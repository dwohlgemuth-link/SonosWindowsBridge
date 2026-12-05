using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SonosWindowsBridge.App.Services;
using SonosWindowsBridge.Core.Topology;

namespace SonosWindowsBridge.App.ViewModels;

public sealed partial class RoomCardViewModel(string key) : ObservableObject
{
    public string Key { get; } = key;

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DetailText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsTv { get; set; }

    [ObservableProperty]
    public partial bool CanLeave { get; set; }

    [ObservableProperty]
    public partial bool CanJoin { get; set; }

    internal SonosRoom? Room { get; set; }
}

public sealed partial class GroupCardViewModel(string key, Func<GroupCardViewModel, string, Task> command)
    : ObservableObject
{
    public string Key { get; } = key;

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StateText { get; set; } = string.Empty;

    /// <summary>Ist oben als Ziel gewählt.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    public partial bool CanPlay { get; set; }

    [ObservableProperty]
    public partial bool CanPause { get; set; }

    [ObservableProperty]
    public partial bool CanStop { get; set; }

    [RelayCommand]
    private Task Play() => command(this, "Play");

    [RelayCommand]
    private Task Pause() => command(this, "Pause");

    [RelayCommand]
    private Task Stop() => command(this, "Stop");
}

/// <summary>Raum-Karten, Gruppieren und Transportsteuerung.</summary>
public sealed partial class RoomsViewModel(
    SonosController sonos,
    Func<Func<Task>, Task> run,
    Func<Task> refresh) : ObservableObject
{
    private IReadOnlyList<GroupState> _groups = [];
    private string? _selected;

    public ObservableCollection<RoomCardViewModel> Rooms { get; } = [];

    public ObservableCollection<GroupCardViewModel> Groups { get; } = [];

    [ObservableProperty]
    public partial bool IsEmpty { get; set; } = true;

    /// <summary>Hebt die Gruppe mit diesem Koordinator hervor.</summary>
    public void Select(string? key)
    {
        _selected = key;
        foreach (var card in Groups)
        {
            card.IsSelected = card.Key == key;
        }
    }

    public void Apply(IReadOnlyList<GroupState> groups)
    {
        _groups = groups;
        IsEmpty = groups.Count == 0;

        CollectionSync.Apply(
            Groups,
            groups,
            c => c.Key,
            g => g.Coordinator.Uuid,
            g => new GroupCardViewModel(g.Coordinator.Uuid, TransportAsync),
            (card, g) =>
            {
                card.Name = g.Group.DisplayName;
                card.IsSelected = card.Key == _selected;
                card.StateText = Describe(g);
                card.CanPlay = !g.IsPlaying && g.Actions.Contains("Play");

                // Im HDMI-TV-Modus lehnt Sonos Pause mit UPnP-Fehler 701 ab.
                card.CanPause = !g.IsTv && g.IsPlaying && g.Actions.Contains("Pause");
                card.CanStop = g.IsPlaying && g.Actions.Contains("Stop");
            });

        var rooms = groups
            .SelectMany(g => g.Group.Rooms.Select(r => (Room: r, State: g)))
            .OrderBy(r => r.Room.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        CollectionSync.Apply(
            Rooms,
            rooms,
            c => c.Key,
            r => r.Room.Uuid,
            r => new RoomCardViewModel(r.Room.Uuid),
            (card, r) =>
            {
                card.Room = r.Room;
                card.Name = r.Room.Name;
                var bond = r.Room.Bond switch
                {
                    BondType.HomeTheater => Loc.Format("Bond_HomeTheater", r.Room.BondedDevices.Count + 1),
                    BondType.StereoPair => Loc.Get("Bond_StereoPair"),
                    _ => Loc.Get("Bond_Single")
                };
                var membership = r.State.Group.IsStandalone
                    ? Loc.Get("Group_Standalone")
                    : Loc.Format("Group_Member", r.State.Group.DisplayName);
                card.DetailText = $"{bond} · {membership}";
                card.IsTv = r.State.IsTv;
                card.CanLeave = !r.State.Group.IsStandalone;
                card.CanJoin = groups.Count > 1;
            });
    }

    /// <summary>Gruppen, denen der Raum beitreten kann.</summary>
    public IReadOnlyList<(string Key, string Name)> JoinTargets(RoomCardViewModel card)
    {
        ArgumentNullException.ThrowIfNull(card);

        return _groups
            .Where(g => !g.Group.Rooms.Any(r => r.ContainsDevice(card.Key)))
            .Select(g => (g.Coordinator.Uuid, g.Group.DisplayName))
            .ToArray();
    }

    public Task JoinAsync(RoomCardViewModel card, string coordinatorUuid) => run(async () =>
    {
        ArgumentNullException.ThrowIfNull(card);
        var target = _groups.FirstOrDefault(g => g.Coordinator.Uuid == coordinatorUuid);
        if (card.Room is { } room && target is not null)
        {
            await sonos.Grouping.JoinAsync(room, target.Group);
            await RefreshSoonAsync();
        }
    });

    public Task LeaveAsync(RoomCardViewModel card) => run(async () =>
    {
        ArgumentNullException.ThrowIfNull(card);
        if (card.Room is { } room)
        {
            await sonos.Grouping.LeaveAsync(room);
            await RefreshSoonAsync();
        }
    });

    private Task TransportAsync(GroupCardViewModel card, string action) => run(async () =>
    {
        if (_groups.FirstOrDefault(g => g.Coordinator.Uuid == card.Key) is not { } state)
        {
            return;
        }

        await (action switch
        {
            "Play" => sonos.Transport.PlayAsync(state.Coordinator),
            "Pause" => sonos.Transport.PauseAsync(state.Coordinator),
            _ => sonos.Transport.StopAsync(state.Coordinator)
        });
        await RefreshSoonAsync();
    });

    private async Task RefreshSoonAsync()
    {
        // Sonos braucht einen Moment, bis der neue Zustand sichtbar ist.
        await Task.Delay(TimeSpan.FromSeconds(1));
        await refresh();
    }

    private static string Describe(GroupState state)
    {
        if (state.IsTv)
        {
            return Loc.Get("Badge_Tv");
        }

        return state.State switch
        {
            "PLAYING" or "TRANSITIONING" => Loc.Get("Transport_Playing"),
            "PAUSED_PLAYBACK" => Loc.Get("Transport_Paused"),
            "STOPPED" => Loc.Get("Transport_Stopped"),
            _ => Loc.Get("Transport_Unknown")
        };
    }
}
