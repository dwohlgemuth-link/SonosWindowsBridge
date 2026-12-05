using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SonosWindowsBridge.App.ViewModels;

namespace SonosWindowsBridge.App.Views;

public sealed partial class TransportPanel : UserControl
{
    private const double OneRowWidth = 560;
    private const double ButtonWidth = 232;

    public static readonly DependencyProperty ShellProperty = DependencyProperty.Register(
        nameof(Shell), typeof(ShellViewModel), typeof(TransportPanel), new PropertyMetadata(null, OnShellChanged));

    public TransportPanel() => InitializeComponent();

    public ShellViewModel Shell
    {
        get => (ShellViewModel)GetValue(ShellProperty);
        set => SetValue(ShellProperty, value);
    }

    private static void OnShellChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((TransportPanel)sender).Bindings.Update();

    // Nach der eigenen Breite: ein Fensterbreiten-Trigger träfe auch das schmale Flyout.
    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var oneRow = e.NewSize.Width >= OneRowWidth;
        ButtonColumn.Width = new GridLength(oneRow ? ButtonWidth : 0);
        Grid.SetRow(StartButton, oneRow ? 0 : 1);
        Grid.SetColumn(StartButton, oneRow ? 1 : 0);
        StartButton.Margin = new Thickness(oneRow ? 8 : 0, 0, 0, 0);
    }
}
