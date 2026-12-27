using System.Net;
using System.Text;
using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

public class ImdbYearLookupTests
{
    private const string SeinfeldJson = """
        {"d":[
          {"id":"tt0098904","l":"Seinfeld","q":"TV series","qid":"tvSeries","rank":473,"y":1989},
          {"id":"nm0000632","l":"Jerry Seinfeld","rank":5995},
          {"id":"tt5885804","l":"Seinfeld: Inside Look","q":"TV series","qid":"tvSeries","rank":122796,"y":2004},
          {"id":"tt7310906","l":"Jerry Before Seinfeld","q":"TV special","qid":"tvSpecial","rank":125402,"y":2017},
          {"id":"tt0438407","l":"The Seinfeld Story","q":"TV movie","qid":"tvMovie","rank":179039,"y":2004}
        ],"q":"seinfeld","v":1}
        """;

    private const string OfficeJson = """
        {"d":[
          {"id":"tt0386676","l":"The Office","qid":"tvSeries","y":2005},
          {"id":"tt0290978","l":"The Office","qid":"tvSeries","y":2001},
          {"id":"tt34231110","l":"The Office","qid":"tvSeries","y":2026},
          {"id":"tt31187479","l":"The Office Movers","qid":"tvSeries","y":2024},
          {"id":"tt1711525","l":"Office Christmas Party","qid":"movie","y":2016},
          {"id":"tt10193026","l":"The Office","qid":"tvSeries","y":2024}
        ]}
        """;

    private const string BattlestarJson = """
        {"d":[
          {"id":"tt0407362","l":"Battlestar Galactica","qid":"tvSeries","y":2004},
          {"id":"tt0314979","l":"Battlestar Galactica","qid":"tvMiniSeries","y":2003},
          {"id":"tt0076984","l":"Battlestar Galactica","qid":"tvSeries","y":1978},
          {"id":"tt0077215","l":"Battlestar Galactica","qid":"movie","y":1978},
          {"id":"in0000278","l":"Battlestar Galactica"},
          {"id":"tt0991178","l":"Battlestar Galactica: Razor","qid":"tvMovie","y":2007}
        ]}
        """;

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
        public Uri? LastUri { get; private set; }
        public string? LastUserAgent { get; private set; }

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

        public static StubHandler Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
            new(_ => new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") });

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastUri = request.RequestUri;
            LastUserAgent = request.Headers.UserAgent.ToString();
            return Task.FromResult(_respond(request));
        }
    }

    [Fact]
    public async Task SeinfeldResolvesTo1989()
    {
        var handler = StubHandler.Json(SeinfeldJson);
        using var lookup = new ImdbYearLookup(handler);

        var results = await lookup.LookupAsync("Seinfeld", preferSeries: true);

        Assert.NotEmpty(results);
        Assert.Equal("tt0098904", results[0].Id);
        Assert.Equal(1989, results[0].Year);
        Assert.Equal("https://v3.sg.media-imdb.com/suggestion/x/seinfeld.json", handler.LastUri?.ToString());
        Assert.Contains("BatchMuxer", handler.LastUserAgent);
        Assert.DoesNotContain(results, c => c.Id.StartsWith("nm", StringComparison.Ordinal));
    }

    [Fact]
    public void MissingOrOffByOneFilenameYearIsReplacedByImdbYear()
    {
        var ranked = ImdbYearLookup.Rank(ImdbYearLookup.Parse(SeinfeldJson), "Seinfeld", preferSeries: true);

        Assert.Equal(1989, ImdbYearLookup.ResolveYear(ranked, "Seinfeld", preferSeries: true, filenameYear: null));
        Assert.Equal(1989, ImdbYearLookup.ResolveYear(ranked, "Seinfeld", preferSeries: true, filenameYear: 1990));
    }

    [Fact]
    public void FilenameYearIsKeptWhenImdbHasNoCleanMatch()
    {
        var ranked = ImdbYearLookup.Rank(ImdbYearLookup.Parse(SeinfeldJson), "Something Else Entirely", preferSeries: true);

        Assert.Equal(1991, ImdbYearLookup.ResolveYear(ranked, "Something Else Entirely", preferSeries: true, filenameYear: 1991));
        Assert.Null(ImdbYearLookup.ResolveYear([], "Seinfeld", preferSeries: true, filenameYear: null));
        Assert.Equal(1990, ImdbYearLookup.ResolveYear([], "Seinfeld", preferSeries: true, filenameYear: 1990));
    }

    [Fact]
    public void PreferSeriesRanksSeriesAboveMovieAndViceVersa()
    {
        var parsed = ImdbYearLookup.Parse(BattlestarJson);

        var series = ImdbYearLookup.Rank(parsed, "Battlestar Galactica", preferSeries: true);
        Assert.True(series[0].IsSeries);
        Assert.Equal(2004, series[0].Year);

        var movies = ImdbYearLookup.Rank(parsed, "Battlestar Galactica", preferSeries: false);
        Assert.True(movies[0].IsSeries == false);
        Assert.True(movies[0].IsMovie);
        Assert.Equal(1978, movies[0].Year);
    }

    [Fact]
    public void RemakesKeepImdbPopularityOrderForDisambiguation()
    {
        var office = ImdbYearLookup.Rank(ImdbYearLookup.Parse(OfficeJson), "The Office", preferSeries: true);
        Assert.Equal([2005, 2001, 2026, 2024], office.Take(4).Select(c => c.Year));
        Assert.Equal("The Office (2005) · TV Series", office[0].DisplayText);

        var battlestar = ImdbYearLookup.Rank(ImdbYearLookup.Parse(BattlestarJson), "Battlestar Galactica", preferSeries: true);
        Assert.Equal(["tt0407362", "tt0314979", "tt0076984"], battlestar.Take(3).Select(c => c.Id));
        Assert.DoesNotContain(battlestar, c => c.Id.StartsWith("in", StringComparison.Ordinal));

        var plausible = ImdbYearLookup.PlausibleCandidates(office, "The Office");
        Assert.DoesNotContain(plausible, c => c.Title == "Office Christmas Party");
    }

    [Fact]
    public void LeadingArticleAndPunctuationDoNotBlockExactMatch()
    {
        var office = ImdbYearLookup.Rank(ImdbYearLookup.Parse(OfficeJson), "office", preferSeries: true);
        Assert.Equal(2005, office[0].Year);
        Assert.True(ImdbYearLookup.IsCleanMatch(office, "office", preferSeries: true));
        Assert.Equal("office", ImdbYearLookup.NormalizeTitle("The Office!"));
        Assert.Equal("marvels agents of s h i e l d", ImdbYearLookup.NormalizeTitle("Marvel's Agents of S.H.I.E.L.D."));
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("{}")]
    [InlineData("{\"d\": \"nope\"}")]
    [InlineData("[]")]
    [InlineData("")]
    public async Task MalformedJsonReturnsEmpty(string json)
    {
        using var lookup = new ImdbYearLookup(StubHandler.Json(json));
        var results = await lookup.LookupAsync("Seinfeld", preferSeries: true);
        Assert.Empty(results);
    }

    [Fact]
    public async Task HttpFailureReturnsEmpty()
    {
        using var lookup = new ImdbYearLookup(StubHandler.Json("{}", HttpStatusCode.ServiceUnavailable));
        Assert.Empty(await lookup.LookupAsync("Seinfeld", preferSeries: true));
    }

    [Fact]
    public async Task OfflineReturnsEmpty()
    {
        var handler = new StubHandler(_ => throw new HttpRequestException("No such host is known."));
        using var lookup = new ImdbYearLookup(handler);
        Assert.Empty(await lookup.LookupAsync("Seinfeld", preferSeries: true));
    }

    [Fact]
    public async Task TimeoutReturnsEmpty()
    {
        var handler = new StubHandler(_ => throw new TaskCanceledException("timeout"));
        using var lookup = new ImdbYearLookup(handler);
        Assert.Empty(await lookup.LookupAsync("Seinfeld", preferSeries: true));
    }

    [Fact]
    public async Task CallerCancellationPropagates()
    {
        var handler = new StubHandler(_ => throw new OperationCanceledException());
        using var lookup = new ImdbYearLookup(handler);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lookup.LookupAsync("Seinfeld", true, cts.Token));
    }

    [Fact]
    public async Task BlankTitleSkipsNetwork()
    {
        var handler = new StubHandler(_ => throw new InvalidOperationException("should not be called"));
        using var lookup = new ImdbYearLookup(handler);
        Assert.Empty(await lookup.LookupAsync("  ", preferSeries: true));
    }
}

public class ShowTitleDetectorTests
{
    [Theory]
    [InlineData("Seinfeld", "Seinfeld", null)]
    [InlineData("Seinfeld Season 3", "Seinfeld", null)]
    [InlineData("Seinfeld (1990) Season 3", "Seinfeld", 1990)]
    [InlineData("Seinfeld.S03.1080p.BluRay", "Seinfeld", null)]
    [InlineData("Seinfeld Season 3 (1991)", "Seinfeld", 1991)]
    [InlineData("The Office (US) S02", "The Office", null)]
    [InlineData("Season 03", null, null)]
    [InlineData("S03", null, null)]
    public void ParsesFolderNames(string name, string? title, int? year)
    {
        var parsed = ShowTitleDetector.Parse(name);
        Assert.Equal(title, parsed?.Title);
        if (title is not null)
        {
            Assert.Equal(year, parsed?.Year);
        }
    }

    [Theory]
    [InlineData("S03E03 Seinfeld S03E03 The Pen", "Seinfeld")]
    [InlineData("Seinfeld S03E01 The Stakeout", "Seinfeld")]
    [InlineData("Seinfeld.S03E01.1080p", "Seinfeld")]
    public void ParsesReleaseNames(string name, string title)
    {
        Assert.Equal(title, ShowTitleDetector.Parse(name)?.Title);
    }

    [Fact]
    public void SeasonOnlyFolderFallsBackToParent()
    {
        var detected = ShowTitleDetector.Detect(@"D:\TV\Seinfeld (1989)\Season 03", []);
        Assert.Equal("Seinfeld", detected?.Title);
        Assert.Equal(1989, detected?.Year);
    }

    [Fact]
    public void DroppedFolderNameWins()
    {
        var detected = ShowTitleDetector.Detect(@"D:\TV\Battlestar Galactica Season 1", ["S01E01 Something"]);
        Assert.Equal("Battlestar Galactica", detected?.Title);
    }
}

public class EpisodeLabelTests
{
    [Fact]
    public void DoesNotDuplicateTokenAlreadyInReleaseName()
    {
        Assert.Equal("S03E03 Seinfeld S03E03 The Pen", EpisodeLabels.Format(3, 3, "S03E03 Seinfeld S03E03 The Pen"));
        Assert.Equal("S03E03 Seinfeld S03E03 The Pen", EpisodeLabels.Format(3, 3, "S03E03 Seinfeld S03E03 The Pen", "  "));
    }

    [Fact]
    public void PrependsTokenWhenMissing()
    {
        Assert.Equal("S03E01 The Stakeout", EpisodeLabels.Format(3, 1, "The Stakeout"));
        Assert.Equal("S03E01  The Stakeout", EpisodeLabels.Format(3, 1, "The Stakeout", "  "));
    }

    [Fact]
    public void PrependsWhenReleaseNameHasDifferentEpisodeToken()
    {
        Assert.Equal("S03E02 Show S03E01 Title", EpisodeLabels.Format(3, 2, "Show S03E01 Title"));
    }

    [Fact]
    public void TokenMatchIsCaseInsensitiveAndBounded()
    {
        Assert.Equal("s03e03 title", EpisodeLabels.Format(3, 3, "s03e03 title"));
        Assert.Equal("S03E03 XS03E03Y", EpisodeLabels.Format(3, 3, "XS03E03Y"));
    }

    [Fact]
    public void MovieWithoutEpisodeNumbersUsesReleaseName()
    {
        Assert.Equal("Blade Runner (1982)", EpisodeLabels.Format(null, null, "Blade Runner (1982)"));
    }
}
