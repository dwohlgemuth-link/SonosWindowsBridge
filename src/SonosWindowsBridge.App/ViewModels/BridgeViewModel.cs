using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SonosWindowsBridge.App.Services;
using SonosWindowsBridge.Audio.Capture;
using SonosWindowsBridge.Audio.Encoders;
using SonosWindowsBridge.Core.Topology;
using SonosWindowsBridge.Core.Upnp;
using SonosWindowsBridge.Streaming;

namespace SonosWindowsBridge.App.ViewModels;

public sealed partial class TargetItem(string key) : ObservableObject
{
    /// <summary>UUID des Gruppen-Koordinators.</summary>
    public string Key { get; } = key;

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Detail { get; set; } = string.Empty;
}

/// <summary>Zielauswahl, Start/Stopp, Status und Lautstärken.</summary>
public sealed partial class BridgeViewModel : ObservableObject, IAsyncDisposable
{
    private readonly SonosController _sonos;
    private readonly SettingsStore _store;
    private readonly AudioViewModel _audio;
    private readonly SonosBridgeSession _session;
    private readonly Action<string, bool> _report;
    private readonly Func<Func<Task>, Task> _run;
    private readonly Action<Action> _dispatch;
    private readonly SessionLog _log;
    private IReadOnlyList<GroupState> _groups = [];
    private bool _applyingTargets;
    private bool _restarting;
    private readonly HashSet<string> _noHomeTheater = [];
    private readonly Dictionary<string, string> _playback = [];

    public BridgeViewModel(
        SonosController sonos,
        SettingsStore store,
        AudioViewModel audio,
        SonosBridgeSession session,
        Action<string, bool> report,
        Func<Func<Task>, Task> run,
        Action<Action> dispatch,
        SessionLog log)
    {
        ArgumentNullException.ThrowIfNull(sonos);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(audio);
        ArgumentNullException.ThrowIfNull(session);

        _sonos = sonos;
        _store = store;
        _audio = audio;
        _session = session;
        _report = report;
        _run = run;
        _dispatch = dispatch;
        _log = log;

        GroupVolume = new VolumeViewModel(
            "group",
            v => WithCoordinator(c => _sonos.GroupRendering.SetGroupVolumeAsync(c, v)),
            m => WithCoordinator(c => _sonos.GroupRendering.SetGroupMuteAsync(c, m)),
            run);

        BadgeText = Loc.Get("Badge_Ready");
        IsReady = true;
        DetailText = string.Empty;
        ToggleText = Loc.Get("Action_Start");

        _session.StateChanged += _ => _dispatch(UpdateStatus);
        _session.Unstable += () => _dispatch(OnUnstable);
        _session.Notice += notice => _dispatch(() => OnNotice(notice));
        _audio.Changed += change => _ = _run(() => ApplyAsync(change));
    }

    /// <summary>Diagnosemeldungen der Übertragung.</summary>
    public event Action<string>? Diagnostic;

    public ObservableCollection<TargetItem> Targets { get; } = [];

    public ObservableCollection<VolumeViewModel> RoomVolumes { get; } = [];

    public VolumeViewModel GroupVolume { get; }

    public ObservableCollection<RoomSoundViewModel> RoomSounds { get; } = [];

    [ObservableProperty]
    public partial string BadgeText { get; set; }

    [ObservableProperty]
    public partial bool IsLive { get; set; }

    [ObservableProperty]
    public partial bool IsBuffering { get; set; }

    [ObservableProperty]
    public partial bool IsReady { get; set; }

    [ObservableProperty]
    public partial TargetItem? SelectedTarget { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetail))]
    public partial string DetailText { get; set; }

    public bool HasDetail => !string.IsNullOrEmpty(DetailText);

    /// <summary>Banner mit der Empfehlung für ein robusteres Format.</summary>
    [ObservableProperty]
    public partial bool IsUnstable { get; set; }

    [ObservableProperty]
    public partial bool CanSuggestWav16 { get; set; }

    [ObservableProperty]
    public partial bool HasMultipleRooms { get; set; }

    [ObservableProperty]
    public partial string ToggleText { get; set; }

    [ObservableProperty]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial bool HasTarget { get; set; }

    private GroupState? Selected =>
        _groups.FirstOrDefault(g => g.Coordinator.Uuid == SelectedTarget?.Key);

    public void Apply(IReadOnlyList<GroupState> groups)
    {
        _groups = groups;
        LogPlaybackChanges(groups);
        var previous = SelectedTarget?.Key;

        _applyingTargets = true;
        try
        {
            CollectionSync.Apply(
                Targets,
                groups,
                t => t.Key,
                g => g.Coordinator.Uuid,
                g => new TargetItem(g.Coordinator.Uuid),
                (t, g) =>
                {
                    t.Name = g.Group.DisplayName;
                    t.Detail = g.IsTv ? Loc.Get("Badge_Tv") : string.Empty;
                });

            // Beim Neustart auf ein anderes Ziel darf das alte die Auswahl nicht zurückholen.
            var wanted = (_restarting ? null : _session.CoordinatorUuid) ?? previous ?? PreferredCoordinator(groups);
            SelectedTarget = Targets.FirstOrDefault(t => t.Key == wanted) ?? Targets.FirstOrDefault();
        }
        finally
        {
            _applyingTargets = false;
        }

        HasTarget = SelectedTarget is not null;
        UpdateStatus();
    }

    /// <summary>Lautstärken der gewählten Gruppe vom Lautsprecher lesen.</summary>
    public async Task RefreshVolumesAsync()
    {
        if (Selected is not { } state)
        {
            RoomSounds.Clear();
            RoomVolumes.Clear();
            HasMultipleRooms = false;
            return;
        }

        var volume = await _sonos.GroupRendering.GetGroupVolumeAsync(state.Coordinator);
        var mute = await _sonos.GroupRendering.GetGroupMuteAsync(state.Coordinator);

        var rooms = new List<(SonosRoom Room, int Volume, bool Mute)>();
        foreach (var room in state.Group.Rooms)
        {
            rooms.Add((
                room,
                await _sonos.Rendering.GetVolumeAsync(room.Primary),
                await _sonos.Rendering.GetMuteAsync(room.Primary)));
        }

        // Während der Abfrage kann das Ziel gewechselt worden sein.
        if (SelectedTarget?.Key != state.Coordinator.Uuid)
        {
            return;
        }

        GroupVolume.Apply(volume, mute);
        CollectionSync.Apply(
            RoomVolumes,
            rooms,
            v => v.Key,
            r => r.Room.Uuid,
            r => CreateRoomVolume(r.Room),
            (v, r) =>
            {
                v.Name = r.Room.Name;
                v.Apply(r.Volume, r.Mute);
            });

        HasMultipleRooms = RoomVolumes.Count > 1;

        await RefreshSoundsAsync(state);
    }

    private async Task RefreshSoundsAsync(GroupState state)
    {
        var sounds = new List<(SonosRoom Room, bool Loudness, (bool, bool)? HomeTheater)>();
        foreach (var room in state.Group.Rooms)
        {
            var loudness = await _sonos.Rendering.GetLoudnessAsync(room.Primary);
            (bool, bool)? homeTheater = null;
            if (!_noHomeTheater.Contains(room.Uuid))
            {
                try
                {
                    homeTheater = (
                        await _sonos.Rendering.GetEqAsync(room.Primary, "NightMode"),
                        await _sonos.Rendering.GetEqAsync(room.Primary, "DialogLevel"));
                }
                catch (SonosUpnpException ex) when (ex.UpnpErrorCode is not null)
                {
                    _noHomeTheater.Add(room.Uuid); // Kein Heimkino-Gerät: nicht erneut fragen.
                }
            }

            sounds.Add((room, loudness, homeTheater));
        }

        if (SelectedTarget?.Key != state.Coordinator.Uuid)
        {
            return;
        }

        CollectionSync.Apply(
            RoomSounds,
            sounds,
            v => v.Key,
            s => s.Room.Uuid,
            s => CreateRoomSound(s.Room),
            (v, s) =>
            {
                v.Name = s.Room.Name;
                v.Apply(s.Loudness, s.HomeTheater);
            });
    }

    private RoomSoundViewModel CreateRoomSound(SonosRoom room) => new(
        room.Uuid,
        on => _sonos.Rendering.SetLoudnessAsync(room.Primary, on),
        on => _sonos.Rendering.SetEqAsync(room.Primary, "NightMode", on),
        on => _sonos.Rendering.SetEqAsync(room.Primary, "DialogLevel", on),
        _run);

    private void LogPlaybackChanges(IReadOnlyList<GroupState> groups)
    {
        foreach (var group in groups)
        {
            var scheme = group.MediaUri.Split(':')[0];
            var now = $"{group.State} ({scheme})";
            if (!_playback.TryGetValue(group.Coordinator.Uuid, out var before) || before != now)
            {
                _playback[group.Coordinator.Uuid] = now;
                _log.Write($"Gruppe {group.Group.DisplayName}: {now}");
            }
        }
    }

    /// <summary>Anzeige von Status, Pegel und Pufferfüllung (häufig aufgerufen).</summary>
    public void UpdateLive(bool uiVisible)
    {
        _audio.UpdateMeters(
            _session.Telemetry, _session.BufferFillMs, uiVisible && _session.State == BridgeState.Stopped);
        UpdateStatus();
    }

    public async ValueTask DisposeAsync() => await _session.DisposeAsync();

    [RelayCommand]
    private Task Toggle() => _run(async () =>
    {
        if (_session.State == BridgeState.Stopped)
        {
            await StartAsync();
        }
        else
        {
            await _session.StopAsync();
        }
    });

    [RelayCommand]
    private void SwitchToWav16()
    {
        _audio.Use24Bit = false;
        CloseSuggestion();
    }

    [RelayCommand]
    private void SwitchToAac()
    {
        var best = _audio.Bitrates.IndexOf(320);
        _audio.BitrateIndex = best >= 0 ? best : _audio.Bitrates.Count - 1;
        _audio.CodecIndex = (int)AudioCodec.Aac;
        CloseSuggestion();
    }

    [RelayCommand]
    private void CloseSuggestion()
    {
        IsUnstable = false;
        _session.ResetDisturbances();
    }

    private void OnUnstable()
    {
        // Bei AAC gibt es nichts Robusteres vorzuschlagen.
        if (_audio.IsWav)
        {
            CanSuggestWav16 = _audio.Use24Bit;
            IsUnstable = true;
        }
    }

    private async Task StartAsync()
    {
        if (Selected is not { } state)
        {
            _report(Loc.Get("Error_NoTarget"), true);
            return;
        }

        if (_audio.BuildCapture() is not { } capture)
        {
            _report(Loc.Get("Error_NoSource"), true);
            return;
        }

        IsUnstable = false;
        var (routing, routingDevice) = _audio.Routing;
        var settings = new BridgeSettings
        {
            Capture = capture,
            Dsp = _audio.BuildDsp(),
            Output = _audio.BuildOutput(),
            Routing = routing,
            RoutingDeviceId = routingDevice,
            VolumeBoost = (int)_audio.VolumeBoost,
            Streaming = new StreamingOptions
            {
                Port = _store.Current.Port,
                BufferMs = (int)_audio.BufferMs,
                AutoReconnect = _store.Current.AutoReconnect,
                StationName = Environment.MachineName,
                Source = _audio.SourceLabel
            }
        };

        try
        {
            await Task.Run(() => _session.StartAsync(state.Group, settings));
        }
        catch (Exception ex) when (capture.Mode == CaptureMode.ExcludeApps
            && ex is COMException or NotSupportedException or InvalidCastException or TimeoutException)
        {
            // Process-Loopback fehlt auf diesem System: Standardgerät mitschneiden.
            _report(Loc.Get("Notice_LoopbackFallback"), false);
            await Task.Run(() => _session.StartAsync(state.Group, settings with { Capture = new CaptureSettings() }));
        }

        UpdateStatus();
    }

    private async Task ApplyAsync(AudioChange change)
    {
        if (_session.State is BridgeState.Stopped or BridgeState.Starting or BridgeState.Stopping)
        {
            return;
        }

        switch (change)
        {
            case AudioChange.Capture when _audio.BuildCapture() is { } capture:
                _session.SetSourceLabel(_audio.SourceLabel);
                _session.SetCapture(capture);
                if (_audio.MutePc)
                {
                    await ApplyRoutingAsync();
                }

                break;
            case AudioChange.Dsp:
                _session.SetDsp(_audio.BuildDsp());
                break;
            case AudioChange.Output:
                var output = _audio.BuildOutput();
                await Task.Run(() => _session.SwitchOutputAsync(output));
                break;
            case AudioChange.Buffer:
                _session.SetBuffer((int)_audio.BufferMs);
                break;
            case AudioChange.Routing:
                await ApplyRoutingAsync();
                break;
        }
    }

    private Task ApplyRoutingAsync()
    {
        var (mode, device) = _audio.Routing;
        return Task.Run(() => _session.SetRoutingAsync(mode, device));
    }

    partial void OnSelectedTargetChanged(TargetItem? value)
    {
        HasTarget = value is not null;

        // Ein Auswahlfeld meldet beim Neuaufbau kurz "nichts"; nur echte Nutzerwahl zählt.
        if (_applyingTargets || value is null)
        {
            return;
        }

        RoomVolumes.Clear();
        RoomSounds.Clear();
        HasMultipleRooms = false;
        _ = _run(async () =>
        {
            await RestartOnNewTargetAsync();
            await RefreshVolumesAsync();
        });
    }

    private async Task RestartOnNewTargetAsync()
    {
        if (_restarting || _session.CoordinatorUuid is not { } current || current == SelectedTarget?.Key)
        {
            return;
        }

        _restarting = true;
        try
        {
            await _session.StopAsync();
            await StartAsync();
        }
        finally
        {
            _restarting = false;
        }
    }

    private VolumeViewModel CreateRoomVolume(SonosRoom room) => new(
        room.Uuid,
        v => _sonos.Rendering.SetVolumeAsync(room.Primary, v),
        m => _sonos.Rendering.SetMuteAsync(room.Primary, m),
        _run);

    private Task WithCoordinator(Func<SonosDevice, Task> action) =>
        Selected is { } state ? action(state.Coordinator) : Task.CompletedTask;

    private string? PreferredCoordinator(IReadOnlyList<GroupState> groups) =>
        _store.Current.PreferredRoomUuid is { } room
            ? groups.FirstOrDefault(g => g.Group.Rooms.Any(r => r.ContainsDevice(room)))?.Coordinator.Uuid
            : null;

    private void OnNotice(BridgeNotice notice)
    {
        Diagnostic?.Invoke(notice.ToString());

        if (notice.Kind == BridgeNoticeKind.Diagnostic)
        {
            return;
        }

        var informational = notice.Kind is BridgeNoticeKind.SourceChanged
            or BridgeNoticeKind.TvTakeover or BridgeNoticeKind.Reconnecting;
        _report(Loc.Format($"Notice_{notice.Kind}", notice.Detail), !informational);
    }

    private void UpdateStatus()
    {
        var state = _session.State;
        IsRunning = state != BridgeState.Stopped;
        ToggleText = Loc.Get(IsRunning ? "Action_Stop" : "Action_Start");

        IsLive = state == BridgeState.Playing && _session.IsConnected;
        IsReady = state == BridgeState.Stopped;
        IsBuffering = !IsLive && !IsReady;
        BadgeText = IsReady ? Loc.Get("Badge_Ready")
            : !IsLive || _session.Format is not { } live ? Loc.Get("Badge_Buffering")
            : live.Codec == AudioCodec.Aac ? Loc.Format("Badge_LiveAac", live.BitrateKbps)
            : Loc.Format("Badge_LiveWav", live.BitsPerSample);

        if (!IsRunning || _session.Format is not { } format)
        {
            DetailText = string.Empty;
            return;
        }

        var kHz = (format.SampleRate / 1000.0).ToString("0.#", CultureInfo.CurrentCulture);
        var quality = format.Codec == AudioCodec.Aac
            ? $"AAC · {format.BitrateKbps} kbps · {kHz} kHz"
            : Loc.Format($"Path_{_session.SignalPath}", format.BitsPerSample, kHz);
        var connection = Loc.Get(_session.IsConnected ? "Connection_Active" : "Connection_Waiting");
        DetailText = $"{quality} · {connection}";
    }
}
