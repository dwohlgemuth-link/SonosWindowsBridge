using System.Xml;
using SonosWindowsBridge.Core.Topology;
using SonosWindowsBridge.Core.Upnp;

namespace SonosWindowsBridge.Core.Discovery;

/// <summary>Kombiniert SSDP-Suche und Topologie-Abfrage: erster erreichbarer Player liefert das ganze Household.</summary>
public sealed class SonosDiscoveryService
{
    private readonly SonosTopologyClient _topology;

    public SonosDiscoveryService(SonosTopologyClient? topology = null)
    {
        _topology = topology ?? new SonosTopologyClient();
    }

    public async Task<SonosTopology?> DiscoverTopologyAsync(
        TimeSpan ssdpTimeout,
        CancellationToken cancellationToken = default)
    {
        var responses = await SsdpDiscovery.DiscoverAsync(ssdpTimeout, cancellationToken).ConfigureAwait(false);

        foreach (var response in responses)
        {
            try
            {
                return await _topology
                    .GetTopologyAsync(response.Address, response.Location.Port, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (SonosUpnpException)
            {
            }
            catch (HttpRequestException)
            {
            }
            catch (XmlException)
            {
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // HTTP-Timeout dieses Players -> nächsten probieren.
            }
        }

        return null;
    }
}
