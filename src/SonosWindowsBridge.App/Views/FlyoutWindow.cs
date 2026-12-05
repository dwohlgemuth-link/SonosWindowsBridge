using System.Diagnostics;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using SonosWindowsBridge.App.Interop;
using SonosWindowsBridge.App.Services;
using SonosWindowsBridge.App.ViewModels;
using Windows.Graphics;
using WinRT.Interop;

namespace SonosWindowsBridge.App.Views;

/// <summary>Kompaktes Flyout über dem Infobereich; verschwindet beim Fokusverlust.</summary>
public sealed partial class FlyoutWindow : Window
{
    private const int WidthDip = 380;
    private const int HeightDip = 620;
    private const int MarginDip = 12;

    // Der Klick aufs Tray-Icon nimmt zuerst den Fokus weg; ohne Sperre ginge das Flyout sofort wieder auf.
    private static readonly TimeSpan ReopenGuard = TimeSpan.FromMilliseconds(300);

    private long _hiddenAt;
    private bool _closing;

    public FlyoutWindow(ShellViewModel shell)
    {
        Title = Loc.Get("App_Title");
        Content = new FlyoutPage(shell);

        var presenter = OverlappedPresenter.Create();
        presenter.SetBorderAndTitleBar(hasBorder: true, hasTitleBar: false);
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;
        AppWindow.Closing += OnClosing;
        Activated += OnActivated;
    }

    public void Toggle()
    {
        if (AppWindow.IsVisible)
        {
            Hide();
            return;
        }

        if (_hiddenAt != 0 && Stopwatch.GetElapsedTime(_hiddenAt) < ReopenGuard)
        {
            return;
        }

        var handle = WindowNative.GetWindowHandle(this);
        var (x, y) = NativeMethods.CursorPosition();
        var area = DisplayArea.GetFromPoint(new PointInt32(x, y), DisplayAreaFallback.Nearest).WorkArea;

        // Erst auf den Zielmonitor schieben, damit dessen Skalierung gilt.
        AppWindow.Move(new PointInt32(area.X, area.Y));
        var scale = NativeMethods.Scale(handle);
        var margin = (int)(MarginDip * scale);
        var width = (int)(WidthDip * scale);
        var height = Math.Min((int)(HeightDip * scale), area.Height - (2 * margin));

        AppWindow.MoveAndResize(new RectInt32(
            area.X + area.Width - width - margin,
            area.Y + area.Height - height - margin,
            width,
            height));
        AppWindow.Show();
        Activate();
        NativeMethods.BringToFront(handle);
    }

    public void ForceClose()
    {
        _closing = true;
        Close();
    }

    private void Hide()
    {
        _hiddenAt = Stopwatch.GetTimestamp();
        AppWindow.Hide();
    }

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated && !_closing && AppWindow.IsVisible)
        {
            Hide();
        }
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (!_closing)
        {
            args.Cancel = true;
            Hide();
        }
    }
}
