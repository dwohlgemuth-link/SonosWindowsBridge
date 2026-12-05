using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using SonosWindowsBridge.Audio;
using SonosWindowsBridge.Audio.Capture;
using SonosWindowsBridge.Audio.Devices;
using SonosWindowsBridge.Audio.Dsp;
using SonosWindowsBridge.Audio.Encoders;
using SonosWindowsBridge.Audio.Routing;
using SonosWindowsBridge.AudioCheck;

Console.OutputEncoding = Encoding.UTF8;
var directory = Path.Combine(Path.GetTempPath(), "SonosWindowsBridge-AudioCheck");

// Ctrl+C beendet regulär, damit eine aktive Umleitung zurückgesetzt wird.
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    AudioRouting.RestorePending();
    Environment.Exit(1);
};

AudioRouting.RestorePending();

while (true)
{
    Console.WriteLine();
    Console.WriteLine(" 1) Audiogeräte         2) Audio-Sessions/Apps");
    Console.WriteLine(" 3) Live-Capture-Test   4) DSP-/Encoder-Selbsttest");
    Console.WriteLine(" 5) Hot-Plug beobachten 6) An Sonos streamen");
    Console.WriteLine(" 7) Streaming-Selbsttest 0) Beenden");

    var choice = Prompt("Auswahl");
    if (choice is null or "0")
    {
        return;
    }

    try
    {
        switch (choice)
        {
            case "1":
                ListDevices();
                break;
            case "2":
                ListSessions();
                break;
            case "3":
                LiveTest();
                break;
            case "4":
                SelfTest.Run(directory);
                break;
            case "5":
                Watch();
                break;
            case "6":
                await SonosStreamTest.RunAsync(SelectPlaybackDevice);
                break;
            case "7":
                StreamingSelfTest.Run();
                break;
            default:
                Console.WriteLine("Unbekannte Auswahl.");
                break;
        }
    }
    catch (Exception ex) when (ex is COMException or InvalidOperationException or NotSupportedException
        or ArgumentException or TimeoutException or IOException or UnauthorizedAccessException or InvalidCastException
        or HttpRequestException or TaskCanceledException or System.Net.Sockets.SocketException
        or SonosWindowsBridge.Core.Upnp.SonosUpnpException)
    {
        Console.WriteLine($"Fehler: {ex.Message} (0x{ex.HResult:X8})");
    }
}

static string? Prompt(string text)
{
    Console.Write($"{text}: ");
    return Console.ReadLine()?.Trim();
}

static void ListDevices()
{
    foreach (var device in AudioDeviceService.GetDevices().Where(d => d.State != AudioDeviceState.NotPresent))
    {
        var flags = (device.IsDefaultMultimedia ? " [Standard]" : string.Empty)
            + (device.IsDefaultCommunications ? " [Kommunikation]" : string.Empty);
        var format = device.MixSampleRate > 0 ? $"{device.MixSampleRate} Hz, {device.MixChannels} Kanäle" : "-";
        Console.WriteLine($"  {device.Flow,-9} {device.State,-9} {device.Name}  ({format}){flags}");
    }
}

static void ListSessions()
{
    var sessions = AudioDeviceService.GetSessions();
    if (sessions.Count == 0)
    {
        Console.WriteLine("  Keine App-Sessions.");
    }

    foreach (var session in sessions)
    {
        Console.WriteLine(
            $"  {session.ProcessName,-30} PID {session.ProcessId,-7} {(session.IsActive ? "aktiv " : "inaktiv")} "
            + $"Peak {TelemetrySnapshot.ToDb(session.Peak),7:F1} dBFS  auf {session.DeviceName}");
    }
}

static AudioDevice? SelectPlaybackDevice(string title)
{
    var devices = AudioDeviceService.GetDevices()
        .Where(d => d.Flow == AudioFlow.Playback && d.State == AudioDeviceState.Active)
        .ToList();

    Console.WriteLine(title);
    for (var i = 0; i < devices.Count; i++)
    {
        Console.WriteLine($"  {i + 1}) {devices[i].Name}");
    }

    return int.TryParse(Prompt("Nummer"), NumberStyles.None, CultureInfo.InvariantCulture, out var n)
        && n >= 1 && n <= devices.Count
            ? devices[n - 1]
            : null;
}

void LiveTest()
{
    var mode = Prompt("Quelle: 1=Standardgerät 2=bestimmtes Gerät 3=nur Apps 4=alle außer Apps (leer=1)");
    CaptureSettings capture;

    switch (mode)
    {
        case "2":
            if (SelectPlaybackDevice("Welches Gerät?") is not { } source)
            {
                return;
            }

            capture = new CaptureSettings { Mode = CaptureMode.SpecificDevice, DeviceId = source.Id };
            break;
        case "3" or "4":
            var apps = (Prompt("Prozessnamen, durch Komma getrennt") ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            capture = new CaptureSettings
            {
                Mode = mode == "3" ? CaptureMode.IncludeApps : CaptureMode.ExcludeApps,
                Apps = apps
            };
            break;
        default:
            capture = new CaptureSettings();
            break;
    }

    var routingChoice = Prompt("Routing: m=lokal stummschalten, u=Standardgerät umschalten, leer=nichts ändern");
    string? target = null;
    if (routingChoice == "u")
    {
        target = SelectPlaybackDevice("Auf welches Gerät umschalten?")?.Id;
        if (target is null)
        {
            return;
        }
    }

    using var routing = AudioRouting.Apply(
        routingChoice switch
        {
            "m" => RoutingMode.MuteOutput,
            "u" => RoutingMode.SwitchDefaultDevice,
            _ => RoutingMode.None
        },
        target);

    var sink = new RecordingSink();
    using var engine = new AudioEngine(sink) { Capture = capture };
    engine.Faulted += ex => Console.WriteLine($"  [Fehler] {ex.Message}");
    engine.Start();

    Console.WriteLine("3 s WAV ...");
    ShowLevels(engine);

    Console.WriteLine("Umschalten auf AAC 192 kbps im laufenden Betrieb, 3 s ...");
    engine.Output = new OutputSettings { Codec = AudioCodec.Aac, AacBitrateKbps = 192 };
    ShowLevels(engine);

    engine.Stop();
    sink.Save(directory, "live");
}

static void ShowLevels(AudioEngine engine)
{
    var snapshot = new TelemetrySnapshot();
    for (var i = 0; i < 6; i++)
    {
        Thread.Sleep(500);
        engine.Telemetry.Read(snapshot);
        Console.WriteLine(
            $"  Peak L {TelemetrySnapshot.ToDb(snapshot.PeakLeft),7:F1}  R {TelemetrySnapshot.ToDb(snapshot.PeakRight),7:F1}  "
            + $"RMS L {TelemetrySnapshot.ToDb(snapshot.RmsLeft),7:F1}  R {TelemetrySnapshot.ToDb(snapshot.RmsRight),7:F1} dBFS");
    }
}

static void Watch()
{
    using var service = new AudioDeviceService();
    service.DevicesChanged += () =>
    {
        Console.WriteLine("[Änderung] Aktive Wiedergabegeräte:");
        foreach (var device in AudioDeviceService.GetDevices()
                     .Where(d => d.Flow == AudioFlow.Playback && d.State == AudioDeviceState.Active))
        {
            Console.WriteLine($"  {device.Name}{(device.IsDefaultMultimedia ? " [Standard]" : string.Empty)}");
        }
    };
    service.StartWatching();
    Prompt("Geräte an-/abstecken, Enter beendet");
}
