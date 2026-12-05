using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace SonosWindowsBridge.Streaming.Network;

public enum FirewallStatus
{
    /// <summary>Eingehende Verbindungen sind erlaubt (oder die Firewall ist aus).</summary>
    Allowed,

    /// <summary>Keine passende Regel.</summary>
    Missing,

    /// <summary>Eine Blockregel für dieses Programm hat Vorrang.</summary>
    Blocked,

    /// <summary>Ein aktives öffentliches Netzwerk ist von keiner Regel abgedeckt.</summary>
    PublicNetwork,

    /// <summary>Die Firewall-Einstellungen ließen sich nicht lesen.</summary>
    Unknown
}

/// <summary>Eingehende Windows-Firewall-Regel für den Streaming-Port. Lesen braucht keine Adminrechte.</summary>
public static class FirewallRule
{
    private const string RuleName = "SonosWindowsBridge";
    private const int ProtocolTcp = 6;
    private const int ProtocolAny = 256;
    private const int DirectionIn = 1;
    private const int ActionBlock = 0;
    private const int ProfileDomain = 1;
    private const int ProfilePrivate = 2;
    private const int ProfilePublic = 4;
    private const int ElevationCancelled = 1223;

    public static FirewallStatus Check(int port, string programPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(programPath);

        try
        {
            var type = Type.GetTypeFromProgID("HNetCfg.FwPolicy2", throwOnError: true)!;
            dynamic policy = Activator.CreateInstance(type)!;
            int current = policy.CurrentProfileTypes;

            // Windows führt je Adapter ein Profil: jedes aktive muss erlaubt sein, nicht nur irgendeines
            // (sonst zählt z. B. ein privater VPN-Adapter, während das LAN als öffentlich gilt).
            var required = new[] { ProfileDomain, ProfilePrivate, ProfilePublic }
                .Where(p => (current & p) != 0 && (bool)policy.FirewallEnabled[p])
                .Aggregate(0, (mask, p) => mask | p);
            if (required == 0)
            {
                return FirewallStatus.Allowed;
            }

            var covered = 0;

            foreach (dynamic rule in policy.Rules)
            {
                if (!(bool)rule.Enabled || (int)rule.Direction != DirectionIn
                    || (int)rule.Protocol is not (ProtocolTcp or ProtocolAny)
                    || !string.IsNullOrEmpty((string?)rule.ServiceName))
                {
                    continue;
                }

                var program = (string?)rule.ApplicationName;
                var ports = (string?)rule.LocalPorts;
                var ownProgram = !string.IsNullOrEmpty(program) && string.Equals(
                    Environment.ExpandEnvironmentVariables(program), programPath, StringComparison.OrdinalIgnoreCase);

                // Ohne Programmbindung zählt nur eine Regel, die den Port ausdrücklich nennt.
                var matches = ownProgram
                    ? ContainsPort(ports, port, anyMatches: true)
                    : string.IsNullOrEmpty(program) && ContainsPort(ports, port, anyMatches: false);
                if (!matches)
                {
                    continue;
                }

                var profiles = (int)rule.Profiles;
                if ((int)rule.Action != ActionBlock)
                {
                    covered |= profiles;
                }
                else if ((profiles & required) != 0)
                {
                    return FirewallStatus.Blocked;
                }
            }

            var missing = required & ~covered;
            return missing == 0 ? FirewallStatus.Allowed
                : missing == ProfilePublic && covered != 0 ? FirewallStatus.PublicNetwork
                : FirewallStatus.Missing;
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidCastException
            or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            return FirewallStatus.Unknown;
        }
    }

    /// <summary>
    /// Richtet die Regel mit UAC-Abfrage ein und ersetzt vorhandene Regeln gleichen Namens sowie eingehende
    /// Regeln dieses Programms. Sie gilt für alle Netzwerktypen, weil Windows Heimnetze oft als öffentlich
    /// einstuft, lässt aber nur das lokale Subnetz zu. Falsch, wenn der Nutzer ablehnt oder netsh scheitert.
    /// </summary>
    public static async Task<bool> AddAsync(int port, string programPath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(programPath);
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);

        // '%' würde cmd als Variable auflösen, '"' die Quotierung verlassen.
        if (programPath.AsSpan().IndexOfAny('%', '"') >= 0)
        {
            throw new ArgumentException("Programmpfad enthält unzulässige Zeichen.", nameof(programPath));
        }

        var netsh = Path.Combine(Environment.SystemDirectory, "netsh.exe");
        var portText = port.ToString(CultureInfo.InvariantCulture);
        var deleteNamed = $"\"{netsh}\" advfirewall firewall delete rule name=\"{RuleName}\" dir=in";
        var deleteProgram = $"\"{netsh}\" advfirewall firewall delete rule name=all dir=in program=\"{programPath}\"";
        var add = $"\"{netsh}\" advfirewall firewall add rule name=\"{RuleName}\" dir=in action=allow protocol=TCP "
            + $"localport={portText} program=\"{programPath}\" profile=any remoteip=localsubnet";

        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            // delete scheitert, wenn es nichts zu löschen gibt; entscheidend ist das Ergebnis von add.
            Arguments = $"/s /c \"{deleteNamed} & {deleteProgram} & {add}\"",
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden
        };

        try
        {
            using var process = Process.Start(start);
            if (process is null)
            {
                return false;
            }

            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return process.ExitCode == 0;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ElevationCancelled)
        {
            return false;
        }
    }

    private static bool ContainsPort(string? ports, int port, bool anyMatches)
    {
        if (string.IsNullOrEmpty(ports) || ports == "*")
        {
            return anyMatches;
        }

        return ports.Split(',', StringSplitOptions.TrimEntries).Any(entry =>
        {
            var range = entry.Split('-');
            return int.TryParse(range[0], NumberStyles.None, CultureInfo.InvariantCulture, out var first)
                && int.TryParse(range[^1], NumberStyles.None, CultureInfo.InvariantCulture, out var last)
                && port >= first && port <= last;
        });
    }
}
