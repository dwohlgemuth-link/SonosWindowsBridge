using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SonosWindowsBridge.App.ViewModels;

namespace SonosWindowsBridge.App.Views;

/// <summary>Welcher PC überträgt welche Quelle in welchem Format.</summary>
public sealed partial class StreamInfoPanel : UserControl
{
    public static readonly DependencyProperty ShellProperty = DependencyProperty.Register(
        nameof(Shell), typeof(ShellViewModel), typeof(StreamInfoPanel), new PropertyMetadata(null, OnShellChanged));

    public StreamInfoPanel() => InitializeComponent();

    public ShellViewModel Shell
    {
        get => (ShellViewModel)GetValue(ShellProperty);
        set => SetValue(ShellProperty, value);
    }

    private static void OnShellChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((StreamInfoPanel)sender).Bindings.Update();
}
