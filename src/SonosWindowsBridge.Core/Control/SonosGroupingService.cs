using SonosWindowsBridge.Core.Topology;

namespace SonosWindowsBridge.Core.Control;

/// <summary>Gruppen bilden und trennen.</summary>
public sealed class SonosGroupingService(AvTransportClient? transport = null)
{
    private readonly AvTransportClient _transport = transport ?? new AvTransportClient();

    public Task JoinAsync(SonosRoom room, SonosGroup target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(target);

        if (target.Rooms.Any(r => r.ContainsDevice(room.Uuid)))
        {
            throw new InvalidOperationException($"{room.Name} ist bereits in der Gruppe {target.DisplayName}.");
        }

        return _transport.SetUriAsync(
            room.Primary, $"x-rincon:{target.CoordinatorUuid}", cancellationToken: cancellationToken);
    }

    public Task LeaveAsync(SonosRoom room, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(room);

        return _transport.BecomeCoordinatorOfStandaloneGroupAsync(room.Primary, cancellationToken);
    }
}
