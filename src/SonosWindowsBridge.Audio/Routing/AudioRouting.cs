using System.Runtime.InteropServices;
using System.Text.Json;
using SonosWindowsBridge.Audio.Devices;
using SonosWindowsBridge.Audio.Interop;
using Windows.Win32.Media.Audio;

namespace SonosWindowsBridge.Audio.Routing;

public enum RoutingMode
{
    /// <summary>Windows bleibt unverändert.</summary>
    None,

    /// <summary>Standardgerät (alle Rollen) auf ein Zielgerät umschalten, z. B. ein virtuelles Kabel.</summary>
    SwitchDefaultDevice,

    /// <summary>Pre-Mute: lokalen Ausgang stummschalten, während per Loopback mitgeschnitten wird.</summary>
    MuteOutput
}

/// <summary>
/// Aktive Umleitung. Dispose stellt den Ausgangszustand wieder her; zusätzlich greift ein Handler beim
/// Prozessende. Nach hartem Abbruch stellt <see cref="RestorePending"/> beim nächsten Start wieder her.
/// </summary>
public sealed class AudioRouting : IDisposable
{
    private static readonly string StateFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SonosWindowsBridge", "routing-restore.json");

    private static readonly Lock Gate = new();

    private bool _disposed;

    private AudioRouting()
    {
        AppDomain.CurrentDomain.ProcessExit += OnExit;
        AppDomain.CurrentDomain.UnhandledException += OnCrash;
    }

    /// <summary>
    /// <paramref name="deviceId"/>: bei SwitchDefaultDevice das Ziel (Pflicht), bei MuteOutput das
    /// stummzuschaltende Gerät (ohne Angabe das aktuelle Standardgerät).
    /// </summary>
    public static AudioRouting Apply(RoutingMode mode, string? deviceId = null)
    {
        RestorePending();
        var state = new RestoreState();

        if (mode == RoutingMode.SwitchDefaultDevice)
        {
            ArgumentException.ThrowIfNullOrEmpty(deviceId);
            state.TargetId = deviceId;
            foreach (var role in Enum.GetValues<AudioRole>())
            {
                if (AudioDeviceService.GetDefaultDeviceId(AudioFlow.Playback, role) is { } original)
                {
                    state.Defaults[role] = original;
                }
            }
        }
        else if (mode == RoutingMode.MuteOutput)
        {
            var target = deviceId ?? AudioDeviceService.GetDefaultDeviceId()
                ?? throw new InvalidOperationException("Kein Wiedergabegerät zum Stummschalten vorhanden.");

            // Ein bereits stummes Gerät bleibt beim Wiederherstellen stumm.
            if (!AudioDeviceService.IsMuted(target))
            {
                state.MutedId = target;
            }
        }

        // Erst sichern, dann ändern.
        Save(state);
        var routing = new AudioRouting();

        try
        {
            if (state.TargetId is not null)
            {
                var policy = ComClasses.CreatePolicyConfig();
                foreach (var role in Enum.GetValues<AudioRole>())
                {
                    policy.SetDefaultEndpoint(state.TargetId, (ERole)(int)role);
                }
            }

            if (state.MutedId is not null)
            {
                AudioDeviceService.SetMuted(state.MutedId, true);
            }

            return routing;
        }
        catch
        {
            routing.Dispose();
            throw;
        }
    }

    /// <summary>Stellt eine liegengebliebene Umleitung wieder her. Ohne Zustandsdatei passiert nichts.</summary>
    public static void RestorePending()
    {
        lock (Gate)
        {
            if (!File.Exists(StateFile))
            {
                return;
            }

            RestoreState? state = null;
            try
            {
                state = JsonSerializer.Deserialize<RestoreState>(File.ReadAllText(StateFile));
            }
            catch (JsonException)
            {
                // Beschädigte Datei wird unten entfernt.
            }

            if (state?.TargetId is not null)
            {
                var policy = ComClasses.CreatePolicyConfig();
                foreach (var (role, original) in state.Defaults)
                {
                    // Nur zurücksetzen, wenn der Nutzer nicht selbst umgeschaltet hat.
                    if (AudioDeviceService.GetDefaultDeviceId(AudioFlow.Playback, role) == state.TargetId)
                    {
                        TryRun(() => policy.SetDefaultEndpoint(original, (ERole)(int)role));
                    }
                }
            }

            if (state?.MutedId is { } muted)
            {
                TryRun(() => AudioDeviceService.SetMuted(muted, false));
            }

            File.Delete(StateFile);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        AppDomain.CurrentDomain.ProcessExit -= OnExit;
        AppDomain.CurrentDomain.UnhandledException -= OnCrash;
        RestorePending();
    }

    private static void Save(RestoreState state)
    {
        lock (Gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StateFile)!);
            File.WriteAllText(StateFile, JsonSerializer.Serialize(state));
        }
    }

    private static void TryRun(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or FileNotFoundException)
        {
            // Gerät inzwischen entfernt: nichts wiederherzustellen.
        }
    }

    private void OnExit(object? sender, EventArgs e) => Dispose();

    private void OnCrash(object sender, UnhandledExceptionEventArgs e) => Dispose();

    private sealed class RestoreState
    {
        public string? TargetId { get; set; }

        public Dictionary<AudioRole, string> Defaults { get; init; } = [];

        public string? MutedId { get; set; }
    }
}
