using System.Diagnostics;
using System.Runtime.InteropServices;
using SonosWindowsBridge.Audio.Devices;

namespace SonosWindowsBridge.Audio.Capture;

/// <summary>
/// Setzt <see cref="CaptureSettings"/> in einen oder mehrere Loopback-Clients um.
/// Erzeugung und Zugriff ausschließlich auf dem Capture-Thread (MTA).
/// </summary>
internal sealed class CaptureSession : IDisposable
{
    private readonly CaptureSettings _settings;
    private readonly EventWaitHandle _signal;
    private readonly Dictionary<(int ProcessId, bool Exclude), (int Key, LoopbackClient Client)> _processes = [];
    private readonly StereoMixer _mixer;
    private readonly Stopwatch _sinceRescan = Stopwatch.StartNew();
    private readonly Action<float[], int> _push;
    private readonly ChannelLayout _processLayout = ChannelLayout.Stereo;
    private LoopbackClient? _device;
    private string? _deviceId;
    private float[] _scratch = new float[8192];
    private int _nextKey;
    private int _currentKey;

    public CaptureSession(CaptureSettings settings, int processSampleRate, EventWaitHandle signal)
    {
        _settings = settings;
        _signal = signal;

        try
        {
            if (settings.Mode is CaptureMode.DefaultDevice or CaptureMode.SpecificDevice)
            {
                _deviceId = ResolveDeviceId();
                _device = LoopbackClient.ForDevice(_deviceId, signal);
                SampleRate = _device.SampleRate;
            }
            else
            {
                // Process Loopback hat kein eigenes Format: die Mischrate des Standardgeräts ist die native.
                var mixRate = 48000;
                if (AudioDeviceService.GetDefaultDeviceId() is { } id)
                {
                    (mixRate, _processLayout) = LoopbackClient.GetMixFormat(id);
                }

                SampleRate = processSampleRate != 0 ? processSampleRate : mixRate % 11025 == 0 ? 44100 : 48000;
            }

            _mixer = new StereoMixer(maxLagFrames: SampleRate / 10, capacityFrames: SampleRate);
            _push = (samples, frames) => _mixer.Push(_currentKey, samples.AsSpan(0, frames * 2));

            if (_device is not null)
            {
                _mixer.Add(_currentKey);
            }
            else
            {
                SyncProcesses();
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public int SampleRate { get; }

    private float _centerGain = 0.70794576f;
    private float _surroundGain = 0.70794576f;

    public bool IsDownmixing =>
        _device?.IsDownmixing ?? _processes.Values.Any(p => p.Client.IsDownmixing);

    /// <summary>Anteile für den 5.1/7.1-Downmix.</summary>
    public void SetDownmix(float centerDb, float surroundDb)
    {
        _centerGain = MathF.Pow(10f, centerDb / 20f);
        _surroundGain = MathF.Pow(10f, surroundDb / 20f);
    }

    /// <summary>Wahr, wenn im Modus DefaultDevice inzwischen ein anderes Gerät Standard ist.</summary>
    public bool DefaultDeviceMoved() =>
        _settings.Mode == CaptureMode.DefaultDevice && AudioDeviceService.GetDefaultDeviceId() != _deviceId;

    /// <summary>Liest alle Quellen und schreibt das Mischergebnis nach <paramref name="target"/>.</summary>
    public void Read(Span<float> target, Action<ReadOnlySpan<float>> onBlock, float[] blockBuffer)
    {
        if (_device is not null)
        {
            _currentKey = 0;
            ApplyDownmix(_device);
            _device.Drain(ref _scratch, _push);
        }
        else
        {
            if (_sinceRescan.Elapsed > TimeSpan.FromSeconds(1))
            {
                SyncProcesses();
            }

            foreach (var (key, client) in _processes.Values)
            {
                _currentKey = key;
                ApplyDownmix(client);
                client.Drain(ref _scratch, _push);
            }
        }

        int frames;
        while ((frames = _mixer.Pull(target)) > 0)
        {
            onBlock(blockBuffer.AsSpan(0, frames * 2));
        }
    }

    public void Dispose()
    {
        _device?.Dispose();
        _device = null;

        foreach (var (_, client) in _processes.Values)
        {
            client.Dispose();
        }

        _processes.Clear();
    }

    private void ApplyDownmix(LoopbackClient client)
    {
        client.CenterGain = _centerGain;
        client.SurroundGain = _surroundGain;
    }

    private string ResolveDeviceId() =>
        _settings.Mode == CaptureMode.SpecificDevice
            ? _settings.DeviceId!
            : AudioDeviceService.GetDefaultDeviceId()
              ?? throw new InvalidOperationException("Kein Standard-Wiedergabegerät vorhanden.");

    private void SyncProcesses()
    {
        _sinceRescan.Restart();
        var wanted = ResolveTargets();

        foreach (var target in _processes.Keys.Where(k => !wanted.Contains(k)).ToList())
        {
            var (key, client) = _processes[target];
            client.Dispose();
            _mixer.Remove(key);
            _processes.Remove(target);
        }

        foreach (var target in wanted.Where(t => !_processes.ContainsKey(t)))
        {
            try
            {
                var client = LoopbackClient.ForProcess(
                    target.ProcessId, target.Exclude, SampleRate, _processLayout, _signal);
                var key = ++_nextKey;
                _mixer.Add(key);
                _processes[target] = (key, client);
            }
            catch (COMException) when (!target.Exclude)
            {
                // Prozess ist inzwischen beendet; beim nächsten Abgleich erneut prüfen.
            }
        }
    }

    private HashSet<(int ProcessId, bool Exclude)> ResolveTargets()
    {
        var snapshot = ProcessSnapshot.Capture();
        var names = _settings.Apps.Select(ProcessSnapshot.Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var named = snapshot.FindByName(names).Select(snapshot.AppRoot).ToHashSet();
        var namedRoots = named.Where(p => !named.Any(o => o != p && snapshot.IsDescendant(p, o))).ToList();

        if (_settings.Mode == CaptureMode.IncludeApps)
        {
            return namedRoots.Select(p => (p, false)).ToHashSet();
        }

        // Windows kann pro Client nur EINEN Prozessbaum ausschließen.
        if (namedRoots.Count <= 1)
        {
            return [(namedRoots.Count == 1 ? namedRoots[0] : Environment.ProcessId, true)];
        }

        // Mehrere Ausschlüsse: alle übrigen Apps mit Audio-Session einzeln aufnehmen und mischen.
        var candidates = AudioDeviceService.GetSessions()
            .Select(s => snapshot.AppRoot(s.ProcessId))
            .Where(p => p != Environment.ProcessId
                && !namedRoots.Any(x => x == p || snapshot.IsDescendant(p, x) || snapshot.IsDescendant(x, p)))
            .ToHashSet();

        return candidates
            .Where(p => !candidates.Any(o => o != p && snapshot.IsDescendant(p, o)))
            .Select(p => (p, false))
            .ToHashSet();
    }
}
