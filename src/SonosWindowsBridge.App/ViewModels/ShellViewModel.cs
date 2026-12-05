using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
using SonosWindowsBridge.App.Services;
using SonosWindowsBridge.Audio.Devices;
using SonosWindowsBridge.Streaming;

namespace SonosWindowsBridge.App.ViewModels;

/// <summary>Gemeinsames Modell von Hauptfenster und Flyout; lebt auf dem UI-Thread.</summary>
public sealed partial class ShellViewModel : ObservableObject, IAsyncDisposable
{
    private readonly SonosController _sonos;
    private readonly DispatcherQueue _dispatcher;
    private readonly AudioDeviceService _devices = new();
    private readonly DispatcherQueueTimer _poll;
    private readonly DispatcherQueueTimer _live;
    private readonly DispatcherQueueTimer _daily;
    private readonly SessionLog _log;
    private bool _refreshing;

    public ShellViewModel(
        SonosController sonos,
        SettingsStore store,
        SonosBridgeSession session,
        SessionLog log)
    {
        _log = log;
        _sonos = sonos;
        _dispatcher = DispatcherQueue.GetForCurrentThread();

        Audio = new AudioViewModel(store);
        Settings = new SettingsViewModel(store, RunAsync, log);
        Bridge = new BridgeViewModel(sonos, store, Audio, session, Report, RunAsync, Dispatch, log);
        Rooms = new RoomsViewModel(sonos, RunAsync, RefreshAsync);
        Update = new UpdateViewModel(store, log);
        Bridge.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(BridgeViewModel.SelectedTarget))
            {
                Rooms.Select(Bridge.SelectedTarget?.Key);
            }
        };
        Bridge.Diagnostic += Settings.AddLog;
        Message = string.Empty;

        _poll = _dispatcher.CreateTimer();
        _poll.Interval = TimeSpan.FromSeconds(3);
        _poll.Tick += (_, _) => _ = RefreshAsync();

        _live = _dispatcher.CreateTimer();
        _live.Interval = TimeSpan.FromMilliseconds(60);
        _live.Tick += (_, _) => Bridge.UpdateLive(IsUiVisible());

        _daily = _dispatcher.CreateTimer();
        _daily.Interval = TimeSpan.FromHours(24);
        _daily.Tick += (_, _) => _ = Update.CheckAutomaticallyAsync();

        _devices.DevicesChanged += () => Dispatch(() => _ = RunAsync(Audio.RefreshSourcesAsync));
    }

    /// <summary>Ist gerade ein Fenster zu sehen? Nur dann wird die Quelle für die Pegelanzeige mitgehört.</summary>
    public Func<bool> IsUiVisible { get; set; } = () => false;

    public AudioViewModel Audio { get; }

    public BridgeViewModel Bridge { get; }

    public RoomsViewModel Rooms { get; }

    public SettingsViewModel Settings { get; }

    public UpdateViewModel Update { get; }

    [ObservableProperty]
    public partial string Message { get; set; }

    [ObservableProperty]
    public partial bool HasMessage { get; set; }

    [ObservableProperty]
    public partial InfoBarSeverity MessageSeverity { get; set; }

    public async Task StartAsync()
    {
        await RunAsync(() =>
        {
            _devices.StartWatching();
            return Task.CompletedTask;
        });
        await RunAsync(Audio.RefreshSourcesAsync);
        await RunAsync(Settings.CheckFirewallAsync);
        await RefreshAsync();
        _poll.Start();
        _live.Start();
        _daily.Start();
        _ = Update.CheckAutomaticallyAsync();
    }

    /// <summary>Topologie, Wiedergabezustand, Lautstärken und App-Liste neu lesen.</summary>
    public async Task RefreshAsync()
    {
        if (_refreshing)
        {
            return;
        }

        _refreshing = true;
        try
        {
            await RunAsync(async () =>
            {
                var groups = await _sonos.ReadAsync();
                Bridge.Apply(groups);
                Rooms.Apply(groups);
                Settings.ApplyRooms(groups);
                await Bridge.RefreshVolumesAsync();
            });
            await RunAsync(Audio.RefreshSourcesAsync);
        }
        finally
        {
            _refreshing = false;
        }
    }

    /// <summary>Führt eine Aktion aus und zeigt erwartbare Fehler an, statt abzustürzen.</summary>
    public async Task RunAsync(Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        try
        {
            await action();
        }
        catch (Exception ex) when (Errors.IsExpected(ex))
        {
            _log.Write($"Fehler: {ex.GetType().Name}: {ex.Message}");
            Settings.AddLog(ex.Message);
            Report(Errors.Describe(ex), true);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _poll.Stop();
        _live.Stop();
        _daily.Stop();
        Update.Dispose();
        _devices.Dispose();
        Audio.Dispose();
        await Bridge.DisposeAsync();
    }

    private void Report(string message, bool isError)
    {
        Message = message;
        MessageSeverity = isError ? InfoBarSeverity.Warning : InfoBarSeverity.Informational;
        HasMessage = true;
    }

    private void Dispatch(Action action)
    {
        if (_dispatcher.HasThreadAccess)
        {
            action();
        }
        else
        {
            _dispatcher.TryEnqueue(() => action());
        }
    }
}
