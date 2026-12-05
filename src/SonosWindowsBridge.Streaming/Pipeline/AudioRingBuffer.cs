namespace SonosWindowsBridge.Streaming.Pipeline;

/// <summary>Ring fester Größe aus ganzen Audio-Einheiten; ist er voll, fällt die älteste heraus.</summary>
internal sealed class AudioRingBuffer
{
    /// <summary>Größer als jeder ADTS-Rahmen und jede 10-ms-PCM-Einheit.</summary>
    public const int MaxUnitBytes = 8192;

    private readonly Lock _gate = new();
    private readonly byte[][] _slots;
    private readonly int[] _lengths;
    private int _head;
    private int _count;
    private bool _overflowed;

    private readonly int _frameBytes;

    /// <param name="capacity">Zahl der Einheiten.</param>
    /// <param name="frameBytes">PCM: Bytes je Sample-Frame (4 bzw. 6); AAC: 1, dort sind Einheiten ADTS-Rahmen.</param>
    public AudioRingBuffer(int capacity, int frameBytes)
    {
        _frameBytes = frameBytes;
        _slots = new byte[capacity][];
        _lengths = new int[capacity];
        for (var i = 0; i < capacity; i++)
        {
            _slots[i] = new byte[MaxUnitBytes];
        }
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _count;
            }
        }
    }

    /// <summary>Wahr, wenn seit dem letzten Aufruf Einheiten wegen Überlaufs verloren gingen.</summary>
    public bool TakeOverflow()
    {
        lock (_gate)
        {
            var overflowed = _overflowed;
            _overflowed = false;
            return overflowed;
        }
    }

    /// <summary>Verwirft die ältesten Einheiten, bis höchstens <paramref name="count"/> übrig sind.</summary>
    public void TrimTo(int count)
    {
        lock (_gate)
        {
            while (_count > count)
            {
                _head = (_head + 1) % _slots.Length;
                _count--;
            }
        }
    }

    public void Write(ReadOnlySpan<byte> unit)
    {
        // Nie angebrochene Sample-Frames weitergeben: der Player würde High- und Low-Bytes vertauschen.
        unit = unit[..(unit.Length - (unit.Length % _frameBytes))];
        if (unit.IsEmpty)
        {
            return;
        }

        lock (_gate)
        {
            if (_count == _slots.Length)
            {
                _head = (_head + 1) % _slots.Length;
                _count--;
                _overflowed = true;
            }

            var tail = (_head + _count) % _slots.Length;
            unit.CopyTo(_slots[tail]);
            _lengths[tail] = unit.Length;
            _count++;
        }
    }

    /// <summary>Liefert die Länge der gelesenen Einheit, 0 wenn der Ring leer ist.</summary>
    public int Read(Span<byte> target)
    {
        lock (_gate)
        {
            if (_count == 0)
            {
                return 0;
            }

            var length = _lengths[_head];
            _slots[_head].AsSpan(0, length).CopyTo(target);
            _head = (_head + 1) % _slots.Length;
            _count--;
            return length;
        }
    }
}
