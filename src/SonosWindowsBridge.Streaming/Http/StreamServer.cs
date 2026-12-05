using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using SonosWindowsBridge.Audio.Encoders;
using SonosWindowsBridge.Streaming.Pipeline;

namespace SonosWindowsBridge.Streaming.Http;

/// <summary>
/// HTTP/1.0-Server für den Live-Strom: kein chunked, Ende = Verbindungsende. Jeder Empfänger bekommt
/// einen eigenen Thread, Ringpuffer und <see cref="OutputRateGovernor"/>.
/// </summary>
public sealed class StreamServer : IDisposable
{
    // Sonos öffnet je Start eine Probe- und eine Stream-Verbindung; beim Formatwechsel laufen alte noch aus.
    private const int MaxClients = 16; // dazu kurze Cover-Abrufe
    private static readonly TimeSpan StaleLimit = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan IcyRejectWindow = TimeSpan.FromSeconds(10);
    private const int MaxRequestBytes = 8192;

    /// <summary>Soviel Stille geht sofort an jede neue Verbindung, damit der Player schnell anläuft.</summary>
    private const int InitialBurstMs = 350;

    /// <summary>Soviel Audio muss nach Start oder Stille bereitliegen, bevor es gesendet wird.</summary>
    private const int PrefillMs = 30;

    // Anlauf und Probeverbindungen zählen nicht als Störung.
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(10);

    private readonly StreamHub _hub;
    private readonly TcpListener _listener;
    private readonly Func<IPAddress, bool> _allow;
    private readonly bool _icy;
    private readonly string _stationName;
    private readonly Lock _gate = new();
    private readonly Dictionary<TcpClient, Thread> _clients = [];
    private Thread? _acceptThread;
    private volatile bool _stopping;
    private volatile bool _icyRejected;
    private int _connectionId;

    public StreamServer(
        StreamHub hub,
        IPAddress address,
        int port = 0,
        Func<IPAddress, bool>? allow = null,
        bool icyMetadata = true,
        string stationName = "Windows-PC")
    {
        ArgumentNullException.ThrowIfNull(hub);
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(stationName);

        _hub = hub;
        _allow = allow ?? (_ => true);
        _icy = icyMetadata;
        _stationName = new string(stationName.Where(c => c is >= ' ' and < (char)127).ToArray());
        _listener = new TcpListener(address, port) { ExclusiveAddressUse = true };
    }

    /// <summary>Meldungen zu Verbindungen und abgewiesenen Anfragen (aus Hintergrund-Threads).</summary>
    public event Action<string>? Log;

    /// <summary>Aussetzer (Sendestau) oder Abbruch einer laufenden Verbindung (aus Hintergrund-Threads).</summary>
    public event Action? Disturbed;

    public IPEndPoint EndPoint => (IPEndPoint)_listener.LocalEndpoint;

    public void Start()
    {
        _listener.Start();
        _acceptThread = new Thread(Accept) { IsBackground = true, Name = "Stream accept" };
        _acceptThread.Start();
    }

    public void Dispose()
    {
        if (_stopping)
        {
            return;
        }

        _stopping = true;
        _listener.Stop();
        _acceptThread?.Join();

        List<Thread> threads;
        lock (_gate)
        {
            foreach (var client in _clients.Keys)
            {
                client.Close();
            }

            threads = [.. _clients.Values];
        }

        foreach (var thread in threads)
        {
            thread.Join();
        }
    }

    private void Accept()
    {
        while (!_stopping)
        {
            TcpClient client;
            try
            {
                client = _listener.AcceptTcpClient();
            }
            catch (Exception ex) when (ex is SocketException or InvalidOperationException)
            {
                // Beim Beenden oder bei einer abgebrochenen Annahme.
                continue;
            }

            var remote = (client.Client.RemoteEndPoint as IPEndPoint)?.Address;

            lock (_gate)
            {
                // Die Sonos-App lädt das Cover selbst: Heimnetz zulassen, den Stream prüft Serve.
                if (_stopping || remote is null || (!_allow(remote) && !IsLocalNetwork(remote))
                    || _clients.Count >= MaxClients)
                {
                    Log?.Invoke($"Verbindung von {remote} abgewiesen.");
                    client.Dispose();
                    continue;
                }

                var thread = new Thread(() => Serve(client, remote))
                {
                    IsBackground = true,
                    Name = "Stream client",
                    Priority = ThreadPriority.AboveNormal
                };
                _clients.Add(client, thread);
                thread.Start();
            }
        }
    }

    private void Serve(TcpClient client, IPAddress remote)
    {
        try
        {
            client.NoDelay = true;
            client.ReceiveTimeout = 5000;
            client.SendTimeout = 10000;
            var network = client.GetStream();

            if (ReadRequest(network) is not { } request)
            {
                return;
            }

            if (request.Method is not ("GET" or "HEAD"))
            {
                Respond(network, "HTTP/1.0 405 Method Not Allowed\r\nContent-Length: 0\r\n\r\n");
                return;
            }

            if (request.Path == AppCover.Path)
            {
                SendCover(network, request.Method);
                return;
            }

            if (!_allow(remote))
            {
                Log?.Invoke($"Verbindung von {remote} abgewiesen.");
                return;
            }

            // Sonos tastet WAV-URLs wie spulbare Dateien ab; ein Livestream hat keine Byte-Bereiche.
            if (request.HasRange && request.Path.EndsWith(".wav", StringComparison.Ordinal))
            {
                Log?.Invoke($"{remote}: Range-Anfrage auf WAV abgelehnt (416).");
                Respond(network, "HTTP/1.0 416 Range Not Satisfiable\r\nAccept-Ranges: none\r\n"
                    + "Content-Range: bytes */*\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                return;
            }

            if (_hub.Subscribe(request.Path) is not { } subscriber)
            {
                Log?.Invoke($"{remote}: unbekannte oder veraltete Stream-URL (404).");
                Respond(network, "HTTP/1.0 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                return;
            }

            try
            {
                // ICY nur bei AAC: PCM/WAV ist kein ICY-Format, eingestreute Bytes würden das Signal zerstören.
                var metadata = _icy && !_icyRejected && request.WantsMetadata
                    && subscriber.Stream.Format.Codec == AudioCodec.Aac;
                var head = new StringBuilder("HTTP/1.0 200 OK\r\n")
                    .Append("Content-Type: ").Append(subscriber.Stream.Format.ContentType).Append("\r\n")
                    .Append("Cache-Control: no-cache, no-store\r\nPragma: no-cache\r\nConnection: close\r\n");
                if (subscriber.Stream.Format.Codec == AudioCodec.Wav)
                {
                    // Wie RoomRelay: keine ICY-Header (sonst MP3-Radio-Dekoder), dafür DLNA-Streaming.
                    head.Append("Accept-Ranges: none\r\ntransferMode.dlna.org: Streaming\r\n")
                        .Append("contentFeatures.dlna.org: DLNA.ORG_PN=WAV;DLNA.ORG_OP=00;DLNA.ORG_CI=0;")
                        .Append("DLNA.ORG_FLAGS=01700000000000000000000000000000\r\n");
                }
                else
                {
                    head.Append("icy-name: ").Append(_stationName).Append("\r\n");
                }

                if (metadata)
                {
                    head.Append("icy-metaint: ").Append(IcyWriter.Interval).Append("\r\n");
                }

                Respond(network, head.Append("\r\n").ToString());

                if (request.Method == "GET")
                {
                    var id = Interlocked.Increment(ref _connectionId);
                    var label = $"{remote} #{id} ({subscriber.Stream.Format.ContentType}, ICY {(metadata ? "an" : "aus")})";
                    var duration = Stopwatch.StartNew();
                    Log?.Invoke($"{label}: verbunden.");
                    try
                    {
                        Pump(client, subscriber, metadata);
                    }
                    finally
                    {
                        Log?.Invoke($"{label}: getrennt nach {duration.Elapsed.TotalSeconds:F1} s.");

                        // Beim Ausblenden vor Stop oder Formatwechsel ist das Ende gewollt.
                        if (!_stopping && !subscriber.IsStale && !_hub.Muted && duration.Elapsed > SettleTime)
                        {
                            Disturbed?.Invoke();
                        }

                        // Bricht ein Player den Strom mit Metadaten sofort ab, ab jetzt ohne senden.
                        if (metadata && !_stopping && !subscriber.IsStale && duration.Elapsed < IcyRejectWindow)
                        {
                            _icyRejected = true;
                            Log?.Invoke("ICY-Metadaten werden für diese Übertragung abgeschaltet.");
                        }
                    }
                }
            }
            finally
            {
                _hub.Unsubscribe(subscriber);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or InvalidOperationException)
        {
            if (!_stopping)
            {
                Log?.Invoke($"{remote}: Verbindung beendet ({ex.Message}).");
            }
        }
        finally
        {
            client.Dispose();
            lock (_gate)
            {
                _clients.Remove(client);
            }
        }
    }

    private void Pump(TcpClient client, StreamSubscriber subscriber, bool metadata)
    {
        var stream = subscriber.Stream;

        // Kleiner Kernelpuffer, damit sich dort keine versteckte Latenz ansammelt.
        client.SendBufferSize = Math.Max(8192, stream.Format.BitrateKbps * _hub.BufferMs / 8);

        var writer = new IcyWriter(client.GetStream(), metadata, () => (_hub.Title, _hub.CoverUrl));
        var unit = new byte[AudioRingBuffer.MaxUnitBytes];
        var declicker = stream.Format.Codec == AudioCodec.Wav
            ? new PcmDeclicker(stream.Format.SampleRate, stream.Format.BitsPerSample)
            : null;
        using var resolution = new TimerResolution();
        subscriber.Streaming = true;

        writer.Write(stream.Format.Header.Span);

        var clock = Stopwatch.StartNew();
        var governor = new OutputRateGovernor(clock.Elapsed);

        // Initial-Burst aus Stille. Liegt er über dem eingestellten Vorlauf, baut der Governor
        // den Überschuss direkt nach dem Start wieder ab.
        var burst = TimeSpan.FromMilliseconds(Math.Max(_hub.BufferMs, InitialBurstMs));
        while (governor.Lead(clock.Elapsed) < burst)
        {
            SendSilence();
        }

        var prefill = (int)Math.Ceiling(PrefillMs / stream.UnitDuration.TotalMilliseconds);
        var prefillDuration = stream.UnitDuration * prefill;
        var primed = false;

        // Nach einem Formatwechsel mit Stille weitersenden, bis der Player auf die neue URL wechselt.
        while (!_stopping && !(subscriber.IsStale && subscriber.StaleFor > StaleLimit))
        {
            var muted = _hub.Muted;
            if (muted)
            {
                while (subscriber.Buffer.Read(unit) > 0)
                {
                    // Beim Ausblenden wird kein neues Material mehr gesendet.
                }
            }

            var buffer = TimeSpan.FromMilliseconds(_hub.BufferMs);

            if (!primed && !muted)
            {
                // Erst anlaufen, wenn ein Überschuss (Initial-Burst) abgebaut ist, sonst würde verworfen.
                if (subscriber.Buffer.Count >= prefill && governor.Lead(clock.Elapsed) <= buffer)
                {
                    // Vorlauf auffüllen, damit nach dem Anlauf wieder Reserve gegen Paketjitter da ist.
                    while (governor.Lead(clock.Elapsed) < buffer - prefillDuration)
                    {
                        SendSilence();
                    }

                    primed = true;
                }
                else
                {
                    // Während des Anlaufs nur das Neueste behalten, damit keine Latenz entsteht.
                    subscriber.Buffer.TrimTo(prefill);
                }
            }

            if (subscriber.Buffer.TakeOverflow())
            {
                declicker?.Skip();
                if (primed && !muted && !subscriber.IsStale && clock.Elapsed > SettleTime)
                {
                    Disturbed?.Invoke();
                }
            }

            var now = clock.Elapsed;
            var action = governor.Decide(now, buffer, primed && !muted && subscriber.Buffer.Count > 0);

            if (!subscriber.IsStale)
            {
                _hub.FillMs = (int)Math.Max(0, governor.Lead(now).TotalMilliseconds);
            }

            switch (action)
            {
                case GovernorAction.Send:
                    var length = subscriber.Buffer.Read(unit);
                    if (length > 0)
                    {
                        declicker?.Audio(unit.AsSpan(0, length));
                        writer.Write(unit.AsSpan(0, length));
                        governor.Commit(stream.UnitDuration);
                    }

                    break;
                case GovernorAction.Drop:
                    subscriber.Buffer.Read(unit);
                    declicker?.Skip();
                    break;
                case GovernorAction.Silence:
                    primed = false;
                    SendSilence();
                    break;
                default:
                    subscriber.Signal.WaitOne(5);
                    break;
            }
        }

        void SendSilence()
        {
            if (declicker is null)
            {
                // AAC: gültiger, vorab encodierter ADTS-Rahmen, niemals rohe Nullbytes.
                writer.Write(stream.Silence.Span);
            }
            else
            {
                var silence = unit.AsSpan(0, stream.Silence.Length);
                stream.Silence.Span.CopyTo(silence);
                declicker.Silence(silence);
                writer.Write(silence);
            }

            governor.Commit(stream.UnitDuration);
        }
    }

    private static void SendCover(NetworkStream network, string method)
    {
        Respond(network, $"HTTP/1.0 200 OK\r\nContent-Type: image/png\r\nContent-Length: {AppCover.Bytes.Length}\r\n"
            + "Cache-Control: max-age=86400\r\nConnection: close\r\n\r\n");
        if (method == "GET")
        {
            network.Write(AppCover.Bytes.Span);
        }
    }

    private static bool IsLocalNetwork(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return IPAddress.IsLoopback(address) || (bytes.Length == 4 && (bytes[0] == 10
            || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
            || (bytes[0] == 192 && bytes[1] == 168)
            || (bytes[0] == 169 && bytes[1] == 254)));
    }

    private static void Respond(NetworkStream stream, string text) => stream.Write(Encoding.ASCII.GetBytes(text));

    private static Request? ReadRequest(NetworkStream stream)
    {
        var buffer = new byte[MaxRequestBytes];
        var filled = 0;
        int end;

        while ((end = buffer.AsSpan(0, filled).IndexOf("\r\n\r\n"u8)) < 0)
        {
            var read = filled < buffer.Length ? stream.Read(buffer, filled, buffer.Length - filled) : 0;
            if (read == 0)
            {
                return null;
            }

            filled += read;
        }

        var lines = Encoding.ASCII.GetString(buffer, 0, end).Split("\r\n");
        var parts = lines[0].Split(' ');
        if (parts.Length < 3)
        {
            return null;
        }

        var wantsMetadata = lines.Skip(1).Any(line =>
            line.Replace(" ", string.Empty, StringComparison.Ordinal)
                .Equals("Icy-MetaData:1", StringComparison.OrdinalIgnoreCase));

        var hasRange = lines.Skip(1).Any(line => line.StartsWith("Range:", StringComparison.OrdinalIgnoreCase));

        return new Request(parts[0], parts[1], wantsMetadata, hasRange);
    }

    private sealed record Request(string Method, string Path, bool WantsMetadata, bool HasRange);
}
