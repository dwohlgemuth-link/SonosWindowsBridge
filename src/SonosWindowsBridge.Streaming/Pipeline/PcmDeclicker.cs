namespace SonosWindowsBridge.Streaming.Pipeline;

/// <summary>
/// Überblendet jede Nahtstelle im PCM-Strom (Stille ↔ Signal, verworfene Einheiten) 5 ms lang vom
/// zuletzt gesendeten Abtastwert aus. Im durchgehenden Signal bleiben die Daten bitgenau.
/// </summary>
internal sealed class PcmDeclicker
{
    private const int RampMs = 5;

    private readonly int _bytesPerSample;
    private readonly int _rampFrames;
    private int _lastLeft;
    private int _lastRight;
    private bool _wasSilent = true;
    private bool _skipped;

    public PcmDeclicker(int sampleRate, int bitsPerSample)
    {
        _bytesPerSample = bitsPerSample / 8;
        _rampFrames = sampleRate * RampMs / 1000;
    }

    public void Audio(Span<byte> unit) => Process(unit, silent: false);

    public void Silence(Span<byte> unit) => Process(unit, silent: true);

    /// <summary>Eine Einheit wurde verworfen: die nächste gesendete wird überblendet.</summary>
    public void Skip() => _skipped = true;

    private void Process(Span<byte> unit, bool silent)
    {
        var frameBytes = 2 * _bytesPerSample;
        var frames = unit.Length / frameBytes;
        if (frames == 0)
        {
            return;
        }

        if (silent != _wasSilent || _skipped)
        {
            var count = Math.Min(frames, _rampFrames);
            for (var i = 0; i < count; i++)
            {
                var gain = (i + 1d) / count;
                var frame = unit.Slice(i * frameBytes, frameBytes);
                Blend(frame[.._bytesPerSample], _lastLeft, gain);
                Blend(frame[_bytesPerSample..], _lastRight, gain);
            }
        }

        var last = unit.Slice((frames - 1) * frameBytes, frameBytes);
        _lastLeft = Read(last);
        _lastRight = Read(last[_bytesPerSample..]);
        _wasSilent = silent;
        _skipped = false;
    }

    private void Blend(Span<byte> sample, int from, double gain) =>
        Write(sample, (int)Math.Round(from + ((Read(sample) - from) * gain)));

    private int Read(ReadOnlySpan<byte> sample) => _bytesPerSample == 2
        ? (short)(sample[0] | (sample[1] << 8))
        : ((sample[0] << 8) | (sample[1] << 16) | (sample[2] << 24)) >> 8;

    private void Write(Span<byte> sample, int value)
    {
        for (var i = 0; i < _bytesPerSample; i++)
        {
            sample[i] = (byte)(value >> (8 * i));
        }
    }
}
