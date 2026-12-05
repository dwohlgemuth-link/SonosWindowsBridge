using System.Net;
using SonosWindowsBridge.Core.Upnp;

namespace SonosWindowsBridge.Core.Topology;

/// <summary>Liest die Household-Topologie über ZoneGroupTopology#GetZoneGroupState.</summary>
public sealed class SonosTopologyClient
{
    private readonly UpnpSoapClient _soap;

    public SonosTopologyClient(UpnpSoapClient? soap = null)
    {
        _soap = soap ?? new UpnpSoapClient();
    }

    public async Task<SonosTopology> GetTopologyAsync(
        IPAddress player,
        int port = 1400,
        CancellationToken cancellationToken = default)
    {
        var result = await _soap.InvokeAsync(
            player, port, SonosService.ZoneGroupTopology.ControlPath, SonosService.ZoneGroupTopology.ServiceType,
            "GetZoneGroupState", null, cancellationToken).ConfigureAwait(false);

        if (!result.TryGetValue("ZoneGroupState", out var xml) || string.IsNullOrWhiteSpace(xml))
        {
            throw new SonosUpnpException("GetZoneGroupState lieferte keinen ZoneGroupState.");
        }

        return ZoneGroupStateParser.Parse(xml);
    }
}
