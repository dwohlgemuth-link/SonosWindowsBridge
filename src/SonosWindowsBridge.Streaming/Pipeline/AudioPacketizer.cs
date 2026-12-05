using SonosWindowsBridge.Audio.Encoders;

namespace SonosWindowsBridge.Streaming.Pipeline;

internal delegate void UnitConsumer(ReadOnlySpan<byte> unit);

/// <summary>Zerlegt den Encoderstrom in ganze Einheiten: 10 ms PCM bzw. einen ADTS-Rahmen.</summary>
internal sealed class AudioPacketizer
{
    private const int AdtsHeaderBytes = 7;
    private const int AacSamplesPerFrame = 1024;

    private readonly bool _adts;
    private readonly byte[] _pending = new byte[AudioRingBuffer.MaxUnitBytes];
    private int _filled;

    public AudioPacketizer(StreamFormat format)
    {
        _adts = format.Codec == AudioCodec.Aac;
        var frames = _adts ? AacSamplesPerFrame : format.SampleRate / 100;
        UnitDuration = TimeSpan.FromSeconds((double)frames / format.SampleRate);
        PcmUnitBytes = _adts ? 0 : frames * 2 * format.BitsPerSample / 8;
    }

    public TimeSpan UnitDuration { get; }

    /// <summary>Größe einer PCM-Einheit; bei AAC 0, da die Rahmen unterschiedlich groß sind.</summary>
    public int PcmUnitBytes { get; }

    public void Push(ReadOnlySpan<byte> data, UnitConsumer consumer)
    {
        while (!data.IsEmpty)
        {
            var take = Math.Min(data.Length, Needed() - _filled);
            data[..take].CopyTo(_pending.AsSpan(_filled));
            _filled += take;
            data = data[take..];

            if (_adts)
            {
                // Bis zum nächsten Syncwort verwerfen, falls der Strom verrutscht ist.
                while (_filled >= AdtsHeaderBytes && !IsHeader())
                {
                    _pending.AsSpan(1, --_filled).CopyTo(_pending);
                }
            }

            var needed = Needed();
            if (_filled == needed && (!_adts || needed > AdtsHeaderBytes))
            {
                consumer(_pending.AsSpan(0, _filled));
                _filled = 0;
            }
        }
    }

    private int Needed()
    {
        if (!_adts)
        {
            return PcmUnitBytes;
        }

        return _filled >= AdtsHeaderBytes ? FrameLength() : AdtsHeaderBytes;
    }

    private bool IsHeader() =>
        _pending[0] == 0xFF && (_pending[1] & 0xF6) == 0xF0 && FrameLength() > AdtsHeaderBytes;

    private int FrameLength() => ((_pending[3] & 0x03) << 11) | (_pending[4] << 3) | (_pending[5] >> 5);
}
