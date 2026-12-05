namespace SonosWindowsBridge.Audio.Dsp;

/// <summary>
/// Mehrkanal (5.1/7.1) → Stereo als reine Pegelmischung ohne Filter oder Verzögerung, also phasentreu.
/// LFE entfällt (ITU-R BS.775). Spitzen über 0 dBFS fängt der Limiter der <see cref="DspChain"/> ab.
/// </summary>
public static class Downmixer
{
    private const float Half = 0.70710678f;

    /// <param name="channelMask">Lautsprecherbelegung wie in WAVEFORMATEXTENSIBLE; 0 = Standard.</param>
    public static void ToStereo(
        ReadOnlySpan<float> source,
        int channels,
        uint channelMask,
        float centerGain,
        float surroundGain,
        Span<float> target)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(channels, 2);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(channels, 18);

        var mask = channelMask != 0 ? channelMask : channels switch { 6 => 0x3Fu, 8 => 0x63Fu, _ => 0x3u };
        Span<(float Left, float Right)> gains = stackalloc (float, float)[channels];

        // Die Kanäle liegen in der Reihenfolge der gesetzten Maskenbits.
        var channel = 0;
        for (var bit = 0; bit < 18 && channel < channels; bit++)
        {
            if ((mask & (1u << bit)) == 0)
            {
                continue;
            }

            gains[channel++] = (1u << bit) switch
            {
                0x1 => (1f, 0f),
                0x2 => (0f, 1f),
                0x4 => (centerGain, centerGain),
                0x10 or 0x200 => (surroundGain, 0f),
                0x20 or 0x400 => (0f, surroundGain),
                0x40 => (Half, 0f),
                0x80 => (0f, Half),
                0x100 => (surroundGain * Half, surroundGain * Half),
                _ => (0f, 0f)
            };
        }

        var frames = source.Length / channels;
        for (var i = 0; i < frames; i++)
        {
            var left = 0f;
            var right = 0f;
            for (var c = 0; c < channels; c++)
            {
                var sample = source[(i * channels) + c];
                left += sample * gains[c].Left;
                right += sample * gains[c].Right;
            }

            target[2 * i] = left;
            target[(2 * i) + 1] = right;
        }
    }
}
