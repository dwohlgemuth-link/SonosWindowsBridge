using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SonosWindowsBridge.App.ViewModels;

/// <summary>Lautstärke und Stummschaltung einer Gruppe oder eines Raums.</summary>
public sealed partial class VolumeViewModel : ObservableObject
{
    private static readonly TimeSpan UserGrace = TimeSpan.FromSeconds(2);

    private readonly Func<int, Task> _setVolume;
    private readonly Func<bool, Task> _setMute;
    private readonly Func<Func<Task>, Task> _run;
    private long _touched;
    private int? _pending;
    private bool _sending;
    private bool _applying;

    public VolumeViewModel(
        string key,
        Func<int, Task> setVolume,
        Func<bool, Task> setMute,
        Func<Func<Task>, Task> run)
    {
        Key = key;
        _setVolume = setVolume;
        _setMute = setMute;
        _run = run;
        Name = string.Empty;
    }

    public string Key { get; }

    [ObservableProperty]
    public partial string Name { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PercentText))]
    public partial double Volume { get; set; }

    public string PercentText => string.Create(CultureInfo.CurrentCulture, $"{Volume:0} %");

    [ObservableProperty]
    public partial bool Muted { get; set; }

    /// <summary>Stand vom Lautsprecher übernehmen, ohne eine laufende Bedienung zu überschreiben.</summary>
    public void Apply(int volume, bool muted)
    {
        if (_sending || (_touched != 0 && Stopwatch.GetElapsedTime(_touched) < UserGrace))
        {
            return;
        }

        _applying = true;
        Volume = volume;
        Muted = muted;
        _applying = false;
    }

    partial void OnVolumeChanged(double value)
    {
        if (_applying)
        {
            return;
        }

        _touched = Stopwatch.GetTimestamp();
        _pending = (int)Math.Round(value);
        if (!_sending)
        {
            _ = SendAsync();
        }
    }

    partial void OnMutedChanged(bool value)
    {
        if (!_applying)
        {
            _touched = Stopwatch.GetTimestamp();
            _ = _run(() => _setMute(value));
        }
    }

    /// <summary>Immer nur ein Aufruf unterwegs; beim Ziehen zählt der neueste Wert.</summary>
    private async Task SendAsync()
    {
        _sending = true;
        try
        {
            while (_pending is { } volume)
            {
                _pending = null;
                await _run(() => _setVolume(volume));
            }
        }
        finally
        {
            _sending = false;
        }
    }
}
