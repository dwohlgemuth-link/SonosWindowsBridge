namespace SonosWindowsBridge.Audio.Capture;

/// <summary>
/// Summiert mehrere Stereo-Quellen gleicher Samplerate. Gewartet wird auf die langsamste Quelle,
/// höchstens aber bis zu <c>maxLagFrames</c> Rückstand. Nur vom Capture-Thread benutzen.
/// </summary>
internal sealed class StereoMixer(int maxLagFrames, int capacityFrames)
{
    private readonly Dictionary<int, Fifo> _sources = [];

    public void Add(int key) => _sources.TryAdd(key, new Fifo(capacityFrames * 2));

    public void Remove(int key) => _sources.Remove(key);

    public void Clear() => _sources.Clear();

    public void Push(int key, ReadOnlySpan<float> samples) => _sources[key].Write(samples);

    /// <summary>Schreibt gemischte Samples nach <paramref name="target"/> und liefert die Frame-Anzahl.</summary>
    public int Pull(Span<float> target)
    {
        var min = int.MaxValue;
        var max = 0;
        foreach (var fifo in _sources.Values)
        {
            min = Math.Min(min, fifo.Count);
            max = Math.Max(max, fifo.Count);
        }

        if (max == 0)
        {
            return 0;
        }

        var samples = Math.Min(Math.Max(min, max - (maxLagFrames * 2)), target.Length & ~1);
        if (samples <= 0)
        {
            return 0;
        }

        target[..samples].Clear();
        foreach (var fifo in _sources.Values)
        {
            fifo.AddTo(target[..samples]);
        }

        return samples / 2;
    }

    private sealed class Fifo(int capacity)
    {
        private readonly float[] _buffer = new float[capacity];
        private int _start;

        public int Count { get; private set; }

        public void Write(ReadOnlySpan<float> samples)
        {
            foreach (var sample in samples)
            {
                if (Count == _buffer.Length)
                {
                    _start = (_start + 1) % _buffer.Length; // Überlauf: ältestes verwerfen.
                    Count--;
                }

                _buffer[(_start + Count) % _buffer.Length] = sample;
                Count++;
            }
        }

        public void AddTo(Span<float> target)
        {
            var take = Math.Min(Count, target.Length);
            for (var i = 0; i < take; i++)
            {
                target[i] += _buffer[(_start + i) % _buffer.Length];
            }

            _start = (_start + take) % _buffer.Length;
            Count -= take;
        }
    }
}
