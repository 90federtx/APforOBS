using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace APforOBS.Audio;

public sealed class AudioDeviceItem
{
    public string Id { get; init; } = string.Empty;
    public string FriendlyName { get; init; } = string.Empty;
    public bool IsVirtualCable =>
        FriendlyName.Contains("CABLE", StringComparison.OrdinalIgnoreCase) ||
        FriendlyName.Contains("VoiceMeeter", StringComparison.OrdinalIgnoreCase) ||
        FriendlyName.Contains("Voicemod", StringComparison.OrdinalIgnoreCase);

    public int VirtualPriority
    {
        get
        {
            if (FriendlyName.Contains("CABLE Input", StringComparison.OrdinalIgnoreCase)) return 0;
            if (FriendlyName.Contains("CABLE", StringComparison.OrdinalIgnoreCase)) return 1;
            if (FriendlyName.Contains("VoiceMeeter", StringComparison.OrdinalIgnoreCase)) return 2;
            if (FriendlyName.Contains("Voicemod", StringComparison.OrdinalIgnoreCase)) return 3;
            return 99;
        }
    }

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
    /// Finds the Apple Music process that is actively producing audio.
    /// On Windows, Apple Music routes playback through AMPLibraryAgent.exe (a separate
    /// process tree under svchost.exe), so we inspect active WASAPI sessions first.
    /// </summary>
    public static Process? FindAppleMusicProcess()
    {
        string[] candidateNames = ["AMPLibraryAgent", "AppleMusic", "iTunes"];

        // Tier 1: Inspect active WASAPI render sessions and pick the matching process with audio activity
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);

            uint bestPid = 0;
            float bestPeak = -1f;
            bool bestIsAmpAgent = false;

            foreach (var dev in devices)
            {
                try
                {
                    var sessions = dev.AudioSessionManager.Sessions;
                    for (int i = 0; i < sessions.Count; i++)
                    {
                        var session = sessions[i];
                        uint pid = session.GetProcessID;
                        if (pid == 0) continue;

                        string? procName = null;
                        try
                        {
                            using var p = Process.GetProcessById((int)pid);
                            procName = p.ProcessName;
                        }
                        catch
                        {
                            continue;
                        }

                        if (!candidateNames.Any(n => string.Equals(n, procName, StringComparison.OrdinalIgnoreCase)))
                            continue;

                        float peak = session.AudioMeterInformation.MasterPeakValue;
                        bool isActive = session.State == AudioSessionState.AudioSessionStateActive || peak > 0.0001f;
                        if (!isActive) continue;

                        bool isAmpAgent = string.Equals(procName, "AMPLibraryAgent", StringComparison.OrdinalIgnoreCase);
                        bool isBetter = bestPid == 0
                            || peak > bestPeak + 0.0001f
                            || (Math.Abs(peak - bestPeak) <= 0.0001f && isAmpAgent && !bestIsAmpAgent);

                        if (isBetter)
                        {
                            bestPid = pid;
                            bestPeak = peak;
                            bestIsAmpAgent = isAmpAgent;
                        }
                    }
                }
                catch
                {
                    // Skip problematic endpoints
                }
                finally
                {
                    dev.Dispose();
                }
            }

            if (bestPid != 0)
            {
                return Process.GetProcessById((int)bestPid);
            }
        }
        catch
        {
            // Fall through to Tier 2 process name lookup
        }

        // Tier 2: Process fallback when playback is paused (AMPLibraryAgent first)
        foreach (var name in candidateNames)
        {
            var procs = Process.GetProcessesByName(name);
            if (procs.Length > 0)
            {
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
