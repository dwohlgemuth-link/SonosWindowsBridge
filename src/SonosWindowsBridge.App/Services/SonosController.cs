using System.Net;
using SonosWindowsBridge.Core.Control;
using SonosWindowsBridge.Core.Discovery;
using SonosWindowsBridge.Core.Topology;

namespace SonosWindowsBridge.App.Services;

/// <summary>Momentaufnahme einer Gruppe samt Wiedergabezustand.</summary>
public sealed record GroupState(
    SonosGroup Group,
    SonosDevice Coordinator,
    string MediaUri,
    string State,
    IReadOnlySet<string> Actions)
{
    public bool IsTv => MediaUri.StartsWith("x-sonos-htastream:", StringComparison.Ordinal);

    public bool IsPlaying => State is "PLAYING" or "TRANSITIONING";
}

/// <summary>Suche, Topologie und Steuer-Clients für das Sonos-Household.</summary>
public sealed class SonosController(
    SonosDiscoveryService discovery,
    SonosTopologyClient topology,
    AvTransportClient transport,
    GroupRenderingControlClient groupRendering,
    RenderingControlClient rendering,
    SonosGroupingService grouping)
{
    private SonosDevice? _knownPlayer;

    public AvTransportClient Transport { get; } = transport;

    public GroupRenderingControlClient GroupRendering { get; } = groupRendering;

    public RenderingControlClient Rendering { get; } = rendering;

    public SonosGroupingService Grouping { get; } = grouping;

    /// <summary>Liest alle Gruppen; leer, wenn kein Player erreichbar ist.</summary>
    public async Task<IReadOnlyList<GroupState>> ReadAsync(CancellationToken cancellationToken = default)
    {
        var current = await ReadTopologyAsync(cancellationToken).ConfigureAwait(false);
        if (current is null)
        {
            return [];
        }

        _knownPlayer = current.AllRooms.Select(r => r.Primary).FirstOrDefault();

        var tasks = current.Groups
            .Select(g => (Group: g, Coordinator: g.CoordinatorRoom?.AllDevices.FirstOrDefault(
                d => string.Equals(d.Uuid, g.CoordinatorUuid, StringComparison.OrdinalIgnoreCase))))
            .Where(g => g.Coordinator is not null)
            .Select(g => ReadGroupAsync(g.Group, g.Coordinator!, cancellationToken));

        var states = await Task.WhenAll(tasks).ConfigureAwait(false);
        return states.OrderBy(s => s.Group.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private async Task<SonosTopology?> ReadTopologyAsync(CancellationToken cancellationToken)
    {
        if (_knownPlayer is { } player)
        {
            try
            {
                return await topology
                    .GetTopologyAsync(IPAddress.Parse(player.IpAddress), player.Port, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (Errors.IsExpected(ex) && !cancellationToken.IsCancellationRequested)
            {
                _knownPlayer = null; // Player weg: neu suchen.
            }
        }

        return await discovery.DiscoverTopologyAsync(TimeSpan.FromSeconds(3), cancellationToken).ConfigureAwait(false);
    }

    private async Task<GroupState> ReadGroupAsync(
        SonosGroup group,
        SonosDevice coordinator,
        CancellationToken cancellationToken)
    {
        try
        {
            var uri = await Transport.GetMediaUriAsync(coordinator, cancellationToken).ConfigureAwait(false);
            var info = await Transport.GetTransportInfoAsync(coordinator, cancellationToken).ConfigureAwait(false);
            var actions = await Transport.GetCurrentTransportActionsAsync(coordinator, cancellationToken)
                .ConfigureAwait(false);
            return new GroupState(group, coordinator, uri, info.State, actions);
        }
        catch (Exception ex) when (Errors.IsExpected(ex) && !cancellationToken.IsCancellationRequested)
        {
            return new GroupState(group, coordinator, string.Empty, string.Empty, new HashSet<string>());
        }
    }
}
