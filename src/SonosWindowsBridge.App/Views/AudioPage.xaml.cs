using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SonosWindowsBridge.App.ViewModels;

namespace SonosWindowsBridge.App.Views;

public sealed partial class AudioPage : UserControl
{
    public static readonly DependencyProperty ShellProperty = DependencyProperty.Register(
        nameof(Shell), typeof(ShellViewModel), typeof(AudioPage), new PropertyMetadata(null, OnShellChanged));

    public AudioPage() => InitializeComponent();

    public ShellViewModel Shell
    {
        get => (ShellViewModel)GetValue(ShellProperty);
        set => SetValue(ShellProperty, value);
    }

    private static void OnShellChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((AudioPage)sender).Bindings.Update();
}
