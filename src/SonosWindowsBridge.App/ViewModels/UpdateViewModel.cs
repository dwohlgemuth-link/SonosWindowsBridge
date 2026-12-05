using System.Diagnostics;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SonosWindowsBridge.App.Services;

namespace SonosWindowsBridge.App.ViewModels;

/// <summary>Update-Prüfung, Hinweisbanner, Release-Notes und Installation.</summary>
public sealed partial class UpdateViewModel : ObservableObject, IDisposable
{
    private readonly SettingsStore _store;
    private readonly SessionLog _log;
    private readonly UpdateService _service = new();
    private ReleaseInfo? _release;
    private bool _rebuilt;

    public UpdateViewModel(SettingsStore store, SessionLog log)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _log = log;
        AutoCheck = store.Current.CheckForUpdates;
        StatusText = BannerText = Title = string.Empty;
        IsIdle = true;
        HasSkipped = store.Current.SkippedUpdateVersion is not null;
    }

    [ObservableProperty]
    public partial bool HasSkipped { get; set; }

    [ObservableProperty]
    public partial bool AutoCheck { get; set; }

    [ObservableProperty]
    public partial bool IsAvailable { get; set; }

    [ObservableProperty]
    public partial bool IsIdle { get; set; }

    [ObservableProperty]
    public partial bool IsDownloading { get; set; }

    [ObservableProperty]
    public partial double Progress { get; set; }

    [ObservableProperty]
    public partial string Title { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; }

    /// <summary>Fortschritt und Fehler der Installation im Banner.</summary>
    [ObservableProperty]
    public partial string BannerText { get; set; }

    /// <summary>Die Oberfläche soll die Release-Notes zeigen.</summary>
    public event Action? NotesRequested;

    /// <summary>Hintergrundprüfung beim Start und einmal täglich.</summary>
    public Task CheckAutomaticallyAsync() => AutoCheck ? CheckAsync() : Task.CompletedTask;

    public void Dispose() => _service.Dispose();

    /// <summary>
    /// Vollständige Release-Notes, frisch von GitHub. Ist GitHub nicht erreichbar, gilt der Stand der letzten
    /// Prüfung; ohne beides steht dort eine Fehlermeldung.
    /// </summary>
    public async Task<string> LoadNotesAsync()
    {
        try
        {
            var release = await _service.GetReleaseAsync(_release?.Tag);
            return release?.Notes is { Length: > 0 } notes ? notes : Loc.Get("Notes_Empty");
        }
        catch (Exception ex) when (ex is JsonException || Errors.IsExpected(ex))
        {
            _log.Write($"Release-Notes: {ex.Message}");
            return _release?.Notes is { Length: > 0 } cached ? cached : Loc.Get("Notes_Failed");
        }
    }

    [RelayCommand]
    private void ShowNotes() => NotesRequested?.Invoke();

    [RelayCommand]
    private async Task CheckAsync()
    {
        if (!IsIdle)
        {
            return;
        }

        IsIdle = false;
        StatusText = Loc.Get("Update_Checking");
        try
        {
            var release = await _service.GetReleaseAsync();
            _rebuilt = release is not null && await _service.IsRebuiltAsync(release);
            _release = release;
            Present();
        }
        catch (Exception ex) when (ex is JsonException || Errors.IsExpected(ex))
        {
            _log.Write($"Update-Prüfung: {ex.Message}");
            StatusText = Loc.Format("Update_StatusFailed", UpdateService.CurrentVersion);
        }
        finally
        {
            IsIdle = true;
        }
    }

    /// <summary>Status und Banner zum zuletzt abgefragten Release.</summary>
    private void Present()
    {
        var current = UpdateService.CurrentVersion;
        IsAvailable = false;
        if (_release is not { } release)
        {
            StatusText = Loc.Format("Update_StatusNone", current);
            return;
        }

        var newer = release.Version > current;
        if (!newer && !_rebuilt)
        {
            StatusText = Loc.Format("Update_StatusCurrent", current, release.Version);
            return;
        }

        if (_store.Current.SkippedUpdateVersion == release.Version.ToString()
            && _store.Current.SkippedUpdateBuild == release.Build)
        {
            StatusText = Loc.Format("Update_StatusSkipped", current, release.Version);
            return;
        }

        Title = Loc.Format(newer ? "Update_Available" : "Update_Rebuilt", release.Version);
        StatusText = Loc.Format(newer ? "Update_StatusAvailable" : "Update_StatusRebuilt", current, release.Version);
        BannerText = string.Empty;
        IsAvailable = true;
    }

    /// <summary>Dieses Release nicht mehr anbieten; neu hochgeladene Dateien gelten wieder als Update.</summary>
    [RelayCommand]
    private void Skip()
    {
        if (_release is not { } release || !IsIdle)
        {
            return;
        }

        _store.Update(s =>
        {
            s.SkippedUpdateVersion = release.Version.ToString();
            s.SkippedUpdateBuild = release.Build;
        });
        HasSkipped = true;
        Present();
    }

    [RelayCommand]
    private void ResetSkipped()
    {
        _store.Update(s =>
        {
            s.SkippedUpdateVersion = null;
            s.SkippedUpdateBuild = null;
        });
        HasSkipped = false;
        if (_release is not null && IsIdle)
        {
            Present();
        }
    }

    [RelayCommand]
    private async Task InstallAsync()
    {
        if (_release is not { } release || !IsIdle)
        {
            return;
        }

        // Portabel (oder Release ohne Installer): das Herunterladen übernimmt der Browser.
        if (!UpdateService.IsInstalled || release.Setup is not { } setup)
        {
            View();
            return;
        }

        IsIdle = false;
        IsDownloading = true;
        Progress = 0;
        BannerText = Loc.Get("Update_Downloading");
        try
        {
            await _service.InstallAsync(setup, new Progress<double>(p => Progress = p));
            BannerText = Loc.Get("Update_Installing");
        }
        catch (Exception ex) when (Errors.IsExpected(ex))
        {
            // Auch eine abgelehnte Rückfrage von Windows landet hier; die App läuft weiter.
            _log.Write($"Update-Installation: {ex.Message}");
            BannerText = Loc.Format("Update_InstallFailed", ex.Message);
        }
        finally
        {
            IsDownloading = false;
            IsIdle = true;
        }
    }

    [RelayCommand]
    private void View()
    {
        if (_release is not { } release)
        {
            return;
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo(release.Page.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex) when (Errors.IsExpected(ex))
        {
            BannerText = ex.Message;
        }
    }

    /// <summary>Banner schließen; die nächste Prüfung zeigt es wieder.</summary>
    [RelayCommand]
    private void Later() => IsAvailable = false;

    partial void OnAutoCheckChanged(bool value)
    {
        if (_store.Current.CheckForUpdates != value)
        {
            _store.Update(s => s.CheckForUpdates = value);
        }
    }
}
