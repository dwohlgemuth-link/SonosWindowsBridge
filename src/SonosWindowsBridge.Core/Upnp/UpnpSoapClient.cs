using System.Net;
using System.Security;
using System.Text;
using System.Xml.Linq;

namespace SonosWindowsBridge.Core.Upnp;

public sealed class SonosUpnpException : Exception
{
    public SonosUpnpException(string message, int? httpStatus = null, int? upnpErrorCode = null)
        : base(message)
    {
        HttpStatus = httpStatus;
        UpnpErrorCode = upnpErrorCode;
    }

    public int? HttpStatus { get; }

    public int? UpnpErrorCode { get; }
}

/// <summary>Abgeschlossener SOAP-Aufruf für die Protokollierung; <c>Error</c> ist bei Erfolg <c>null</c>.</summary>
public sealed record SoapCall(
    string Host, string Action, IReadOnlyList<KeyValuePair<string, string>> Arguments, string? Error);

/// <summary>Minimaler UPnP-SOAP-Client für die lokale Sonos-Steuerung (Port 1400).</summary>
public sealed class UpnpSoapClient
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    // Beim Vorpuffern eines Live-Streams antwortet der Player erst spät.
    private static readonly TimeSpan PlaybackTimeout = TimeSpan.FromSeconds(15);

    // Das Zeitlimit gilt je Aktion, siehe InvokeAsync.
    private static readonly HttpClient SharedClient = new() { Timeout = Timeout.InfiniteTimeSpan };

    private readonly HttpClient _http;

    public UpnpSoapClient(HttpClient? httpClient = null)
    {
        _http = httpClient ?? SharedClient;
    }

    /// <summary>Nach jedem Aufruf, aus beliebigen Threads.</summary>
    public event Action<SoapCall>? Completed;

    public async Task<IReadOnlyDictionary<string, string>> InvokeAsync(
        IPAddress host,
        int port,
        string controlPath,
        string serviceType,
        string action,
        IEnumerable<KeyValuePair<string, string>>? arguments = null,
        CancellationToken cancellationToken = default)
    {
        var all = arguments?.ToList() ?? [];
        var envelope = BuildEnvelope(serviceType, action, all);
        var uri = new UriBuilder(Uri.UriSchemeHttp, host.ToString(), port, controlPath).Uri;

        using var request = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = new StringContent(envelope, Encoding.UTF8, "text/xml")
        };
        request.Headers.TryAddWithoutValidation("SOAPACTION", $"\"{serviceType}#{action}\"");

        var limit = action is "SetAVTransportURI" or "Play" ? PlaybackTimeout : DefaultTimeout;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(limit);

        try
        {
            using var response = await _http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw new SonosUpnpException(
                    $"UPnP-Aufruf {action} fehlgeschlagen (HTTP {(int)response.StatusCode}).",
                    (int)response.StatusCode,
                    TryReadErrorCode(body));
            }

            var result = ParseResponse(body, action);
            Completed?.Invoke(new SoapCall(host.ToString(), action, all, null));
            return result;
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            var timedOut = new TaskCanceledException(
                $"UPnP-Aufruf {action}: keine Antwort innerhalb von {limit.TotalSeconds:F0} s.", ex);
            Completed?.Invoke(new SoapCall(host.ToString(), action, all, timedOut.Message));
            throw timedOut;
        }
        catch (Exception ex) when (ex is SonosUpnpException or HttpRequestException)
        {
            var code = (ex as SonosUpnpException)?.UpnpErrorCode;
            Completed?.Invoke(new SoapCall(
                host.ToString(), action, all, code is null ? ex.Message : $"{ex.Message} UPnP-Fehler {code}"));
            throw;
        }
    }

    private static string BuildEnvelope(
        string serviceType,
        string action,
        IEnumerable<KeyValuePair<string, string>>? arguments)
    {
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
        sb.Append("<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" ");
        sb.Append("s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\"><s:Body>");
        sb.Append("<u:").Append(action).Append(" xmlns:u=\"").Append(serviceType).Append("\">");

        if (arguments is not null)
        {
            foreach (var argument in arguments)
            {
                sb.Append('<').Append(argument.Key).Append('>')
                  .Append(SecurityElement.Escape(argument.Value) ?? string.Empty)
                  .Append("</").Append(argument.Key).Append('>');
            }
        }

        sb.Append("</u:").Append(action).Append("></s:Body></s:Envelope>");
        return sb.ToString();
    }

    private static Dictionary<string, string> ParseResponse(string body, string action)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(body);
        }
        catch (System.Xml.XmlException ex)
        {
            throw new SonosUpnpException($"Ungültige SOAP-Antwort für {action}: {ex.Message}");
        }

        var responseElement = document.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == action + "Response")
            ?? throw new SonosUpnpException($"SOAP-Antwort enthält kein Element {action}Response.");

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var child in responseElement.Elements())
        {
            result[child.Name.LocalName] = child.Value;
        }

        return result;
    }

    private static int? TryReadErrorCode(string body)
    {
        try
        {
            var codeElement = XDocument.Parse(body).Descendants()
                .FirstOrDefault(e => e.Name.LocalName == "errorCode");
            return int.TryParse(codeElement?.Value, out var code) ? code : null;
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }
}
