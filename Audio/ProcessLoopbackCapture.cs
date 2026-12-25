using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace APforOBS.Audio;

/// <summary>
/// Captures audio from a specific Windows process (and its child process tree)
/// using the Windows 10 2004+ / Windows 11 WASAPI Process Loopback API.
/// </summary>
public sealed class ProcessLoopbackCapture : IDisposable
{
    private const string VIRTUAL_AUDIO_DEVICE_PROCESS_LOOPBACK = "VAD\\Process_Loopback";
    private const uint AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK = 1;
    private const uint PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE = 0;

    private const int AUDCLNT_SHAREMODE_SHARED = 0;
    private const uint AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
    private const uint AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM = 0x80000000;
    private const uint AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY = 0x08000000;
    private const uint AUDCLNT_BUFFERFLAGS_SILENT = 0x2;

    private static readonly Guid IID_IAudioClient = new("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
    private static readonly Guid IID_IAudioCaptureClient = new("C8ADBD64-E71E-48a0-A4DE-185C395CD317");

    private readonly uint _processId;
    private readonly WaveFormat _waveFormat;

    private Thread? _captureThread;
    private volatile bool _isCapturing;
    private bool _disposed;

    public WaveFormat WaveFormat => _waveFormat;
    public bool IsCapturing => _isCapturing;

    public event Action<byte[], int>? DataAvailable;
    public event Action<Exception?>? RecordingStopped;

    public ProcessLoopbackCapture(int processId, int sampleRate = 48000, int channels = 2)
    {
        _processId = (uint)processId;
        _waveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, channels);
    }

    public void StartRecording()
    {
        if (_isCapturing) return;

        using var initDone = new ManualResetEventSlim(false);
        ExceptionDispatchInfo? initError = null;
        int bytesPerFrame = _waveFormat.BlockAlign;

        _captureThread = new Thread(() =>
        {
            IAudioClient? audioClient = null;
            IAudioCaptureClient? captureClient = null;
            bool started = false;
            Exception? captureError = null;
            bool initSignaled = false;

            try
            {
                var activationParams = new AUDIOCLIENT_ACTIVATION_PARAMS
                {
                    ActivationType = AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK,
                    ProcessLoopbackParams = new AUDIOCLIENT_PROCESS_LOOPBACK_PARAMS
                    {
                        TargetProcessId = _processId,
                        ProcessLoopbackMode = PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE
                    }
                };

                int paramsSize = Marshal.SizeOf<AUDIOCLIENT_ACTIVATION_PARAMS>();
                IntPtr paramsPtr = Marshal.AllocHGlobal(paramsSize);
                IntPtr propVariantPtr = Marshal.AllocHGlobal(Marshal.SizeOf<PROPVARIANT>());

                try
                {
                    Marshal.StructureToPtr(activationParams, paramsPtr, false);

                    var propVariant = new PROPVARIANT
                    {
                        vt = 65, // VT_BLOB
                        blob = new BLOB
                        {
                            cbSize = (uint)paramsSize,
                            pBlobData = paramsPtr
                        }
                    };
                    Marshal.StructureToPtr(propVariant, propVariantPtr, false);

                    var handler = new ActivateAudioInterfaceCompletionHandler();
                    int hr = ActivateAudioInterfaceAsync(
                        VIRTUAL_AUDIO_DEVICE_PROCESS_LOOPBACK,
                        IID_IAudioClient,
                        propVariantPtr,
                        handler,
                        out var asyncOp);

                    Marshal.ThrowExceptionForHR(hr);

                    audioClient = handler.WaitForAudioClient(TimeSpan.FromSeconds(5));
                    GC.KeepAlive(asyncOp);
                }
                finally
                {
                    Marshal.FreeHGlobal(propVariantPtr);
                    Marshal.FreeHGlobal(paramsPtr);
                }

                // Initialize IAudioClient in loopback mode with explicit WAVEFORMATEX (48kHz 32-bit IEEE float stereo)
                var wfx = new WAVEFORMATEX
                {
                    wFormatTag = 3, // WAVE_FORMAT_IEEE_FLOAT
                    nChannels = (ushort)_waveFormat.Channels,
                    nSamplesPerSec = (uint)_waveFormat.SampleRate,
                    wBitsPerSample = (ushort)_waveFormat.BitsPerSample,
                    nBlockAlign = (ushort)_waveFormat.BlockAlign,
                    nAvgBytesPerSec = (uint)_waveFormat.AverageBytesPerSecond,
                    cbSize = 0
                };

                IntPtr formatPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WAVEFORMATEX>());
                try
                {
                    Marshal.StructureToPtr(wfx, formatPtr, false);
                    long bufferDuration = 200_000; // 20 ms in 100-ns units
                    uint flags = AUDCLNT_STREAMFLAGS_LOOPBACK
                               | AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM
                               | AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY;

                    int hr = audioClient.Initialize(
                        AUDCLNT_SHAREMODE_SHARED,
                        flags,
                        bufferDuration,
                        0,
                        formatPtr,
                        Guid.Empty);

                    Marshal.ThrowExceptionForHR(hr);
                }
                finally
                {
                    Marshal.FreeHGlobal(formatPtr);
                }

                int serviceHr = audioClient.GetService(IID_IAudioCaptureClient, out object captureObj);
                Marshal.ThrowExceptionForHR(serviceHr);
                captureClient = (IAudioCaptureClient)captureObj;

                int startHr = audioClient.Start();
                Marshal.ThrowExceptionForHR(startHr);

                _isCapturing = true;
                started = true;
                initSignaled = true;
                initDone.Set();

                // Capture loop on the same MTA thread that created the COM objects
                byte[] buffer = new byte[48000 * bytesPerFrame / 10]; // 100ms scratch buffer
                while (_isCapturing)
                {
                    int hr = captureClient.GetNextPacketSize(out uint packetLength);
                    if (hr < 0)
                    {
                        Marshal.ThrowExceptionForHR(hr);
                    }

                    if (packetLength == 0)
                    {
                        Thread.Sleep(5);
                        continue;
                    }

                    while (packetLength > 0 && _isCapturing)
                    {
                        hr = captureClient.GetBuffer(
                            out IntPtr dataPtr,
                            out uint numFramesToRead,
                            out uint flags,
                            out _,
                            out _);

                        if (hr < 0)
                        {
                            Marshal.ThrowExceptionForHR(hr);
                        }

                        try
                        {
                            int byteCount = (int)(numFramesToRead * bytesPerFrame);
                            if (byteCount > 0)
                            {
                                if (buffer.Length < byteCount)
                                {
                                    buffer = new byte[byteCount];
                                }

                                if ((flags & AUDCLNT_BUFFERFLAGS_SILENT) != 0 || dataPtr == IntPtr.Zero)
                                {
                                    Array.Clear(buffer, 0, byteCount);
                                }
                                else
                                {
                                    Marshal.Copy(dataPtr, buffer, 0, byteCount);
                                }

                                DataAvailable?.Invoke(buffer, byteCount);
                            }
                        }
                        finally
                        {
                            captureClient.ReleaseBuffer(numFramesToRead);
                        }

                        hr = captureClient.GetNextPacketSize(out packetLength);
                        if (hr < 0) break;
                    }
                }
            }
            catch (Exception ex)
            {
                if (!started)
                {
                    initError = ExceptionDispatchInfo.Capture(ex);
                }
                else
                {
                    captureError = ex;
                }
            }
            finally
            {
                _isCapturing = false;
                try { audioClient?.Stop(); } catch { }

                if (captureClient != null)
                {
                    try { Marshal.ReleaseComObject(captureClient); } catch { }
                }

                if (audioClient != null)
                {
                    try { Marshal.ReleaseComObject(audioClient); } catch { }
                }

                if (!initSignaled)
                {
                    initDone.Set();
                }

                if (started)
                {
                    RecordingStopped?.Invoke(captureError);
                }
            }
        })
        {
            IsBackground = true,
            Name = "APforOBS-LoopbackCapture",
            Priority = ThreadPriority.AboveNormal
        };

        _captureThread.SetApartmentState(ApartmentState.MTA);
        _captureThread.Start();

        initDone.Wait();

        if (initError != null)
        {
            _captureThread.Join(1000);
            _captureThread = null;
            initError.Throw();
        }
    }

    public void StopRecording()
    {
        _isCapturing = false;
        _captureThread?.Join(1000);
        _captureThread = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopRecording();
    }

    #region Native Interop

    [DllImport("mmdevapi.dll", ExactSpelling = true)]
    private static extern int ActivateAudioInterfaceAsync(
        [In, MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath,
        [In, MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        [In] IntPtr activationParams,
        [In] IActivateAudioInterfaceCompletionHandler completionHandler,
        out IActivateAudioInterfaceAsyncOperation activationOperation);

    [StructLayout(LayoutKind.Sequential)]
    private struct AUDIOCLIENT_PROCESS_LOOPBACK_PARAMS
    {
        public uint TargetProcessId;
        public uint ProcessLoopbackMode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AUDIOCLIENT_ACTIVATION_PARAMS
    {
        public uint ActivationType;
        public AUDIOCLIENT_PROCESS_LOOPBACK_PARAMS ProcessLoopbackParams;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BLOB
    {
        public uint cbSize;
        public IntPtr pBlobData;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPVARIANT
    {
        public ushort vt;
        public ushort wReserved1;
        public ushort wReserved2;
        public ushort wReserved3;
        public BLOB blob;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WAVEFORMATEX
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [ComImport]
    [Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAgileObject { }

    [ComImport]
    [Guid("41D949AB-9862-444A-80F6-C261334DA5EB")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceCompletionHandler
    {
        void ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation);
    }

    [ComImport]
    [Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceAsyncOperation
    {
        void GetActivateResult(
            out int activateResult,
            [MarshalAs(UnmanagedType.IUnknown)] out object activatedInterface);
    }

    [ComImport]
    [Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig]
        int Initialize(
            int shareMode,
            uint streamFlags,
            long hnsBufferDuration,
            long hnsPeriodicity,
            IntPtr pFormat,
            [In, MarshalAs(UnmanagedType.LPStruct)] Guid audioSessionGuid);

        [PreserveSig]
        int GetBufferSize(out uint numBufferFrames);

        [PreserveSig]
        int GetStreamLatency(out long phnsLatency);

        [PreserveSig]
        int GetCurrentPadding(out uint numPaddingFrames);

        [PreserveSig]
        int IsFormatSupported(int shareMode, IntPtr pFormat, out IntPtr ppClosestMatch);

        [PreserveSig]
        int GetMixFormat(out IntPtr ppDeviceFormat);

        [PreserveSig]
        int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);

        [PreserveSig]
        int Start();

        [PreserveSig]
        int Stop();

        [PreserveSig]
        int Reset();

        [PreserveSig]
        int SetEventHandle(IntPtr eventHandle);

        [PreserveSig]
        int GetService(
            [In, MarshalAs(UnmanagedType.LPStruct)] Guid riid,
            [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
    }

    [ComImport]
    [Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig]
        int GetBuffer(
            out IntPtr ppData,
            out uint pNumFramesToRead,
            out uint pdwFlags,
            out ulong pu64DevicePosition,
            out ulong pu64QPCPosition);

        [PreserveSig]
        int ReleaseBuffer(uint numFramesRead);

        [PreserveSig]
        int GetNextPacketSize(out uint pNumFramesInNextPacket);
    }

    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.None)]
    private sealed class ActivateAudioInterfaceCompletionHandler : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        private readonly TaskCompletionSource<IAudioClient> _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation)
        {
            try
            {
                activateOperation.GetActivateResult(out int hr, out object activatedInterface);
                if (hr < 0)
                {
                    _tcs.TrySetException(Marshal.GetExceptionForHR(hr) ?? new COMException("ActivateAudioInterfaceAsync failed", hr));
                    return;
                }

                _tcs.TrySetResult((IAudioClient)activatedInterface);
            }
            catch (Exception ex)
            {
                _tcs.TrySetException(ex);
            }
        }

        public IAudioClient WaitForAudioClient(TimeSpan timeout)
        {
            if (!_tcs.Task.Wait(timeout))
            {
                throw new TimeoutException("Timed out waiting for WASAPI Process Loopback activation.");
            }
            return _tcs.Task.Result;
        }
    }

    #endregion
}
