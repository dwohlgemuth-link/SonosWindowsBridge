namespace SonosWindowsBridge.Audio.Dsp;

/// <summary>Was zwischen Windows-Mitschnitt und Stream mit dem Signal geschieht.</summary>
public enum SignalPath
{
    /// <summary>DSP, Resampling, Downmix oder verlustbehaftete Kodierung.</summary>
    Processed,

    /// <summary>WAV ohne Eingriff; nur die Wortbreite wird (mit Dither) reduziert.</summary>
    Unprocessed,

    /// <summary>Gemessen: jeder Abtastwert passte ohne Rundung in das Ausgabeformat.</summary>
    BitExact
}
