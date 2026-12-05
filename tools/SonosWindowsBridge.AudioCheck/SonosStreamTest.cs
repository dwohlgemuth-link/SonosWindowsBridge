using System.Globalization;
using System.Runtime.InteropServices;
using SonosWindowsBridge.Audio.Capture;
using SonosWindowsBridge.Audio.Devices;
using SonosWindowsBridge.Audio.Dsp;
using SonosWindowsBridge.Audio.Encoders;
using SonosWindowsBridge.Audio.Routing;
using SonosWindowsBridge.Core.Discovery;
using SonosWindowsBridge.Streaming;

namespace SonosWindowsBridge.AudioCheck;

/// <summary>Live-Audio des PCs an einen Sonos-Raum streamen.</summary>
internal static class SonosStreamTest
{
    private const int DefaultPort = StreamingOptions.DefaultPort;

    public static async Task RunAsync(Func<string, AudioDevice?> selectDevice)
    {
        Console.WriteLine("Suche Sonos ...");
        var topology = await new SonosDiscoveryService().DiscoverTopologyAsync(TimeSpan.FromSeconds(3));
        if (topology is null)
        {
            Console.WriteLine("Keine Sonos-Geräte gefunden.");
            return;
        }

        var targets = topology.Groups
            .SelectMany(g => g.Rooms.Select(r => (Room: r, Group: g)))
            .OrderBy(t => t.Room.Name, StringComparer.CurrentCulture)
            .ToList();
        for (var i = 0; i < targets.Count; i++)
        {
            var (room, group) = targets[i];
            Console.WriteLine($"  {i + 1}) {room.Name}{(group.IsStandalone ? string.Empty : $"  (Gruppe {group.DisplayName})")}");
        }

        if (ReadNumber("Raum", 0) is var n && (n < 1 || n > targets.Count))
        {
            return;
        }

        if (SelectSource(selectDevice) is not var (capture, appTitle))
        {
            return;
        }

        var codec = Prompt("Format: 1=WAV 2=AAC (leer=1)") == "2" ? AudioCodec.Aac : AudioCodec.Wav;
        var buffer = ReadNumber(
            $"Puffer in ms, {StreamingOptions.MinBufferMs}-{StreamingOptions.MaxBufferMs} (leer={StreamingOptions.BalancedBufferMs})",
            StreamingOptions.BalancedBufferMs);
        var port = ReadNumber($"Port (leer={DefaultPort}, 0=beliebig)", DefaultPort);
        var mute = Prompt("PC-Lautsprecher stummschalten? j/N") is "j" or "J";

        Console.WriteLine();
        Console.WriteLine("Windows-Firewall: Der Lautsprecher verbindet sich EINGEHEND per TCP mit diesem PC.");
        Console.WriteLine("Den Firewall-Dialog zulassen oder einmalig als Administrator:");
        Console.WriteLine(
            $"  netsh advfirewall firewall add rule name=\"SonosWindowsBridge\" dir=in action=allow protocol=TCP localport={(port == 0 ? DefaultPort : port)} profile=any remoteip=localsubnet");
        Console.WriteLine();

        await using var session = new SonosBridgeSession();
        session.Notice += message => Console.WriteLine($"  {message}");
        session.StateChanged += state => Console.WriteLine($"  [{state}]");

        var output = new OutputSettings { Codec = codec };
        var settings = new BridgeSettings
        {
            Capture = capture,
            Output = output,
            Routing = mute ? RoutingMode.MuteOutput : RoutingMode.None,
            Streaming = new StreamingOptions { Port = port, BufferMs = buffer, Source = appTitle is null ? "Windows Audio" : $"App: {appTitle}" }
        };

        try
        {
            await session.StartAsync(targets[n - 1].Group, settings);
        }
        catch (Exception ex) when (capture.Mode == CaptureMode.ExcludeApps
            && ex is COMException or NotSupportedException or InvalidCastException or TimeoutException)
        {
            // Process-Loopback gibt es erst ab neueren Windows-Versionen.
            Console.WriteLine($"Systemweiter Loopback nicht verfügbar ({ex.Message}); nutze das Standardgerät.");
            await session.StartAsync(targets[n - 1].Group, settings with { Capture = new CaptureSettings() });
        }

        Console.WriteLine($"Stream: {session.StreamUri}");

        var levels = new TelemetrySnapshot();
        while (session.State != BridgeState.Stopped)
        {
            var command = Prompt("w=WAV a=AAC p=Puffer l=Pegel q=Ende");
            if (command is null or "q" || session.State == BridgeState.Stopped)
            {
                break;
            }

            try
            {
                switch (command)
                {
                    case "w" or "a":
                        output = output with { Codec = command == "a" ? AudioCodec.Aac : AudioCodec.Wav };
                        await session.SwitchOutputAsync(output);
                        Console.WriteLine($"Stream: {session.StreamUri}");
                        break;
                    case "p":
                        session.SetBuffer(ReadNumber("Puffer in ms", StreamingOptions.BalancedBufferMs));
                        break;
                    case "l" when session.Telemetry is { } telemetry:
                        telemetry.Read(levels);
                        Console.WriteLine(
                            $"  Peak L {TelemetrySnapshot.ToDb(levels.PeakLeft):F1}  R {TelemetrySnapshot.ToDb(levels.PeakRight):F1} dBFS");
                        break;
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException
                or HttpRequestException or TaskCanceledException or COMException or Core.Upnp.SonosUpnpException)
            {
                Console.WriteLine($"Fehler: {ex.Message}");
            }
        }

        await session.StopAsync();
    }

    private static (CaptureSettings Capture, string? Title)? SelectSource(Func<string, AudioDevice?> selectDevice)
    {
        Console.WriteLine("Audioquelle:");
        Console.WriteLine("  1) Gesamter Windows-Systemsound (empfohlen)");
        Console.WriteLine("  2) Bestimmtes Windows-Wiedergabegerät wählen");
        Console.WriteLine("  3) Einzelne laufende App wählen");

        switch (Prompt("Quelle (leer=1)"))
        {
            case null or "" or "1":
                // Ohne Namen schließt ExcludeApps nur den eigenen Prozessbaum aus.
                return (new CaptureSettings { Mode = CaptureMode.ExcludeApps }, null);
            case "2":
                return selectDevice("Welches Gerät?") is { } device
                    ? (new CaptureSettings { Mode = CaptureMode.SpecificDevice, DeviceId = device.Id }, null)
                    : null;
            case "3":
                return SelectApp() is { } app
                    ? (new CaptureSettings { Mode = CaptureMode.IncludeApps, Apps = [app] }, app)
                    : null;
            default:
                Console.WriteLine("Unbekannte Auswahl.");
                return null;
        }
    }

    private static string? SelectApp()
    {
        var apps = AudioDeviceService.GetSessions()
            .Where(s => s.ProcessId != 0 && s.ProcessId != Environment.ProcessId)
            .GroupBy(s => s.ProcessName, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Name: g.Key, Active: g.Any(s => s.IsActive)))
            .OrderByDescending(a => a.Active)
            .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        if (apps.Count == 0)
        {
            Console.WriteLine("Keine App mit Audio gefunden. Erst die Wiedergabe in der App starten.");
            return null;
        }

        for (var i = 0; i < apps.Count; i++)
        {
            Console.WriteLine($"  {i + 1}) {apps[i].Name}{(apps[i].Active ? "  (spielt)" : string.Empty)}");
        }

        var n = ReadNumber("App", 0);
        return n >= 1 && n <= apps.Count ? apps[n - 1].Name : null;
    }

    private static string? Prompt(string text)
    {
        Console.Write($"{text}: ");
        return Console.ReadLine()?.Trim();
    }

    private static int ReadNumber(string text, int fallback) =>
        int.TryParse(Prompt(text), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : fallback;
}
