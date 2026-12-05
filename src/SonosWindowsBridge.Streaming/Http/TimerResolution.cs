using System.Runtime.InteropServices;

namespace SonosWindowsBridge.Streaming.Http;

/// <summary>1-ms-Timerauflösung, solange gestreamt wird (sonst ca. 15,6 ms).</summary>
internal sealed partial class TimerResolution : IDisposable
{
    public TimerResolution() => _ = TimeBeginPeriod(1);

    public void Dispose() => _ = TimeEndPeriod(1);

    [LibraryImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint TimeBeginPeriod(uint period);

    [LibraryImport("winmm.dll", EntryPoint = "timeEndPeriod")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint TimeEndPeriod(uint period);
}
