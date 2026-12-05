using System.Security.Cryptography;
using SonosWindowsBridge.Audio.Encoders;

namespace SonosWindowsBridge.Streaming.Pipeline;

/// <summary>Ein angekündigtes Format mit eigener Token-URL. Ein Formatwechsel erzeugt einen neuen Eintrag.</summary>
internal sealed record PublishedStream(
    int Generation,
    string Path,
    StreamFormat Format,
    ReadOnlyMemory<byte> Silence,
    TimeSpan UnitDuration);

internal sealed class StreamSubscriber(PublishedStream stream, int capacity) : IDisposable
{
    public PublishedStream Stream { get; } = stream;

    public AudioRingBuffer Buffer { get; } = new(
        capacity, stream.Format.Codec == AudioCodec.Wav ? 2 * stream.Format.BitsPerSample / 8 : 1);

    public AutoResetEvent Signal { get; } = new(false);

    /// <summary>Wird gerade mit Audio beliefert (nicht nur Header).</summary>
    public volatile bool Streaming;

    private long _staleSince;

    /// <summary>Das Format wurde abgelöst: keine neuen Daten mehr, die Verbindung läuft mit Stille aus.</summary>
    public bool IsStale => Interlocked.Read(ref _staleSince) != 0;

    public TimeSpan StaleFor => System.Diagnostics.Stopwatch.GetElapsedTime(Interlocked.Read(ref _staleSince));

    public void MarkStale() =>
        Interlocked.CompareExchange(ref _staleSince, System.Diagnostics.Stopwatch.GetTimestamp(), 0);

    public void Dispose() => Signal.Dispose();
}

/// <summary>Nimmt den Encoderstrom entgegen und verteilt ihn auf die verbundenen Empfänger.</summary>
public sealed class StreamHub : IAudioSink
{
    private readonly Lock _gate = new();
    private readonly List<StreamSubscriber> _subscribers = [];
    private readonly UnitConsumer _distribute;
    private AudioPacketizer? _packetizer;
    private PublishedStream? _current;
    private long _lastDisconnect;
    private volatile int _bufferMs;
    private volatile string _title = string.Empty;
    private volatile string _coverUrl = string.Empty;
    private volatile bool _muted;
    private volatile int _fillMs;

    public StreamHub(int bufferMs = StreamingOptions.BalancedBufferMs)
    {
        BufferMs = bufferMs;
        _distribute = Distribute;
    }

    public int BufferMs
    {
        get => _bufferMs;
        set
        {
            StreamingOptions.ValidateBuffer(value);
            _bufferMs = value;
        }
    }

    /// <summary>Blendet alle Verbindungen weich auf Stille aus (vor dem Stoppen).</summary>
    public bool Muted
    {
        get => _muted;
        set => _muted = value;
    }

    /// <summary>Aktueller Vorlauf der gesendeten Daten gegenüber der Echtzeit in Millisekunden.</summary>
    public int FillMs
    {
        get => _fillMs;
        internal set => _fillMs = value;
    }

    /// <summary>ICY-Titel (Quelle und Format); wird je Verbindung einmal gesendet.</summary>
    public string Title
    {
        get => _title;
        set => _title = value ?? string.Empty;
    }

    /// <summary>Cover-Adresse für ICY; leer ohne Cover.</summary>
    public string CoverUrl
    {
        get => _coverUrl;
        set => _coverUrl = value ?? string.Empty;
    }

    /// <summary>Zählt bei jedem Formatwechsel hoch; 0 solange kein Format bekannt ist.</summary>
    public int Generation => Current?.Generation ?? 0;

    /// <summary>Pfad der aktuellen Stream-URL, z. B. <c>/stream/abc.aac</c>.</summary>
    public string? Path => Current?.Path;

    public StreamFormat? Format => Current?.Format;

    /// <summary>Verbindungen, die gerade den aktuellen Stream beziehen.</summary>
    public int ActiveStreams
    {
        get
        {
            lock (_gate)
            {
                return _subscribers.Count(s => s.Streaming && !s.IsStale);
            }
        }
    }

    /// <summary>Zeit seit dem Ende der letzten Verbindung zum aktuellen Stream.</summary>
    public TimeSpan SinceLastDisconnect
    {
        get
        {
            lock (_gate)
            {
                return _lastDisconnect == 0
                    ? TimeSpan.MaxValue
                    : System.Diagnostics.Stopwatch.GetElapsedTime(_lastDisconnect);
            }
        }
    }

    internal PublishedStream? Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    public void OnFormat(StreamFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);

        // Nach einem Gerätefehler kündigt die Engine dasselbe Format erneut an: Stream weiterlaufen lassen.
        var previous = Current;
        if (previous is not null
            && (previous.Format.Codec, previous.Format.SampleRate, previous.Format.BitsPerSample, previous.Format.BitrateKbps)
               == (format.Codec, format.SampleRate, format.BitsPerSample, format.BitrateKbps))
        {
            return;
        }

        var silence = SilenceFrames.Create(format);
        var packetizer = new AudioPacketizer(format);
        var extension = format.Codec == AudioCodec.Aac ? "aac" : "wav";
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

        lock (_gate)
        {
            _packetizer = packetizer;
            _current = new PublishedStream(
                (previous?.Generation ?? 0) + 1, $"/stream/{token}.{extension}", format, silence, packetizer.UnitDuration);

            foreach (var subscriber in _subscribers)
            {
                subscriber.MarkStale();
                subscriber.Signal.Set();
            }
        }
    }

    public void OnData(ReadOnlySpan<byte> data) => _packetizer?.Push(data, _distribute);

    internal StreamSubscriber? Subscribe(string path)
    {
        lock (_gate)
        {
            if (_current is null || !string.Equals(_current.Path, path, StringComparison.Ordinal))
            {
                return null;
            }

            var capacity = (int)Math.Ceiling((BufferMs + 500) / _current.UnitDuration.TotalMilliseconds);
            var subscriber = new StreamSubscriber(_current, capacity);
            _subscribers.Add(subscriber);
            return subscriber;
        }
    }

    internal void Unsubscribe(StreamSubscriber subscriber)
    {
        lock (_gate)
        {
            _subscribers.Remove(subscriber);
            if (subscriber.Streaming && !subscriber.IsStale)
            {
                _lastDisconnect = System.Diagnostics.Stopwatch.GetTimestamp();
            }

            subscriber.Dispose();
        }
    }

    private void Distribute(ReadOnlySpan<byte> unit)
    {
        lock (_gate)
        {
            foreach (var subscriber in _subscribers)
            {
                if (!subscriber.IsStale)
                {
                    subscriber.Buffer.Write(unit);
                    subscriber.Signal.Set();
                }
            }
        }
    }
}
