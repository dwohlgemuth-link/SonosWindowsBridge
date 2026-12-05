using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SonosWindowsBridge.App.Services;
using SonosWindowsBridge.Streaming.Network;
using Windows.ApplicationModel.DataTransfer;

namespace SonosWindowsBridge.App.ViewModels;

public sealed class RoomChoice(string uuid, string name)
{
    public string Uuid { get; } = uuid;

    public string Name { get; } = name;
}

/// <summary>Startverhalten, Standard-Raum, Netzwerk/Firewall und Diagnose.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private const int LogLimit = 200;

    private readonly SettingsStore _store;
    private readonly Func<Func<Task>, Task> _run;
    private readonly SessionLog _log;
    private bool _loading = true;

    public SettingsViewModel(SettingsStore store, Func<Func<Task>, Task> run, SessionLog log)
    {
        _log = log;
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _run = run;

        StartWithWindows = AutoStart.IsEnabled;
        StartInTray = store.Current.StartInTray;
        AutoReconnect = store.Current.AutoReconnect;
        LanguageIndex = store.Current.Language switch
        {
            Language.German => 1,
            Language.English => 2,
            _ => 0
        };
        Port = store.Current.Port;
        FirewallText = Loc.Get("Firewall_Checking");
        NetworkText = string.Empty;
        _loading = false;
    }

    public ObservableCollection<RoomChoice> Rooms { get; } = [];

    public ObservableCollection<string> Log { get; } = [];

    public static double MinPort => SettingsStore.MinPort;

    public static double MaxPort => SettingsStore.MaxPort;

    [ObservableProperty]
    public partial bool StartWithWindows { get; set; }

    [ObservableProperty]
    public partial bool StartInTray { get; set; }

    [ObservableProperty]
    public partial bool AutoReconnect { get; set; }

    /// <summary>0 = wie Windows, 1 = Deutsch, 2 = English.</summary>
    [ObservableProperty]
    public partial int LanguageIndex { get; set; }

    public event Action? OnboardingRequested;

    public static string VersionText =>
        Loc.Format("About_Version", typeof(SettingsViewModel).Assembly.GetName().Version!.ToString(3));

    /// <summary>Wird nach dem Schließen der Einführung gesetzt.</summary>
    public bool FirstRunCompleted
    {
        get => _store.Current.FirstRunCompleted;
        set => _store.Update(s => s.FirstRunCompleted = value);
    }

    [RelayCommand]
    private void ShowOnboarding() => OnboardingRequested?.Invoke();

    [ObservableProperty]
    public partial double Port { get; set; }

    [ObservableProperty]
    public partial RoomChoice? PreferredRoom { get; set; }

    [ObservableProperty]
    public partial string FirewallText { get; set; }

    [ObservableProperty]
    public partial bool CanSetupFirewall { get; set; }

    [ObservableProperty]
    public partial string NetworkText { get; set; }

    public void ApplyRooms(IReadOnlyList<GroupState> groups)
    {
        var rooms = groups
            .SelectMany(g => g.Group.Rooms)
            .Select(r => new RoomChoice(r.Uuid, r.Name))
            .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        _loading = true;
        try
        {
            CollectionSync.Apply(Rooms, rooms, r => r.Uuid + r.Name, r => r.Uuid + r.Name, r => r);
            PreferredRoom = Rooms.FirstOrDefault(r => r.Uuid == _store.Current.PreferredRoomUuid);
        }
        finally
        {
            _loading = false;
        }

        if (groups.Count > 0)
        {
            NetworkText = DescribeNetwork(groups[0]);
        }
        else
        {
            NetworkText = Loc.Get("Network_NoPlayers");
        }
    }

    public void AddLog(string message)
    {
        Log.Insert(0, $"{DateTime.Now.ToString("T", CultureInfo.CurrentCulture)}  {message}");
        while (Log.Count > LogLimit)
        {
            Log.RemoveAt(Log.Count - 1);
        }
    }

    public async Task CheckFirewallAsync()
    {
        var port = _store.Current.Port;
        var status = await Task.Run(() => FirewallRule.Check(port, Environment.ProcessPath!));
        FirewallText = Loc.Format($"Firewall_{status}", port);
        CanSetupFirewall = status is not FirewallStatus.Allowed;
    }

    [RelayCommand]
    private Task SetupFirewall() => _run(async () =>
    {
        if (!await FirewallRule.AddAsync(_store.Current.Port, Environment.ProcessPath!))
        {
            AddLog(Loc.Get("Firewall_SetupFailed"));
        }

        await CheckFirewallAsync();
    });

    [RelayCommand]
    private Task RecheckFirewall() => _run(CheckFirewallAsync);

    [RelayCommand]
    private Task OpenLogFolder() => _run(() =>
    {
        Directory.CreateDirectory(_log.Folder);
        using var process = Process.Start(new ProcessStartInfo(_log.Folder) { UseShellExecute = true });
        return Task.CompletedTask;
    });

    [RelayCommand]
    private Task CopyDiagnostics() => _run(() =>
    {
        var data = new DataPackage();
        data.SetText($"{NetworkText}{Environment.NewLine}{FirewallText}{Environment.NewLine}{_log.ReadAll()}");
        Clipboard.SetContent(data);
        Clipboard.Flush();
        AddLog(Loc.Get("Diagnostics_Copied"));
        return Task.CompletedTask;
    });

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPropertyChanged(e);

        if (_loading)
        {
            return;
        }

        switch (e.PropertyName)
        {
            case nameof(StartWithWindows):
                var enabled = StartWithWindows;
                _ = _run(() =>
                {
                    AutoStart.Set(enabled);
                    return Task.CompletedTask;
                });
                break;
            case nameof(StartInTray):
                _store.Update(s => s.StartInTray = StartInTray);
                break;
            case nameof(AutoReconnect):
                _store.Update(s => s.AutoReconnect = AutoReconnect);
                break;
            case nameof(LanguageIndex) when LanguageIndex >= 0:
                _store.Update(s => s.Language = LanguageIndex switch
                {
                    1 => Language.German,
                    2 => Language.English,
                    _ => string.Empty
                });
                break;
            case nameof(Port) when Port >= SettingsStore.MinPort && Port <= SettingsStore.MaxPort:
                _store.Update(s => s.Port = (int)Port);
                _ = _run(CheckFirewallAsync);
                break;
            case nameof(PreferredRoom) when PreferredRoom is { } room:
                _store.Update(s => s.PreferredRoomUuid = room.Uuid);
                break;
        }
    }

    private static string DescribeNetwork(GroupState group)
    {
        var player = group.Coordinator;
        try
        {
            var local = LocalAddressSelector.Select(IPAddress.Parse(player.IpAddress), player.Port);
            return Loc.Format("Network_Status", local.ToString(), player.IpAddress);
        }
        catch (Exception ex) when (Errors.IsExpected(ex))
        {
            return Errors.Describe(ex);
        }
    }
}
