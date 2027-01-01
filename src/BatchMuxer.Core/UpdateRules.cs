using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace BatchMuxer.Core;

/// <summary>A semantic version (major.minor.patch with an optional prerelease), as used by version.txt and release asset names.</summary>
public sealed partial class AppVersion : IComparable<AppVersion>
{
    private AppVersion(int major, int minor, int patch, string[] preRelease)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        PreRelease = preRelease;
    }

    public int Major { get; }
    public int Minor { get; }
    public int Patch { get; }

    /// <summary>Dot-separated prerelease identifiers (e.g. "beta", "1"); empty for a stable release.</summary>
    public IReadOnlyList<string> PreRelease { get; }

    public bool IsPreRelease => PreRelease.Count > 0;

    [GeneratedRegex(@"\Av?(?<maj>0|[1-9]\d*)\.(?<min>0|[1-9]\d*)\.(?<pat>0|[1-9]\d*)(?:-(?<pre>[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?(?:\+[0-9A-Za-z.-]+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    /// <summary>Parses "1.2.3", "v1.2.3", "0.1.0-beta.1" or "1.0.0+commit". Build metadata after '+' is ignored.</summary>
    public static bool TryParse(string? text, out AppVersion? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var match = Pattern().Match(text.Trim());
        if (!match.Success
            || !int.TryParse(match.Groups["maj"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var major)
            || !int.TryParse(match.Groups["min"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var minor)
            || !int.TryParse(match.Groups["pat"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var patch))
        {
            return false;
        }

        var pre = match.Groups["pre"].Success ? match.Groups["pre"].Value.Split('.') : [];
        version = new AppVersion(major, minor, patch, pre);
        return true;
    }

    /// <summary>Reads the version from version.txt content: the first non-empty line.</summary>
    public static bool TryParseVersionFile(string? content, out AppVersion? version)
    {
        version = null;
        if (content is null)
        {
            return false;
        }

        var line = content.TrimStart('\uFEFF').Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
        return TryParse(line, out version);
    }

    /// <summary>The normalized text used in asset names, e.g. "0.1.0-beta.1" (no leading "v", no build metadata).</summary>
    public override string ToString()
    {
        var core = string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.{Patch}");
        return IsPreRelease ? core + "-" + string.Join('.', PreRelease) : core;
    }

    /// <summary>SemVer precedence: numbers first; a prerelease is older than its release; prerelease identifiers compare numerically when both numeric, otherwise ordinal.</summary>
    public int CompareTo(AppVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        var c = Major.CompareTo(other.Major);
        if (c == 0) c = Minor.CompareTo(other.Minor);
        if (c == 0) c = Patch.CompareTo(other.Patch);
        if (c != 0)
        {
            return c;
        }

        if (!IsPreRelease || !other.IsPreRelease)
        {
            return IsPreRelease == other.IsPreRelease ? 0 : IsPreRelease ? -1 : 1;
        }

        for (var i = 0; i < Math.Min(PreRelease.Count, other.PreRelease.Count); i++)
        {
            c = CompareIdentifiers(PreRelease[i], other.PreRelease[i]);
            if (c != 0)
            {
                return c;
            }
        }

        return PreRelease.Count.CompareTo(other.PreRelease.Count);
    }

    private static int CompareIdentifiers(string a, string b)
    {
        var an = a.All(char.IsAsciiDigit);
        var bn = b.All(char.IsAsciiDigit);
        if (an && bn)
        {
            var c = a.Length.CompareTo(b.Length);
            return c != 0 ? c : string.CompareOrdinal(a, b);
        }

        if (an != bn)
        {
            return an ? -1 : 1;
        }

        return string.CompareOrdinal(a, b);
    }
}

public enum InstallMode
{
    Installed,
    Portable,
}

/// <summary>Update endpoints, trust rules, checksums, and install-mode detection for the in-app updater (fleet standard).</summary>
public static partial class UpdateRules
{
    /// <summary>Sent on every update request. The ping Worker only counts GET /version.txt requests whose User-Agent starts with this.</summary>
    public const string UserAgentProduct = "BatchMuxer";

    public const string WorkerVersionUrl = "https://batchmuxer-update-pings.dataspike.workers.dev/version.txt";
    public const string ReleaseBaseUrl = "https://github.com/arostad/BatchMuxer/releases/download/latest/";
    public const string GitHubVersionUrl = ReleaseBaseUrl + "version.txt";
    public const string PortableAssetName = "BatchMuxer-Portable.exe";
    public const string SkipUpdatePingEnvVar = "BATCHMUXER_SKIP_UPDATE_PING";

    /// <summary>Fleet-standard About dialog privacy disclaimer (Standards v0.1.70).</summary>
    public const string PrivacyDisclaimer =
        "Each update check sends one anonymous request to the BatchMuxer update server. "
        + "The server counts only the country and region the request came from, which gives me a rough idea of the app\u2019s popularity (or lack thereof). "
        + "Your IP address is never stored. "
        + "To avoid counting repeat checks, the server keeps a one-way scrambled code for up to one day, then deletes it. "
        + "No cookies, telemetry, or lasting identifiers are used.";

    /// <summary>Query marker for a check that the update server serves but does not count.</summary>
    public const string NotCountedQuery = "count=0";

    /// <summary>The local calendar date key stored as the last counted check (yyyy-MM-dd).</summary>
    public static string LocalDateKey(DateTime localNow) =>
        localNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>
    /// Once-a-day counting: true when this check is the first of the local day. A missing, unreadable,
    /// or different saved date means the check is counted.
    /// </summary>
    public static bool IsCountedCheck(string? lastCountedLocalDate, DateTime localNow)
    {
        var saved = lastCountedLocalDate?.Trim();
        if (string.IsNullOrEmpty(saved)
            || !DateTime.TryParseExact(saved, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            return true;
        }

        return !string.Equals(saved, LocalDateKey(localNow), StringComparison.Ordinal);
    }

    /// <summary>Worker version URL for a counted check, or with count=0 for a later check on the same local day.</summary>
    public static string WorkerCheckUrl(bool counted) =>
        counted ? WorkerVersionUrl : WorkerVersionUrl + "?" + NotCountedQuery;

    /// <summary>Returns true when BATCHMUXER_SKIP_UPDATE_PING=1 (or true/yes), used by automated tests and CI runs.</summary>
    public static bool ShouldSkipUpdatePing(Func<string, string?>? getEnv = null)
    {
        var value = (getEnv ?? Environment.GetEnvironmentVariable)(SkipUpdatePingEnvVar)?.Trim();
        return string.Equals(value, "1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "yes", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Inno Setup AppId of the per-user installer; its uninstall key is this plus "_is1".</summary>
    public const string InstallerAppId = "{3307BDB6-8867-4944-BB9A-BB3A950D7F9B}";

    public const long MinAssetBytes = 1L * 1024 * 1024;
    public const long MaxAssetBytes = 500L * 1024 * 1024;
    public const int MaxRedirects = 5;

    public static readonly IReadOnlySet<string> TrustedHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "batchmuxer-update-pings.dataspike.workers.dev",
        "github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
    };

    public static string UserAgent(string? version) =>
        string.IsNullOrWhiteSpace(version) ? UserAgentProduct : UserAgentProduct + "/" + version.Trim();

    /// <summary>HTTPS only, exact host allowlist, no userinfo.</summary>
    public static bool IsTrustedUri(Uri? uri) =>
        uri is not null
        && uri.IsAbsoluteUri
        && string.IsNullOrEmpty(uri.UserInfo)
        && ((string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
             && TrustedHosts.Contains(uri.IdnHost))
            || (LocalUpdateBaseUrl() is not null
                && string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                && uri.IsLoopback));

    /// <summary>Cache-busting query so neither the Worker cache nor a proxy serves a stale version.</summary>
    public static string CacheBust(string url, long unixMilliseconds) =>
        url + (url.Contains('?') ? "&" : "?") + "t=" + unixMilliseconds.ToString(CultureInfo.InvariantCulture);

    public static string InstallerAssetName(AppVersion version) => "BatchMuxer-Installer-v" + version + ".exe";

    public static string AssetName(InstallMode mode, AppVersion version) =>
        mode == InstallMode.Installed ? InstallerAssetName(version) : PortableAssetName;

    /// <summary>
    /// Dev-only local update source. When BATCHMUXER_UPDATE_BASE_URL is an http://127.0.0.1 or http://localhost URL,
    /// version checks and downloads use it instead of the Worker and GitHub. Ignored otherwise, so normal use is unchanged.
    /// </summary>
    public const string UpdateBaseUrlEnvVar = "BATCHMUXER_UPDATE_BASE_URL";

    public static string? LocalUpdateBaseUrl()
    {
        var value = Environment.GetEnvironmentVariable(UpdateBaseUrlEnvVar)?.Trim();
        if (string.IsNullOrEmpty(value) || !Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            return null;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            || !(uri.IsLoopback)
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return null;
        }

        var text = uri.AbsoluteUri;
        return text.EndsWith('/') ? text : text + "/";
    }

    public static string EffectiveReleaseBaseUrl => LocalUpdateBaseUrl() ?? ReleaseBaseUrl;

    public static string AssetUrl(InstallMode mode, AppVersion version) => EffectiveReleaseBaseUrl + AssetName(mode, version);

    public static string ChecksumUrl(InstallMode mode, AppVersion version) => AssetUrl(mode, version) + ".sha256";

    /// <summary>True when <paramref name="remote"/> is a strictly higher version than <paramref name="current"/>.</summary>
    public static bool IsNewer(string? remote, string? current)
    {
        if (!AppVersion.TryParse(remote, out var r) || r is null)
        {
            return false;
        }

        if (!AppVersion.TryParse(current, out var c) || c is null)
        {
            return true;
        }

        return r.CompareTo(c) > 0;
    }

    [GeneratedRegex(@"\A(?<hash>[0-9a-fA-F]{64})(?:[ \t]+\*?(?<name>[^\r\n]+?))?[ \t]*(?:\r?\n)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex ChecksumPattern();

    /// <summary>Parses a sha256sum sidecar ("&lt;hash&gt;  &lt;filename&gt;"). When the sidecar names a file, it must be <paramref name="expectedFileName"/>.</summary>
    public static bool TryParseChecksum(string? text, string? expectedFileName, out string hash)
    {
        hash = string.Empty;
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var match = ChecksumPattern().Match(text.TrimStart('\uFEFF'));
        if (!match.Success)
        {
            return false;
        }

        if (expectedFileName is not null && match.Groups["name"].Success
            && !string.Equals(match.Groups["name"].Value.Trim(), expectedFileName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        hash = match.Groups["hash"].Value.ToLowerInvariant();
        return true;
    }

    public static string Sha256File(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    public static bool FileMatchesHash(string path, string expectedHash) =>
        File.Exists(path) && string.Equals(Sha256File(path), expectedHash, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Installed = the Inno Setup uninstaller sits next to the exe, or this user's uninstall key for our AppId points at the exe's folder.
    /// Everything else (BatchMuxer-Portable.exe, a renamed download, a loose exe) is portable.
    /// </summary>
    public static InstallMode DetectInstallMode(string exePath, Func<string?> readUninstallInstallLocation)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(exePath));
        if (string.IsNullOrEmpty(dir))
        {
            return InstallMode.Portable;
        }

        if (File.Exists(Path.Combine(dir, "unins000.exe")))
        {
            return InstallMode.Installed;
        }

        string? location;
        try
        {
            location = readUninstallInstallLocation();
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            location = null;
        }

        if (!string.IsNullOrWhiteSpace(location))
        {
            try
            {
                var a = Path.TrimEndingDirectorySeparator(Path.GetFullPath(location.Trim().Trim('"')));
                var b = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
                if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
                {
                    return InstallMode.Installed;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
            }
        }

        return InstallMode.Portable;
    }

    public static string? ReadUninstallInstallLocation()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + InstallerAppId + "_is1");
        return key?.GetValue("InstallLocation") as string;
    }
}

public sealed record UpdateCheckResult(AppVersion? RemoteVersion, string? RemoteText, bool IsNewer, string? Error, string? Source)
{
    public bool Succeeded => RemoteVersion is not null && Error is null;
}

/// <summary>HTTPS client for update checks and downloads: manual redirects, every hop checked against the allowlist.</summary>
public sealed class UpdateClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly string _userAgent;

    public UpdateClient(string? currentVersion, HttpMessageHandler? handler = null)
    {
        handler ??= new HttpClientHandler { AllowAutoRedirect = false, UseProxy = true, Proxy = HttpClient.DefaultProxy };
        if (handler is HttpClientHandler h)
        {
            h.AllowAutoRedirect = false;
        }

        _http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(15) };
        _userAgent = UpdateRules.UserAgent(currentVersion);
    }

    /// <summary>User-Agent this client sends (exposed for tests).</summary>
    public string UserAgent => _userAgent;

    public void Dispose() => _http.Dispose();

    /// <summary>Once-a-day counting state kept in app settings: the local date of the last counted check.</summary>
    public sealed class UpdateCountState
    {
        public required Func<string?> GetLastCountedLocalDate { get; init; }
        public required Action<string> RecordCountedLocalDate { get; init; }
        public Func<DateTime> LocalNow { get; init; } = static () => DateTime.Now;
    }

    /// <summary>Worker first (this GET is the anonymous usage ping), then GitHub Releases. Every check is counted.</summary>
    public Task<UpdateCheckResult> CheckAsync(string? currentVersion, CancellationToken cancellationToken = default) =>
        CheckAsync(currentVersion, null, cancellationToken);

    /// <summary>
    /// Worker first, then GitHub Releases. With <paramref name="countState"/>, only the first check of each local
    /// day is a counted check; later checks that day add count=0. The date is recorded only after a successful
    /// Worker response to a counted check. Without it, the check is counted.
    /// </summary>
    public async Task<UpdateCheckResult> CheckAsync(string? currentVersion, UpdateCountState? countState, CancellationToken cancellationToken = default)
    {
        var now = countState?.LocalNow() ?? DateTime.Now;
        var counted = countState is null || UpdateRules.IsCountedCheck(countState.GetLastCountedLocalDate(), now);
        var workerUrl = UpdateRules.WorkerCheckUrl(counted);
        string? lastError = null;
        var sources = UpdateRules.LocalUpdateBaseUrl() is { } localBase
            ? new[] { (localBase + "version.txt", "local test server") }
            : new[] { (workerUrl, "update server"), (UpdateRules.GitHubVersionUrl, "GitHub Releases") };
        foreach (var (url, source) in sources)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(15));
                var text = await ReadSmallTextAsync(url, 1024, timeout.Token).ConfigureAwait(false);
                if (AppVersion.TryParseVersionFile(text, out var remote) && remote is not null)
                {
                    if (counted && countState is not null && source == "update server")
                    {
                        countState.RecordCountedLocalDate(UpdateRules.LocalDateKey(now));
                    }

                    return new UpdateCheckResult(remote, remote.ToString(), UpdateRules.IsNewer(remote.ToString(), currentVersion), null, source);
                }

                lastError = "The update server returned an unreadable version.";
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or InvalidOperationException)
            {
                lastError = Describe(ex);
            }
        }

        return new UpdateCheckResult(null, null, false, lastError ?? "Could not check for updates.", null);
    }

    public async Task<string> ReadSmallTextAsync(string url, int maxChars, CancellationToken cancellationToken)
    {
        using var response = await GetTrustedAsync(url, cancellationToken).ConfigureAwait(false);
        EnsureSuccess(response);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var buffer = new char[maxChars + 1];
        var count = await reader.ReadBlockAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false);
        if (count > maxChars)
        {
            throw new InvalidOperationException("The update server response was unexpectedly large.");
        }

        return new string(buffer, 0, count);
    }

    /// <summary>Downloads to <paramref name="destination"/> (created new), enforcing the size bounds.</summary>
    public async Task DownloadAsync(string url, string destination, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        using var response = await GetTrustedAsync(url, cancellationToken).ConfigureAwait(false);
        EnsureSuccess(response);
        var length = response.Content.Headers.ContentLength;
        if (length is > UpdateRules.MaxAssetBytes)
        {
            throw new InvalidOperationException("The update download was unexpectedly large.");
        }

        await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
        await using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            var buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                total += read;
                if (total > UpdateRules.MaxAssetBytes)
                {
                    throw new InvalidOperationException("The update download was unexpectedly large.");
                }

                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                if (length is > 0)
                {
                    progress?.Report((double)total / length.Value);
                }
            }
        }

        if (new FileInfo(destination).Length < UpdateRules.MinAssetBytes)
        {
            throw new InvalidOperationException("The update download was incomplete.");
        }
    }

    private async Task<HttpResponseMessage> GetTrustedAsync(string url, CancellationToken cancellationToken)
    {
        var current = new Uri(UpdateRules.CacheBust(url, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()), UriKind.Absolute);
        for (var redirect = 0; ; redirect++)
        {
            if (!UpdateRules.IsTrustedUri(current))
            {
                throw new HttpRequestException("The update request was directed to an untrusted location.");
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            request.Headers.TryAddWithoutValidation("User-Agent", _userAgent);
            request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true, NoStore = true };
            var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            var code = (int)response.StatusCode;
            if (code is not (301 or 302 or 303 or 307 or 308))
            {
                return response;
            }

            var location = response.Headers.Location;
            response.Dispose();
            if (location is null)
            {
                throw new HttpRequestException("The update redirect had no destination.");
            }

            if (redirect >= UpdateRules.MaxRedirects)
            {
                throw new HttpRequestException("The update request used too many redirects.");
            }

            current = location.IsAbsoluteUri ? location : new Uri(current, location);
        }
    }

    private static void EnsureSuccess(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                string.Create(CultureInfo.InvariantCulture, $"The server returned {(int)response.StatusCode} ({response.StatusCode})."),
                null,
                response.StatusCode);
        }
    }

    public static string Describe(Exception ex) => ex switch
    {
        OperationCanceledException => "The update server did not respond in time.",
        HttpRequestException { StatusCode: HttpStatusCode.NotFound } => "No published release was found.",
        HttpRequestException h when h.StatusCode is not null => h.Message,
        HttpRequestException => "Could not reach the update server. Check your internet connection.",
        _ => ex.Message,
    };
}

