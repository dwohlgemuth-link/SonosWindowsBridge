using System.Text;

namespace SonosWindowsBridge.Streaming.Http;

/// <summary>Schreibt den Body und fügt auf Wunsch alle <see cref="Interval"/> Bytes einen ICY-Metadatenblock ein.</summary>
internal sealed class IcyWriter(Stream output, bool metadata, Func<(string Title, string CoverUrl)> now)
{
    public const int Interval = 16384;

    private int _remaining = Interval;
    private (string Title, string CoverUrl)? _sent;

    public void Write(ReadOnlySpan<byte> data)
    {
        if (!metadata)
        {
            output.Write(data);
            return;
        }

        while (!data.IsEmpty)
        {
            var take = Math.Min(data.Length, _remaining);
            output.Write(data[..take]);
            data = data[take..];
            _remaining -= take;

            if (_remaining == 0)
            {
                WriteBlock();
                _remaining = Interval;
            }
        }
    }

    private void WriteBlock()
    {
        var current = now();
        if (current == _sent)
        {
            output.WriteByte(0);
            return;
        }

        _sent = current;

        // Apostroph würde das Feld vorzeitig beenden; Länge begrenzt auf 255 * 16 Bytes.
        var clean = current.Title.Replace('\'', '’').ReplaceLineEndings(" ");
        var url = current.CoverUrl.Length == 0 ? string.Empty : $"StreamUrl='{current.CoverUrl}';";
        var text = Encoding.UTF8.GetBytes($"StreamTitle='{clean[..Math.Min(clean.Length, 1000)]}';{url}");
        var blocks = (text.Length + 15) / 16;
        var block = new byte[1 + blocks * 16];
        block[0] = (byte)blocks;
        text.CopyTo(block, 1);
        output.Write(block);
    }
}
