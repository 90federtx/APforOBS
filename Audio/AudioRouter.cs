using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace APforOBS.Audio;

public sealed class AudioDeviceItem
{
    public string Id { get; init; } = string.Empty;
    public string FriendlyName { get; init; } = string.Empty;
    public bool IsVirtualCable =>
        FriendlyName.Contains("CABLE", StringComparison.OrdinalIgnoreCase) ||
        FriendlyName.Contains("VoiceMeeter", StringComparison.OrdinalIgnoreCase) ||
        FriendlyName.Contains("Virtual", StringComparison.OrdinalIgnoreCase);

    public override string ToString() => IsVirtualCable ? $"[Virtuale] {FriendlyName}" : FriendlyName;
}

/// <summary>
/// Routes audio captured from a target process (default: Apple Music)
/// to a selected WASAPI output device, calculating real-time peak levels.
/// </summary>
public sealed class AudioRouter : IDisposable
{
    private ProcessLoopbackCapture? _capture;
    private BufferedWaveProvider? _buffer;
    private WasapiOut? _output;
    private float _gain = 1.0f;
    private bool _disposed;

    public bool IsRunning => _capture?.IsCapturing == true;
    public int? ActiveProcessId { get; private set; }
    public string? ActiveProcessName { get; private set; }

    public float Gain
    {
        get => _gain;
        set => _gain = Math.Clamp(value, 0f, 2.0f);
    }

    /// <summary>
    /// Fires with peak audio level (0.0 to 1.0) on each captured audio packet.
    /// </summary>
    public event Action<float>? PeakLevelChanged;

    /// <summary>
    /// Fires when routing stops unexpectedly or cleanly.
    /// </summary>
    public event Action<string?>? Stopped;

    public static List<AudioDeviceItem> GetOutputDevices()
    {
        var devices = new List<AudioDeviceItem>();
        using var enumerator = new MMDeviceEnumerator();
        foreach (var dev in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            devices.Add(new AudioDeviceItem
            {
                Id = dev.ID,
                FriendlyName = dev.FriendlyName
            });
        }
        return devices;
    }

    /// <summary>
    /// Finds the running Apple Music process on Windows (AppleMusic.exe or AMPLibraryAgent.exe).
    /// </summary>
    public static Process? FindAppleMusicProcess()
    {
        string[] candidateNames = ["AppleMusic", "AMPLibraryAgent", "iTunes"];
        foreach (var name in candidateNames)
        {
            var procs = Process.GetProcessesByName(name);
            if (procs.Length > 0)
            {
                // Prefer the process with a main window handle if multiple exist
                var withWindow = procs.FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero);
                var chosen = withWindow ?? procs[0];
                foreach (var p in procs)
                {
                    if (p != chosen) p.Dispose();
                }
                return chosen;
            }
        }
        return null;
    }

    public void Start(int processId, string processName, string outputDeviceId)
    {
        Stop();

        using var enumerator = new MMDeviceEnumerator();
        var device = enumerator.GetDevice(outputDeviceId);

        _capture = new ProcessLoopbackCapture(processId, sampleRate: 48000, channels: 2);
        _buffer = new BufferedWaveProvider(_capture.WaveFormat)
        {
            DiscardOnBufferOverflow = true,
            BufferDuration = TimeSpan.FromMilliseconds(200),
            ReadFully = true
        };

        _output = new WasapiOut(device, AudioClientShareMode.Shared, useEventSync: true, latency: 30);
        _output.Init(_buffer);

        _capture.DataAvailable += OnDataAvailable;
        _capture.RecordingStopped += OnRecordingStopped;

        _output.Play();
        _capture.StartRecording();

        ActiveProcessId = processId;
        ActiveProcessName = processName;
    }

    private void OnDataAvailable(byte[] data, int byteCount)
    {
        if (_buffer == null || byteCount <= 0) return;

        float peak = 0f;
        float gain = _gain;

        // 32-bit IEEE float samples
        int sampleCount = byteCount / 4;
        for (int i = 0; i < sampleCount; i++)
        {
            int offset = i * 4;
            float sample = BitConverter.ToSingle(data, offset);

            if (Math.Abs(gain - 1.0f) > 0.001f)
            {
                sample = Math.Clamp(sample * gain, -1.0f, 1.0f);
                BitConverter.TryWriteBytes(data.AsSpan(offset, 4), sample);
            }

            float abs = Math.Abs(sample);
            if (abs > peak) peak = abs;
        }

        _buffer.AddSamples(data, 0, byteCount);
        PeakLevelChanged?.Invoke(Math.Min(1.0f, peak));
    }

    private void OnRecordingStopped(Exception? ex)
    {
        Stopped?.Invoke(ex?.Message);
    }

    public void Stop()
    {
        if (_capture != null)
        {
            _capture.DataAvailable -= OnDataAvailable;
            _capture.RecordingStopped -= OnRecordingStopped;
            _capture.Dispose();
            _capture = null;
        }

        if (_output != null)
        {
            try { _output.Stop(); } catch { }
            _output.Dispose();
            _output = null;
        }

        _buffer = null;
        ActiveProcessId = null;
        ActiveProcessName = null;
        PeakLevelChanged?.Invoke(0f);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }
}
