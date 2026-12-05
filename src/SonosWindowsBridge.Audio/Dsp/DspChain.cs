namespace SonosWindowsBridge.Audio.Dsp;

/// <summary>EQ → Preamp/Output-Gain → Mono → Balance → Brickwall-Limiter auf Float32-Stereo, ohne Allokationen.
/// Mit <see cref="DspSettings.IsNeutral"/> und Signal bis 0 dBFS bleiben alle Werte bitgenau.</summary>
public sealed class DspChain
{
    private readonly Biquad[] _filters = [new(), new(), new()];
    private readonly LookAheadLimiter _limiter = new();
    private DspSettings? _applied;
    private int _sampleRate;
    private float _gain = 1f;
    private float _left = 1f;
    private float _right = 1f;

    /// <summary>Verwirft Filter- und Limiterzustand, z. B. wenn die Quelle pausiert.</summary>
    public void Reset()
    {
        foreach (var filter in _filters)
        {
            filter.Reset();
        }

        _limiter.Reset();
    }

    public void Process(Span<float> samples, DspSettings settings, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (!ReferenceEquals(settings, _applied) || sampleRate != _sampleRate)
        {
            Configure(settings, sampleRate);
        }

        for (var i = 0; i + 1 < samples.Length; i += 2)
        {
            var left = samples[i];
            var right = samples[i + 1];

            if (settings.EqEnabled)
            {
                foreach (var filter in _filters)
                {
                    left = filter.Process(left, 0);
                    right = filter.Process(right, 1);
                }
            }

            left *= _gain;
            right *= _gain;

            if (settings.Mono)
            {
                left = right = (left + right) * 0.5f;
            }

            left *= _left;
            right *= _right;
            _limiter.Process(ref left, ref right);
            samples[i] = left;
            samples[i + 1] = right;
        }
    }

    private void Configure(DspSettings settings, int sampleRate)
    {
        _applied = settings;
        if (sampleRate != _sampleRate)
        {
            _limiter.Configure(sampleRate);
        }

        _sampleRate = sampleRate;
        _gain = FromDb(Math.Clamp(settings.PreampDb, -60f, 24f) + Math.Clamp(settings.OutputGainDb, 0f, 24f));
        var balance = Math.Clamp(settings.Balance, -100, 100) / 100f;
        _left = balance > 0 ? 1f - balance : 1f;
        _right = balance < 0 ? 1f + balance : 1f;

        _filters[0].LowShelf(sampleRate, settings.BassHz, ClampEq(settings.BassDb));
        _filters[1].Peaking(sampleRate, settings.MidHz, settings.MidQ, ClampEq(settings.MidDb));
        _filters[2].HighShelf(sampleRate, settings.TrebleHz, ClampEq(settings.TrebleDb));
    }

    private static float ClampEq(float db) => Math.Clamp(db, -18f, 18f);

    private static float FromDb(float db) => MathF.Pow(10f, db / 20f);

    /// <summary>Biquad nach dem RBJ-Cookbook (transponierte Direktform II, zwei Kanäle).</summary>
    private sealed class Biquad
    {
        private readonly double[] _z1 = new double[2];
        private readonly double[] _z2 = new double[2];
        private double _b0 = 1, _b1, _b2, _a1, _a2;

        public void Reset()
        {
            Array.Clear(_z1);
            Array.Clear(_z2);
        }

        public float Process(float input, int channel)
        {
            var output = (_b0 * input) + _z1[channel];
            _z1[channel] = Flush((_b1 * input) - (_a1 * output) + _z2[channel]);
            _z2[channel] = Flush((_b2 * input) - (_a2 * output));
            return (float)output;
        }

        public void Peaking(int rate, double hz, double q, double db)
        {
            var (a, cos, sin) = Prepare(rate, hz, db);
            var alpha = sin / (2 * Math.Max(q, 0.1));
            Set(1 + (alpha * a), -2 * cos, 1 - (alpha * a), 1 + (alpha / a), -2 * cos, 1 - (alpha / a));
        }

        public void LowShelf(int rate, double hz, double db)
        {
            var (a, cos, sin) = Prepare(rate, hz, db);
            var beta = 2 * Math.Sqrt(a) * (sin / 2 * Math.Sqrt(2));
            Set(
                a * (a + 1 - ((a - 1) * cos) + beta),
                2 * a * (a - 1 - ((a + 1) * cos)),
                a * (a + 1 - ((a - 1) * cos) - beta),
                a + 1 + ((a - 1) * cos) + beta,
                -2 * (a - 1 + ((a + 1) * cos)),
                a + 1 + ((a - 1) * cos) - beta);
        }

        public void HighShelf(int rate, double hz, double db)
        {
            var (a, cos, sin) = Prepare(rate, hz, db);
            var beta = 2 * Math.Sqrt(a) * (sin / 2 * Math.Sqrt(2));
            Set(
                a * (a + 1 + ((a - 1) * cos) + beta),
                -2 * a * (a - 1 + ((a + 1) * cos)),
                a * (a + 1 + ((a - 1) * cos) - beta),
                a + 1 - ((a - 1) * cos) + beta,
                2 * (a - 1 - ((a + 1) * cos)),
                a + 1 - ((a - 1) * cos) - beta);
        }

        private static (double A, double Cos, double Sin) Prepare(int rate, double hz, double db)
        {
            var omega = 2 * Math.PI * Math.Clamp(hz, 10, rate * 0.45) / rate;
            return (Math.Pow(10, db / 40), Math.Cos(omega), Math.Sin(omega));
        }

        private static double Flush(double value) => Math.Abs(value) < 1e-20 ? 0 : value;

        private void Set(double b0, double b1, double b2, double a0, double a1, double a2)
        {
            _b0 = b0 / a0;
            _b1 = b1 / a0;
            _b2 = b2 / a0;
            _a1 = a1 / a0;
            _a2 = a2 / a0;
        }
    }
}
