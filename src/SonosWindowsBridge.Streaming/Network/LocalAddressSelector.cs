using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace SonosWindowsBridge.Streaming.Network;

/// <summary>Findet die lokale IPv4-Adresse, unter der ein Player diesen PC erreicht.</summary>
public static class LocalAddressSelector
{
    /// <summary>
    /// Vorrang hat eine Adresse im selben Subnetz wie der Player (ein VPN kann die Standardroute an sich
    /// ziehen). Gibt es mehrere oder keine, entscheidet die Routingtabelle.
    /// </summary>
    public static IPAddress Select(IPAddress player, int port = 1400)
    {
        ArgumentNullException.ThrowIfNull(player);

        // Ein verbundener UDP-Socket verrät die Quelladresse der Route (sendet nichts).
        using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        probe.Connect(player, port);
        var routed = ((IPEndPoint)probe.LocalEndPoint!).Address;

        var sameSubnet = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up
                && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork
                && IsSameSubnet(a.Address, player, a.IPv4Mask))
            .OrderByDescending(a => a.PrefixLength)
            .Select(a => a.Address)
            .ToList();

        return sameSubnet.Count == 0 || sameSubnet.Contains(routed) ? routed : sameSubnet[0];
    }

    private static bool IsSameSubnet(IPAddress first, IPAddress second, IPAddress mask)
    {
        var a = first.GetAddressBytes();
        var b = second.GetAddressBytes();
        var m = mask.GetAddressBytes();

        return m.Any(x => x != 0) && Enumerable.Range(0, 4).All(i => (a[i] & m[i]) == (b[i] & m[i]));
    }
}
