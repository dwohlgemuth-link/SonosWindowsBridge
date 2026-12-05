namespace SonosWindowsBridge.Audio.Capture;

public enum CaptureMode
{
    /// <summary>Loopback des jeweils aktuellen Windows-Standardgeräts.</summary>
    DefaultDevice,

    /// <summary>Loopback eines bestimmten Wiedergabegeräts.</summary>
    SpecificDevice,

    /// <summary>Nur die genannten Apps (inklusive Kindprozesse).</summary>
    IncludeApps,

    /// <summary>Alles außer den genannten Apps.</summary>
    ExcludeApps
}

/// <summary>App-Namen sind Prozessnamen mit oder ohne ".exe", Groß-/Kleinschreibung egal.</summary>
public sealed record CaptureSettings
{
    public CaptureMode Mode { get; init; } = CaptureMode.DefaultDevice;

    public string? DeviceId { get; init; }

    public IReadOnlyList<string> Apps { get; init; } = [];

    internal void Validate()
    {
        if (Mode == CaptureMode.SpecificDevice && string.IsNullOrEmpty(DeviceId))
        {
            throw new ArgumentException("SpecificDevice braucht eine DeviceId.");
        }

        if (Mode == CaptureMode.IncludeApps && Apps.Count == 0)
        {
            throw new ArgumentException("IncludeApps braucht mindestens eine App.");
        }
    }
}
