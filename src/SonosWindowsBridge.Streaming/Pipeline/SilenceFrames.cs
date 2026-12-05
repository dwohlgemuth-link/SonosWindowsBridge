using SonosWindowsBridge.Audio.Encoders;

namespace SonosWindowsBridge.Streaming.Pipeline;

/// <summary>Erzeugt die Stille-Einheit eines Formats; AAC-Stille kommt aus demselben Encoder wie das Signal.</summary>
internal static class SilenceFrames
{
    private const int HeaderBytes = 7;
    private const int ZeroStart = 16;
    private const int CheckedEnd = 64;

    public static byte[] Create(StreamFormat format)
    {
        var packetizer = new AudioPacketizer(format);
        if (format.Codec == AudioCodec.Wav)
        {
            return new byte[packetizer.PcmUnitBytes];
        }

        byte[]? previous = null;
        byte[]? last = null;
        packetizer.Push(AacEncoder.EncodeSilence(format.SampleRate, format.BitrateKbps), unit =>
        {
            previous = last;
            last = unit.ToArray();
        });

        // Länge und Füllbytes schwanken (CBR), der Audio-Anteil am Rahmenanfang muss aber eingeschwungen
        // und leer sein, bevor der Rahmen in Endlosschleife laufen darf.
        return previous is not null && last is not null
            && last.Length > CheckedEnd && previous.Length > CheckedEnd
            && last.AsSpan(HeaderBytes, CheckedEnd - HeaderBytes)
                .SequenceEqual(previous.AsSpan(HeaderBytes, CheckedEnd - HeaderBytes))
            && !last.AsSpan(ZeroStart, CheckedEnd - ZeroStart).ContainsAnyExcept((byte)0)
            ? last
            : throw new InvalidOperationException("Der AAC-Encoder lieferte keinen stabilen Stille-Rahmen.");
    }
}
