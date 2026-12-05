using System.Buffers.Binary;

namespace SonosWindowsBridge.Audio.Encoders;

public enum AudioCodec
{
    /// <summary>Unkomprimiertes PCM, geringste Latenz.</summary>
    Wav,

    /// <summary>AAC-LC mit ADTS-Rahmen, geringe Bandbreite.</summary>
    Aac
}

public enum OutputSampleRate
{
    /// <summary>44,1-kHz-Familie bleibt 44,1 kHz, alles andere wird 48 kHz.</summary>
    Auto = 0,
    Hz44100 = 44100,
    Hz48000 = 48000
}

public sealed record OutputSettings
{
    public AudioCodec Codec { get; init; } = AudioCodec.Wav;

    public OutputSampleRate SampleRate { get; init; } = OutputSampleRate.Auto;

    /// <summary>16 oder 24; gilt nur für WAV (AAC arbeitet immer mit 16 Bit).</summary>
    public int BitsPerSample { get; init; } = 16;

    /// <summary>128, 192, 256 oder 320; siehe <see cref="AacEncoder.GetSupportedBitrates"/>.</summary>
    public int AacBitrateKbps { get; init; } = 192;

    internal int ResolveSampleRate(int sourceRate) => SampleRate != OutputSampleRate.Auto
        ? (int)SampleRate
        : sourceRate % 11025 == 0 ? 44100 : 48000;

    internal void Validate()
    {
        if (BitsPerSample is not (16 or 24))
        {
            throw new ArgumentException("Bittiefe muss 16 oder 24 sein.");
        }

        if (AacBitrateKbps is not (128 or 192 or 256 or 320))
        {
            throw new ArgumentException("AAC-Bitrate muss 128, 192, 256 oder 320 kbps sein.");
        }
    }
}

/// <summary>
/// Beschreibung des erzeugten Datenstroms. <see cref="Header"/> muss jedem neuen Empfänger vor den
/// Daten geschickt werden (bei AAC leer, da jeder ADTS-Rahmen selbstbeschreibend ist).
/// </summary>
public sealed record StreamFormat(
    AudioCodec Codec,
    string ContentType,
    int SampleRate,
    int BitsPerSample,
    int BitrateKbps,
    ReadOnlyMemory<byte> Header)
{
    internal static StreamFormat Wav(int sampleRate, int bits)
    {
        var blockAlign = 2 * bits / 8;
        var header = new byte[44];

        // Livestream: größte positive Int32-Länge, auf ganze Sample-Frames abgerundet. 0xFFFFFFFF
        // könnte ein Player vorzeichenbehaftet als -1 lesen.
        const uint MaxLength = 0x7FFFF000;
        var endless = MaxLength - (MaxLength % (uint)blockAlign);

        "RIFF"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), endless);
        "WAVEfmt "u8.CopyTo(header.AsSpan(8));
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(16), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(20), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(22), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(24), (uint)sampleRate);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(28), (uint)(sampleRate * blockAlign));
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(32), (ushort)blockAlign);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(34), (ushort)bits);
        "data"u8.CopyTo(header.AsSpan(36));
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(40), endless);

        return new StreamFormat(AudioCodec.Wav, "audio/wav", sampleRate, bits, sampleRate * blockAlign * 8 / 1000, header);
    }

    internal static StreamFormat Aac(int sampleRate, int kbps) =>
        new(AudioCodec.Aac, "audio/aac", sampleRate, 16, kbps, ReadOnlyMemory<byte>.Empty);
}

/// <summary>
/// Empfänger des kodierten Stroms. Aufrufe kommen vom Audio-Thread: nicht blockieren, Daten kopieren.
/// </summary>
public interface IAudioSink
{
    void OnFormat(StreamFormat format);

    void OnData(ReadOnlySpan<byte> data);
}
