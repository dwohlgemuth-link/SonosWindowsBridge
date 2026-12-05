using System.Net;
using System.Text;
using System.Xml;
using SonosWindowsBridge.Cli;
using SonosWindowsBridge.Core.Discovery;
using SonosWindowsBridge.Core.Topology;
using SonosWindowsBridge.Core.Upnp;

Console.OutputEncoding = Encoding.UTF8;

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

SonosTopology? topology;

try
{
    if (args.Length > 0 && IPAddress.TryParse(args[0], out var directAddress))
    {
        Console.WriteLine($"Frage Topologie direkt bei {directAddress} ab ...");
        topology = await new SonosTopologyClient().GetTopologyAsync(directAddress, 1400, cts.Token);
    }
    else
    {
        Console.WriteLine("Suche Sonos-Player per SSDP (3 s) ...");
        topology = await new SonosDiscoveryService().DiscoverTopologyAsync(TimeSpan.FromSeconds(3), cts.Token);
    }
}
catch (Exception ex) when (ex is SonosUpnpException or HttpRequestException or XmlException or OperationCanceledException)
{
    Console.WriteLine($"Topologie-Abfrage fehlgeschlagen: {ex.Message}");
    return 1;
}

if (topology is null || !topology.AllRooms.Any())
{
    Console.WriteLine("Keine Sonos-Topologie gefunden. Tipp: IP eines Players als Argument übergeben.");
    return 1;
}

await using var menu = new Menu(topology, cts.Token);
await menu.RunAsync();
return 0;
