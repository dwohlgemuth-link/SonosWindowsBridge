using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace SonosWindowsBridge.Core.Discovery;

public sealed record SsdpResponse(IPAddress Address, Uri Location, string? Usn, string? Server);

/// <summary>
/// SSDP-M-SEARCH über alle aktiven IPv4-Netzwerkschnittstellen nach Sonos-ZonePlayern.
/// </summary>
public static class SsdpDiscovery
{
    public const string SonosSearchTarget = "urn:schemas-upnp-org:device:ZonePlayer:1";

    private const string MulticastAddress = "239.255.255.250";
    private const int MulticastPort = 1900;

    private static readonly byte[] SearchRequest = Encoding.ASCII.GetBytes(
        "M-SEARCH * HTTP/1.1\r\n" +
        "HOST: " + MulticastAddress + ":1900\r\n" +
        "MAN: \"ssdp:discover\"\r\n" +
        "MX: 1\r\n" +
        "ST: " + SonosSearchTarget + "\r\n\r\n");

    public static async Task<IReadOnlyList<SsdpResponse>> DiscoverAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var found = new ConcurrentDictionary<string, SsdpResponse>(StringComparer.Ordinal);

        var probes = GetLocalIPv4Addresses()
            .Select(local => ProbeAsync(local, timeout, found, cancellationToken))
            .ToArray();

        await Task.WhenAll(probes).ConfigureAwait(false);

        return found.Values
            .OrderBy(r => r.Address.ToString(), StringComparer.Ordinal)
            .ToList();
    }

    private static async Task ProbeAsync(
        IPAddress local,
        TimeSpan timeout,
        ConcurrentDictionary<string, SsdpResponse> found,
        CancellationToken cancellationToken)
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);

        try
        {
            socket.Bind(new IPEndPoint(local, 0));
            socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, local.GetAddressBytes());
            socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 2);
        }
        catch (SocketException)
        {
            return;
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);

        var target = new IPEndPoint(IPAddress.Parse(MulticastAddress), MulticastPort);
        var buffer = new byte[4096];
        EndPoint remote = new IPEndPoint(IPAddress.Any, 0);

        try
        {
            // Zweimal senden, weil UDP verlustbehaftet ist (besonders im WLAN).
            for (var i = 0; i < 2; i++)
            {
                await socket.SendToAsync(SearchRequest.AsMemory(), SocketFlags.None, target, cts.Token).ConfigureAwait(false);
                await Task.Delay(100, cts.Token).ConfigureAwait(false);
            }

            while (!cts.IsCancellationRequested)
            {
                var result = await socket.ReceiveFromAsync(buffer.AsMemory(), SocketFlags.None, remote, cts.Token).ConfigureAwait(false);
                var text = Encoding.UTF8.GetString(buffer, 0, result.ReceivedBytes);

                if (TryParseResponse(text, result.RemoteEndPoint, out var response))
                {
                    found[response.Address.ToString()] = response;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Erwartetes Ende der Suchzeit.
        }
        catch (SocketException)
        {
            // Schnittstelle nicht nutzbar (z. B. VPN-Adapter) - ignorieren.
        }
    }

    private static bool TryParseResponse(
        string text,
        EndPoint remoteEndPoint,
        [NotNullWhen(true)] out SsdpResponse? response)
    {
        response = null;

        var lines = text.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0 || !lines[0].StartsWith("HTTP/1.1 200", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var separator = line.IndexOf(':', StringComparison.Ordinal);
            if (separator > 0)
            {
                headers[line[..separator].Trim()] = line[(separator + 1)..].Trim();
            }
        }

        if (!headers.TryGetValue("LOCATION", out var location)
            || !Uri.TryCreate(location, UriKind.Absolute, out var locationUri))
        {
            return false;
        }

        var address = IPAddress.TryParse(locationUri.Host, out var parsed)
            ? parsed
            : (remoteEndPoint as IPEndPoint)?.Address;

        if (address is null)
        {
            return false;
        }

        headers.TryGetValue("USN", out var usn);
        headers.TryGetValue("SERVER", out var server);
        response = new SsdpResponse(address, locationUri, usn, server);
        return true;
    }

    private static IEnumerable<IPAddress> GetLocalIPv4Addresses()
    {
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up
                || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel
                || !nic.SupportsMulticast)
            {
                continue;
            }

            foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
            {
                var address = unicast.Address;
                if (address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(address))
                {
                    continue;
                }

                var bytes = address.GetAddressBytes();
                if (bytes[0] == 169 && bytes[1] == 254)
                {
                    continue; // APIPA
                }

                yield return address;
            }
        }
    }
}
