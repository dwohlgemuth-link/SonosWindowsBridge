using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using SonosWindowsBridge.Core.Upnp;

namespace SonosWindowsBridge.App.Services;

/// <summary>
/// Eine Protokolldatei je Sitzung unter %AppData%\SonosWindowsBridge\logs; die letzten zehn bleiben.
/// Threadsicher; Schreibfehler werden verschluckt, damit das Protokoll nie die App stört.
/// </summary>
public sealed partial class SessionLog : IDisposable
{
    private const int KeptFiles = 10;
    private const int MaxCopyChars = 200_000;

    private readonly Lock _gate = new();
    private StreamWriter? _writer;

    public SessionLog()
    {
        Folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SonosWindowsBridge", "logs");
        FilePath = Path.Combine(
            Folder, $"session-{DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture)}.log");

        try
        {
            Directory.CreateDirectory(Folder);
            foreach (var old in Directory.GetFiles(Folder, "session-*.log")
                         .OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase)
                         .Skip(KeptFiles - 1))
            {
                File.Delete(old);
            }

            var stream = new FileStream(FilePath, FileMode.Create, FileAccess.Write, FileShare.Read);
            _writer = new StreamWriter(stream, Encoding.UTF8) { AutoFlush = true };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Ohne Protokolldatei weiterarbeiten.
        }

        var version = Assembly.GetExecutingAssembly().GetName().Version;
        Write($"Sonos Windows Bridge {version} · {Environment.OSVersion} · .NET {Environment.Version}");
    }

    public string Folder { get; }

    public string FilePath { get; }

    public void Write(string message)
    {
        lock (_gate)
        {
            try
            {
                _writer?.WriteLine(
                    $"{DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)}  {message}");
            }
            catch (IOException)
            {
                // Datenträger voll o. Ä.: Meldung verwerfen.
            }
        }
    }

    /// <summary>Protokolliert Steuerbefehle und Fehler; reine Abfragen ohne Fehler würden alles zudecken.</summary>
    public void Write(SoapCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        if (call.Error is null && call.Action.StartsWith("Get", StringComparison.Ordinal))
        {
            return;
        }

        var arguments = string.Join(", ", call.Arguments
            .Where(a => a.Key is not ("InstanceID" or "CurrentURIMetaData"))
            .Select(a => $"{a.Key}={StreamToken().Replace(a.Value, "/stream/…")}"));
        Write($"UPnP {call.Host} {call.Action}({arguments}): {call.Error ?? "OK"}");
    }

    /// <summary>Inhalt der laufenden Sitzung, bei sehr langen Protokollen das Ende.</summary>
    public string ReadAll()
    {
        using var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        var text = reader.ReadToEnd();
        return text.Length > MaxCopyChars ? text[^MaxCopyChars..] : text;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }

    [GeneratedRegex("/stream/[0-9a-f]{32}")]
    private static partial Regex StreamToken();
}
