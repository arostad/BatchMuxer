using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

public class MuxIssueTests
{
    private const string File = @"C:\season\S03E02\episode.mkv";
    private const string Label = "S03E02";

    private const string GoodJson = """
        {"container":{"recognized":true,"supported":true,"type":"Matroska"},"tracks":[],"errors":[],"warnings":[]}
        """;

    [Fact]
    public void RemuxExit0IsClean()
    {
        var outcome = MkvMergeRunner.ClassifyRemux(File, Label, 0, "Muxing took 1 second.\n", string.Empty);
        Assert.Equal(0, outcome.ExitCode);
        Assert.Null(outcome.Issue);
        Assert.True(outcome.Completed);
    }

    [Fact]
    public void RemuxExit1IsWarningWithWarningLines()
    {
        var stdout = "Progress: 50%\nWarning: 'episode.mkv': The last timecode in this file is smaller than the one before it. This normally indicates a damaged file.\nThe file is being fixed.\nProgress: 100%\n";
        var outcome = MkvMergeRunner.ClassifyRemux(File, Label, 1, stdout, string.Empty);

        Assert.NotNull(outcome.Issue);
        Assert.Equal(MuxIssueSeverity.Warning, outcome.Issue!.Severity);
        Assert.Equal(MuxIssueStage.Mux, outcome.Issue.Stage);
        Assert.Equal(1, outcome.Issue.ExitCode);
        Assert.Equal(File, outcome.Issue.FilePath);
        Assert.Equal(Label, outcome.Issue.EpisodeLabel);
        Assert.StartsWith("'episode.mkv': The last timecode", outcome.Issue.Message);
        Assert.DoesNotContain("Progress", outcome.Issue.Details);
        Assert.True(outcome.Completed);
    }

    [Fact]
    public void RemuxExit1WithoutWarningPrefixKeepsOutput()
    {
        var outcome = MkvMergeRunner.ClassifyRemux(File, Label, 1, "Something odd happened\n", string.Empty);
        Assert.Equal(MuxIssueSeverity.Warning, outcome.Issue!.Severity);
        Assert.Contains("Something odd happened", outcome.Issue.Details);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(-1)]
    public void RemuxExit2OrOtherNonZeroIsError(int exitCode)
    {
        var outcome = MkvMergeRunner.ClassifyRemux(File, Label, exitCode, string.Empty, "Error: The file 'episode.mkv' could not be opened for reading: open file error.\n");
        Assert.NotNull(outcome.Issue);
        Assert.Equal(MuxIssueSeverity.Error, outcome.Issue!.Severity);
        Assert.Equal(MuxIssueStage.Mux, outcome.Issue.Stage);
        Assert.Equal(exitCode, outcome.Issue.ExitCode);
        Assert.Equal("The file 'episode.mkv' could not be opened for reading: open file error.", outcome.Issue.Message);
        Assert.False(outcome.Completed);
    }

    [Fact]
    public void ProbeExit0WithCleanJsonHasNoIssue()
    {
        var outcome = MkvMergeRunner.ClassifyProbe(File, Label, 0, GoodJson, string.Empty);
        Assert.NotNull(outcome.Identification);
        Assert.Null(outcome.Issue);
    }

    [Fact]
    public void ProbeExit2IsErrorAndHasNoIdentification()
    {
        var outcome = MkvMergeRunner.ClassifyProbe(File, Label, 2, string.Empty, "Error: The file 'episode.mkv' could not be opened for reading: the file is too small.\n");
        Assert.Null(outcome.Identification);
        Assert.NotNull(outcome.Issue);
        Assert.Equal(MuxIssueSeverity.Error, outcome.Issue!.Severity);
        Assert.Equal(MuxIssueStage.Probe, outcome.Issue.Stage);
        Assert.Equal(2, outcome.Issue.ExitCode);
        Assert.Contains("could not be opened", outcome.Issue.Details);
    }

    [Fact]
    public void ProbeJsonParseErrorIsError()
    {
        var outcome = MkvMergeRunner.ClassifyProbe(File, Label, 0, "{ this is not json", string.Empty);
        Assert.Null(outcome.Identification);
        Assert.Equal(MuxIssueSeverity.Error, outcome.Issue!.Severity);
        Assert.Equal(MuxIssueStage.Probe, outcome.Issue.Stage);
        Assert.Contains("could not be read", outcome.Issue.Message);
    }

    [Fact]
    public void ProbeEmptyJsonIsError()
    {
        var outcome = MkvMergeRunner.ClassifyProbe(File, Label, 0, string.Empty, string.Empty);
        Assert.Null(outcome.Identification);
        Assert.Equal(MuxIssueSeverity.Error, outcome.Issue!.Severity);
    }

    [Fact]
    public void ProbeUnrecognizedContainerIsError()
    {
        var json = """{"container":{"recognized":false,"supported":false},"tracks":[]}""";
        var outcome = MkvMergeRunner.ClassifyProbe(File, Label, 0, json, string.Empty);
        Assert.Null(outcome.Identification);
        Assert.Equal(MuxIssueSeverity.Error, outcome.Issue!.Severity);
    }

    [Fact]
    public void ProbeExit1KeepsIdentificationAndRecordsWarning()
    {
        var json = """{"container":{"recognized":true,"supported":true},"tracks":[],"warnings":["The file is damaged."]}""";
        var outcome = MkvMergeRunner.ClassifyProbe(File, Label, 1, json, string.Empty);
        Assert.NotNull(outcome.Identification);
        Assert.Equal(MuxIssueSeverity.Warning, outcome.Issue!.Severity);
        Assert.Equal(MuxIssueStage.Probe, outcome.Issue.Stage);
        Assert.Equal("The file is damaged.", outcome.Issue.Message);
    }

    [Fact]
    public void ExtractLinesStripsPrefixesAndDuplicates()
    {
        var lines = MkvMergeRunner.ExtractLines("Progress: 10%\nWarning: a\nwarning: a\n#GUI#warning b\nError: c\n", "Warning:");
        Assert.Equal(["a", "b"], lines);
    }

    [Fact]
    public void TrackerStartsEmpty()
    {
        var tracker = new IssueAckTracker();
        Assert.False(tracker.HasUnacknowledgedIssues);
        Assert.Equal(0, tracker.UnacknowledgedCount);
        Assert.Empty(tracker.UnacknowledgedIssues);
    }

    [Fact]
    public void TrackerKeepsIssuesUntilAcknowledgeAll()
    {
        var tracker = new IssueAckTracker();
        var changes = 0;
        tracker.Changed += (_, _) => changes++;

        tracker.Add(MkvMergeRunner.ClassifyRemux(File, Label, 2, string.Empty, "Error: broken\n").Issue!);
        tracker.Add(MkvMergeRunner.ClassifyRemux(@"C:\season\S03E03\e.mkv", "S03E03", 1, "Warning: odd\n", string.Empty).Issue!);

        Assert.True(tracker.HasUnacknowledgedIssues);
        Assert.Equal(2, tracker.UnacknowledgedCount);
        Assert.Equal(2, tracker.AffectedEpisodeCount);
        Assert.Equal(1, tracker.UnacknowledgedErrorCount);
        Assert.Equal(1, tracker.UnacknowledgedWarningCount);

        // A later clean run or a new folder load adds nothing and must not clear anything.
        tracker.AddRange([]);
        Assert.Equal(2, tracker.UnacknowledgedCount);

        // Reading the list does not clear it.
        _ = tracker.UnacknowledgedIssues;
        Assert.Equal(2, tracker.UnacknowledgedCount);

        tracker.AcknowledgeAll();
        Assert.False(tracker.HasUnacknowledgedIssues);
        Assert.Equal(0, tracker.UnacknowledgedCount);
        Assert.Equal(3, changes);
    }

    [Fact]
    public void TrackerSnapshotIsIndependentOfLaterChanges()
    {
        var tracker = new IssueAckTracker();
        tracker.Add(MkvMergeRunner.ClassifyRemux(File, Label, 1, "Warning: odd\n", string.Empty).Issue!);
        var snapshot = tracker.UnacknowledgedIssues;
        tracker.AcknowledgeAll();
        Assert.Single(snapshot);
    }
}
