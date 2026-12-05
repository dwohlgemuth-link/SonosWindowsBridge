using System.Globalization;
using System.Net;
using System.Xml;
using System.Xml.Linq;
using SonosWindowsBridge.Core.Upnp;

namespace SonosWindowsBridge.Core.Events;

/// <summary>
/// GENA-Abonnement eines Dienstes: SUBSCRIBE, automatische Verlängerung, UNSUBSCRIBE beim Dispose.
/// Die Callbacks laufen auf Hintergrund-Threads.
/// </summary>
public sealed class GenaSubscription : IAsyncDisposable
{
    private const int RequestedSeconds = 600;
    private static readonly TimeSpan MinimumDelay = TimeSpan.FromSeconds(30);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };

    private readonly GenaNotifyListener _listener;
    private readonly Uri _eventUri;
    private readonly Action<Exception>? _onError;
    private readonly CancellationTokenSource _stop = new();
    private Task _listening = Task.CompletedTask;
    private Task _renewing = Task.CompletedTask;
    private string? _sid;
    private TimeSpan _lifetime;
    private bool _disposed;

    private GenaSubscription(GenaNotifyListener listener, Uri eventUri, Action<Exception>? onError)
    {
        _listener = listener;
        _eventUri = eventUri;
        _onError = onError;
    }

    public static async Task<GenaSubscription> SubscribeAsync(
        IPAddress player,
        int port,
        SonosService service,
        Action<IReadOnlyDictionary<string, string>> onEvent,
        Action<Exception>? onError = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(onEvent);

        var subscription = new GenaSubscription(
            new GenaNotifyListener(player, port),
            new UriBuilder(Uri.UriSchemeHttp, player.ToString(), port, service.EventPath).Uri,
            onError);

        try
        {
            // Der Empfänger läuft schon vor SUBSCRIBE, weil das erste NOTIFY sofort kommt.
            subscription._listening = subscription._listener.RunAsync(
                body => subscription.Dispatch(body, onEvent), subscription._stop.Token);

            await subscription.SendSubscribeAsync(null, cancellationToken).ConfigureAwait(false);
            subscription._renewing = subscription.RenewLoopAsync(subscription._stop.Token);
            return subscription;
        }
        catch
        {
            await subscription.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Zerlegt ein GENA-propertyset in Name/Wert-Paare.</summary>
    public static IReadOnlyDictionary<string, string> ParsePropertySet(string xml)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var property in XDocument.Parse(xml).Descendants().Where(e => e.Name.LocalName == "property"))
        {
            foreach (var value in property.Elements())
            {
                result[value.Name.LocalName] = value.Value;
            }
        }

        return result;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await _stop.CancelAsync().ConfigureAwait(false);
        await Task.WhenAll(_listening, _renewing).ConfigureAwait(false);

        if (_sid is not null)
        {
            try
            {
                using var request = new HttpRequestMessage(new HttpMethod("UNSUBSCRIBE"), _eventUri);
                request.Headers.TryAddWithoutValidation("SID", _sid);
                using var response = await Http.SendAsync(request).ConfigureAwait(false);
            }
            catch (HttpRequestException)
            {
                // Player nicht erreichbar: das Abonnement läuft von selbst ab.
            }
            catch (TaskCanceledException)
            {
                // Zeitüberschreitung, gleiche Folge.
            }
        }

        _listener.Dispose();
        _stop.Dispose();
    }

    private void Dispatch(string body, Action<IReadOnlyDictionary<string, string>> onEvent)
    {
        try
        {
            onEvent(ParsePropertySet(body));
        }
        catch (XmlException ex)
        {
            _onError?.Invoke(ex);
        }
    }

    private async Task RenewLoopAsync(CancellationToken cancellationToken)
    {
        var delay = RenewDelay();

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);

                try
                {
                    await SendSubscribeAsync(_sid, cancellationToken).ConfigureAwait(false);
                }
                catch (SonosUpnpException)
                {
                    // SID unbekannt (z. B. Player-Neustart): neu abonnieren.
                    await SendSubscribeAsync(null, cancellationToken).ConfigureAwait(false);
                }

                delay = RenewDelay();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is HttpRequestException or SonosUpnpException or TaskCanceledException)
            {
                _onError?.Invoke(ex);
                delay = MinimumDelay;
            }
        }
    }

    private TimeSpan RenewDelay() => _lifetime / 2 > MinimumDelay ? _lifetime / 2 : MinimumDelay;

    private async Task SendSubscribeAsync(string? sid, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(new HttpMethod("SUBSCRIBE"), _eventUri);

        if (sid is null)
        {
            request.Headers.TryAddWithoutValidation("CALLBACK", $"<{_listener.CallbackUri}>");
            request.Headers.TryAddWithoutValidation("NT", "upnp:event");
        }
        else
        {
            request.Headers.TryAddWithoutValidation("SID", sid);
        }

        request.Headers.TryAddWithoutValidation(
            "TIMEOUT", string.Create(CultureInfo.InvariantCulture, $"Second-{RequestedSeconds}"));

        using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            throw new SonosUpnpException(
                $"SUBSCRIBE fehlgeschlagen (HTTP {(int)response.StatusCode}).", (int)response.StatusCode);
        }

        _sid = response.Headers.TryGetValues("SID", out var sids)
            ? sids.First()
            : sid ?? throw new SonosUpnpException("SUBSCRIBE-Antwort enthält keine SID.");

        _lifetime = TimeSpan.FromSeconds(
            response.Headers.TryGetValues("TIMEOUT", out var timeouts)
            && int.TryParse(
                timeouts.First().Replace("Second-", string.Empty, StringComparison.OrdinalIgnoreCase),
                NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds)
                ? seconds
                : RequestedSeconds);
    }
}
