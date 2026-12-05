using System.Net;
using System.Xml;
using SonosWindowsBridge.Core.Topology;
using SonosWindowsBridge.Core.Upnp;

namespace SonosWindowsBridge.Core.Events;

/// <summary>Meldet Änderungen der Gruppen-Topologie über GENA-Events eines Players.</summary>
public static class TopologyWatcher
{
    /// <summary>
    /// Abonniert ZoneGroupTopology. <paramref name="onChanged"/> kommt einmal für den Anfangsstand
    /// und danach nur, wenn sich Gruppen, Koordinatoren oder Räume ändern.
    /// </summary>
    public static Task<GenaSubscription> StartAsync(
        IPAddress player,
        int port,
        Action<SonosTopology> onChanged,
        Action<Exception>? onError = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(onChanged);

        string? lastSignature = null;

        return GenaSubscription.SubscribeAsync(
            player,
            port,
            SonosService.ZoneGroupTopology,
            properties =>
            {
                if (!properties.TryGetValue("ZoneGroupState", out var xml) || string.IsNullOrWhiteSpace(xml))
                {
                    return;
                }

                SonosTopology topology;
                try
                {
                    topology = ZoneGroupStateParser.Parse(xml);
                }
                catch (XmlException ex)
                {
                    onError?.Invoke(ex);
                    return;
                }

                var signature = Signature(topology);
                if (signature != lastSignature)
                {
                    lastSignature = signature;
                    onChanged(topology);
                }
            },
            onError,
            cancellationToken);
    }

    private static string Signature(SonosTopology topology) => string.Join(
        ';',
        topology.Groups
            .Select(g => g.CoordinatorUuid + ":" + string.Join(
                ',',
                g.Rooms
                    .Select(r => $"{r.Uuid}={r.Name}@{r.Primary.IpAddress}+{r.BondedDevices.Count}")
                    .Order(StringComparer.Ordinal)))
            .Order(StringComparer.Ordinal));
}
