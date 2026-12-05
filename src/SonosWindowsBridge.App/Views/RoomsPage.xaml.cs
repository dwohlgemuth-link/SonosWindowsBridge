using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SonosWindowsBridge.App.ViewModels;

namespace SonosWindowsBridge.App.Views;

public sealed partial class RoomsPage : UserControl
{
    public static readonly DependencyProperty ShellProperty = DependencyProperty.Register(
        nameof(Shell), typeof(ShellViewModel), typeof(RoomsPage), new PropertyMetadata(null, OnShellChanged));

    public RoomsPage() => InitializeComponent();

    public ShellViewModel Shell
    {
        get => (ShellViewModel)GetValue(ShellProperty);
        set => SetValue(ShellProperty, value);
    }

    private static void OnShellChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((RoomsPage)sender).Bindings.Update();

    private void OnJoinClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: RoomCardViewModel card } button)
        {
            return;
        }

        var menu = new MenuFlyout();
        foreach (var (key, name) in Shell.Rooms.JoinTargets(card))
        {
            var item = new MenuFlyoutItem { Text = name };
            item.Click += (_, _) => _ = Shell.Rooms.JoinAsync(card, key);
            menu.Items.Add(item);
        }

        menu.ShowAt(button);
    }

    private void OnLeaveClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: RoomCardViewModel card })
        {
            _ = Shell.Rooms.LeaveAsync(card);
        }
    }
}
