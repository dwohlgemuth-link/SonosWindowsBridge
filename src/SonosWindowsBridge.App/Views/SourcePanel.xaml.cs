using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SonosWindowsBridge.App.ViewModels;

namespace SonosWindowsBridge.App.Views;

public sealed partial class SourcePanel : UserControl
{
    public static readonly DependencyProperty ShellProperty = DependencyProperty.Register(
        nameof(Shell), typeof(ShellViewModel), typeof(SourcePanel), new PropertyMetadata(null, OnShellChanged));

    public SourcePanel() => InitializeComponent();

    public ShellViewModel Shell
    {
        get => (ShellViewModel)GetValue(ShellProperty);
        set => SetValue(ShellProperty, value);
    }

    private static void OnShellChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((SourcePanel)sender).Bindings.Update();
}
