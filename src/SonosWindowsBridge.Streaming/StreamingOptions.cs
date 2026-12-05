namespace SonosWindowsBridge.Streaming;

/// <summary>Einstellungen des HTTP-Streams.</summary>
public sealed record StreamingOptions
{
    public const int MinBufferMs = 50;
    public const int MaxBufferMs = 2000;
    public const int DefaultPort = 51400;
    public const int UltraLowLatencyBufferMs = 100;
    public const int BalancedBufferMs = 300;
    public const int HighStabilityBufferMs = 750;

    /// <summary>0 wählt einen freien Port. Für eine Firewall-Regel einen festen Port setzen.</summary>
    public int Port { get; init; }

    /// <summary>Vorlauf gegenüber Echtzeit in Millisekunden.</summary>
    public int BufferMs { get; init; } = BalancedBufferMs;

    public bool IcyMetadata { get; init; } = true;

    /// <summary>
    /// Startet die Wiedergabe neu, wenn der Lautsprecher den Stream abbricht. Eine in der Sonos-App
    /// gewählte andere Quelle wird nie überschrieben.
    /// </summary>
    public bool AutoReconnect { get; init; } = true;

    public string StationName { get; init; } = "Windows-PC";

    /// <summary>Bezeichnung der übertragenen Quelle für die Anzeige in der Sonos-App.</summary>
    public string Source { get; init; } = "Windows Audio";

    internal void Validate()
    {
        if (Port is < 0 or > 65535)
        {
            throw new ArgumentException("Port muss zwischen 0 und 65535 liegen.");
        }

        ValidateBuffer(BufferMs);
    }

    internal static void ValidateBuffer(int bufferMs)
    {
        if (bufferMs is < MinBufferMs or > MaxBufferMs)
        {
            throw new ArgumentException($"Puffer muss zwischen {MinBufferMs} und {MaxBufferMs} ms liegen.");
        }
    }
}
