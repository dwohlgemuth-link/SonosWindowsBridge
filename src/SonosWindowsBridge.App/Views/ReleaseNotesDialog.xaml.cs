using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SonosWindowsBridge.App.Services;
using SonosWindowsBridge.App.ViewModels;

namespace SonosWindowsBridge.App.Views;

/// <summary>Die vollständigen Release-Notes, beim Öffnen frisch von GitHub geladen.</summary>
public sealed partial class ReleaseNotesDialog : ContentDialog
{
    private const double MaxBodyWidth = 780;
    private const double MaxBodyHeight = 560;

    private readonly UpdateViewModel _update;

    public ReleaseNotesDialog(UpdateViewModel update)
    {
        ArgumentNullException.ThrowIfNull(update);
        _update = update;
        InitializeComponent();
        Title = Loc.Get("Notes_Title");
        CloseButtonText = Loc.Get("Notes_Close");
        if (update.IsAvailable && update.IsIdle)
        {
            PrimaryButtonText = Loc.Get("InstallUpdateButton/Content");
            DefaultButton = ContentDialogButton.Primary;
        }
        else
        {
            DefaultButton = ContentDialogButton.Close;
        }

        Opened += OnOpened;
    }

    private async void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        // Feste Größe passend zum Fenster, damit der Dialog beim Laden nicht springt.
        var window = XamlRoot.Size;
        Body.Width = Math.Clamp(window.Width - 96, 280, MaxBodyWidth);
        Body.Height = Math.Clamp(window.Height - 240, 160, MaxBodyHeight);

        Busy.IsActive = true;
        var notes = await _update.LoadNotesAsync();
        Busy.IsActive = false;
        NotesFormatter.SetMarkdown(NotesText, notes);
    }
}
