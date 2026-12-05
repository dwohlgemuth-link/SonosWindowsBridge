using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Xml;
using SonosWindowsBridge.Core.Control;
using SonosWindowsBridge.Core.Events;
using SonosWindowsBridge.Core.Topology;
using SonosWindowsBridge.Core.Upnp;

namespace SonosWindowsBridge.Cli;

/// <summary>Interaktives Textmenü zum Testen der Steuerung auf echter Hardware.</summary>
internal sealed class Menu(SonosTopology initial, CancellationToken cancellationToken) : IAsyncDisposable
{
    private readonly AvTransportClient _transport = new();
    private readonly RenderingControlClient _rendering = new();
    private readonly GroupRenderingControlClient _groupRendering = new();
    private readonly SonosGroupingService _grouping = new();
    private readonly SonosTopologyClient _topologyClient = new();

    private volatile SonosTopology _topology = initial;
    private GenaSubscription? _watcher;

    public async Task RunAsync()
    {
        PrintTopology();

        while (!cancellationToken.IsCancellationRequested)
        {
            Console.WriteLine();
            Console.WriteLine(" 1) Topologie anzeigen     2) Transport (Play/Pause/Stop/...)");
            Console.WriteLine(" 3) Gruppen-Lautstärke     4) Raum-Lautstärke");
            Console.WriteLine(" 5) Raum zu Gruppe         6) Raum aus Gruppe lösen");
            Console.WriteLine(" 7) Stream-URI abspielen   8) Topologie-Events " + (_watcher is null ? "starten" : "stoppen"));
            Console.WriteLine(" 0) Beenden");

            var choice = Prompt("Auswahl");
            if (choice is null or "0")
            {
                return;
            }

            try
            {
                await ExecuteAsync(choice);
            }
            catch (SonosUpnpException ex)
            {
                var code = ex.UpnpErrorCode is { } value ? $" UPnP-Fehler {value}." : string.Empty;
                Console.WriteLine($"Fehler: {ex.Message}{code}");
            }
            catch (Exception ex) when (ex is HttpRequestException or SocketException or XmlException or InvalidOperationException)
            {
                Console.WriteLine($"Fehler: {ex.Message}");
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                Console.WriteLine("Fehler: Zeitüberschreitung beim Player.");
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_watcher is not null)
        {
            await _watcher.DisposeAsync();
            _watcher = null;
        }
    }

    private Task ExecuteAsync(string choice)
    {
        switch (choice)
        {
            case "1":
                return RefreshAsync();
            case "2":
                return TransportAsync();
            case "3":
                return GroupVolumeAsync();
            case "4":
                return RoomVolumeAsync();
            case "5":
                return JoinAsync();
            case "6":
                return LeaveAsync();
            case "7":
                return PlayUriAsync();
            case "8":
                return ToggleEventsAsync();
            default:
                Console.WriteLine("Unbekannte Auswahl.");
                return Task.CompletedTask;
        }
    }

    private async Task TransportAsync()
    {
        if (SelectGroup() is not { } group)
        {
            return;
        }

        var coordinator = Coordinator(group);
        var info = await _transport.GetTransportInfoAsync(coordinator, cancellationToken);
        Console.WriteLine($"Status: {info.State} ({info.Status})");

        var command = Prompt("p=Play, a=Pause, s=Stop, n=Weiter, v=Zurück, leer=Abbruch");
        var task = command switch
        {
            "p" => _transport.PlayAsync(coordinator, cancellationToken),
            "a" => _transport.PauseAsync(coordinator, cancellationToken),
            "s" => _transport.StopAsync(coordinator, cancellationToken),
            "n" => _transport.NextAsync(coordinator, cancellationToken),
            "v" => _transport.PreviousAsync(coordinator, cancellationToken),
            _ => null
        };

        if (task is not null)
        {
            await task;
            Console.WriteLine("OK.");
        }
    }

    private async Task GroupVolumeAsync()
    {
        if (SelectGroup() is not { } group)
        {
            return;
        }

        var coordinator = Coordinator(group);
        var volume = await _groupRendering.GetGroupVolumeAsync(coordinator, cancellationToken);
        var mute = await _groupRendering.GetGroupMuteAsync(coordinator, cancellationToken);
        Console.WriteLine($"Gruppen-Lautstärke: {volume}{(mute ? " (stumm)" : string.Empty)}");

        var input = Prompt("0-100, m=Stumm umschalten, leer=Abbruch");
        if (input == "m")
        {
            await _groupRendering.SetGroupMuteAsync(coordinator, !mute, cancellationToken);
            Console.WriteLine("OK.");
        }
        else if (TryParseVolume(input, out var desired))
        {
            await _groupRendering.SetGroupVolumeAsync(coordinator, desired, cancellationToken);
            Console.WriteLine("OK.");
        }
    }

    private async Task RoomVolumeAsync()
    {
        if (SelectRoom() is not { } room)
        {
            return;
        }

        var volume = await _rendering.GetVolumeAsync(room.Primary, cancellationToken);
        var mute = await _rendering.GetMuteAsync(room.Primary, cancellationToken);
        Console.WriteLine($"{room.Name}: {volume}{(mute ? " (stumm)" : string.Empty)}");

        var input = Prompt("0-100, m=Stumm umschalten, leer=Abbruch");
        if (input == "m")
        {
            await _rendering.SetMuteAsync(room.Primary, !mute, cancellationToken);
            Console.WriteLine("OK.");
        }
        else if (TryParseVolume(input, out var desired))
        {
            await _rendering.SetVolumeAsync(room.Primary, desired, cancellationToken);
            Console.WriteLine("OK.");
        }
    }

    private async Task JoinAsync()
    {
        Console.WriteLine("Welcher Raum soll beitreten?");
        if (SelectRoom() is not { } room)
        {
            return;
        }

        Console.WriteLine("Welcher Gruppe?");
        if (SelectGroup() is not { } group)
        {
            return;
        }

        await _grouping.JoinAsync(room, group, cancellationToken);
        await RefreshAfterChangeAsync();
    }

    private async Task LeaveAsync()
    {
        if (SelectRoom() is not { } room)
        {
            return;
        }

        await _grouping.LeaveAsync(room, cancellationToken);
        await RefreshAfterChangeAsync();
    }

    private async Task PlayUriAsync()
    {
        if (SelectGroup() is not { } group)
        {
            return;
        }

        var uri = Prompt("URI (z. B. x-rincon-mp3radio://http://host:port/stream.aac)");
        if (string.IsNullOrEmpty(uri))
        {
            return;
        }

        var coordinator = Coordinator(group);
        await _transport.SetUriAsync(coordinator, uri, cancellationToken: cancellationToken);
        await _transport.PlayAsync(coordinator, cancellationToken);
        Console.WriteLine("OK.");
    }

    private async Task ToggleEventsAsync()
    {
        if (_watcher is not null)
        {
            await DisposeAsync();
            Console.WriteLine("Events gestoppt.");
            return;
        }

        var player = _topology.AllRooms.First().Primary;
        _watcher = await TopologyWatcher.StartAsync(
            IPAddress.Parse(player.IpAddress),
            player.Port,
            topology =>
            {
                _topology = topology;
                Console.WriteLine();
                Console.WriteLine("[Event] Topologie:");
                PrintTopology();
            },
            ex => Console.WriteLine($"[Event-Fehler] {ex.Message}"),
            cancellationToken);

        Console.WriteLine($"Events abonniert bei {player.ZoneName}. Kommt nichts an, Windows-Firewall prüfen.");
    }

    private async Task RefreshAfterChangeAsync()
    {
        Console.WriteLine("OK.");
        // Sonos braucht einen Moment, bis die neue Topologie sichtbar ist.
        await Task.Delay(TimeSpan.FromSeconds(1.5), cancellationToken);
        await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        var player = _topology.AllRooms.First().Primary;
        _topology = await _topologyClient.GetTopologyAsync(
            IPAddress.Parse(player.IpAddress), player.Port, cancellationToken);
        PrintTopology();
    }

    private void PrintTopology()
    {
        foreach (var group in _topology.Groups)
        {
            Console.WriteLine();
            Console.WriteLine($"Gruppe: {group.DisplayName}  (Koordinator: {group.CoordinatorRoom?.Name ?? group.CoordinatorUuid})");

            foreach (var room in group.Rooms)
            {
                var bond = room.Bond == BondType.None ? string.Empty : $"  [{room.Bond}, {room.BondedDevices.Count} gebunden]";
                Console.WriteLine($"  - {room.Name}  {room.Primary.IpAddress}:{room.Primary.Port}  {room.Uuid}{bond}");
            }
        }
    }

    private SonosGroup? SelectGroup() => Select(_topology.Groups, g => g.DisplayName);

    private SonosRoom? SelectRoom() => Select(_topology.AllRooms.ToList(), r => r.Name);

    private static T? Select<T>(IReadOnlyList<T> items, Func<T, string> label)
        where T : class
    {
        for (var i = 0; i < items.Count; i++)
        {
            Console.WriteLine($"  {i + 1}) {label(items[i])}");
        }

        var input = Prompt("Nummer (leer=Abbruch)");
        return int.TryParse(input, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            && number >= 1 && number <= items.Count
                ? items[number - 1]
                : null;
    }

    private static SonosDevice Coordinator(SonosGroup group) =>
        group.CoordinatorRoom?.Primary
        ?? throw new InvalidOperationException($"Koordinator von {group.DisplayName} nicht gefunden.");

    private static bool TryParseVolume(string? input, out int volume) =>
        int.TryParse(input, NumberStyles.None, CultureInfo.InvariantCulture, out volume) && volume <= 100;

    private static string? Prompt(string text)
    {
        Console.Write($"{text}: ");
        return Console.ReadLine()?.Trim();
    }
}
