using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using SonosWindowsBridge.App.Interop;
using SonosWindowsBridge.App.Services;
using SonosWindowsBridge.App.ViewModels;
using Windows.Graphics;
using WinRT.Interop;

namespace SonosWindowsBridge.App.Views;

/// <summary>Hauptfenster mit eigener Titelleiste; Schließen blendet nur in den Tray aus.</summary>
public sealed partial class MainWindow : Window
{
    private const int WidthDip = 900;
    private const int HeightDip = 760;

    private bool _closing;

    public MainWindow(ShellViewModel shell)
    {
        Title = Loc.Get("App_Title");
        var page = new MainPage(shell);
        Content = page;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(page.TitleBarElement);

        var handle = WindowNative.GetWindowHandle(this);
        var scale = NativeMethods.Scale(handle);
        AppWindow.Resize(new SizeInt32((int)(WidthDip * scale), (int)(HeightDip * scale)));
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico"));
        AppWindow.TitleBar.PreferredTheme = TitleBarTheme.UseDefaultAppMode;
        AppWindow.Closing += OnClosing;
        NativeMethods.RestoreRoutingOnSessionEnd(handle);
    }

    public void ShowAndActivate()
    {
        AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
        {
            presenter.Restore();
        }

        Activate();
        NativeMethods.BringToFront(WindowNative.GetWindowHandle(this));
    }

    public void ForceClose()
    {
        _closing = true;
        Close();
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (!_closing)
        {
            args.Cancel = true;
            sender.Hide();
        }
    }
}
