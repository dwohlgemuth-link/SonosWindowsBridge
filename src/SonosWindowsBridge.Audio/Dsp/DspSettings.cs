namespace SonosWindowsBridge.Audio.Dsp;

/// <summary>Unveränderliche DSP-Einstellungen; zur Laufzeit als Ganzes austauschbar.</summary>
public sealed record DspSettings
{
    public bool EqEnabled { get; init; }

    public float BassDb { get; init; }

    public float MidDb { get; init; }

    public float TrebleDb { get; init; }

    public float BassHz { get; init; } = 150f;

    public float MidHz { get; init; } = 1000f;

    public float MidQ { get; init; } = 0.7f;

    public float TrebleHz { get; init; } = 6000f;

    public float PreampDb { get; init; }

    /// <summary>-100 (ganz links) bis +100 (ganz rechts).</summary>
    public int Balance { get; init; }

    public bool Mono { get; init; }

    /// <summary>Zusätzliche Verstärkung vor dem Brickwall-Limiter (0 bis +24 dB).</summary>
    public float OutputGainDb { get; init; }

    /// <summary>Center-Anteil beim Downmix von 5.1/7.1.</summary>
    public float CenterDb { get; init; } = -3f;

    /// <summary>Surround-Anteil beim Downmix von 5.1/7.1.</summary>
    public float SurroundDb { get; init; } = -3f;

    /// <summary>Wahr, wenn keine Einstellung das Stereosignal verändert.</summary>
    public bool IsNeutral => !EqEnabled && PreampDb == 0f && OutputGainDb == 0f && Balance == 0 && !Mono;
}
