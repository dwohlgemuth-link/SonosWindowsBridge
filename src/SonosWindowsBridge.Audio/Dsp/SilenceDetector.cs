namespace SonosWindowsBridge.Audio.Dsp;

public sealed record SilenceSettings
{
    public float ThresholdDb { get; init; } = -60f;

    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(30);
}

/// <summary>
/// Meldet Stille nach Ablauf des Timeouts. Zeitbasiert, damit auch ausbleibende Daten zählen
/// (Loopback liefert ohne Wiedergabe nichts).
/// </summary>
public sealed class SilenceDetector(TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private long _lastSound = (time ?? TimeProvider.System).GetTimestamp();

    public bool IsSilent { get; private set; }

    public void Observe(ReadOnlySpan<float> samples, SilenceSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var threshold = MathF.Pow(10f, settings.ThresholdDb / 20f);

        foreach (var sample in samples)
        {
            if (MathF.Abs(sample) > threshold)
            {
                _lastSound = _time.GetTimestamp();
                return;
            }
        }
    }

    /// <summary>Aktualisiert <see cref="IsSilent"/>; wahr, wenn sich der Zustand geändert hat.</summary>
    public bool Update(SilenceSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var silent = _time.GetElapsedTime(_lastSound) >= settings.Timeout;
        if (silent == IsSilent)
        {
            return false;
        }

        IsSilent = silent;
        return true;
    }
}
