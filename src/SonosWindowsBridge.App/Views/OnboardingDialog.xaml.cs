using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SonosWindowsBridge.App.Services;
using SonosWindowsBridge.App.ViewModels;

namespace SonosWindowsBridge.App.Views;

/// <summary>Einführung in drei Schritten: Firewall, Quellen, Infobereich.</summary>
public sealed partial class OnboardingDialog : ContentDialog
{
    private readonly StackPanel[] _steps;
    private int _step;

    public OnboardingDialog(ShellViewModel shell)
    {
        Shell = shell;
        InitializeComponent();
        _steps = [NetworkStep, SourceStep, TrayStep];
        CloseButtonText = Loc.Get("Onboard_Skip");
        Show(0);
    }

    public ShellViewModel Shell { get; }

    private void Show(int step)
    {
        _step = step;
        for (var i = 0; i < _steps.Length; i++)
        {
            _steps[i].Visibility = i == step ? Visibility.Visible : Visibility.Collapsed;
        }

        Counter.Text = Loc.Format("Onboard_Step", step + 1, _steps.Length);
        PrimaryButtonText = Loc.Get(step == _steps.Length - 1 ? "Onboard_Done" : "Onboard_Next");
        SecondaryButtonText = step == 0 ? string.Empty : Loc.Get("Onboard_Back");
    }

    private void OnNext(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (_step < _steps.Length - 1)
        {
            args.Cancel = true;
            Show(_step + 1);
        }
    }

    private void OnBack(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        Show(Math.Max(0, _step - 1));
    }
}
