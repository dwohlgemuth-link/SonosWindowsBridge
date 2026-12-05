using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SonosWindowsBridge.App.Services;
using SonosWindowsBridge.Audio;
using SonosWindowsBridge.Audio.Capture;
using SonosWindowsBridge.Audio.Devices;
using SonosWindowsBridge.Audio.Dsp;
using SonosWindowsBridge.Audio.Encoders;
using SonosWindowsBridge.Audio.Routing;
using Windows.Storage;
using Windows.Storage.FileProperties;

namespace SonosWindowsBridge.App.ViewModels;

public enum AudioChange
{
    Capture,
    Dsp,
    Output,
    Routing,
    Buffer
}

public sealed class DeviceItem(string id, string name)
{
    public string Id { get; } = id;

    public string Name { get; } = name;
}

public sealed partial class AppItem(string processName) : ObservableObject
{
    public string ProcessName { get; } = processName;

    [ObservableProperty]
    public partial ImageSource? Icon { get; set; }
}

/// <summary>Quelle, Format, Puffer, Klangregelung und Pegelanzeige.</summary>
public sealed partial class AudioViewModel : ObservableObject, IDisposable
{
    private const int StreamRate = 48000;
    private const double MeterFloorDb = -60;
    private const double FallPerTick = 4;
    private static readonly TimeSpan PeakHold = TimeSpan.FromSeconds(1.5);

    private readonly SettingsStore _store;
    private readonly TelemetrySnapshot _levels = new();
    private bool _loading = true;
    private AudioEngine? _preview;
    private CaptureSettings? _previewCapture;
    private long _heldLeftSince;
    private long _heldRightSince;

    public AudioViewModel(SettingsStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        var settings = store.Current;

        foreach (var rate in SupportedBitrates())
        {
            Bitrates.Add(rate);
        }

        SourceIndex = (int)settings.Source;
        MutePc = settings.MutePc;
        CodecIndex = (int)settings.Codec;
        var stored = Bitrates.IndexOf(settings.AacBitrateKbps);
        BitrateIndex = stored >= 0 ? stored : Bitrates.Count - 1;
        Use24Bit = settings.Wav24Bit;
        BufferMs = settings.BufferMs;
        EqEnabled = settings.EqEnabled;
        BassDb = settings.BassDb;
        MidDb = settings.MidDb;
        TrebleDb = settings.TrebleDb;
        Balance = settings.Balance;
        PreampDb = settings.PreampDb;
        OutputGainDb = settings.GainFor(settings.Source);
        VolumeBoost = settings.VolumeBoost;
        CenterDb = settings.CenterDb;
        SurroundDb = settings.SurroundDb;
        DbLeft = DbRight = FormatDb(0);
        BufferFillText = Loc.Get("Buffer_Idle");
        _loading = false;
    }

    public event Action<AudioChange>? Changed;

    public ObservableCollection<DeviceItem> Devices { get; } = [];

    public ObservableCollection<AppItem> Apps { get; } = [];

    public ObservableCollection<int> Bitrates { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDeviceSource), nameof(IsAppSource), nameof(SourceSummary))]
    public partial int SourceIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SourceSummary))]
    public partial DeviceItem? SelectedDevice { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SourceSummary))]
    public partial AppItem? SelectedApp { get; set; }

    [ObservableProperty]
    public partial bool MutePc { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWav), nameof(IsAac), nameof(SourceSummary))]
    public partial int CodecIndex { get; set; }

    [ObservableProperty]
    public partial int BitrateIndex { get; set; }

    [ObservableProperty]
    public partial bool Use24Bit { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BufferText))]
    public partial double BufferMs { get; set; }

    [ObservableProperty]
    public partial double BufferFill { get; set; }

    [ObservableProperty]
    public partial string BufferFillText { get; set; }

    [ObservableProperty]
    public partial bool EqEnabled { get; set; }

    [ObservableProperty]
    public partial double BassDb { get; set; }

    [ObservableProperty]
    public partial double MidDb { get; set; }

    [ObservableProperty]
    public partial double TrebleDb { get; set; }

    [ObservableProperty]
    public partial double Balance { get; set; }

    [ObservableProperty]
    public partial double PreampDb { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OutputGainText))]
    public partial double OutputGainDb { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VolumeBoostText))]
    public partial double VolumeBoost { get; set; }

    [ObservableProperty]
    public partial double CenterDb { get; set; }

    [ObservableProperty]
    public partial double SurroundDb { get; set; }

    [ObservableProperty]
    public partial double MeterLeft { get; set; }

    [ObservableProperty]
    public partial double MeterRight { get; set; }

    [ObservableProperty]
    public partial double PeakLeft { get; set; }

    [ObservableProperty]
    public partial double PeakRight { get; set; }

    [ObservableProperty]
    public partial string DbLeft { get; set; }

    [ObservableProperty]
    public partial string DbRight { get; set; }

    public string OutputGainText => string.Create(CultureInfo.CurrentCulture, $"+{OutputGainDb:0.0} dB");

    public string VolumeBoostText => string.Create(CultureInfo.CurrentCulture, $"+{VolumeBoost:0}");

    private int Bitrate => BitrateIndex >= 0 && BitrateIndex < Bitrates.Count ? Bitrates[BitrateIndex] : 320;

    public bool IsDeviceSource => SourceIndex == (int)SourceKind.Device;

    public bool IsAppSource => SourceIndex == (int)SourceKind.Application;

    public bool IsWav => CodecIndex == (int)AudioCodec.Wav;

    public bool IsAac => CodecIndex == (int)AudioCodec.Aac;

    public string BufferText => Loc.Format("Unit_Milliseconds", (int)BufferMs);

    public string StationName { get; } = Environment.MachineName;

    /// <summary>Die gewählte Quelle in Worten.</summary>
    public string SourceLabel => (SourceKind)SourceIndex switch
    {
        SourceKind.Device => Loc.Format("Info_Device", SelectedDevice?.Name ?? "–"),
        SourceKind.Application => Loc.Format("Info_App", SelectedApp?.ProcessName ?? "–"),
        _ => Loc.Get("Info_SystemSound")
    };

    public string SourceSummary => $"{SourceLabel} · {(IsAac ? "AAC" : "WAV")}";

    public (RoutingMode Mode, string? DeviceId) Routing => MutePc
        ? (RoutingMode.MuteOutput, IsDeviceSource ? SelectedDevice?.Id : null)
        : (RoutingMode.None, null);

    /// <summary><c>null</c>, solange die Auswahl unvollständig ist.</summary>
    public CaptureSettings? BuildCapture() => (SourceKind)SourceIndex switch
    {
        // Ohne Namen schließt ExcludeApps nur den eigenen Prozessbaum aus.
        SourceKind.SystemSound => new CaptureSettings { Mode = CaptureMode.ExcludeApps },
        SourceKind.Device => SelectedDevice is { } device
            ? new CaptureSettings { Mode = CaptureMode.SpecificDevice, DeviceId = device.Id }
            : null,
        SourceKind.Application => SelectedApp is { } app
            ? new CaptureSettings { Mode = CaptureMode.IncludeApps, Apps = new[] { app.ProcessName } }
            : null,
        _ => null
    };

    public DspSettings BuildDsp() => new()
    {
        EqEnabled = EqEnabled,
        BassDb = (float)BassDb,
        MidDb = (float)MidDb,
        TrebleDb = (float)TrebleDb,
        Balance = (int)Balance,
        PreampDb = (float)PreampDb,
        OutputGainDb = (float)OutputGainDb,
        CenterDb = (float)CenterDb,
        SurroundDb = (float)SurroundDb
    };

    public OutputSettings BuildOutput() => new()
    {
        Codec = (AudioCodec)CodecIndex,
        SampleRate = OutputSampleRate.Auto,
        BitsPerSample = Use24Bit ? 24 : 16,
        AacBitrateKbps = Bitrate
    };

    /// <summary>Geräte und laufende Apps neu einlesen (nach Hot-Plug und regelmäßig).</summary>
    public async Task RefreshSourcesAsync()
    {
        var (devices, sessions) = await Task.Run(() => (
            AudioDeviceService.GetDevices()
                .Where(d => d.Flow == AudioFlow.Playback && d.State == AudioDeviceState.Active)
                .Select(d => new DeviceItem(d.Id, d.Name))
                .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList(),
            AudioDeviceService.GetSessions()
                .Where(s => s.ProcessId != Environment.ProcessId)
                .GroupBy(s => s.ProcessName, StringComparer.OrdinalIgnoreCase)
                .Select(g => (Name: g.Key, g.First().ProcessId))
                .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList()));

        var settings = _store.Current;
        var added = new List<(AppItem Item, int ProcessId)>();
        var previousDevice = SelectedDevice?.Id;

        _loading = true;
        try
        {
            CollectionSync.Apply(Devices, devices, d => d.Id + d.Name, d => d.Id + d.Name, d => d);
            SelectedDevice = Devices.FirstOrDefault(d => d.Id == (previousDevice ?? settings.SourceDeviceId))
                ?? Devices.FirstOrDefault();

            // Die gewählte App bleibt in der Liste, auch wenn sie gerade keine Audio-Session hat.
            var chosen = SelectedApp?.ProcessName ?? settings.SourceApp;
            if (chosen is not null && !sessions.Any(a => IsSame(a.Name, chosen)))
            {
                sessions.Add((chosen, 0));
            }

            CollectionSync.Apply(
                Apps,
                sessions,
                a => a.ProcessName,
                a => a.Name,
                a =>
                {
                    var item = new AppItem(a.Name);
                    added.Add((item, a.ProcessId));
                    return item;
                });
            SelectedApp ??= Apps.FirstOrDefault(a => chosen is not null && IsSame(a.ProcessName, chosen));
        }
        finally
        {
            _loading = false;
        }

        // Abgestecktes Gerät: die laufende Übertragung auf die neue Auswahl umstellen.
        if (IsDeviceSource && previousDevice is not null && SelectedDevice?.Id != previousDevice)
        {
            Changed?.Invoke(AudioChange.Capture);
        }

        foreach (var (item, processId) in added.Where(a => a.ProcessId != 0))
        {
            item.Icon = await LoadIconAsync(processId);
        }
    }

    /// <summary>Anzeigen aktualisieren.</summary>
    /// <param name="stream">Pegel der laufenden Übertragung, sonst <c>null</c>.</param>
    /// <param name="bufferFillMs">Pufferfüllung der Übertragung.</param>
    /// <param name="preview">Ohne Übertragung die gewählte Quelle zur Anzeige mithören.</param>
    public void UpdateMeters(AudioTelemetry? stream, int bufferFillMs, bool preview)
    {
        var telemetry = Preview(preview && stream is null) ?? stream;

        if (stream is null)
        {
            BufferFill = 0;
            BufferFillText = Loc.Get("Buffer_Idle");
        }
        else
        {
            BufferFill = Math.Min(bufferFillMs, SettingsStore.MaxBufferMs);
            BufferFillText = Loc.Format("Buffer_Fill", bufferFillMs);
        }

        var left = 0d;
        var right = 0d;
        if (telemetry is not null)
        {
            telemetry.Read(_levels);
            left = ToMeter(_levels.PeakLeft);
            right = ToMeter(_levels.PeakRight);
        }

        // Sofort ansteigen, weich abfallen.
        MeterLeft = Math.Max(left, MeterLeft - FallPerTick);
        MeterRight = Math.Max(right, MeterRight - FallPerTick);
        PeakLeft = HoldPeak(MeterLeft, PeakLeft, ref _heldLeftSince);
        PeakRight = HoldPeak(MeterRight, PeakRight, ref _heldRightSince);
        DbLeft = FormatDb(PeakLeft);
        DbRight = FormatDb(PeakRight);
    }

    private static double HoldPeak(double level, double peak, ref long since)
    {
        if (level >= peak)
        {
            since = Stopwatch.GetTimestamp();
            return level;
        }

        return Stopwatch.GetElapsedTime(since) < PeakHold ? peak : Math.Max(level, peak - (FallPerTick / 2));
    }

    private static string FormatDb(double meter) => meter <= 0
        ? "-∞ dB"
        : string.Create(CultureInfo.CurrentCulture, $"{(meter / 100 * -MeterFloorDb) + MeterFloorDb:0.0} dB");

    public void Dispose() => Preview(false);

    /// <summary>Startet, wechselt oder beendet das Mithören; ein Fehlstart wird erst bei neuer Auswahl wiederholt.</summary>
    private AudioTelemetry? Preview(bool wanted)
    {
        var capture = wanted ? BuildCapture() : null;
        var unchanged = capture is null
            ? _previewCapture is null
            : _previewCapture is { } last && last.Mode == capture.Mode && last.DeviceId == capture.DeviceId
              && last.Apps.SequenceEqual(capture.Apps);

        if (unchanged)
        {
            return _preview?.Telemetry;
        }

        _preview?.Dispose();
        _preview = null;
        _previewCapture = capture;

        if (capture is null)
        {
            return null;
        }

        var engine = new AudioEngine(new DiscardSink());
        try
        {
            engine.Capture = capture;
            engine.Dsp = BuildDsp(); // Der Balken zeigt, was gesendet würde.
            engine.Start();
            _preview = engine;
        }
        catch (Exception ex) when (Errors.IsExpected(ex))
        {
            engine.Dispose(); // Quelle nicht zu öffnen: Balken bleibt leer.
        }

        return _preview?.Telemetry;
    }

    [RelayCommand]
    private void ResetSound()
    {
        BassDb = MidDb = TrebleDb = Balance = PreampDb = 0;
        OutputGainDb = AppSettings.DefaultGain((SourceKind)Math.Max(0, SourceIndex));
        CenterDb = SurroundDb = -3;
    }

    /// <summary>Jede Quellenart hat ihren eigenen, festen Gain.</summary>
    partial void OnSourceIndexChanged(int value)
    {
        if (value >= 0)
        {
            OutputGainDb = _store.Current.GainFor((SourceKind)value);
        }
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPropertyChanged(e);

        if (_loading)
        {
            return;
        }

        // Wirkt erst beim nächsten Start: nur speichern.
        if (e.PropertyName == nameof(VolumeBoost))
        {
            Save();
            return;
        }

        AudioChange? change = e.PropertyName switch
        {
            nameof(SourceIndex) when SourceIndex >= 0 => AudioChange.Capture,
            nameof(SelectedDevice) when SelectedDevice is not null => AudioChange.Capture,
            nameof(SelectedApp) when SelectedApp is not null => AudioChange.Capture,
            nameof(MutePc) => AudioChange.Routing,
            nameof(CodecIndex) when CodecIndex >= 0 => AudioChange.Output,
            nameof(BitrateIndex) when BitrateIndex >= 0 => AudioChange.Output,
            nameof(Use24Bit) => AudioChange.Output,
            nameof(BufferMs) => AudioChange.Buffer,
            nameof(EqEnabled) or nameof(BassDb) or nameof(MidDb) or nameof(TrebleDb)
                or nameof(Balance) or nameof(PreampDb) or nameof(OutputGainDb)
                or nameof(CenterDb) or nameof(SurroundDb) => AudioChange.Dsp,
            _ => null
        };

        if (change is null)
        {
            return;
        }

        if (change == AudioChange.Dsp && _preview is not null)
        {
            _preview.Dsp = BuildDsp();
        }

        Save();
        Changed?.Invoke(change.Value);
    }

    private void Save() => _store.Update(s =>
    {
        s.Source = (SourceKind)Math.Max(0, SourceIndex);
        s.SourceDeviceId = SelectedDevice?.Id ?? s.SourceDeviceId;
        s.SourceApp = SelectedApp?.ProcessName ?? s.SourceApp;
        s.MutePc = MutePc;
        s.Codec = (AudioCodec)Math.Max(0, CodecIndex);
        s.AacBitrateKbps = Bitrate;
        s.Wav24Bit = Use24Bit;
        s.BufferMs = (int)BufferMs;
        s.EqEnabled = EqEnabled;
        s.BassDb = (float)BassDb;
        s.MidDb = (float)MidDb;
        s.TrebleDb = (float)TrebleDb;
        s.Balance = (int)Balance;
        s.PreampDb = (float)PreampDb;
        if (SourceIndex >= 0)
        {
            s.SetGain((SourceKind)SourceIndex, (float)OutputGainDb);
        }

        s.VolumeBoost = (int)VolumeBoost;
        s.CenterDb = (float)CenterDb;
        s.SurroundDb = (float)SurroundDb;
    });

    private sealed class DiscardSink : IAudioSink
    {
        public void OnFormat(StreamFormat format)
        {
        }

        public void OnData(ReadOnlySpan<byte> data)
        {
        }
    }

    private static IEnumerable<int> SupportedBitrates() =>
        AacEncoder.GetSupportedBitrates(StreamRate).Where(r => r is 128 or 192 or 256 or 320);

    private static bool IsSame(string first, string second) =>
        string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private static double ToMeter(float peak) =>
        Math.Clamp((TelemetrySnapshot.ToDb(peak) - MeterFloorDb) / -MeterFloorDb * 100, 0, 100);

    private static async Task<ImageSource?> LoadIconAsync(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            if (process.MainModule?.FileName is not { } path)
            {
                return null;
            }

            var file = await StorageFile.GetFileFromPathAsync(path);
            using var thumbnail = await file.GetThumbnailAsync(ThumbnailMode.SingleItem, 32);
            var image = new BitmapImage();
            await image.SetSourceAsync(thumbnail);
            return image;
        }
        catch (Exception ex) when (Errors.IsExpected(ex))
        {
            return null; // Z. B. Prozess mit höheren Rechten: App ohne Symbol anzeigen.
        }
    }
}
