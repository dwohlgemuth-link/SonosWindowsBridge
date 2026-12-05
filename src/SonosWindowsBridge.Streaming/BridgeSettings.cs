using SonosWindowsBridge.Audio.Capture;
using SonosWindowsBridge.Audio.Dsp;
using SonosWindowsBridge.Audio.Encoders;
using SonosWindowsBridge.Audio.Routing;

namespace SonosWindowsBridge.Streaming;

public sealed record BridgeSettings
{
    public CaptureSettings Capture { get; init; } = new();

    public DspSettings Dsp { get; init; } = new();

    public OutputSettings Output { get; init; } = new();

    public RoutingMode Routing { get; init; } = RoutingMode.None;

    /// <summary>Zielgerät für <see cref="Routing"/>, siehe <see cref="AudioRouting.Apply"/>.</summary>
    public string? RoutingDeviceId { get; init; }

    public StreamingOptions Streaming { get; init; } = new();

    public const int MaxVolumeBoost = 15;

    /// <summary>Anhebung der Gruppenlautstärke für die Dauer der Übertragung (0 bis <see cref="MaxVolumeBoost"/>).</summary>
    public int VolumeBoost { get; init; }
}

public enum BridgeNoticeKind
{
    /// <summary>Technische Meldung (Verbindungen, abgewiesene Anfragen).</summary>
    Diagnostic,
    AudioError,
    StopFailed,

    /// <summary>Der Lautsprecher hat den Stream nie abgeholt; Detail = Port.</summary>
    NotFetched,
    SourceChanged,
    TvTakeover,
    StreamAborted,

    /// <summary>Detail = Versuch/Maximum.</summary>
    Reconnecting,
    SpeakerError
}

public sealed record BridgeNotice(BridgeNoticeKind Kind, string Detail = "")
{
    public override string ToString() => Detail.Length == 0 ? Kind.ToString() : $"{Kind}: {Detail}";
}

public enum BridgeState
{
    Stopped,
    Starting,
    Playing,
    Reconnecting,
    Stopping
}
