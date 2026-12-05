using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SonosWindowsBridge.Audio.Routing;

namespace SonosWindowsBridge.App.Interop;

/// <summary>Die wenigen Fensterfunktionen, die WinUI 3 nicht selbst anbietet.</summary>
internal static partial class NativeMethods
{
    private const uint WmEndSession = 0x0016;
    private const int ProcessPowerThrottling = 4;
    private const uint ThrottleExecutionSpeed = 0x1;
    private const uint ThrottleIgnoreTimerResolution = 0x4;

    public static double Scale(nint window) => GetDpiForWindow(window) / 96.0;

    public static (int X, int Y) CursorPosition() => GetCursorPos(out var point) ? (point.X, point.Y) : (0, 0);

    public static void BringToFront(nint window) => _ = SetForegroundWindow(window);

    /// <summary>
    /// Ohne Fenster im Vordergrund drosselt Windows 11 sonst Prozessor und Timerauflösung; das
    /// Echtzeit-Pacing des Streams würde stocken.
    /// </summary>
    public static unsafe void DisablePowerThrottling()
    {
        var state = new PowerThrottlingState
        {
            Version = 1,
            ControlMask = ThrottleExecutionSpeed | ThrottleIgnoreTimerResolution,
            StateMask = 0
        };
        _ = SetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling, &state, (uint)sizeof(PowerThrottlingState));
    }

    /// <summary>Setzt beim Abmelden oder Herunterfahren die PC-Stummschaltung zurück.</summary>
    public static unsafe void RestoreRoutingOnSessionEnd(nint window) =>
        _ = SetWindowSubclass(window, &SessionEndProc, 1, 0);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint SessionEndProc(nint window, uint message, nint wParam, nint lParam, nuint id, nuint data)
    {
        if (message == WmEndSession && wParam != 0)
        {
            try
            {
                AudioRouting.RestorePending();
            }
            catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException
                or InvalidOperationException or ArgumentException)
            {
                // Eine Ausnahme darf die native Grenze nicht überschreiten; der nächste Start stellt wieder her.
            }
        }

        return DefSubclassProc(window, message, wParam, lParam);
    }

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetDpiForWindow(nint window);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out Point point);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);

    [LibraryImport("comctl32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static unsafe partial int SetWindowSubclass(
        nint window,
        delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nuint, nuint, nint> procedure,
        nuint id,
        nuint data);

    [LibraryImport("comctl32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint DefSubclassProc(nint window, uint message, nint wParam, nint lParam);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static unsafe partial int SetProcessInformation(
        nint process,
        int informationClass,
        PowerThrottlingState* information,
        uint size);

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottlingState
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }
}
