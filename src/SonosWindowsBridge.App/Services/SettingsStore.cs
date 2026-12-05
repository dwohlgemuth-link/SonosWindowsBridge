using System.Text.Json;
using System.Text.Json.Serialization;
using SonosWindowsBridge.Audio.Encoders;
using SonosWindowsBridge.Streaming;

namespace SonosWindowsBridge.App.Services;

public enum SourceKind
{
    SystemSound,
    Device,
    Application
}

public sealed class AppSettings
{
    public string? PreferredRoomUuid { get; set; }

    public AudioCodec Codec { get; set; } = AudioCodec.Wav;

    public int AacBitrateKbps { get; set; } = 320;

    public bool Wav24Bit { get; set; } = true;

    public int BufferMs { get; set; } = StreamingOptions.BalancedBufferMs;

    public int Port { get; set; } = StreamingOptions.DefaultPort;

    public SourceKind Source { get; set; } = SourceKind.SystemSound;

    public string? SourceDeviceId { get; set; }

    public string? SourceApp { get; set; }

    public bool MutePc { get; set; }

    public bool EqEnabled { get; set; }

    public float BassDb { get; set; }

    public float MidDb { get; set; }

    public float TrebleDb { get; set; }

    public int Balance { get; set; }

    public float PreampDb { get; set; }

    public const float DefaultPcGainDb = 8f;

    public const float DefaultDeviceGainDb = 19f;

    /// <summary>Output-Gain für Systemsound und laufende App.</summary>
    public float PcGainDb { get; set; } = DefaultPcGainDb;

    /// <summary>Output-Gain für ein Wiedergabegerät.</summary>
    public float DeviceGainDb { get; set; } = DefaultDeviceGainDb;

    public int VolumeBoost { get; set; }

    public float CenterDb { get; set; } = -3f;

    public float SurroundDb { get; set; } = -3f;

    public bool AutoReconnect { get; set; } = true;

    /// <summary>Leer folgt der Windows-Anzeigesprache.</summary>
    public string Language { get; set; } = string.Empty;

    public bool FirstRunCompleted { get; set; }

    public bool StartInTray { get; set; }

    public bool CheckForUpdates { get; set; } = true;

    /// <summary>Übersprungenes Update: Version und Kennung der veröffentlichten Dateien.</summary>
    public string? SkippedUpdateVersion { get; set; }

    public string? SkippedUpdateBuild { get; set; }

    public static float DefaultGain(SourceKind source) =>
        source == SourceKind.Device ? DefaultDeviceGainDb : DefaultPcGainDb;

    public float GainFor(SourceKind source) => source == SourceKind.Device ? DeviceGainDb : PcGainDb;

    public void SetGain(SourceKind source, float db)
    {
        if (source == SourceKind.Device)
        {
            DeviceGainDb = db;
        }
        else
        {
            PcGainDb = db;
        }
    }

    /// <summary>Bringt von Hand geänderte oder veraltete Werte in den gültigen Bereich.</summary>
    internal void Normalize()
    {
        BufferMs = Math.Clamp(BufferMs, SettingsStore.MinBufferMs, SettingsStore.MaxBufferMs);
        Port = Port is >= SettingsStore.MinPort and <= SettingsStore.MaxPort ? Port : StreamingOptions.DefaultPort;
        AacBitrateKbps = AacBitrateKbps is 128 or 192 or 256 or 320 ? AacBitrateKbps : 320;
        Codec = Enum.IsDefined(Codec) ? Codec : AudioCodec.Wav;
        Source = Enum.IsDefined(Source) ? Source : SourceKind.SystemSound;
        BassDb = Math.Clamp(BassDb, -12f, 12f);
        MidDb = Math.Clamp(MidDb, -12f, 12f);
        TrebleDb = Math.Clamp(TrebleDb, -12f, 12f);
        Balance = Math.Clamp(Balance, -100, 100);
        PreampDb = Math.Clamp(PreampDb, -24f, 12f);
        PcGainDb = Math.Clamp(PcGainDb, 0f, 24f);
        DeviceGainDb = Math.Clamp(DeviceGainDb, 0f, 24f);
        VolumeBoost = Math.Clamp(VolumeBoost, 0, BridgeSettings.MaxVolumeBoost);
        CenterDb = Math.Clamp(CenterDb, -12f, 3f);
        SurroundDb = Math.Clamp(SurroundDb, -12f, 3f);
    }
}

/// <summary>%AppData%\SonosWindowsBridge\settings.json; Änderungen werden gebündelt gespeichert.</summary>
public sealed class SettingsStore : IDisposable
{
    public const int MinBufferMs = 100;
    public const int MaxBufferMs = 1500;
    public const int MinPort = 1024;
    public const int MaxPort = 65535;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _file = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SonosWindowsBridge", "settings.json");

    private readonly Lock _gate = new();
    private readonly Timer _timer;
    private string? _pending;

    public SettingsStore()
    {
        _timer = new Timer(_ => Flush());
        Current = Load();
    }

    public AppSettings Current { get; }

    /// <summary>Nur vom UI-Thread aufrufen.</summary>
    public void Update(Action<AppSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        change(Current);

        lock (_gate)
        {
            _pending = JsonSerializer.Serialize(Current, Json);
        }

        _timer.Change(500, Timeout.Infinite);
    }

    public void Flush()
    {
        lock (_gate)
        {
            if (_pending is null)
            {
                return;
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
                var temporary = _file + ".tmp";
                File.WriteAllText(temporary, _pending);
                File.Move(temporary, _file, overwrite: true);
                _pending = null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Datei gerade gesperrt: bleibt vorgemerkt und wird beim nächsten Speichern geschrieben.
            }
        }
    }

    public void Dispose()
    {
        _timer.Dispose();
        Flush();
    }

    private AppSettings Load()
    {
        try
        {
            if (File.Exists(_file) && JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_file), Json) is { } loaded)
            {
                loaded.Normalize();
                return loaded;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Unlesbar oder beschädigt: mit Standardwerten weiterarbeiten.
        }

        return new AppSettings();
    }
}
