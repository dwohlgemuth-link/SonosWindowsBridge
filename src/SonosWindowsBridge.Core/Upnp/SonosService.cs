namespace SonosWindowsBridge.Core.Upnp;

/// <summary>Adressdaten eines UPnP-Dienstes auf einem Sonos-Player.</summary>
public sealed record SonosService(string ServiceType, string ControlPath, string EventPath)
{
    public static SonosService ZoneGroupTopology { get; } = Create("ZoneGroupTopology", string.Empty);

    public static SonosService AvTransport { get; } = Create("AVTransport", "/MediaRenderer");

    public static SonosService RenderingControl { get; } = Create("RenderingControl", "/MediaRenderer");

    public static SonosService GroupRenderingControl { get; } = Create("GroupRenderingControl", "/MediaRenderer");

    private static SonosService Create(string name, string prefix) => new(
        $"urn:schemas-upnp-org:service:{name}:1",
        $"{prefix}/{name}/Control",
        $"{prefix}/{name}/Event");
}
