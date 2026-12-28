using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace BatchMuxer.Core;

public enum MkvToolNixUpdateStatus
{
    Unknown,
    UpToDate,
    Outdated,
}

/// <summary>
/// Compares the installed mkvmerge version with the latest MKVToolNix release published at
/// <see cref="LatestReleaseUrl"/> (XML rooted at mkvtoolnix-releases, version in latest-source/version).
/// </summary>
public static class MkvToolNixUpdateChecker
{
    public const string LatestReleaseUrl = "https://mkvtoolnix.download/latest-release.xml";

    private static readonly Regex VersionPattern = new(@"\bv?(\d+(?:\.\d+){1,3})\b", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>Parses e.g. "mkvmerge v103.0 ('The Darkness') 64-bit" into 103.0. Null when no version is found.</summary>
    public static Version? ParseInstalledVersion(string? versionOutput)
    {
        if (string.IsNullOrWhiteSpace(versionOutput))
        {
            return null;
        }

        try
        {
            var m = VersionPattern.Match(versionOutput);
            return m.Success ? ParseVersion(m.Groups[1].Value) : null;
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    /// <summary>Reads latest-source/version from latest-release.xml. Null for malformed, empty, or unexpected XML.</summary>
    public static Version? ParseLatestReleaseXml(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml))
        {
            return null;
        }

        try
        {
            var doc = XDocument.Parse(xml.TrimStart('\uFEFF'));
            var text = doc.Root?.Element("latest-source")?.Element("version")?.Value;
            return string.IsNullOrWhiteSpace(text) ? null : ParseVersion(text.Trim().TrimStart('v'));
        }
        catch (XmlException)
        {
            return null;
        }
    }

    public static MkvToolNixUpdateStatus Compare(Version? installed, Version? latest)
    {
        if (installed is null || latest is null)
        {
            return MkvToolNixUpdateStatus.Unknown;
        }

        return Normalize(installed) < Normalize(latest) ? MkvToolNixUpdateStatus.Outdated : MkvToolNixUpdateStatus.UpToDate;
    }

    /// <summary>Fetches the latest release version. Returns null on any network, timeout, or parse failure.</summary>
    public static async Task<Version?> FetchLatestAsync(HttpClient http, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(http);
        try
        {
            var xml = await http.GetStringAsync(LatestReleaseUrl, cancellationToken).ConfigureAwait(false);
            return ParseLatestReleaseXml(xml);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or IOException)
        {
            return null;
        }
    }

    /// <summary>Display form without trailing zero parts beyond minor, e.g. "103.0".</summary>
    public static string Format(Version v)
    {
        ArgumentNullException.ThrowIfNull(v);
        var text = $"{v.Major}.{Math.Max(v.Minor, 0)}";
        if (v.Build > 0)
        {
            text += $".{v.Build}";
        }

        if (v.Revision > 0)
        {
            text += $".{v.Revision}";
        }

        return text;
    }

    private static Version? ParseVersion(string text) =>
        Version.TryParse(text.Contains('.') ? text : text + ".0", out var v) ? v : null;

    private static Version Normalize(Version v) => new(v.Major, Math.Max(v.Minor, 0), Math.Max(v.Build, 0), Math.Max(v.Revision, 0));
}
