using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SonosWindowsBridge.App.Services;
using SonosWindowsBridge.App.ViewModels;

namespace SonosWindowsBridge.App.Views;

public sealed partial class MainPage : UserControl
{
    public MainPage(ShellViewModel shell)
    {
        Shell = shell;
        InitializeComponent();
        TitleText.Text = Loc.Get("App_Title");
        Navigation.SelectedItem = RoomsItem;
        Loaded += OnLoaded;
        shell.Settings.OnboardingRequested += () => _ = ShowOnboardingAsync();
        shell.Update.NotesRequested += () => _ = ShowNotesAsync();
    }

    private bool _dialogOpen;

    public ShellViewModel Shell { get; }

    /// <summary>Ziehbereich für die eigene Titelleiste.</summary>
    public UIElement TitleBarElement => TitleBar;

    public static Visibility HasText(string text) =>
        string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        Loaded -= OnLoaded;
        if (!Shell.Settings.FirstRunCompleted)
        {
            _ = ShowOnboardingAsync();
        }
    }

    private Task ShowOnboardingAsync() => ShowSingleDialogAsync(async () =>
    {
        await new OnboardingDialog(Shell) { XamlRoot = XamlRoot, RequestedTheme = ActualTheme }.ShowAsync();
        Shell.Settings.FirstRunCompleted = true;
    });

    private Task ShowNotesAsync() => ShowSingleDialogAsync(async () =>
    {
        var dialog = new ReleaseNotesDialog(Shell.Update) { XamlRoot = XamlRoot, RequestedTheme = ActualTheme };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            Shell.Update.InstallCommand.Execute(null);
        }
    });

    /// <summary>Je Fenster ist nur ein Dialog erlaubt.</summary>
    private Task ShowSingleDialogAsync(Func<Task> show) => Shell.RunAsync(async () =>
    {
        if (_dialogOpen)
        {
            return;
        }

        _dialogOpen = true;
        try
        {
            await show();
        }
        finally
        {
            _dialogOpen = false;
        }
    });

    private void OnSectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        RoomsSection.Visibility = Show(RoomsItem);
        AudioSection.Visibility = Show(AudioItem);
        SettingsSection.Visibility = Show(SettingsItem);

        Visibility Show(SelectorBarItem item) =>
            sender.SelectedItem == item ? Visibility.Visible : Visibility.Collapsed;
    }
}
