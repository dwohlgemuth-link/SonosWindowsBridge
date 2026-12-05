using SonosWindowsBridge.Core.Topology;
using SonosWindowsBridge.Core.Upnp;

namespace SonosWindowsBridge.Core.Control;

/// <summary>Master-Lautstärke einer Gruppe. Aufrufe gehen an den Koordinator.</summary>
public sealed class GroupRenderingControlClient(UpnpSoapClient? soap = null)
    : SonosServiceClient(SonosService.GroupRenderingControl, soap)
{
    public async Task<int> GetGroupVolumeAsync(SonosDevice coordinator, CancellationToken cancellationToken = default)
    {
        var result = await InvokeAsync(coordinator, "GetGroupVolume", cancellationToken).ConfigureAwait(false);
        return ReadInt(result, "CurrentVolume");
    }

    public async Task SetGroupVolumeAsync(
        SonosDevice coordinator,
        int volume,
        CancellationToken cancellationToken = default)
    {
        // Ohne Snapshot verteilt Sonos nach veralteten Verhältnissen zwischen den Räumen.
        await InvokeAsync(coordinator, "SnapshotGroupVolume", cancellationToken).ConfigureAwait(false);
        await InvokeAsync(
            coordinator, "SetGroupVolume", cancellationToken,
            ("DesiredVolume", Format(Math.Clamp(volume, 0, 100)))).ConfigureAwait(false);
    }

    public async Task<bool> GetGroupMuteAsync(SonosDevice coordinator, CancellationToken cancellationToken = default)
    {
        var result = await InvokeAsync(coordinator, "GetGroupMute", cancellationToken).ConfigureAwait(false);
        return ReadInt(result, "CurrentMute") != 0;
    }

    public Task SetGroupMuteAsync(SonosDevice coordinator, bool mute, CancellationToken cancellationToken = default) =>
        InvokeAsync(coordinator, "SetGroupMute", cancellationToken, ("DesiredMute", Format(mute)));
}
