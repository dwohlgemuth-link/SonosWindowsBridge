using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace SonosWindowsBridge.App.Services;

/// <summary>Ein Release auf GitHub; die Adressen sind bereits geprüft.</summary>
public sealed record ReleaseInfo(
    string Tag, Version Version, string Notes, Uri Page, ReleaseAsset? Setup, ReleaseAsset? Portable)
{
    /// <summary>Kennung der veröffentlichten Dateien; ändert sich, wenn sie neu hochgeladen werden.</summary>
    public string Build =>
        Setup?.Sha256 ?? Portable?.Sha256 ?? Setup?.UpdatedAt ?? Portable?.UpdatedAt ?? string.Empty;
}

public sealed record ReleaseAsset(string Name, Uri Url, string? Sha256, string? UpdatedAt);

/// <summary>Fragt das neueste Release ab und lädt auf Wunsch den Installer.</summary>
public sealed class UpdateService : IDisposable
{
    private const string Repository = "dwohlgemuth-link/SonosWindowsBridge";
    private const string DownloadFolder = "SonosWindowsBridge-Update";
    private const string SetupHashFile = "setup.sha256";
    private static readonly Uri Releases = new($"https://api.github.com/repos/{Repository}/releases/");
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(15);

    private readonly HttpClient _http = new() { Timeout = Timeout.InfiniteTimeSpan };

    public UpdateService()
    {
        _http.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("SonosWindowsBridge", CurrentVersion.ToString()));
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    public static Version CurrentVersion { get; } = Normalize(typeof(UpdateService).Assembly.GetName().Version!);

    /// <summary>Commit, aus dem diese App gebaut wurde; <c>null</c> bei einem Build ohne Git.</summary>
    private static string? BuildCommit { get; } =
        typeof(UpdateService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion.Split('+') is [_, var commit] ? commit : null;

    /// <summary>Der Installer legt seinen Uninstaller neben die App; die portable Version hat keinen.</summary>
    public static bool IsInstalled => File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));

    /// <summary>Das Release zum Tag, ohne Tag das neueste; <c>null</c>, wenn es keines gibt.</summary>
    public async Task<ReleaseInfo?> GetReleaseAsync(string? tag = null)
    {
        var address = new Uri(Releases, tag is null ? "latest" : $"tags/{Uri.EscapeDataString(tag)}");
        using var timeout = new CancellationTokenSource(CheckTimeout);
        using var response = await _http.GetAsync(address, timeout.Token);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
        return Parse(json.RootElement)
            ?? throw new JsonException("Release ohne gültige Versionsnummer oder Adresse.");
    }

    /// <summary>
    /// Wurde dieselbe Version neu veröffentlicht? Installierte Kopien vergleichen die Prüfsumme ihres Installers
    /// mit der des Release, alle anderen den Commit ihres Builds mit dem des Tags.
    /// </summary>
    public async Task<bool> IsRebuiltAsync(ReleaseInfo release)
    {
        ArgumentNullException.ThrowIfNull(release);
        if (release.Version != CurrentVersion)
        {
            return false;
        }

        if (release.Setup?.Sha256 is { } published && ReadSetupHash() is { } installed)
        {
            return !installed.Equals(published, StringComparison.OrdinalIgnoreCase);
        }

        return BuildCommit is { } local
            && await GetCommitAsync(release.Tag) is { } remote
            && !local.Equals(remote, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Lädt den Installer in einen neuen Ordner unter %TEMP%, prüft ihn und startet ihn.</summary>
    public async Task InstallAsync(ReleaseAsset setup, IProgress<double> progress)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(progress);

        var root = Path.Combine(Path.GetTempPath(), DownloadFolder);
        RemoveOldDownloads(root);
        var folder = Directory.CreateDirectory(Path.Combine(root, Guid.NewGuid().ToString("N"))).FullName;
        var file = Path.Combine(folder, Path.GetFileName(setup.Name));

        using var timeout = new CancellationTokenSource(DownloadTimeout);
        using (var response = await _http.GetAsync(setup.Url, HttpCompletionOption.ResponseHeadersRead, timeout.Token))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength;
            await using var source = await response.Content.ReadAsStreamAsync(timeout.Token);
            await using var target = new FileStream(file, FileMode.CreateNew, FileAccess.Write);

            var buffer = new byte[81920];
            long done = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, timeout.Token)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
                done += read;
                if (total > 0)
                {
                    progress.Report(100.0 * done / total.Value);
                }
            }

            if (total is { } expected && done != expected)
            {
                throw new IOException(Loc.Get("Update_Damaged"));
            }
        }

        // Bis zum Start offen halten: so kann die geprüfte Datei nicht mehr ausgetauscht werden.
        await using var locked = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (setup.Sha256 is { } hash
            && !hash.Equals(Convert.ToHexString(await SHA256.HashDataAsync(locked)), StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException(Loc.Get("Update_Damaged"));
        }

        // Der Installer beendet diese App selbst über --quit und startet sie danach neu.
        using var process = Process.Start(new ProcessStartInfo(file, "/SILENT /SUPPRESSMSGBOXES /NORESTART /RELAUNCH=1")
        {
            UseShellExecute = true
        });
    }

    public void Dispose() => _http.Dispose();

    /// <summary>Vom Installer neben die App geschrieben; die portable Version hat die Datei nicht.</summary>
    private static string? ReadSetupHash()
    {
        try
        {
            var file = Path.Combine(AppContext.BaseDirectory, SetupHashFile);
            return File.Exists(file) && File.ReadAllText(file).Trim() is { Length: 64 } hash ? hash : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary><c>null</c>, wenn GitHub den Commit des Tags nicht nennt.</summary>
    private async Task<string?> GetCommitAsync(string tag)
    {
        using var timeout = new CancellationTokenSource(CheckTimeout);
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            new Uri($"https://api.github.com/repos/{Repository}/commits/{Uri.EscapeDataString(tag)}"));
        request.Headers.Accept.ParseAdd("application/vnd.github.sha");
        using var response = await _http.SendAsync(request, timeout.Token);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var sha = (await response.Content.ReadAsStringAsync(timeout.Token)).Trim();
        return sha.Length == 40 ? sha : null;
    }

    private static void RemoveOldDownloads(string root)
    {
        try
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Noch in Benutzung: beim nächsten Update erneut versuchen.
        }
    }

    private static ReleaseInfo? Parse(JsonElement release)
    {
        if (release.ValueKind != JsonValueKind.Object
            || Text(release, "tag_name") is not { } tag
            || !Version.TryParse(tag.TrimStart('v', 'V').Split('-', '+')[0], out var version)
            || Trusted(Text(release, "html_url")) is not { } page)
        {
            return null;
        }

        var assets = new List<ReleaseAsset>();
        if (release.TryGetProperty("assets", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in list.EnumerateArray())
            {
                if (Text(item, "name") is { } name && Trusted(Text(item, "browser_download_url")) is { } url)
                {
                    var digest = Text(item, "digest");
                    assets.Add(new ReleaseAsset(
                        name, url, digest?.StartsWith("sha256:", StringComparison.Ordinal) == true ? digest[7..] : null,
                        Text(item, "updated_at")));
                }
            }
        }

        ReleaseAsset? Find(string suffix) =>
            assets.FirstOrDefault(a => a.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));

        return new ReleaseInfo(
            tag, Normalize(version), Text(release, "body")?.Trim() ?? string.Empty, page,
            Find("-Setup.exe"), Find("-win-x64-portable.zip"));
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>Nur Adressen des eigenen Repositorys über HTTPS.</summary>
    private static Uri? Trusted(string? address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
        && uri.Host == "github.com"
        && uri.AbsolutePath.StartsWith($"/{Repository}/", StringComparison.OrdinalIgnoreCase)
            ? uri
            : null;

    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));
}
