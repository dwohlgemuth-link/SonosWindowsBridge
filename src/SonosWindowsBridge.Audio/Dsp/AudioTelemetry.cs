namespace SonosWindowsBridge.Audio.Dsp;

/// <summary>Zielpuffer für <see cref="AudioTelemetry.Read"/>; einmal anlegen und wiederverwenden.</summary>
public sealed class TelemetrySnapshot
{
    public float PeakLeft { get; internal set; }

    public float PeakRight { get; internal set; }

    public float RmsLeft { get; internal set; }

    public float RmsRight { get; internal set; }

    public int SampleRate { get; internal set; }

    /// <summary>Beträge in dBFS; Bin i entspricht i * SampleRate / <see cref="AudioTelemetry.FftSize"/> Hz.</summary>
    public float[] Spectrum { get; } = new float[AudioTelemetry.FftSize / 2];

    public static float ToDb(float linear) => linear > 1e-6f ? 20f * MathF.Log10(linear) : -120f;
}

/// <summary>Pegel und Spektrum. Ein Schreiber (Audio-Thread), beliebig viele Leser, ohne Locks (Seqlock).</summary>
public sealed class AudioTelemetry
{
    public const int FftSize = 2048;

    private readonly TelemetrySnapshot _published = new();
    private readonly float[] _ring = new float[FftSize];
    private readonly float[] _real = new float[FftSize];
    private readonly float[] _imaginary = new float[FftSize];
    private int _version;
    private int _ringPosition;
    private int _frames;
    private float _peakLeft;
    private float _peakRight;
    private double _squareLeft;
    private double _squareRight;

    public AudioTelemetry() => Array.Fill(_published.Spectrum, -120f);

    public void Read(TelemetrySnapshot target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var spin = default(SpinWait);

        while (true)
        {
            var before = Volatile.Read(ref _version);
            if ((before & 1) == 0)
            {
                target.PeakLeft = _published.PeakLeft;
                target.PeakRight = _published.PeakRight;
                target.RmsLeft = _published.RmsLeft;
                target.RmsRight = _published.RmsRight;
                target.SampleRate = _published.SampleRate;
                _published.Spectrum.CopyTo(target.Spectrum, 0);

                Interlocked.MemoryBarrier();
                if (Volatile.Read(ref _version) == before)
                {
                    return;
                }
            }

            spin.SpinOnce();
        }
    }

    /// <summary>Nimmt Float32-Stereo auf und veröffentlicht etwa alle 33 ms.</summary>
    public void Write(ReadOnlySpan<float> samples, int sampleRate)
    {
        for (var i = 0; i + 1 < samples.Length; i += 2)
        {
            var left = samples[i];
            var right = samples[i + 1];
            _peakLeft = MathF.Max(_peakLeft, MathF.Abs(left));
            _peakRight = MathF.Max(_peakRight, MathF.Abs(right));
            _squareLeft += left * left;
            _squareRight += right * right;
            _ring[_ringPosition] = (left + right) * 0.5f;
            _ringPosition = (_ringPosition + 1) % FftSize;

            if (++_frames >= sampleRate / 30)
            {
                Publish(sampleRate);
            }
        }
    }

    /// <summary>Setzt die Anzeige auf Stille (Quelle liefert nichts mehr).</summary>
    public void Clear()
    {
        Interlocked.Increment(ref _version);
        _published.PeakLeft = _published.PeakRight = _published.RmsLeft = _published.RmsRight = 0f;
        Array.Fill(_published.Spectrum, -120f);
        Interlocked.Increment(ref _version);
        Array.Clear(_ring);
        ResetWindow();
    }

    private void Publish(int sampleRate)
    {
        for (var i = 0; i < FftSize; i++)
        {
            var window = 0.5f - (0.5f * MathF.Cos(2f * MathF.PI * i / (FftSize - 1)));
            _real[i] = _ring[(_ringPosition + i) % FftSize] * window;
            _imaginary[i] = 0f;
        }

        Fft(_real, _imaginary);

        Interlocked.Increment(ref _version);
        _published.PeakLeft = _peakLeft;
        _published.PeakRight = _peakRight;
        _published.RmsLeft = (float)Math.Sqrt(_squareLeft / _frames);
        _published.RmsRight = (float)Math.Sqrt(_squareRight / _frames);
        _published.SampleRate = sampleRate;

        for (var i = 0; i < FftSize / 2; i++)
        {
            // Faktor 4/N: Ausgleich für einseitiges Spektrum und Hann-Fenster.
            var magnitude = MathF.Sqrt((_real[i] * _real[i]) + (_imaginary[i] * _imaginary[i])) * 4f / FftSize;
            _published.Spectrum[i] = TelemetrySnapshot.ToDb(magnitude);
        }

        Interlocked.Increment(ref _version);
        ResetWindow();
    }

    private void ResetWindow()
    {
        _frames = 0;
        _peakLeft = _peakRight = 0f;
        _squareLeft = _squareRight = 0;
    }

    private static void Fft(float[] real, float[] imaginary)
    {
        var n = real.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1)
            {
                j ^= bit;
            }

            j |= bit;
            if (i < j)
            {
                (real[i], real[j]) = (real[j], real[i]);
                (imaginary[i], imaginary[j]) = (imaginary[j], imaginary[i]);
            }
        }

        for (var length = 2; length <= n; length <<= 1)
        {
            var (stepSin, stepCos) = MathF.SinCos(-2f * MathF.PI / length);
            for (var start = 0; start < n; start += length)
            {
                float cos = 1f, sin = 0f;
                for (var k = 0; k < length / 2; k++)
                {
                    var even = start + k;
                    var odd = even + (length / 2);
                    var tr = (real[odd] * cos) - (imaginary[odd] * sin);
                    var ti = (real[odd] * sin) + (imaginary[odd] * cos);
                    real[odd] = real[even] - tr;
                    imaginary[odd] = imaginary[even] - ti;
                    real[even] += tr;
                    imaginary[even] += ti;
                    (cos, sin) = ((cos * stepCos) - (sin * stepSin), (cos * stepSin) + (sin * stepCos));
                }
            }
        }
    }
}
