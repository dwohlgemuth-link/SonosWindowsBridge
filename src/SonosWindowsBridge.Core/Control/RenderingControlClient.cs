using SonosWindowsBridge.Core.Topology;
using SonosWindowsBridge.Core.Upnp;

namespace SonosWindowsBridge.Core.Control;

/// <summary>Lautstärke und Klangschalter eines einzelnen Raums am Raum-Primary.</summary>
public sealed class RenderingControlClient(UpnpSoapClient? soap = null)
    : SonosServiceClient(SonosService.RenderingControl, soap)
{
    private const string Channel = "Master";

    public async Task<int> GetVolumeAsync(SonosDevice primary, CancellationToken cancellationToken = default)
    {
        var result = await InvokeAsync(primary, "GetVolume", cancellationToken, ("Channel", Channel))
            .ConfigureAwait(false);
        return ReadInt(result, "CurrentVolume");
    }

    public Task SetVolumeAsync(SonosDevice primary, int volume, CancellationToken cancellationToken = default) =>
        InvokeAsync(
            primary, "SetVolume", cancellationToken,
            ("Channel", Channel), ("DesiredVolume", Format(Math.Clamp(volume, 0, 100))));

    public async Task<bool> GetMuteAsync(SonosDevice primary, CancellationToken cancellationToken = default)
    {
        var result = await InvokeAsync(primary, "GetMute", cancellationToken, ("Channel", Channel))
            .ConfigureAwait(false);
        return ReadInt(result, "CurrentMute") != 0;
    }

    public Task SetMuteAsync(SonosDevice primary, bool mute, CancellationToken cancellationToken = default) =>
        InvokeAsync(primary, "SetMute", cancellationToken, ("Channel", Channel), ("DesiredMute", Format(mute)));

    public async Task<bool> GetLoudnessAsync(SonosDevice primary, CancellationToken cancellationToken = default)
    {
        var result = await InvokeAsync(primary, "GetLoudness", cancellationToken, ("Channel", Channel))
            .ConfigureAwait(false);
        return ReadInt(result, "CurrentLoudness") != 0;
    }

    public Task SetLoudnessAsync(SonosDevice primary, bool on, CancellationToken cancellationToken = default) =>
        InvokeAsync(
            primary, "SetLoudness", cancellationToken, ("Channel", Channel), ("DesiredLoudness", Format(on)));

    /// <summary>Heimkino-Schalter (nur Soundbars): <c>NightMode</c> oder <c>DialogLevel</c>.</summary>
    public async Task<bool> GetEqAsync(
        SonosDevice primary, string type, CancellationToken cancellationToken = default)
    {
        var result = await InvokeAsync(primary, "GetEQ", cancellationToken, ("EQType", type))
            .ConfigureAwait(false);
        return ReadInt(result, "CurrentValue") != 0;
    }

    public Task SetEqAsync(
        SonosDevice primary, string type, bool on, CancellationToken cancellationToken = default) =>
        InvokeAsync(primary, "SetEQ", cancellationToken, ("EQType", type), ("DesiredValue", Format(on)));
}
