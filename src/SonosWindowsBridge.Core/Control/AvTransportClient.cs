using SonosWindowsBridge.Core.Topology;
using SonosWindowsBridge.Core.Upnp;

namespace SonosWindowsBridge.Core.Control;

public sealed record TransportInfo(string State, string Status);

/// <summary>Geladene Quelle samt Metadaten, z. B. zum Wiederherstellen.</summary>
public sealed record MediaSource(string Uri, string Metadata);

/// <summary>AVTransport. Transportbefehle müssen an den Gruppen-Koordinator gehen.</summary>
public sealed class AvTransportClient(UpnpSoapClient? soap = null)
    : SonosServiceClient(SonosService.AvTransport, soap)
{
    public Task PlayAsync(SonosDevice coordinator, CancellationToken cancellationToken = default) =>
        InvokeAsync(coordinator, "Play", cancellationToken, ("Speed", "1"));

    public Task PauseAsync(SonosDevice coordinator, CancellationToken cancellationToken = default) =>
        InvokeAsync(coordinator, "Pause", cancellationToken);

    public Task StopAsync(SonosDevice coordinator, CancellationToken cancellationToken = default) =>
        InvokeAsync(coordinator, "Stop", cancellationToken);

    public Task NextAsync(SonosDevice coordinator, CancellationToken cancellationToken = default) =>
        InvokeAsync(coordinator, "Next", cancellationToken);

    public Task PreviousAsync(SonosDevice coordinator, CancellationToken cancellationToken = default) =>
        InvokeAsync(coordinator, "Previous", cancellationToken);

    public Task SetUriAsync(
        SonosDevice device,
        string uri,
        string metadata = "",
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);

        return InvokeAsync(
            device, "SetAVTransportURI", cancellationToken, ("CurrentURI", uri), ("CurrentURIMetaData", metadata));
    }

    /// <summary>Entlädt die Quelle; die Anzeige verschwindet aus den Controllern.</summary>
    public Task ClearUriAsync(SonosDevice coordinator, CancellationToken cancellationToken = default) =>
        InvokeAsync(
            coordinator, "SetAVTransportURI", cancellationToken, ("CurrentURI", ""), ("CurrentURIMetaData", ""));

    public async Task<MediaSource> GetMediaSourceAsync(
        SonosDevice coordinator,
        CancellationToken cancellationToken = default)
    {
        var result = await InvokeAsync(coordinator, "GetMediaInfo", cancellationToken).ConfigureAwait(false);

        return new MediaSource(
            result.GetValueOrDefault("CurrentURI", string.Empty),
            result.GetValueOrDefault("CurrentURIMetaData", string.Empty));
    }

    /// <summary>DIDL-Lite des laufenden Titels, wie der Player es führt.</summary>
    public async Task<string> GetTrackMetadataAsync(
        SonosDevice coordinator,
        CancellationToken cancellationToken = default)
    {
        var result = await InvokeAsync(coordinator, "GetPositionInfo", cancellationToken).ConfigureAwait(false);

        return result.GetValueOrDefault("TrackMetaData", string.Empty);
    }

    public Task BecomeCoordinatorOfStandaloneGroupAsync(
        SonosDevice device,
        CancellationToken cancellationToken = default) =>
        InvokeAsync(device, "BecomeCoordinatorOfStandaloneGroup", cancellationToken);

    /// <summary>URI der aktuell geladenen Quelle.</summary>
    public async Task<string> GetMediaUriAsync(
        SonosDevice coordinator,
        CancellationToken cancellationToken = default)
    {
        var result = await InvokeAsync(coordinator, "GetMediaInfo", cancellationToken).ConfigureAwait(false);

        return result.GetValueOrDefault("CurrentURI", string.Empty);
    }

    /// <summary>Gerade erlaubte Aktionen, z. B. <c>Play</c>, <c>Pause</c>, <c>Stop</c>.</summary>
    public async Task<IReadOnlySet<string>> GetCurrentTransportActionsAsync(
        SonosDevice coordinator,
        CancellationToken cancellationToken = default)
    {
        var result = await InvokeAsync(coordinator, "GetCurrentTransportActions", cancellationToken)
            .ConfigureAwait(false);

        return result.GetValueOrDefault("Actions", string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public async Task<TransportInfo> GetTransportInfoAsync(
        SonosDevice coordinator,
        CancellationToken cancellationToken = default)
    {
        var result = await InvokeAsync(coordinator, "GetTransportInfo", cancellationToken).ConfigureAwait(false);

        return new TransportInfo(
            result.GetValueOrDefault("CurrentTransportState", string.Empty),
            result.GetValueOrDefault("CurrentTransportStatus", string.Empty));
    }
}
