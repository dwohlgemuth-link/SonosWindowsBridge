namespace SonosWindowsBridge.Core.Topology;

/// <summary>Art der Bindung mehrerer physischer Geräte zu einem logischen Raum.</summary>
public enum BondType
{
    None,
    StereoPair,
    HomeTheater
}

/// <summary>Ein physisches Sonos-Gerät (Lautsprecher, Sub, Surround-Satellit).</summary>
public sealed record SonosDevice(
    string Uuid,
    string IpAddress,
    int Port,
    string ZoneName,
    Uri Location,
    bool IsInvisible,
    bool IsSatellite,
    string? ChannelMapSet,
    string? HtSatChanMapSet,
    string? SoftwareVersion);

/// <summary>Ein logischer Raum. Gebundene Geräte (Stereopaar, Sub, Surrounds) bilden ein Ziel.</summary>
public sealed record SonosRoom(
    string Name,
    SonosDevice Primary,
    IReadOnlyList<SonosDevice> BondedDevices,
    BondType Bond)
{
    public string Uuid => Primary.Uuid;

    public IEnumerable<SonosDevice> AllDevices => BondedDevices.Prepend(Primary);

    public bool ContainsDevice(string uuid) =>
        AllDevices.Any(d => string.Equals(d.Uuid, uuid, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Eine Gruppe aus einem oder mehreren Räumen mit gemeinsamem Koordinator.</summary>
public sealed record SonosGroup(
    string Id,
    string CoordinatorUuid,
    IReadOnlyList<SonosRoom> Rooms)
{
    public SonosRoom? CoordinatorRoom =>
        Rooms.FirstOrDefault(r => r.ContainsDevice(CoordinatorUuid));

    public bool IsStandalone => Rooms.Count == 1;

    public string DisplayName => string.Join(" + ", Rooms.Select(r => r.Name));
}

/// <summary>Momentaufnahme der gesamten Household-Topologie.</summary>
public sealed record SonosTopology(
    IReadOnlyList<SonosGroup> Groups,
    DateTimeOffset RetrievedAt)
{
    public IEnumerable<SonosRoom> AllRooms => Groups.SelectMany(g => g.Rooms);
}
