namespace SonosWindowsBridge.Audio.Dsp;

/// <summary>
/// Brickwall-Limiter mit 2 ms Vorausschau auf Float32-Stereo: die Verstärkung sinkt weich, bevor die
/// Spitze eintrifft, und erholt sich mit 100 ms. Er greift nur über 0 dBFS; alles darunter bleibt bis
/// auf die Verzögerung bitgenau, auch nachdem er zuvor eingegriffen hat.
/// </summary>
internal sealed class LookAheadLimiter
{
    /// <summary>0 dBFS.</summary>
    public const float Ceiling = 1f;

    private float[] _delay = [];
    private double[] _smooth = [];
    private (long Index, double Gain)[] _minima = [];
    private double _sum;
    private double _envelope;
    private double _release;
    private long _index;
    private int _first;
    private int _count;
    private int _position;
    private int _unity;

    public void Configure(int sampleRate)
    {
        var length = Math.Max(1, sampleRate * 2 / 1000);
        _delay = new float[length * 2];
        _smooth = new double[length];
        _minima = new (long, double)[length + 1];
        _release = 1 - Math.Exp(-1.0 / (0.1 * sampleRate));
        Reset();
    }

    public void Reset()
    {
        Array.Clear(_delay);
        Array.Fill(_smooth, 1.0);
        _sum = _smooth.Length;
        _envelope = 1;
        _index = 0;
        _first = 0;
        _count = 0;
        _position = 0;
        _unity = 0;
    }

    public void Process(ref float left, ref float right)
    {
        var peak = MathF.Max(MathF.Abs(left), MathF.Abs(right));
        var minimum = SlidingMinimum(peak > Ceiling ? Ceiling / (double)peak : 1.0);
        _envelope = minimum < _envelope ? minimum : _envelope + ((minimum - _envelope) * _release);

        // Die Erholung nähert sich 1 nur an: einrasten, damit die Verstärkung wieder exakt 1 wird.
        if (_envelope > 0.999999)
        {
            _envelope = 1;
        }

        _unity = _envelope < 1 ? 0 : Math.Min(_unity + 1, _smooth.Length);

        // Gleitender Mittelwert: die Absenkung ist genau dann vollständig, wenn die Spitze herauskommt.
        _sum += _envelope - _smooth[_position];
        _smooth[_position] = _envelope;
        if (_unity == _smooth.Length)
        {
            _sum = _smooth.Length; // Rundungsreste der laufenden Summe verwerfen.
        }

        var gain = _sum / _smooth.Length;

        var delayedLeft = _delay[2 * _position];
        var delayedRight = _delay[(2 * _position) + 1];
        _delay[2 * _position] = left;
        _delay[(2 * _position) + 1] = right;
        _position = (_position + 1) % _smooth.Length;

        // Die Begrenzung fängt nur noch Rundungsfehler ab.
        left = Math.Clamp((float)(delayedLeft * gain), -Ceiling, Ceiling);
        right = Math.Clamp((float)(delayedRight * gain), -Ceiling, Ceiling);
    }

    /// <summary>Kleinste geforderte Verstärkung im Vorausschaufenster (monotone Warteschlange).</summary>
    private double SlidingMinimum(double gain)
    {
        var size = _minima.Length;
        if (_count > 0 && _minima[_first].Index <= _index - size)
        {
            _first = (_first + 1) % size;
            _count--;
        }

        while (_count > 0 && _minima[(_first + _count - 1) % size].Gain >= gain)
        {
            _count--;
        }

        _minima[(_first + _count) % size] = (_index++, gain);
        _count++;
        return _minima[_first].Gain;
    }
}
