using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Security;
using SonosWindowsBridge.Audio;
using SonosWindowsBridge.Audio.Capture;
using SonosWindowsBridge.Audio.Dsp;
using SonosWindowsBridge.Audio.Encoders;
using SonosWindowsBridge.Audio.Routing;
using SonosWindowsBridge.Core.Control;
using SonosWindowsBridge.Core.Topology;
using SonosWindowsBridge.Core.Upnp;
using SonosWindowsBridge.Streaming.Http;
using SonosWindowsBridge.Streaming.Network;
using SonosWindowsBridge.Streaming.Pipeline;

namespace SonosWindowsBridge.Streaming;

/// <summary>
/// Eine Übertragung PC → Sonos-Gruppe: Routing, Capture/Encoder, HTTP-Server und Transportsteuerung.
/// Alle Methoden sind threadsicher; Events kommen aus Hintergrund-Threads.
/// </summary>
public sealed class SonosBridgeSession : IAsyncDisposable
{
    private const int MaxReconnects = 5;
    private static readonly TimeSpan ClientGrace = TimeSpan.FromSeconds(3);

    // Meldet der Player noch PLAYING, spielt er womöglich aus seinem Puffer.
    private static readonly TimeSpan PlayingGrace = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan StableAfter = TimeSpan.FromSeconds(30);

    private const string TvPrefix = "x-sonos-htastream:";
    private const int TvCheckSeconds = 3;

    private readonly AvTransportClient _transport;
    private readonly GroupRenderingControlClient _volume;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly DisturbanceDetector _disturbances = new();
    private Active? _active;
    private volatile BridgeState _state;
    private bool _disposed;

    public SonosBridgeSession(AvTransportClient? transport = null, GroupRenderingControlClient? volume = null)
    {
        _transport = transport ?? new AvTransportClient();
        _volume = volume ?? new GroupRenderingControlClient();
    }

    public event Action<BridgeState>? StateChanged;

    /// <summary>Hinweise und Fehler im laufenden Betrieb; die Oberfläche formuliert die Texte.</summary>
    public event Action<BridgeNotice>? Notice;

    /// <summary>Wiederholte Abbrüche, Aussetzer oder Neustarts (aus Hintergrund-Threads).</summary>
    public event Action? Unstable;

    public BridgeState State => _state;

    public Uri? StreamUri => _active?.PlayingUri;

    public AudioTelemetry? Telemetry => _active?.Engine.Telemetry;

    public StreamFormat? Format => _active?.Hub.Format;

    public SignalPath SignalPath => _active?.Engine.SignalPath ?? SignalPath.Processed;

    /// <summary>Wahr, solange ein Lautsprecher den aktuellen Stream bezieht.</summary>
    public bool IsConnected => _active is { Hub.ActiveStreams: > 0 };

    /// <summary>Aktueller Sende-Vorlauf in Millisekunden; 0 ohne Verbindung.</summary>
    public int BufferFillMs => _active is { Hub.ActiveStreams: > 0 } active ? active.Hub.FillMs : 0;

    public string? CoordinatorUuid => _active?.Coordinator.Uuid;

    public async Task StartAsync(SonosGroup group, BridgeSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(settings);
        settings.Streaming.Validate();

        var room = group.CoordinatorRoom
            ?? throw new InvalidOperationException($"Gruppe {group.DisplayName} hat keinen Koordinator.");
        var coordinator = room.AllDevices.First(
            d => string.Equals(d.Uuid, group.CoordinatorUuid, StringComparison.OrdinalIgnoreCase));

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_active is not null)
            {
                throw new InvalidOperationException("Die Übertragung läuft bereits.");
            }

            _disturbances.Reset();
            SetState(BridgeState.Starting);
            var active = Open(coordinator, room, settings);
            try
            {
                active.Previous = await ReadSourceAsync(active, cancellationToken).ConfigureAwait(false);
                await PlayAsync(active, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await RestoreVolumeAsync(active).ConfigureAwait(false);
                await RestoreSourceAsync(active).ConfigureAwait(false);
                active.Dispose();
                SetState(BridgeState.Stopped);
                throw;
            }

            _active = active;
            SetState(BridgeState.Playing);
            active.Monitor = Task.Run(() => MonitorAsync(active), CancellationToken.None);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Wechselt WAV/AAC, Rate oder Bitrate im laufenden Betrieb.</summary>
    public async Task SwitchOutputAsync(OutputSettings output, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(output);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var active = Require();
            active.Engine.Output = output;

            // Der Audio-Thread übernimmt das neue Format innerhalb weniger Millisekunden.
            var waited = Stopwatch.StartNew();
            while (active.Hub.Generation == active.PlayingGeneration && waited.ElapsedMilliseconds < 1000)
            {
                await Task.Delay(20, cancellationToken).ConfigureAwait(false);
            }

            if (active.Hub.Generation != active.PlayingGeneration)
            {
                await PlayAsync(active, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public void SetCapture(CaptureSettings capture) => Require().Engine.Capture = capture;

    public void SetDsp(DspSettings dsp) => Require().Engine.Dsp = dsp;

    public void SetBuffer(int bufferMs) => Require().Hub.BufferMs = bufferMs;

    /// <summary>Ändert PC-Stummschaltung bzw. Standardgerät, ohne den Stream zu unterbrechen.</summary>
    public async Task SetRoutingAsync(
        RoutingMode mode,
        string? deviceId = null,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var active = Require();
            active.Routing.Dispose();
            active.Routing = AudioRouting.Apply(mode, deviceId);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Neue Quellenbezeichnung; geht erst mit dem nächsten Setzen der Quelle an Sonos.</summary>
    public void SetSourceLabel(string label)
    {
        if (_active is { } active)
        {
            active.SourceLabel = label;
        }
    }

    public Task StopAsync(CancellationToken cancellationToken = default) =>
        StopAsync(null, stopSpeaker: true, cancellationToken);

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await StopAsync().ConfigureAwait(false);
        _gate.Dispose();
    }

    private async Task StopAsync(Active? only, bool stopSpeaker, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_active is not { } active || (only is not null && only != active))
            {
                return;
            }

            _active = null;
            SetState(BridgeState.Stopping);
            await active.Cancellation.CancelAsync().ConfigureAwait(false);

            var restore = false;
            try
            {
                // Hat inzwischen jemand eine andere Quelle gewählt, bleibt der Lautsprecher unangetastet.
                if (stopSpeaker && await IsStillOursAsync(active, cancellationToken).ConfigureAwait(false))
                {
                    restore = true;
                    try
                    {
                        // Erst weich ausblenden und den Vorlauf auslaufen lassen, dann stoppen.
                        if (active.Hub.ActiveStreams > 0)
                        {
                            active.Hub.Muted = true;
                            await Task.Delay(active.Hub.BufferMs + 100, cancellationToken).ConfigureAwait(false);
                        }

                        await _transport.StopAsync(active.Coordinator, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (IsTransportError(ex))
                    {
                        Report(BridgeNoticeKind.StopFailed, ex.Message);
                    }
                }
            }
            finally
            {
                // Auch bei Abbruch oder TV-Übernahme: Lautstärke und PC-Stummschaltung zurücksetzen.
                await RestoreVolumeAsync(active).ConfigureAwait(false);
                if (restore)
                {
                    await RestoreSourceAsync(active).ConfigureAwait(false);
                }

                active.Dispose();
                SetState(BridgeState.Stopped);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private Active Open(SonosDevice coordinator, SonosRoom room, BridgeSettings settings)
    {
        var options = settings.Streaming;
        var local = LocalAddressSelector.Select(IPAddress.Parse(coordinator.IpAddress), coordinator.Port);
        var players = room.AllDevices.Select(d => IPAddress.Parse(d.IpAddress)).ToHashSet();
        var hub = new StreamHub(options.BufferMs);
        AudioRouting? routing = null;
        AudioEngine? engine = null;
        StreamServer? server = null;

        try
        {
            server = new StreamServer(
                hub, local, options.Port, players.Contains, options.IcyMetadata, options.StationName);
            server.Log += message => Report(BridgeNoticeKind.Diagnostic, message);
            server.Disturbed += RecordDisturbance;
            server.Start();

            routing = AudioRouting.Apply(settings.Routing, settings.RoutingDeviceId);

            engine = new AudioEngine(hub)
            {
                Capture = settings.Capture,
                Dsp = settings.Dsp,
                Output = settings.Output
            };
            engine.Faulted += ex => Report(BridgeNoticeKind.AudioError, ex.Message);

            var active = new Active(coordinator, options, hub, server, engine, routing)
            {
                VolumeBoost = Math.Clamp(settings.VolumeBoost, 0, BridgeSettings.MaxVolumeBoost)
            };
            // Einmal festgelegt: während der Wiedergabe wird nichts an der Anzeige geändert.
            hub.CoverUrl = CoverUrl(active);
            engine.Start();
            return active;
        }
        catch
        {
            engine?.Dispose();
            routing?.Dispose();
            server?.Dispose();
            throw;
        }
    }

    private async Task PlayAsync(Active active, CancellationToken cancellationToken)
    {
        // Wird ein laufender Strom ersetzt, erst ausblenden und den Vorlauf mit Stille auslaufen lassen.
        var replacing = active.PlayingUri is not null;
        if (replacing)
        {
            active.Hub.Muted = true;
        }

        int generation;
        Uri uri;
        bool wav;
        try
        {
            if (replacing)
            {
                await Task.Delay(active.Hub.BufferMs + 100, cancellationToken).ConfigureAwait(false);
            }

            generation = active.Hub.Generation;
            var path = active.Hub.Path ?? throw new InvalidOperationException("Noch kein Audioformat vorhanden.");
            wav = active.Hub.Format?.Codec == AudioCodec.Wav;
            var endpoint = active.Server.EndPoint;

            // Das Radio-Schema erzwingt den MPEG-Radio-Dekoder: nur für AAC, WAV braucht schlichtes HTTP.
            var scheme = wav ? "http" : "x-rincon-mp3radio";
            uri = new Uri($"{scheme}://{endpoint.Address}:{endpoint.Port}{path}");
            await SetMediaAsync(active, uri, wav, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            active.Hub.Muted = false;
        }

        // Vor dem ersten Play, damit kein Sprung hörbar ist.
        await BoostVolumeAsync(active, cancellationToken).ConfigureAwait(false);

        await ResumeAsync(active, wav, cancellationToken).ConfigureAwait(false);

        active.PlayingUri = uri;
        active.PlayingGeneration = generation;
        active.SinceClient.Restart();
    }

    /// <summary>Einmal je Übertragung; Wiederverbindungen heben nicht erneut an.</summary>
    private async Task BoostVolumeAsync(Active active, CancellationToken cancellationToken)
    {
        if (active.VolumeBoost == 0)
        {
            return;
        }

        var boost = active.VolumeBoost;
        active.VolumeBoost = 0;
        try
        {
            var current = await _volume.GetGroupVolumeAsync(active.Coordinator, cancellationToken).ConfigureAwait(false);
            var target = Math.Min(current + boost, 100);

            // Vor dem Senden merken: Kommt nur die Antwort nicht an, wird trotzdem zurückgesetzt.
            active.AppliedBoost = target - current;
            await _volume.SetGroupVolumeAsync(active.Coordinator, target, cancellationToken).ConfigureAwait(false);
        }
        catch (SonosUpnpException ex)
        {
            // Abgelehnt oder nicht erreichbar: ohne Anhebung weiterspielen.
            Report(BridgeNoticeKind.SpeakerError, ex.Message);
        }
    }

    /// <summary>Zieht die Anhebung wieder ab; eigene Änderungen während der Übertragung bleiben erhalten.</summary>
    private async Task RestoreVolumeAsync(Active active)
    {
        if (active.AppliedBoost == 0)
        {
            return;
        }

        var boost = active.AppliedBoost;
        active.AppliedBoost = 0;
        try
        {
            var current = await _volume.GetGroupVolumeAsync(active.Coordinator).ConfigureAwait(false);
            await _volume.SetGroupVolumeAsync(active.Coordinator, Math.Max(current - boost, 0)).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsTransportError(ex))
        {
            Report(BridgeNoticeKind.SpeakerError, ex.Message);
        }
    }

    private async Task<(MediaSource Source, bool Playing)?> ReadSourceAsync(
        Active active, CancellationToken cancellationToken)
    {
        try
        {
            var source = await _transport.GetMediaSourceAsync(active.Coordinator, cancellationToken).ConfigureAwait(false);
            var info = await _transport.GetTransportInfoAsync(active.Coordinator, cancellationToken).ConfigureAwait(false);
            return (source, info.State is "PLAYING" or "TRANSITIONING");
        }
        catch (SonosUpnpException ex)
        {
            Report(BridgeNoticeKind.Diagnostic, $"Vorherige Quelle nicht lesbar: {ex.Message}");
            return null;
        }
    }

    private async Task<bool> IsStillOursAsync(Active active, CancellationToken cancellationToken)
    {
        try
        {
            var current = await _transport.GetMediaUriAsync(active.Coordinator, cancellationToken).ConfigureAwait(false);
            return string.Equals(current, active.PlayingUri?.OriginalString, StringComparison.Ordinal);
        }
        catch (Exception ex) when (IsTransportError(ex))
        {
            return true; // Nicht feststellbar: Stop trotzdem versuchen.
        }
    }

    /// <summary>TV-Eingang zurückholen, sonst die Quelle entladen, damit unsere Anzeige verschwindet.</summary>
    private async Task RestoreSourceAsync(Active active)
    {
        if (!active.OwnsSource)
        {
            return;
        }

        active.OwnsSource = false;
        try
        {
            if (active.Previous is { } previous && previous.Source.Uri.StartsWith(TvPrefix, StringComparison.Ordinal))
            {
                await _transport
                    .SetUriAsync(active.Coordinator, previous.Source.Uri, previous.Source.Metadata)
                    .ConfigureAwait(false);
                if (previous.Playing)
                {
                    await _transport.PlayAsync(active.Coordinator).ConfigureAwait(false);
                }

                return;
            }

            try
            {
                await _transport.ClearUriAsync(active.Coordinator).ConfigureAwait(false);
            }
            catch (SonosUpnpException ex)
            {
                // Lehnt der Player eine leere Quelle ab, ist seine Warteschlange der Grundzustand.
                Report(BridgeNoticeKind.Diagnostic, $"Leere Quelle abgelehnt: {ex.Message}");
                await _transport
                    .SetUriAsync(active.Coordinator, $"x-rincon-queue:{active.Coordinator.Uuid}#0")
                    .ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (IsTransportError(ex))
        {
            Report(BridgeNoticeKind.Diagnostic, $"Quelle nicht zurückgesetzt: {ex.Message}");
        }
    }

    /// <summary>Hält im Protokoll fest, was der Player verstanden hat (ohne Titel im Klartext).</summary>
    private async Task ReportMetadataAsync(Active active, CancellationToken cancellationToken)
    {
        var didl = await _transport.GetTrackMetadataAsync(active.Coordinator, cancellationToken).ConfigureAwait(false);
        string Has(string element) => didl.Contains($"<{element}>", StringComparison.Ordinal) ? "ja" : "nein";
        var start = didl.IndexOf("<upnp:class>", StringComparison.Ordinal);
        var end = didl.IndexOf("</upnp:class>", StringComparison.Ordinal);
        var itemClass = start >= 0 && end > start ? didl[(start + 12)..end] : "-";
        Report(
            BridgeNoticeKind.Diagnostic,
            $"Player-Metadaten: Titel {Has("dc:title")}, Künstler {Has("dc:creator")}, Album {Has("upnp:album")}, Klasse {itemClass}, "
            + $"streamContent {Has("r:streamContent")}, Länge {didl.Length}");
    }

    /// <summary>SetAVTransportURI mit der festen Anzeige: PC, Quelle und Format.</summary>
    private async Task SetMediaAsync(Active active, Uri uri, bool wav, CancellationToken cancellationToken)
    {
        var codec = active.Hub.Format?.Codec == AudioCodec.Aac ? "AAC" : "WAV";
        var content = $"{active.SourceLabel} · {codec}";
        var station = $"Windows Audio · {active.Options.StationName}";

        // AAC ordnet sich als Radio selbst in zwei Zeilen (ICY-Titel über dem Sendernamen). Bei http://-WAV
        // zeigt die Sonos-App nur dc:title: dort steht deshalb alles in einer Zeile.
        active.Hub.Title = content;
        var (title, second) = wav ? ($"{content} · {station}", station) : (station, content);

        await _transport
            .SetUriAsync(
                active.Coordinator,
                uri.OriginalString,
                Metadata(uri.OriginalString, title, second, CoverUrl(active), wav),
                cancellationToken)
            .ConfigureAwait(false);

        active.OwnsSource = true;
        active.ReportMetadata = true;
    }

    private async Task ResumeAsync(Active active, bool wav, CancellationToken cancellationToken)
    {
        try
        {
            await _transport.PlayAsync(active.Coordinator, cancellationToken).ConfigureAwait(false);
        }
        catch (TaskCanceledException) when (
            wav && !cancellationToken.IsCancellationRequested && active.Hub.ActiveStreams > 0)
        {
            // Beim Vorpuffern von WAV antwortet der Player teils sehr spät; der Strom läuft bereits.
        }
    }

    private static string CoverUrl(Active active)
    {
        var endpoint = active.Server.EndPoint;
        return $"http://{endpoint.Address}:{endpoint.Port}{AppCover.Path}";
    }

    private static string Metadata(string uri, string title, string second, string cover, bool wav)
    {
        static string Element(string name, string value) =>
            value.Length == 0 ? string.Empty : $"<{name}>{SecurityElement.Escape(value)}</{name}>";

        // WAV bekommt denselben Radio-Eintrag wie AAC, dazu r:streamContent (bei AAC kommt der Text per ICY)
        // und das res-Element mit dem Format.
        var streamContent = wav ? Element("r:streamContent", second) : string.Empty;
        var album = wav ? Element("upnp:album", second) : string.Empty;
        var resource = wav
            ? $"<res protocolInfo=\"http-get:*:audio/wav:*\">{SecurityElement.Escape(uri)}</res>"
            : string.Empty;

        return "<DIDL-Lite xmlns:dc=\"http://purl.org/dc/elements/1.1/\" "
            + "xmlns:upnp=\"urn:schemas-upnp-org:metadata-1-0/upnp/\" "
            + "xmlns:r=\"urn:schemas-rinconnetworks-com:metadata-1-0/\" "
            + "xmlns=\"urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/\">"
            + "<item id=\"R:0/0/0\" parentID=\"R:0/0\" restricted=\"true\">"
            + Element("dc:title", title)
            + Element("dc:creator", second)
            + Element("upnp:artist", second)
            + album
            + Element("upnp:albumArtURI", cover)
            + streamContent
            + "<upnp:class>object.item.audioItem.audioBroadcast</upnp:class>"
            + resource
            + "<desc id=\"cdudn\" nameSpace=\"urn:schemas-rinconnetworks-com:metadata-1-0/\">SA_RINCON65031_</desc>"
            + "</item></DIDL-Lite>";
    }

    /// <summary>Formatwechsel durch Gerätewechsel und Wiederverbindung.</summary>
    private async Task MonitorAsync(Active active)
    {
        var token = active.Cancellation.Token;
        var attempts = 0;
        var connected = new Stopwatch();
        var warned = false;
        var everConnected = false;
        var ticks = 0;
        var path = string.Empty;

        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                if (active.Hub.Format is { } format)
                {
                    var current = $"{active.Engine.SignalPath}, {format.ContentType}, "
                        + $"{format.BitsPerSample} Bit, {format.SampleRate} Hz";
                    if (current != path)
                    {
                        path = current;
                        Report(BridgeNoticeKind.Diagnostic, $"Signalweg: {current}");
                    }
                }

                await _gate.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    if (active.Hub.Generation != active.PlayingGeneration)
                    {
                        await PlayAsync(active, token).ConfigureAwait(false);
                        continue;
                    }

                    if (active.ReportMetadata && active.Hub.ActiveStreams > 0 && connected.Elapsed.TotalSeconds >= 3)
                    {
                        active.ReportMetadata = false;
                        await ReportMetadataAsync(active, token).ConfigureAwait(false);
                    }

                    if (active.Hub.ActiveStreams > 0)
                    {
                        everConnected = true;
                        active.SinceClient.Restart();
                        if (!connected.IsRunning)
                        {
                            connected.Restart();
                        }
                        else if (connected.Elapsed > StableAfter)
                        {
                            attempts = 0;
                        }

                        SetState(BridgeState.Playing);

                        // Übernimmt der Fernseher, endet die Übertragung auch bei noch offener Verbindung.
                        if (++ticks % TvCheckSeconds == 0
                            && (await _transport.GetMediaUriAsync(active.Coordinator, token).ConfigureAwait(false))
                                .StartsWith(TvPrefix, StringComparison.Ordinal))
                        {
                            Report(BridgeNoticeKind.TvTakeover);
                            _ = Task.Run(() => StopAsync(active, stopSpeaker: false, CancellationToken.None), CancellationToken.None);
                            return;
                        }

                        continue;
                    }

                    connected.Reset();
                    // Probe-Verbindungen kommen und gehen: erst nach durchgehender Ruhe eingreifen.
                    var sinceDisconnect = active.Hub.SinceLastDisconnect;
                    var quiet = sinceDisconnect < active.SinceClient.Elapsed ? sinceDisconnect : active.SinceClient.Elapsed;
                    if (quiet < ClientGrace)
                    {
                        continue;
                    }

                    if (!everConnected && !warned)
                    {
                        warned = true;
                        Report(
                            BridgeNoticeKind.NotFetched,
                            active.Server.EndPoint.Port.ToString(CultureInfo.InvariantCulture));
                    }

                    var current = await _transport.GetMediaUriAsync(active.Coordinator, token).ConfigureAwait(false);
                    if (!string.Equals(current, active.PlayingUri?.OriginalString, StringComparison.Ordinal))
                    {
                        Report(current.StartsWith(TvPrefix, StringComparison.Ordinal)
                            ? BridgeNoticeKind.TvTakeover
                            : BridgeNoticeKind.SourceChanged);
                        _ = Task.Run(() => StopAsync(active, stopSpeaker: false, CancellationToken.None), CancellationToken.None);
                        return;
                    }

                    var info = await _transport.GetTransportInfoAsync(active.Coordinator, token).ConfigureAwait(false);
                    if (info.State is "TRANSITIONING" or "PAUSED_PLAYBACK"
                        || (info.State == "PLAYING" && quiet < PlayingGrace)
                        || active.Hub.ActiveStreams > 0)
                    {
                        continue;
                    }

                    if (!active.Options.AutoReconnect || attempts >= MaxReconnects)
                    {
                        Report(BridgeNoticeKind.StreamAborted);
                        _ = Task.Run(() => StopAsync(active, stopSpeaker: true, CancellationToken.None), CancellationToken.None);
                        return;
                    }

                    attempts++;
                    RecordDisturbance();
                    SetState(BridgeState.Reconnecting);
                    Report(BridgeNoticeKind.Reconnecting, $"{attempts}/{MaxReconnects}");
                    await PlayAsync(active, token).ConfigureAwait(false);
                }
                catch (Exception ex) when (IsTransportError(ex) && !token.IsCancellationRequested)
                {
                    // Lautsprecher kurz nicht erreichbar: beim nächsten Durchlauf erneut versuchen.
                    Report(BridgeNoticeKind.SpeakerError, ex.Message);
                    active.SinceClient.Restart();
                }
                finally
                {
                    _gate.Release();
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Reguläres Ende.
        }
    }

    /// <summary>Nach einem Formatwechsel auf Empfehlung wird neu gezählt.</summary>
    public void ResetDisturbances() => _disturbances.Reset();

    private void RecordDisturbance()
    {
        if (_disturbances.Record())
        {
            Report(BridgeNoticeKind.Diagnostic, "Wiederholte Störungen erkannt.");
            Unstable?.Invoke();
        }
    }

    private static bool IsTransportError(Exception ex) =>
        ex is SonosUpnpException or HttpRequestException or TaskCanceledException;

    private void Report(BridgeNoticeKind kind, string detail = "") => Notice?.Invoke(new BridgeNotice(kind, detail));

    private Active Require() => _active ?? throw new InvalidOperationException("Es läuft keine Übertragung.");

    private void SetState(BridgeState state)
    {
        if (_state != state)
        {
            _state = state;
            StateChanged?.Invoke(state);
        }
    }

    private sealed class Active(
        SonosDevice coordinator,
        StreamingOptions options,
        StreamHub hub,
        StreamServer server,
        AudioEngine engine,
        AudioRouting routing) : IDisposable
    {
        public SonosDevice Coordinator { get; } = coordinator;

        public StreamingOptions Options { get; } = options;

        public string SourceLabel { get; set; } = options.Source;

        public StreamHub Hub { get; } = hub;

        public StreamServer Server { get; } = server;

        public AudioEngine Engine { get; } = engine;

        public CancellationTokenSource Cancellation { get; } = new();

        public Stopwatch SinceClient { get; } = Stopwatch.StartNew();

        public Uri? PlayingUri { get; set; }

        public int PlayingGeneration { get; set; }

        /// <summary>Quelle vor dem Start; <c>null</c>, wenn nicht lesbar.</summary>
        public (MediaSource Source, bool Playing)? Previous { get; set; }

        /// <summary>Der Player hat unsere Quelle geladen.</summary>
        public bool OwnsSource { get; set; }

        public bool ReportMetadata { get; set; }

        /// <summary>Noch ausstehende Anhebung; 0, sobald sie versucht wurde.</summary>
        public int VolumeBoost { get; set; }

        /// <summary>Tatsächlich addierter Wert, der beim Ende abgezogen wird.</summary>
        public int AppliedBoost { get; set; }

        public Task? Monitor { get; set; }

        public AudioRouting Routing { get; set; } = routing;

        // Cancellation wird bewusst nicht disposed: der Monitor kann das Token noch lesen.
        public void Dispose()
        {
            Cancellation.Cancel();
            Engine.Dispose();
            Server.Dispose();
            Routing.Dispose();
        }
    }
}
