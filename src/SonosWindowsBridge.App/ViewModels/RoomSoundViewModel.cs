using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SonosWindowsBridge.App.ViewModels;

/// <summary>Sonos-Klangschalter eines Raums; Nachtmodus und Sprachverbesserung nur bei Soundbars.</summary>
public sealed partial class RoomSoundViewModel : ObservableObject
{
    private static readonly TimeSpan UserGrace = TimeSpan.FromSeconds(2);

    private readonly Func<bool, Task> _setLoudness;
    private readonly Func<bool, Task> _setNightMode;
    private readonly Func<bool, Task> _setDialog;
    private readonly Func<Func<Task>, Task> _run;
    private long _touched;
    private bool _applying;

    public RoomSoundViewModel(
        string key,
        Func<bool, Task> setLoudness,
        Func<bool, Task> setNightMode,
        Func<bool, Task> setDialog,
        Func<Func<Task>, Task> run)
    {
        Key = key;
        _setLoudness = setLoudness;
        _setNightMode = setNightMode;
        _setDialog = setDialog;
        _run = run;
        Name = string.Empty;
    }

    public string Key { get; }

    [ObservableProperty]
    public partial string Name { get; set; }

    [ObservableProperty]
    public partial bool Loudness { get; set; }

    [ObservableProperty]
    public partial bool NightMode { get; set; }

    [ObservableProperty]
    public partial bool Dialog { get; set; }

    [ObservableProperty]
    public partial bool IsHomeTheater { get; set; }

    /// <summary>Stand vom Lautsprecher übernehmen; <paramref name="homeTheater"/> ist <c>null</c> ohne Soundbar.</summary>
    public void Apply(bool loudness, (bool NightMode, bool Dialog)? homeTheater)
    {
        if (_touched != 0 && Stopwatch.GetElapsedTime(_touched) < UserGrace)
        {
            return;
        }

        _applying = true;
        Loudness = loudness;
        IsHomeTheater = homeTheater is not null;
        NightMode = homeTheater?.NightMode ?? false;
        Dialog = homeTheater?.Dialog ?? false;
        _applying = false;
    }

    partial void OnLoudnessChanged(bool value) => Send(_setLoudness, value);

    partial void OnNightModeChanged(bool value) => Send(_setNightMode, value);

    partial void OnDialogChanged(bool value) => Send(_setDialog, value);

    private void Send(Func<bool, Task> set, bool value)
    {
        if (!_applying)
        {
            _touched = Stopwatch.GetTimestamp();
            _ = _run(() => set(value));
        }
    }
}
