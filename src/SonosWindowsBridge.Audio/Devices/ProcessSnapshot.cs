using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.System.Diagnostics.ToolHelp;

namespace SonosWindowsBridge.Audio.Devices;

/// <summary>Momentaufnahme aller Prozesse mit Eltern-Beziehung.</summary>
internal sealed class ProcessSnapshot
{
    private readonly Dictionary<int, (int Parent, string Name)> _processes;

    internal ProcessSnapshot(Dictionary<int, (int Parent, string Name)> processes) => _processes = processes;

    public static ProcessSnapshot Capture()
    {
        var processes = new Dictionary<int, (int, string)>();
        using var handle = PInvoke.CreateToolhelp32Snapshot_SafeHandle(
            CREATE_TOOLHELP_SNAPSHOT_FLAGS.TH32CS_SNAPPROCESS, 0);

        var entry = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
        for (bool more = PInvoke.Process32FirstW(handle, ref entry);
             more;
             more = PInvoke.Process32NextW(handle, ref entry))
        {
            processes[(int)entry.th32ProcessID] =
                ((int)entry.th32ParentProcessID, Normalize(entry.szExeFile.ToString()));
        }

        return new ProcessSnapshot(processes);
    }

    /// <summary>Vergleichsform eines App-Namens: ohne ".exe".</summary>
    public static string Normalize(string name)
    {
        var end = name.IndexOf('\0', StringComparison.Ordinal);
        var trimmed = (end >= 0 ? name[..end] : name).Trim();
        return trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? trimmed[..^4] : trimmed;
    }

    public string? NameOf(int pid) => _processes.TryGetValue(pid, out var p) ? p.Name : null;

    public IEnumerable<int> FindByName(IReadOnlySet<string> names) =>
        _processes.Where(p => names.Contains(p.Value.Name)).Select(p => p.Key);

    /// <summary>Oberster Vorfahre mit gleichem Namen (z. B. Hauptprozess eines Browsers).</summary>
    public int AppRoot(int pid)
    {
        var name = NameOf(pid);
        var visited = new HashSet<int> { pid };

        while (_processes.TryGetValue(pid, out var process)
               && string.Equals(NameOf(process.Parent), name, StringComparison.OrdinalIgnoreCase)
               && visited.Add(process.Parent))
        {
            pid = process.Parent;
        }

        return pid;
    }

    public bool IsDescendant(int pid, int ancestor)
    {
        var visited = new HashSet<int> { pid };

        while (_processes.TryGetValue(pid, out var process) && visited.Add(process.Parent))
        {
            if (process.Parent == ancestor)
            {
                return true;
            }

            pid = process.Parent;
        }

        return false;
    }
}
