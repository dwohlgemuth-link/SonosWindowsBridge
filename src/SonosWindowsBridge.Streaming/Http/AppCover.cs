namespace SonosWindowsBridge.Streaming.Http;

/// <summary>Das App-Icon als festes Bild für die Anzeige in der Sonos-App.</summary>
public static class AppCover
{
    /// <summary>Pfad am Stream-Server; unveränderlich, damit Sonos nichts nachlädt.</summary>
    public const string Path = "/cover/app.png";

    public static ReadOnlyMemory<byte> Bytes { get; } = Load();

    private static byte[] Load()
    {
        using var source = typeof(AppCover).Assembly.GetManifestResourceStream("app.png")
            ?? throw new InvalidOperationException("Das App-Cover fehlt.");
        using var buffer = new MemoryStream();
        source.CopyTo(buffer);
        return buffer.ToArray();
    }
}
