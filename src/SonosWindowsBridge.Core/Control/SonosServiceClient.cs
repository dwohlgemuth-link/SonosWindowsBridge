using System.Globalization;
using System.Net;
using SonosWindowsBridge.Core.Topology;
using SonosWindowsBridge.Core.Upnp;

namespace SonosWindowsBridge.Core.Control;

/// <summary>Gemeinsame Basis der Dienst-Clients: Aufruf mit InstanceID 0 auf einem Gerät.</summary>
public abstract class SonosServiceClient
{
    private readonly UpnpSoapClient _soap;
    private readonly SonosService _service;

    protected SonosServiceClient(SonosService service, UpnpSoapClient? soap)
    {
        _service = service;
        _soap = soap ?? new UpnpSoapClient();
    }

    protected Task<IReadOnlyDictionary<string, string>> InvokeAsync(
        SonosDevice device,
        string action,
        CancellationToken cancellationToken,
        params (string Name, string Value)[] arguments)
    {
        ArgumentNullException.ThrowIfNull(device);

        var all = arguments
            .Select(a => KeyValuePair.Create(a.Name, a.Value))
            .Prepend(KeyValuePair.Create("InstanceID", "0"));

        return _soap.InvokeAsync(
            IPAddress.Parse(device.IpAddress), device.Port, _service.ControlPath, _service.ServiceType,
            action, all, cancellationToken);
    }

    protected static string Format(int value) => value.ToString(CultureInfo.InvariantCulture);

    protected static string Format(bool value) => value ? "1" : "0";

    protected static int ReadInt(IReadOnlyDictionary<string, string> result, string name)
    {
        ArgumentNullException.ThrowIfNull(result);

        return result.TryGetValue(name, out var text)
            && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                ? value
                : throw new SonosUpnpException($"Antwort enthält keinen gültigen Wert für {name}.");
    }
}
