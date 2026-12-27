using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BatchMuxer.Core;

/// <summary>One IMDb title returned by the suggestion endpoint.</summary>
public sealed record ImdbCandidate(string Id, string Title, int Year, string? Kind, string? KindLabel)
{
    public bool IsSeries => Kind is "tvSeries" or "tvMiniSeries";

    public bool IsMovie => Kind is "movie" or "tvMovie";

    /// <summary>E.g. "Seinfeld (1989) · TV Series".</summary>
    public string DisplayText => $"{Title} ({Year.ToString(CultureInfo.InvariantCulture)}) · {FriendlyKind}";

    public string FriendlyKind => Kind switch
    {
        "tvSeries" => "TV Series",
        "tvMiniSeries" => "TV Mini-Series",
        "movie" => "Movie",
        "tvMovie" => "TV Movie",
        "tvSpecial" => "TV Special",
        "video" => "Video",
        "short" => "Short",
        "tvShort" => "TV Short",
        "tvEpisode" => "TV Episode",
        null or "" => KindLabel ?? "Title",
        _ => KindLabel ?? Kind,
    };
}

/// <summary>
/// Looks up IMDb premiere years through IMDb's public suggestion JSON endpoint (no API key).
/// Network, timeout, HTTP, and JSON failures return an empty list instead of throwing.
/// </summary>
public sealed partial class ImdbYearLookup : IDisposable
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    private readonly HttpClient _http;
    private readonly bool _ownsClient;

    public ImdbYearLookup(HttpMessageHandler? handler = null, TimeSpan? timeout = null)
    {
        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _ownsClient = true;
        _http.Timeout = timeout ?? DefaultTimeout;
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("BatchMuxer", "1.0"));
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    public static Uri BuildUri(string query) =>
        new($"https://v3.sg.media-imdb.com/suggestion/x/{Uri.EscapeDataString(query.Trim().ToLowerInvariant())}.json");

    /// <summary>Ranked candidates for <paramref name="title"/>. Empty when nothing matched or the lookup failed.</summary>
    public async Task<IReadOnlyList<ImdbCandidate>> LookupAsync(string? title, bool preferSeries, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return [];
        }

        try
        {
            using var response = await _http.GetAsync(BuildUri(title), cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return [];
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return Rank(Parse(json), title, preferSeries);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or JsonException or InvalidOperationException or UriFormatException)
        {
            // Offline, timed out, or unreadable response: caller falls back to the filename year.
            return [];
        }
    }

    /// <summary>Parses suggestion JSON. Entries without a tt id or a premiere year in 1900..2100 (people, companies) are dropped.</summary>
    public static IReadOnlyList<ImdbCandidate> Parse(string json)
    {
        var list = new List<ImdbCandidate>();
        if (string.IsNullOrWhiteSpace(json))
        {
            return list;
        }

        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object
            || !doc.RootElement.TryGetProperty("d", out var d)
            || d.ValueKind != JsonValueKind.Array)
        {
            return list;
        }

        foreach (var item in d.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var id = GetString(item, "id");
            var title = GetString(item, "l");
            if (id is null || title is null || !id.StartsWith("tt", StringComparison.Ordinal))
            {
                continue;
            }

            if (!item.TryGetProperty("y", out var y) || y.ValueKind != JsonValueKind.Number || !y.TryGetInt32(out var year))
            {
                continue;
            }

            if (year < 1900 || year > 2100)
            {
                continue;
            }

            list.Add(new ImdbCandidate(id, title, year, GetString(item, "qid"), GetString(item, "q")));
        }

        return list;
    }

    /// <summary>
    /// Ranks candidates: preferred media type first, then exact normalized title, then prefix, then substring,
    /// keeping IMDb's own popularity order within each group.
    /// </summary>
    public static IReadOnlyList<ImdbCandidate> Rank(IReadOnlyList<ImdbCandidate> candidates, string query, bool preferSeries)
    {
        var q = NormalizeTitle(query);
        return candidates
            .Select((c, index) => (Candidate: c, Index: index))
            .OrderBy(x => TypeMatches(x.Candidate, preferSeries) ? 0 : 1)
            .ThenBy(x => TitleScore(NormalizeTitle(x.Candidate.Title), q))
            .ThenBy(x => x.Index)
            .Select(x => x.Candidate)
            .ToList();
    }

    /// <summary>
    /// Picks the year to use: the top IMDb candidate when it is a clean match (preferred media type and exact
    /// normalized title), otherwise the filename/folder year, otherwise null (keep the current year).
    /// </summary>
    public static int? ResolveYear(IReadOnlyList<ImdbCandidate> ranked, string query, bool preferSeries, int? filenameYear)
    {
        if (IsCleanMatch(ranked, query, preferSeries))
        {
            return ranked[0].Year;
        }

        return filenameYear;
    }

    /// <summary>True when the top candidate has the preferred media type and the same normalized title as the query.</summary>
    public static bool IsCleanMatch(IReadOnlyList<ImdbCandidate> ranked, string query, bool preferSeries)
    {
        if (ranked.Count == 0)
        {
            return false;
        }

        var top = ranked[0];
        return TypeMatches(top, preferSeries)
            && string.Equals(NormalizeTitle(top.Title), NormalizeTitle(query), StringComparison.Ordinal);
    }

    /// <summary>Candidates worth offering in the picker: same normalized title, or a prefix/substring match.</summary>
    public static IReadOnlyList<ImdbCandidate> PlausibleCandidates(IReadOnlyList<ImdbCandidate> ranked, string query)
    {
        var q = NormalizeTitle(query);
        var exact = ranked.Where(c => TitleScore(NormalizeTitle(c.Title), q) == 0).ToList();
        return exact.Count > 0 ? exact : ranked.Where(c => TitleScore(NormalizeTitle(c.Title), q) <= 2).ToList();
    }

    private static bool TypeMatches(ImdbCandidate c, bool preferSeries) => preferSeries ? c.IsSeries : c.IsMovie;

    private static int TitleScore(string title, string query)
    {
        if (query.Length == 0)
        {
            return 3;
        }

        if (string.Equals(title, query, StringComparison.Ordinal))
        {
            return 0;
        }

        if (title.StartsWith(query + " ", StringComparison.Ordinal) || query.StartsWith(title + " ", StringComparison.Ordinal))
        {
            return 1;
        }

        if (title.Contains(query, StringComparison.Ordinal) || query.Contains(title, StringComparison.Ordinal))
        {
            return 2;
        }

        return 3;
    }

    [GeneratedRegex(@"^(the|a|an)\s+", RegexOptions.CultureInvariant)]
    private static partial Regex LeadingArticle();

    /// <summary>Lowercase, no diacritics, punctuation to spaces, collapsed whitespace, leading article removed.</summary>
    public static string NormalizeTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return string.Empty;
        }

        var decomposed = title.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (ch is '\'' or '\u2019' or '\u02BC')
            {
                continue;
            }

            sb.Append(char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : ' ');
        }

        var collapsed = string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var stripped = LeadingArticle().Replace(collapsed, string.Empty);
        return stripped.Length == 0 ? collapsed : stripped;
    }

    private static string? GetString(JsonElement item, string name) =>
        item.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public void Dispose()
    {
        if (_ownsClient)
        {
            _http.Dispose();
        }
    }
}
