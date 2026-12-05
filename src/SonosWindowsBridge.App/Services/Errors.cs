using System.ComponentModel;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Xml;
using SonosWindowsBridge.Core.Upnp;

namespace SonosWindowsBridge.App.Services;

internal static class Errors
{
    /// <summary>"Transition not available", z. B. Pause im HDMI-TV-Modus.</summary>
    private const int TransitionNotAvailable = 701;

    /// <summary>Fehler aus Netzwerk, Geräten und Dateisystem, die gemeldet statt weitergeworfen werden.</summary>
    public static bool IsExpected(Exception ex) =>
        ex is SonosUpnpException or HttpRequestException or TaskCanceledException or SocketException
            or COMException or InvalidOperationException or NotSupportedException or ArgumentException
            or TimeoutException or IOException or UnauthorizedAccessException or InvalidCastException
            or Win32Exception or XmlException;

    public static string Describe(Exception ex) => ex switch
    {
        SonosUpnpException { UpnpErrorCode: TransitionNotAvailable } => Loc.Get("Error_NotAvailable"),
        SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse } => Loc.Get("Error_PortInUse"),
        _ => ex.Message
    };
}
