using System.Diagnostics;
using System.Runtime.InteropServices;
using SonosWindowsBridge.Audio.Capture;
using SonosWindowsBridge.Audio.Devices;
using SonosWindowsBridge.Audio.Dsp;
using SonosWindowsBridge.Audio.Encoders;

namespace SonosWindowsBridge.Audio;

/// <summary>
/// Capture → DSP → Telemetrie → Resampler/Encoder auf einem eigenen MTA-Thread.
/// Alle Einstellungen sind im Betrieb änderbar. Events kommen vom Audio-Thread.
/// </summary>
public sealed class AudioEngine : IDisposable
{
    private readonly IAudioSink _sink;
    private readonly AudioDeviceService _devices = new();
    private readonly AutoResetEvent _signal = new(false);
    private readonly DspChain _dsp = new();
    private volatile CaptureSettings _capture = new();
    private volatile DspSettings _dspSettings = new();
    private volatile OutputSettings _output = new();
    private volatile SilenceSettings _silence = new();
    private volatile bool _stopping;
    private volatile bool _devicesChanged;
    private volatile SignalPath _signalPath;
    private Thread? _thread;

    public AudioEngine(IAudioSink sink)
    {
        ArgumentNullException.ThrowIfNull(sink);
        _sink = sink;
        _devices.DevicesChanged += OnDevicesChanged;
    }

    /// <summary>Fehler im laufenden Betrieb; die Engine versucht es danach erneut.</summary>
    public event Action<Exception>? Faulted;

    /// <summary>Stille (true) bzw. wieder Signal (false), z. B. für Auto-Pause.</summary>
    public event Action<bool>? SilenceChanged;

    public AudioTelemetry Telemetry { get; } = new();

    public SignalPath SignalPath => _signalPath;

    public CaptureSettings Capture
    {
        get => _capture;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            value.Validate();
            _capture = value;
        }
    }

    public DspSettings Dsp
    {
        get => _dspSettings;
        set => _dspSettings = value ?? throw new ArgumentNullException(nameof(value));
    }

    public OutputSettings Output
    {
        get => _output;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            value.Validate();
            if (value.Codec == AudioCodec.Aac)
            {
                EnsureBitrate(value);
            }

            _output = value;
        }
    }

    public SilenceSettings Silence
    {
        get => _silence;
        set => _silence = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Startet die Verarbeitung und wirft, wenn die Quelle nicht geöffnet werden kann.</summary>
    public void Start()
    {
        if (_thread is not null)
        {
            throw new InvalidOperationException("Die Engine läuft bereits.");
        }

        _stopping = false;
        _devices.StartWatching();

        var started = new TaskCompletionSource();
        _thread = new Thread(() => Run(started))
        {
            IsBackground = true,
            Name = "Audio capture",
            Priority = ThreadPriority.Highest
        };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();

        try
        {
            started.Task.GetAwaiter().GetResult();
        }
        catch
        {
            _thread.Join();
            _thread = null;
            throw;
        }
    }

    public void Stop()
    {
        if (_thread is null)
        {
            return;
        }

        _stopping = true;
        _signal.Set();
        _thread.Join();
        _thread = null;
        Telemetry.Clear();
    }

    public void Dispose()
    {
        Stop();
        _devices.DevicesChanged -= OnDevicesChanged;
        _devices.Dispose();
        _signal.Dispose();
    }

    private static void EnsureBitrate(OutputSettings settings)
    {
        int[] rates = settings.SampleRate == OutputSampleRate.Auto ? [44100, 48000] : [(int)settings.SampleRate];
        foreach (var rate in rates)
        {
            var supported = AacEncoder.GetSupportedBitrates(rate);
            if (!supported.Contains(settings.AacBitrateKbps))
            {
                throw new NotSupportedException(
                    $"Der Windows-AAC-Encoder unterstützt {settings.AacBitrateKbps} kbps bei {rate} Hz nicht. "
                    + $"Verfügbar: {string.Join(", ", supported)} kbps.");
            }
        }
    }

    private void OnDevicesChanged() => _devicesChanged = true;

    private void Run(TaskCompletionSource started)
    {
        CaptureSession? session = null;
        try
        {
            using var pipeline = new EncoderPipeline(_sink);
            var block = new float[8192];
            var silence = new SilenceDetector();
            var sinceData = Stopwatch.StartNew();
            var cleared = true;
            var capture = _capture;
            session = Open(capture);

            // Format auch ohne Audiodaten ankündigen: Geräte-Loopback liefert bei Leerlauf nichts.
            pipeline.Process([], session.SampleRate, _output);
            started.SetResult();

            void OnBlock(ReadOnlySpan<float> data)
            {
                var samples = block.AsSpan(0, data.Length);
                silence.Observe(samples, _silence);
                _dsp.Process(samples, _dspSettings, session!.SampleRate);
                Telemetry.Write(samples, session.SampleRate);
                pipeline.Passthrough = _dspSettings.IsNeutral;
                pipeline.Process(samples, session.SampleRate, _output);
                _signalPath = Classify(pipeline, session);
                sinceData.Restart();
                cleared = false;
            }

            while (!_stopping)
            {
                _signal.WaitOne(10);

                try
                {
                    var reopen = !ReferenceEquals(capture, _capture);
                    if (_devicesChanged)
                    {
                        _devicesChanged = false;
                        reopen |= session?.DefaultDeviceMoved() ?? true;
                    }

                    if (reopen || session is null)
                    {
                        session?.Dispose();
                        session = null;
                        capture = _capture;
                        session = Open(capture);
                    }

                    var dsp = _dspSettings;
                    session.SetDownmix(dsp.CenterDb, dsp.SurroundDb);
                    session.Read(block, OnBlock, block);
                    pipeline.Process([], session.SampleRate, _output);

                    // Länger als jede normale Paketlücke ohne Daten: Wiedergabe steht.
                    if (sinceData.ElapsedMilliseconds > 100)
                    {
                        _dsp.Reset();
                        pipeline.Idle();
                    }

                    if (!cleared && sinceData.ElapsedMilliseconds > 200)
                    {
                        Telemetry.Clear();
                        cleared = true;
                    }

                    if (silence.Update(_silence))
                    {
                        SilenceChanged?.Invoke(silence.IsSilent);
                    }
                }
                catch (Exception ex) when (ex is COMException or InvalidOperationException or TimeoutException
                    or NotSupportedException or ArgumentException or IOException)
                {
                    // Gerät abgezogen, Dienst neu gestartet o. Ä.: schließen und später neu öffnen.
                    Faulted?.Invoke(ex);
                    session?.Dispose();
                    session = null;
                    pipeline.Reset();
                    _signal.WaitOne(1000);
                }
            }
        }
        catch (Exception ex)
        {
            if (!started.TrySetException(ex))
            {
                Faulted?.Invoke(ex);
            }
        }
        finally
        {
            session?.Dispose();
        }
    }

    private SignalPath Classify(EncoderPipeline pipeline, CaptureSession session)
    {
        if (!_dspSettings.IsNeutral || session.IsDownmixing
            || pipeline.Format is not { Codec: AudioCodec.Wav } format || format.SampleRate != session.SampleRate)
        {
            return SignalPath.Processed;
        }

        // Erst nach einer Sekunde ununterbrochen ohne Rundung (Stereo: zwei Werte je Frame).
        return pipeline.ExactRun >= format.SampleRate * 2L ? SignalPath.BitExact : SignalPath.Unprocessed;
    }

    private CaptureSession Open(CaptureSettings settings)
    {
        // Auto (0): die Sitzung übernimmt die Mischrate von Windows.
        return new CaptureSession(settings, (int)_output.SampleRate, _signal);
    }
}
