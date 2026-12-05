using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Media.Audio;

namespace SonosWindowsBridge.Audio.Interop;

/// <summary>COM-Klassen, die erzeugt werden, aber nicht (vollständig) in den Win32-Metadaten stehen.</summary>
internal static class ComClasses
{
    private static readonly Guid MMDeviceEnumeratorId = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid ResamplerId = new("F447B69E-1884-4A7E-8055-346F74D6EDB3");
    private static readonly Guid AacEncoderId = new("93AF0C51-2275-45D2-A35B-F2BA21CAED00");
    private static readonly Guid PolicyConfigClientId = new("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9");

    public static IMMDeviceEnumerator CreateDeviceEnumerator() => (IMMDeviceEnumerator)Create(MMDeviceEnumeratorId);

    public static object CreateResampler() => Create(ResamplerId);

    public static object CreateAacEncoder() => Create(AacEncoderId);

    public static IPolicyConfig CreatePolicyConfig() => (IPolicyConfig)Create(PolicyConfigClientId);

    private static object Create(Guid clsid) =>
        Activator.CreateInstance(Type.GetTypeFromCLSID(clsid, throwOnError: true)!)!;
}

/// <summary>
/// Undokumentierte Schnittstelle zum Setzen des Standardgeräts. Nur SetDefaultEndpoint wird benutzt;
/// die übrigen Einträge halten die Reihenfolge der vtable ein.
/// </summary>
[ComImport]
[Guid("F8679F50-850A-41CF-9C72-430F290290C8")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPolicyConfig
{
    void Slot0();

    void Slot1();

    void Slot2();

    void Slot3();

    void Slot4();

    void Slot5();

    void Slot6();

    void Slot7();

    void Slot8();

    void Slot9();

    void SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, ERole role);
}

/// <summary>PROPVARIANT mit VT_BLOB, wie ActivateAudioInterfaceAsync sie erwartet.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct BlobPropVariant
{
    public ushort Type;
    public ushort Reserved1;
    public ushort Reserved2;
    public ushort Reserved3;
    public uint Size;
    public nint Data;
}

internal static class LoopbackActivationNative
{
    [DllImport("Mmdevapi.dll", ExactSpelling = true, PreserveSig = false)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern void ActivateAudioInterfaceAsync(
        [MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath,
        in Guid riid,
        nint activationParams,
        IActivateAudioInterfaceCompletionHandler completionHandler,
        out IActivateAudioInterfaceAsyncOperation operation);
}

/// <summary>Media-Foundation-Initialisierung für die Lebensdauer eines Objekts.</summary>
internal sealed class MediaFoundationSession : IDisposable
{
    public MediaFoundationSession() =>
        PInvoke.MFStartup(PInvoke.MF_VERSION, PInvoke.MFSTARTUP_LITE).ThrowOnFailure();

    public void Dispose() => PInvoke.MFShutdown().ThrowOnFailure();
}
