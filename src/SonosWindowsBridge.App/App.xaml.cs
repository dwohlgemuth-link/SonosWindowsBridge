using CommunityToolkit.Mvvm.Input;
using H.NotifyIcon;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using SonosWindowsBridge.App.Interop;
using SonosWindowsBridge.App.Services;
using SonosWindowsBridge.App.ViewModels;
using SonosWindowsBridge.App.Views;
using SonosWindowsBridge.Audio.Routing;
using SonosWindowsBridge.Core.Control;
using SonosWindowsBridge.Core.Discovery;
using SonosWindowsBridge.Core.Topology;
using SonosWindowsBridge.Core.Upnp;
using SonosWindowsBridge.Streaming;

namespace SonosWindowsBridge.App;

public sealed partial class App : Application, IDisposable
{
    private const string InstanceName = @"Local\SonosWindowsBridge.Show";
    private const string TrayArgument = "--tray";
    private const string QuitName = @"Local\SonosWindowsBridge.Quit";
    private const string QuitArgument = "--quit";
    private static readonly TimeSpan QuitTimeout = TimeSpan.FromSeconds(15);

    private EventWaitHandle? _quit;
    private RegisteredWaitHandle? _quitWait;

    private IHost? _host;
    private SessionLog? _log;
    private ShellViewModel? _shell;
    private MainWindow? _main;
    private FlyoutWindow? _flyout;
    private TaskbarIcon? _tray;
    private EventWaitHandle? _instance;
    private RegisteredWaitHandle? _instanceWait;
    private bool _exiting;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            _log?.Write($"Unbehandelte Ausnahme: {e.Exception}");
            AudioRouting.RestorePending();
        };
    }

    public void Dispose()
    {
        _instanceWait?.Unregister(null);
        _instance?.Dispose();
        _quitWait?.Unregister(null);
        _quit?.Dispose();
        _log?.Dispose();
        _tray?.Dispose();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Für den Deinstaller: die laufende Instanz regulär beenden lassen und darauf warten.
        if (Environment.GetCommandLineArgs().Contains(QuitArgument, StringComparer.OrdinalIgnoreCase))
        {
            QuitRunningInstance();
            Environment.Exit(0);
        }

        // Nur eine Instanz: ein zweiter Start holt das vorhandene Fenster nach vorn.
        _instance = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName, out var first);
        if (!first)
        {
            _instance.Set();
            Environment.Exit(0);
        }

        // Nach einem harten Abbruch zuerst die PC-Stummschaltung zurücksetzen.
        AudioRouting.RestorePending();
        NativeMethods.DisablePowerThrottling();

        _host = BuildHost();
        Services.Language.Apply(_host.Services.GetRequiredService<SettingsStore>().Current.Language);
        HookLog(_host.Services);
        _shell = _host.Services.GetRequiredService<ShellViewModel>();
        _main = new MainWindow(_shell);
        _shell.IsUiVisible = () => _main.AppWindow.IsVisible || _flyout?.AppWindow.IsVisible == true;

        var dispatcher = DispatcherQueue.GetForCurrentThread();
        _instanceWait = ThreadPool.RegisterWaitForSingleObject(
            _instance,
            (_, _) => dispatcher.TryEnqueue(() => _main.ShowAndActivate()),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);

        _quit = new EventWaitHandle(false, EventResetMode.AutoReset, QuitName);
        _quitWait = ThreadPool.RegisterWaitForSingleObject(
            _quit,
            (_, _) => dispatcher.TryEnqueue(() => _ = ExitAsync()),
            null,
            Timeout.Infinite,
            executeOnlyOnce: true);

        CreateTray();

        var toTray = _host.Services.GetRequiredService<SettingsStore>().Current.StartInTray
            || Environment.GetCommandLineArgs().Contains(TrayArgument, StringComparer.OrdinalIgnoreCase);
        if (!toTray)
        {
            _main.ShowAndActivate();
        }

        await _shell.StartAsync();
    }

    private static void QuitRunningInstance()
    {
        if (!EventWaitHandle.TryOpenExisting(QuitName, out var quit))
        {
            return;
        }

        using (quit)
        {
            quit.Set();
        }

        using var current = System.Diagnostics.Process.GetCurrentProcess();
        foreach (var other in System.Diagnostics.Process.GetProcessesByName(current.ProcessName))
        {
            using (other)
            {
                if (other.Id != current.Id)
                {
                    other.WaitForExit(QuitTimeout);
                }
            }
        }
    }

    /// <summary>Direkt an den Quellen mitschreiben, damit auch die letzten Meldungen beim Beenden ankommen.</summary>
    private void HookLog(IServiceProvider services)
    {
        var log = _log = services.GetRequiredService<SessionLog>();
        var session = services.GetRequiredService<SonosBridgeSession>();
        session.Notice += notice => log.Write($"{notice.Kind}: {notice.Detail}");
        session.StateChanged += state => log.Write(
            $"Zustand: {state}{(session.Format is { } f ? $" ({f.ContentType}, {f.SampleRate} Hz, {f.BitsPerSample} Bit)" : "")}");
        services.GetRequiredService<UpnpSoapClient>().Completed += log.Write;
    }

    private static IHost BuildHost()
    {
        var builder = Host.CreateEmptyApplicationBuilder(null);
        builder.Services
            .AddSingleton<SettingsStore>()
            .AddSingleton<SessionLog>()
            .AddSingleton<UpnpSoapClient>()
            .AddSingleton<SonosTopologyClient>()
            .AddSingleton<SonosDiscoveryService>()
            .AddSingleton<AvTransportClient>()
            .AddSingleton<GroupRenderingControlClient>()
            .AddSingleton<RenderingControlClient>()
            .AddSingleton<SonosGroupingService>()
            .AddSingleton<SonosController>()
            .AddSingleton<SonosBridgeSession>()
            .AddSingleton<ShellViewModel>();
        return builder.Build();
    }

    private void CreateTray()
    {
        var menu = new MenuFlyout();
        menu.Items.Add(new MenuFlyoutItem
        {
            Text = Loc.Get("Tray_Open"),
            Command = new RelayCommand(() => _main!.ShowAndActivate())
        });
        menu.Items.Add(new MenuFlyoutItem
        {
            Text = Loc.Get("Tray_Exit"),
            Command = new AsyncRelayCommand(ExitAsync)
        });

        _tray = new TaskbarIcon
        {
            ToolTipText = Loc.Get("App_Title"),
            IconSource = new BitmapImage(new Uri("ms-appx:///Assets/app.ico")),
            ContextFlyout = menu,
            NoLeftClickDelay = true,
            LeftClickCommand = new RelayCommand(ToggleFlyout)
        };

        // Kein Effizienzmodus: er würde die Audioverarbeitung ausbremsen.
        _tray.ForceCreate(enablesEfficiencyMode: false);
    }

    private void ToggleFlyout()
    {
        _flyout ??= new FlyoutWindow(_shell!);
        _flyout.Toggle();
    }

    /// <summary>Stoppt den Stream, stellt den PC-Ton wieder her und beendet die App.</summary>
    private async Task ExitAsync()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        try
        {
            _flyout?.AppWindow.Hide();
            _main?.AppWindow.Hide();
            await _shell!.RunAsync(() => _shell.DisposeAsync().AsTask());
        }
        finally
        {
            AudioRouting.RestorePending();
            _host!.Services.GetRequiredService<SettingsStore>().Flush();
            _log?.Write("Beendet.");
            _log?.Dispose();
            Dispose();
            _flyout?.ForceClose();
            _main?.ForceClose();
            Exit();
        }
    }
}
