using System.Net;
using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

public class UpdateRulesTests
{
    [Theory]
    [InlineData("0.1.1", "0.1.0", true)]
    [InlineData("0.2.0", "0.1.9", true)]
    [InlineData("1.0.0", "0.9.9", true)]
    [InlineData("v0.1.1", "0.1.0", true)]
    [InlineData("0.1.0", "0.1.0", false)]
    [InlineData("0.1.0", "0.1.1", false)]
    [InlineData("0.1.0", "0.1.0-beta.1", true)]
    [InlineData("0.1.0-beta.1", "0.1.0", false)]
    [InlineData("0.1.0-beta.2", "0.1.0-beta.1", true)]
    [InlineData("0.1.0-beta.10", "0.1.0-beta.2", true)]
    [InlineData("0.1.0-beta", "0.1.0-alpha", true)]
    [InlineData("0.1.0-beta.1", "0.1.0-beta", true)]
    [InlineData("not a version", "0.1.0", false)]
    [InlineData("", "0.1.0", false)]
    [InlineData(null, "0.1.0", false)]
    public void NewerVersionComparison(string? remote, string current, bool expected) =>
        Assert.Equal(expected, UpdateRules.IsNewer(remote, current));

    [Fact]
    public void VersionFileUsesFirstNonEmptyLineAndDropsBuildMetadata()
    {
        Assert.True(AppVersion.TryParseVersionFile("\uFEFF\r\n0.1.0-beta.1+abc123\r\n", out var v));
        Assert.Equal("0.1.0-beta.1", v!.ToString());
        Assert.False(AppVersion.TryParseVersionFile("<html>not found</html>", out _));
        Assert.False(AppVersion.TryParse("1.2", out _));
    }

    [Theory]
    [InlineData("https://batchmuxer-update-pings.dataspike.workers.dev/version.txt", true)]
    [InlineData("https://github.com/arostad/BatchMuxer/releases/download/latest/version.txt", true)]
    [InlineData("https://objects.githubusercontent.com/x", true)]
    [InlineData("https://release-assets.githubusercontent.com/x", true)]
    [InlineData("https://GITHUB.COM/x", true)]
    [InlineData("http://github.com/arostad/BatchMuxer", false)]
    [InlineData("https://evil.example.com/version.txt", false)]
    [InlineData("https://github.com.evil.example/x", false)]
    [InlineData("https://batchmuxer-beta-update-pings.dataspike.workers.dev/version.txt", false)]
    [InlineData("https://user:pw@github.com/x", false)]
    public void HostAllowlistIsHttpsAndExact(string url, bool expected) =>
        Assert.Equal(expected, UpdateRules.IsTrustedUri(new Uri(url)));

    [Fact]
    public void AssetUrlsMatchReleaseNames()
    {
        Assert.True(AppVersion.TryParse("0.1.0-beta.1", out var v));
        Assert.Equal("https://github.com/arostad/BatchMuxer/releases/download/latest/BatchMuxer-Installer-v0.1.0-beta.1.exe", UpdateRules.AssetUrl(InstallMode.Installed, v!));
        Assert.Equal("https://github.com/arostad/BatchMuxer/releases/download/latest/BatchMuxer-Installer-v0.1.0-beta.1.exe.sha256", UpdateRules.ChecksumUrl(InstallMode.Installed, v!));
        Assert.Equal("https://github.com/arostad/BatchMuxer/releases/download/latest/BatchMuxer-Portable.exe", UpdateRules.AssetUrl(InstallMode.Portable, v!));
        Assert.Equal("https://github.com/arostad/BatchMuxer/releases/download/latest/BatchMuxer-Portable.exe.sha256", UpdateRules.ChecksumUrl(InstallMode.Portable, v!));
        Assert.Equal("https://batchmuxer-update-pings.dataspike.workers.dev/version.txt", UpdateRules.WorkerVersionUrl);
        Assert.Equal("https://github.com/arostad/BatchMuxer/releases/download/latest/version.txt", UpdateRules.GitHubVersionUrl);
        Assert.Equal("https://github.com/x?t=5", UpdateRules.CacheBust("https://github.com/x", 5));
        Assert.Equal("https://github.com/x?a=1&t=5", UpdateRules.CacheBust("https://github.com/x?a=1", 5));
    }

    [Fact]
    public void UserAgentStartsWithBatchMuxer()
    {
        Assert.Equal("BatchMuxer", UpdateRules.UserAgentProduct);
        Assert.StartsWith("BatchMuxer", UpdateRules.UserAgent(null), StringComparison.Ordinal);
        Assert.Equal("BatchMuxer/0.1.0-beta.1", UpdateRules.UserAgent("0.1.0-beta.1"));
        Assert.StartsWith("BatchMuxer", new UpdateClient("0.1.0-beta.1").UserAgent, StringComparison.Ordinal);
    }

    [Fact]
    public void ChecksumParsingAndVerification()
    {
        var hash = new string('a', 64);
        Assert.True(UpdateRules.TryParseChecksum(hash + "  BatchMuxer-Portable.exe\n", "BatchMuxer-Portable.exe", out var parsed));
        Assert.Equal(hash, parsed);
        Assert.True(UpdateRules.TryParseChecksum(hash.ToUpperInvariant() + " *BatchMuxer-Portable.exe", "batchmuxer-portable.exe", out parsed));
        Assert.Equal(hash, parsed);
        Assert.True(UpdateRules.TryParseChecksum(hash, "BatchMuxer-Portable.exe", out _));
        Assert.False(UpdateRules.TryParseChecksum(hash + "  Other.exe\n", "BatchMuxer-Portable.exe", out _));
        Assert.False(UpdateRules.TryParseChecksum("zz" + hash[2..], null, out _));
        Assert.False(UpdateRules.TryParseChecksum("", null, out _));

        var file = Path.Combine(Path.GetTempPath(), "bm-sha-" + Guid.NewGuid().ToString("N") + ".bin");
        try
        {
            File.WriteAllText(file, "abc");
            const string abc = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
            Assert.Equal(abc, UpdateRules.Sha256File(file));
            Assert.True(UpdateRules.FileMatchesHash(file, abc.ToUpperInvariant()));
            Assert.False(UpdateRules.FileMatchesHash(file, new string('0', 64)));
            Assert.False(UpdateRules.FileMatchesHash(file + ".missing", abc));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void InstallModeDetection()
    {
        var root = Path.Combine(Path.GetTempPath(), "bm-mode-" + Guid.NewGuid().ToString("N"));
        var installed = Path.Combine(root, "installed");
        var portable = Path.Combine(root, "portable");
        Directory.CreateDirectory(installed);
        Directory.CreateDirectory(portable);
        try
        {
            File.WriteAllText(Path.Combine(installed, "unins000.exe"), "");
            Assert.Equal(InstallMode.Installed, UpdateRules.DetectInstallMode(Path.Combine(installed, "BatchMuxer.App.exe"), () => null));
            Assert.Equal(InstallMode.Portable, UpdateRules.DetectInstallMode(Path.Combine(portable, "BatchMuxer-Portable.exe"), () => null));
            Assert.Equal(InstallMode.Installed, UpdateRules.DetectInstallMode(Path.Combine(portable, "BatchMuxer.App.exe"), () => portable + Path.DirectorySeparatorChar));
            Assert.Equal(InstallMode.Installed, UpdateRules.DetectInstallMode(Path.Combine(portable, "BatchMuxer.App.exe"), () => "\"" + portable.ToUpperInvariant() + "\""));
            Assert.Equal(InstallMode.Portable, UpdateRules.DetectInstallMode(Path.Combine(portable, "BatchMuxer.App.exe"), () => installed + "-elsewhere"));
            Assert.Equal("{3307BDB6-8867-4944-BB9A-BB3A950D7F9B}", UpdateRules.InstallerAppId);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class ScriptedHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
        public List<(Uri Uri, string? UserAgent)> Requests { get; } = [];

        public ScriptedHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.RequestUri!, request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : request.Headers.TryGetValues("User-Agent", out var v) ? string.Join(" ", v) : null));
            return Task.FromResult(_respond(request));
        }
    }

    private static HttpResponseMessage Text(HttpStatusCode code, string body) =>
        new(code) { Content = new StringContent(body) };

    private static HttpResponseMessage Redirect(string to)
    {
        var r = new HttpResponseMessage(HttpStatusCode.Found);
        r.Headers.Location = new Uri(to);
        return r;
    }

    [Fact]
    public async Task CheckSendsBatchMuxerUserAgentToWorkerFirst()
    {
        var handler = new ScriptedHandler(_ => Text(HttpStatusCode.OK, "0.2.0\n"));
        using var client = new UpdateClient("0.1.0-beta.1", handler);
        var result = await client.CheckAsync("0.1.0-beta.1");
        Assert.True(result.Succeeded);
        Assert.True(result.IsNewer);
        Assert.Equal("0.2.0", result.RemoteText);
        var req = Assert.Single(handler.Requests);
        Assert.Equal("batchmuxer-update-pings.dataspike.workers.dev", req.Uri.Host);
        Assert.Equal("/version.txt", req.Uri.AbsolutePath);
        Assert.StartsWith("t=", req.Uri.Query.TrimStart('?'));
        Assert.StartsWith("BatchMuxer", req.UserAgent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckFallsBackToGitHubWhenWorkerFails()
    {
        var handler = new ScriptedHandler(r => r.RequestUri!.Host.Contains("workers.dev")
            ? Text(HttpStatusCode.BadGateway, "")
            : Text(HttpStatusCode.OK, "0.1.0-beta.1\n"));
        using var client = new UpdateClient("0.1.0-beta.1", handler);
        var result = await client.CheckAsync("0.1.0-beta.1");
        Assert.True(result.Succeeded);
        Assert.False(result.IsNewer);
        Assert.Equal("GitHub Releases", result.Source);
        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, q => Assert.StartsWith("BatchMuxer", q.UserAgent, StringComparison.Ordinal));
    }

    [Fact]
    public async Task CheckReportsFailureWhenBothSourcesFail()
    {
        var handler = new ScriptedHandler(_ => Text(HttpStatusCode.NotFound, ""));
        using var client = new UpdateClient("0.1.0-beta.1", handler);
        var result = await client.CheckAsync("0.1.0-beta.1");
        Assert.False(result.Succeeded);
        Assert.False(result.IsNewer);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public async Task RedirectToUntrustedHostIsRejected()
    {
        var handler = new ScriptedHandler(r => r.RequestUri!.Host == "github.com"
            ? Redirect("https://evil.example.com/BatchMuxer-Portable.exe")
            : Text(HttpStatusCode.OK, "x"));
        using var client = new UpdateClient("0.1.0-beta.1", handler);
        await Assert.ThrowsAsync<HttpRequestException>(() => client.ReadSmallTextAsync(UpdateRules.GitHubVersionUrl, 1024, CancellationToken.None));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task RedirectToGitHubAssetsIsFollowed()
    {
        var handler = new ScriptedHandler(r => r.RequestUri!.Host == "github.com"
            ? Redirect("https://release-assets.githubusercontent.com/asset")
            : Text(HttpStatusCode.OK, "0.3.0"));
        using var client = new UpdateClient("0.1.0-beta.1", handler);
        Assert.Equal("0.3.0", await client.ReadSmallTextAsync(UpdateRules.GitHubVersionUrl, 1024, CancellationToken.None));
    }

    [Fact]
    public async Task UntrustedStartUrlIsNeverRequested()
    {
        var handler = new ScriptedHandler(_ => Text(HttpStatusCode.OK, "x"));
        using var client = new UpdateClient("0.1.0-beta.1", handler);
        await Assert.ThrowsAsync<HttpRequestException>(() => client.ReadSmallTextAsync("http://github.com/x", 1024, CancellationToken.None));
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("0", false)]
    [InlineData("false", false)]
    [InlineData("1", true)]
    [InlineData(" 1 ", true)]
    [InlineData("true", true)]
    [InlineData("YES", true)]
    public void ShouldSkipUpdatePing_HonorsEnvVar(string? envValue, bool expected)
    {
        Assert.Equal(expected, UpdateRules.ShouldSkipUpdatePing(name =>
            name == UpdateRules.SkipUpdatePingEnvVar ? envValue : null));
    }

    [Fact]
    public void PrivacyDisclaimer_MatchesStandardsAndHasNoStaleStateProvinceWording()
    {
        var text = UpdateRules.PrivacyDisclaimer;
        Assert.Equal(
            "Each update check sends one anonymous request to the BatchMuxer update server. "
            + "The server counts only the country and region the request came from, which gives me a rough idea of the app\u2019s popularity (or lack thereof). "
            + "Your IP address is never stored. "
            + "To avoid counting repeat checks, the server keeps a one-way scrambled code for up to one day, then deletes it. "
            + "No cookies, telemetry, or lasting identifiers are used.",
            text);
        Assert.Contains("country and region", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("state/province", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("state or province", text, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class MemoryCountState
    {
        public string? Last;
        public DateTime Now = new(2026, 12, 31, 9, 0, 0, DateTimeKind.Local);
        public int Records;

        public UpdateClient.UpdateCountState State => new()
        {
            GetLastCountedLocalDate = () => Last,
            RecordCountedLocalDate = d => { Last = d; Records++; },
            LocalNow = () => Now,
        };
    }

    private static bool IsNotCounted(Uri uri) =>
        uri.Query.TrimStart('?').Split('&').Contains("count=0");

    [Fact]
    public async Task FirstCheckOfLocalDayIsCountedAndRecordsTheDate()
    {
        var handler = new ScriptedHandler(_ => Text(HttpStatusCode.OK, "1.1.2\n"));
        using var client = new UpdateClient("1.1.1", handler);
        var mem = new MemoryCountState();
        var result = await client.CheckAsync("1.1.1", mem.State);
        Assert.True(result.Succeeded);
        var req = Assert.Single(handler.Requests);
        Assert.Equal("batchmuxer-update-pings.dataspike.workers.dev", req.Uri.Host);
        Assert.False(IsNotCounted(req.Uri));
        Assert.StartsWith("t=", req.Uri.Query.TrimStart('?'));
        Assert.Equal("2026-12-31", mem.Last);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LaterCheckSameLocalDaySendsCountZero(bool manual)
    {
        var handler = new ScriptedHandler(_ => Text(HttpStatusCode.OK, "1.1.2\n"));
        using var client = new UpdateClient("1.1.1", handler);
        var mem = new MemoryCountState { Last = "2026-12-31" };
        // Launch checks and the manual About check share this path; the flag only documents both callers.
        _ = manual;
        var result = await client.CheckAsync("1.1.1", mem.State);
        Assert.True(result.Succeeded);
        var req = Assert.Single(handler.Requests);
        Assert.True(IsNotCounted(req.Uri));
        Assert.Contains("t=", req.Uri.Query);
        Assert.Equal("2026-12-31", mem.Last);
        Assert.Equal(0, mem.Records);
    }

    [Fact]
    public async Task NextLocalDayIsCountedAgain()
    {
        var handler = new ScriptedHandler(_ => Text(HttpStatusCode.OK, "1.1.2\n"));
        using var client = new UpdateClient("1.1.1", handler);
        var mem = new MemoryCountState { Last = "2026-12-31", Now = new DateTime(2027, 1, 1, 0, 5, 0, DateTimeKind.Local) };
        var result = await client.CheckAsync("1.1.1", mem.State);
        Assert.True(result.Succeeded);
        Assert.False(IsNotCounted(Assert.Single(handler.Requests).Uri));
        Assert.Equal("2027-01-01", mem.Last);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("yesterday")]
    [InlineData("12/31/2026")]
    public void MissingOrUnreadableSavedDateIsCounted(string? saved)
    {
        Assert.True(UpdateRules.IsCountedCheck(saved, new DateTime(2026, 12, 31)));
        Assert.False(UpdateRules.IsCountedCheck("2026-12-31", new DateTime(2026, 12, 31, 23, 59, 0)));
        Assert.True(UpdateRules.IsCountedCheck("2026-12-30", new DateTime(2026, 12, 31)));
    }

    [Fact]
    public async Task FailedWorkerResponseDoesNotRecordTheCountedDate()
    {
        var handler = new ScriptedHandler(r => r.RequestUri!.Host.Contains("workers.dev")
            ? Text(HttpStatusCode.BadGateway, "")
            : Text(HttpStatusCode.OK, "1.1.2\n"));
        using var client = new UpdateClient("1.1.1", handler);
        var mem = new MemoryCountState();
        var result = await client.CheckAsync("1.1.1", mem.State);
        Assert.True(result.Succeeded);
        Assert.Equal("GitHub Releases", result.Source);
        Assert.Null(mem.Last);
        Assert.False(IsNotCounted(handler.Requests[0].Uri));
    }

    [Fact]
    public void CountedAndNotCountedWorkerUrls()
    {
        Assert.Equal(UpdateRules.WorkerVersionUrl, UpdateRules.WorkerCheckUrl(true));
        Assert.Equal(UpdateRules.WorkerVersionUrl + "?count=0", UpdateRules.WorkerCheckUrl(false));
        Assert.Contains("&t=", UpdateRules.CacheBust(UpdateRules.WorkerCheckUrl(false), 5));
    }
}
