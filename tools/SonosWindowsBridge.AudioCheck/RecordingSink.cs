using SonosWindowsBridge.Audio.Encoders;

namespace SonosWindowsBridge.AudioCheck;

/// <summary>Sammelt den kodierten Strom je Format im Speicher.</summary>
internal sealed class RecordingSink : IAudioSink
{
    private readonly List<(StreamFormat Format, MemoryStream Data)> _segments = [];
    private readonly Lock _gate = new();

    public void OnFormat(StreamFormat format)
    {
        lock (_gate)
        {
            _segments.Add((format, new MemoryStream()));
        }
    }

    public void OnData(ReadOnlySpan<byte> data)
    {
        lock (_gate)
        {
            _segments[^1].Data.Write(data);
        }
    }

    /// <summary>Schreibt jeden Abschnitt als abspielbare Datei und prüft AAC-Rahmen.</summary>
    public void Save(string directory, string prefix)
    {
        lock (_gate)
        {
            if (_segments.Count == 0)
            {
                Console.WriteLine("  Keine Daten empfangen (spielt gerade etwas?).");
                return;
            }

            Directory.CreateDirectory(directory);

            foreach (var (format, data) in _segments)
            {
                var bytes = data.ToArray();
                var aac = format.Codec == AudioCodec.Aac;
                var name = aac
                    ? $"{prefix}-{format.SampleRate}-{format.BitrateKbps}k.aac"
                    : $"{prefix}-{format.SampleRate}-{format.BitsPerSample}bit.wav";
                var path = Path.Combine(directory, name);

                using (var file = File.Create(path))
                {
                    if (!aac)
                    {
                        // Für die Datei echte Längen statt der Streaming-Platzhalter eintragen.
                        var header = format.Header.ToArray();
                        BitConverter.TryWriteBytes(header.AsSpan(4), (uint)(bytes.Length + 36));
                        BitConverter.TryWriteBytes(header.AsSpan(40), (uint)bytes.Length);
                        file.Write(header);
                    }

                    file.Write(bytes);
                }

                var detail = aac ? DescribeAdts(bytes, format.SampleRate) : DescribePcm(bytes, format);
                Console.WriteLine($"  {name}: {bytes.Length:N0} Byte, {detail}");
            }

            Console.WriteLine($"  Ordner: {directory}");
        }
    }

    private static string DescribePcm(byte[] bytes, StreamFormat format)
    {
        var blockAlign = 2 * format.BitsPerSample / 8;
        var seconds = bytes.Length / (double)(blockAlign * format.SampleRate);
        var aligned = bytes.Length % blockAlign == 0 ? "ausgerichtet" : "FEHLER: nicht ausgerichtet";
        return $"{seconds:F2} s, {aligned}";
    }

    private static string DescribeAdts(byte[] bytes, int expectedRate)
    {
        var frames = 0;
        var position = 0;
        var rate = 0;

        while (position + 7 <= bytes.Length && bytes[position] == 0xFF && (bytes[position + 1] & 0xF6) == 0xF0)
        {
            rate = ((bytes[position + 2] >> 2) & 0x0F) switch { 3 => 48000, 4 => 44100, _ => 0 };
            var length = ((bytes[position + 3] & 0x03) << 11) | (bytes[position + 4] << 3) | (bytes[position + 5] >> 5);
            if (length < 7)
            {
                break;
            }

            position += length;
            frames++;
        }

        if (frames == 0 || position != bytes.Length || rate != expectedRate)
        {
            return $"FEHLER: ADTS ungültig ({frames} Rahmen, Position {position}, {rate} Hz)";
        }

        var seconds = frames * 1024d / rate;
        return $"{frames} ADTS-Rahmen, {seconds:F2} s, {bytes.Length * 8 / seconds / 1000:F0} kbps";
    }
}
