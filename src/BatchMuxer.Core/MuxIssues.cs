namespace BatchMuxer.Core;

public enum MuxIssueSeverity
{
    Warning,
    Error,
}

public enum MuxIssueStage
{
    Probe,
    Mux,
}

/// <summary>One warning or error for one episode, from the pre-mux probe or from the mux itself.</summary>
public sealed record MuxIssue
{
    public required MuxIssueSeverity Severity { get; init; }
    public required MuxIssueStage Stage { get; init; }
    public required string FilePath { get; init; }
    public required string EpisodeLabel { get; init; }
    public int? ExitCode { get; init; }
    public required string Message { get; init; }
    public string Details { get; init; } = string.Empty;

    public string SeverityText => Severity == MuxIssueSeverity.Error ? "Error" : "Warning";

    public string StageText => Stage == MuxIssueStage.Probe ? "Probe (before mux)" : "Mux";

    public string ExitCodeText => ExitCode is int code ? $"exit code {code}" : "no exit code";
}

/// <summary>
/// Holds warnings and errors until the user explicitly acknowledges them.
/// Loading another folder or starting a clean run never clears them; only <see cref="AcknowledgeAll"/> does.
/// </summary>
public sealed class IssueAckTracker
{
    private readonly List<MuxIssue> _issues = [];

    public event EventHandler? Changed;

    public bool HasUnacknowledgedIssues => _issues.Count > 0;

    public int UnacknowledgedCount => _issues.Count;

    public IReadOnlyList<MuxIssue> UnacknowledgedIssues => _issues.ToArray();

    public int AffectedEpisodeCount => _issues.Select(i => i.FilePath).Distinct(StringComparer.OrdinalIgnoreCase).Count();

    public int UnacknowledgedErrorCount => _issues.Count(i => i.Severity == MuxIssueSeverity.Error);

    public int UnacknowledgedWarningCount => _issues.Count(i => i.Severity == MuxIssueSeverity.Warning);

    public void Add(MuxIssue issue)
    {
        ArgumentNullException.ThrowIfNull(issue);
        _issues.Add(issue);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void AddRange(IEnumerable<MuxIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(issues);
        var any = false;
        foreach (var issue in issues)
        {
            _issues.Add(issue);
            any = true;
        }

        if (any)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The only way to clear the list. Call it from the user's Acknowledge action.</summary>
    public void AcknowledgeAll()
    {
        if (_issues.Count == 0)
        {
            return;
        }

        _issues.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
