namespace SonosWindowsBridge.Audio.Dsp;

/// <summary>
/// Hartes Noise-Gate auf Float32-Stereo: unter -75 dBFS wird exakte digitale Null ausgegeben.
/// Auf- und Zublenden dauern 5 ms; die Haltezeit verhindert Flattern in Nulldurchgängen.
/// </summary>
internal sealed class NoiseGate
{
    /// <summary>10^(-75/20).</summary>
    private const float Threshold = 1.7782794e-4f;
    private const int RampMs = 5;
    private const int HoldMs = 100;

    private int _rampFrames = 240;
    private int _holdFrames = 4800;
    private int _level;
    private int _hold;
    private float _lastLeft;
    private float _lastRight;

    /// <summary>Zahl der zuletzt am Stück ausgegebenen Null-Frames.</summary>
    public int ClosedFrames { get; private set; }

    public void Configure(int sampleRate)
    {
        _rampFrames = sampleRate * RampMs / 1000;
        _holdFrames = sampleRate * HoldMs / 1000;
        Reset();
    }

    public void Reset()
    {
        _level = 0;
        _hold = 0;
        _lastLeft = 0f;
        _lastRight = 0f;
        ClosedFrames = 0;
    }

    public void Process(ReadOnlySpan<float> input, Span<float> output)
    {
        for (var i = 0; i + 1 < input.Length; i += 2)
        {
            var left = input[i];
            var right = input[i + 1];

            if (MathF.Abs(left) > Threshold || MathF.Abs(right) > Threshold)
            {
                _hold = _holdFrames;
            }
            else if (_hold > 0)
            {
                _hold--;
            }

            _level = _hold > 0 ? Math.Min(_level + 1, _rampFrames) : Math.Max(_level - 1, 0);

            if (_level == 0)
            {
                left = right = 0f;
                ClosedFrames = Math.Min(ClosedFrames + 1, int.MaxValue / 2);
            }
            else
            {
                var gain = (float)_level / _rampFrames;
                left *= gain;
                right *= gain;
                ClosedFrames = 0;
            }

            output[i] = _lastLeft = left;
            output[i + 1] = _lastRight = right;
        }
    }

    /// <summary>
    /// Die Quelle liefert nichts mehr: füllt <paramref name="output"/> mit einer 5-ms-Rampe vom letzten
    /// Abtastwert auf Null, danach mit Nullen, und schließt das Gate.
    /// </summary>
    public void Release(Span<float> output)
    {
        output.Clear();
        var count = Math.Min(output.Length / 2, _rampFrames);
        for (var i = 0; i < count; i++)
        {
            var gain = 1f - ((i + 1f) / count);
            output[2 * i] = _lastLeft * gain;
            output[(2 * i) + 1] = _lastRight * gain;
        }

        var frames = output.Length / 2;
        Reset();
        ClosedFrames = frames;
    }
}
