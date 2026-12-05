using Microsoft.UI.Xaml.Controls;
using SonosWindowsBridge.App.ViewModels;

namespace SonosWindowsBridge.App.Views;

public sealed partial class FlyoutPage : UserControl
{
    public FlyoutPage(ShellViewModel shell)
    {
        Shell = shell;
        InitializeComponent();
    }

    public ShellViewModel Shell { get; }
}
