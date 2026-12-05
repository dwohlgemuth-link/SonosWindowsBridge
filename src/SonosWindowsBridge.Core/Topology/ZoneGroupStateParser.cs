using System.Xml.Linq;

namespace SonosWindowsBridge.Core.Topology;

/// <summary>
/// Parst das ZoneGroupState-XML (Antwort von ZoneGroupTopology#GetZoneGroupState)
/// in logische Gruppen und Räume.
/// </summary>
public static class ZoneGroupStateParser
{
    public static SonosTopology Parse(string zoneGroupStateXml, DateTimeOffset? retrievedAt = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zoneGroupStateXml);

        var document = XDocument.Parse(zoneGroupStateXml);
        var groups = new List<SonosGroup>();

        foreach (var groupElement in document.Descendants().Where(e => e.Name.LocalName == "ZoneGroup"))
        {
            var coordinatorUuid = (string?)groupElement.Attribute("Coordinator") ?? string.Empty;
            var id = (string?)groupElement.Attribute("ID") ?? coordinatorUuid;

            var memberElements = groupElement.Elements()
                .Where(e => e.Name.LocalName == "ZoneGroupMember")
                .ToList();

            var rooms = BuildRooms(memberElements);
            if (rooms.Count > 0)
            {
                groups.Add(new SonosGroup(id, coordinatorUuid, rooms));
            }
        }

        return new SonosTopology(groups, retrievedAt ?? DateTimeOffset.UtcNow);
    }

    private static List<SonosRoom> BuildRooms(List<XElement> memberElements)
    {
        var visible = new List<(XElement Element, SonosDevice Device)>();
        var invisible = new List<SonosDevice>();

        foreach (var element in memberElements)
        {
            var device = ParseDevice(element, isSatellite: false);
            if (device is null)
            {
                continue;
            }

            if (device.IsInvisible)
            {
                invisible.Add(device);
            }
            else
            {
                visible.Add((element, device));
            }
        }

        // Sonderfall: Gruppe enthält nur unsichtbare Mitglieder -> erstes Gerät als Primary verwenden.
        if (visible.Count == 0 && invisible.Count > 0)
        {
            var promoted = invisible[0];
            invisible.RemoveAt(0);
            var element = memberElements.First(e => string.Equals((string?)e.Attribute("UUID"), promoted.Uuid, StringComparison.OrdinalIgnoreCase));
            visible.Add((element, promoted));
        }

        var rooms = new List<SonosRoom>();
        foreach (var (element, primary) in visible)
        {
            var bonded = new List<SonosDevice>();

            foreach (var satelliteElement in element.Elements().Where(e => e.Name.LocalName == "Satellite"))
            {
                var satellite = ParseDevice(satelliteElement, isSatellite: true);
                if (satellite is not null)
                {
                    bonded.Add(satellite);
                }
            }

            bonded.AddRange(invisible.Where(d =>
                string.Equals(d.ZoneName, primary.ZoneName, StringComparison.Ordinal)));

            rooms.Add(new SonosRoom(primary.ZoneName, primary, bonded, Classify(primary, bonded)));
        }

        return rooms;
    }

    private static BondType Classify(SonosDevice primary, List<SonosDevice> bonded)
    {
        if (bonded.Count == 0)
        {
            return BondType.None;
        }

        if (!string.IsNullOrEmpty(primary.HtSatChanMapSet) || bonded.Any(b => b.IsSatellite))
        {
            return BondType.HomeTheater;
        }

        return BondType.StereoPair;
    }

    private static SonosDevice? ParseDevice(XElement element, bool isSatellite)
    {
        var uuid = (string?)element.Attribute("UUID");
        var location = (string?)element.Attribute("Location");

        if (string.IsNullOrWhiteSpace(uuid)
            || string.IsNullOrWhiteSpace(location)
            || !Uri.TryCreate(location, UriKind.Absolute, out var locationUri))
        {
            return null;
        }

        var zoneName = (string?)element.Attribute("ZoneName");
        if (string.IsNullOrWhiteSpace(zoneName))
        {
            zoneName = uuid;
        }

        return new SonosDevice(
            Uuid: uuid,
            IpAddress: locationUri.Host,
            Port: locationUri.Port,
            ZoneName: zoneName,
            Location: locationUri,
            IsInvisible: string.Equals((string?)element.Attribute("Invisible"), "1", StringComparison.Ordinal),
            IsSatellite: isSatellite,
            ChannelMapSet: (string?)element.Attribute("ChannelMapSet"),
            HtSatChanMapSet: (string?)element.Attribute("HTSatChanMapSet"),
            SoftwareVersion: (string?)element.Attribute("SoftwareVersion"));
    }
}
