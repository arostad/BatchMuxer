namespace BatchMuxer.Core;

/// <summary>One file to mux in a season run.</summary>
public sealed class SeasonMuxItem
{
    public required EpisodeSource Source { get; init; }
    public required string EpisodeLabel { get; init; }

    /// <summary>Probe result. Null when the file could not be read; the item is then skipped.</summary>
    public MkvIdentification? Probe { get; init; }

    /// <summary>Probe error recorded when the folder was loaded, if any.</summary>
    public string? ProbeError { get; init; }

    /// <summary>Quality tag for this episode's output name; null uses the naming config's tag.</summary>
    public string? QualityTagOverride { get; init; }
}

public sealed class SeasonMuxResult
{
    public bool Canceled { get; init; }

    /// <summary>Files muxed successfully (including those that finished with warnings).</summary>
    public int Done { get; init; }

    public int Warned { get; init; }

    /// <summary>Files finished (muxed, failed, or skipped) when the run ended.</summary>
    public int CompletedFiles { get; init; }

    public int TotalFiles { get; init; }

    public List<MuxIssue> Issues { get; } = [];
}

/// <summary>Muxes a season file by file, reporting per-file and overall progress, and supports cancellation.</summary>
public sealed class SeasonMuxer
{
    private readonly MkvMergeRunner _runner;

    public SeasonMuxer(MkvMergeRunner runner)
    {
        _runner = runner;
    }

    public async Task<SeasonMuxResult> RunAsync(
        string droppedRoot,
        MuxRuleConfig rules,
        IReadOnlyList<SeasonMuxItem> items,
        IReadOnlySet<string>? alreadyReportedProbeFailures = null,
        IProgress<MuxProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(items);

        var total = items.Count;
        var done = 0;
        var warned = 0;
        var completed = 0;
        var issues = new List<MuxIssue>();
        var canceled = false;

        for (var index = 0; index < total; index++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                canceled = true;
                break;
            }

            var item = items[index];
            var fileIndex = index + 1;
            var outputName = PlannedOutputName(droppedRoot, rules, item.Source, item.QualityTagOverride);

            void Report(double filePercent, MuxPhase phase = MuxPhase.Muxing) =>
                progress?.Report(new MuxProgress(
                    fileIndex,
                    total,
                    completed,
                    outputName,
                    filePercent,
                    MuxProgressMath.OverallPercent(completed, filePercent, total),
                    phase));

            Report(0);

            if (item.Probe is null || item.Source.Season is not int season || item.Source.Episode is not int episode)
            {
                var alreadyReported = alreadyReportedProbeFailures?.Contains(item.Source.InputPath) == true;
                if (!alreadyReported)
                {
                    issues.Add(new MuxIssue
                    {
                        Severity = MuxIssueSeverity.Error,
                        Stage = MuxIssueStage.Probe,
                        FilePath = item.Source.InputPath,
                        EpisodeLabel = item.EpisodeLabel,
                        Message = item.ProbeError ?? (item.Probe is null
                            ? "Episode was not read, so it was not muxed."
                            : "Could not read a season/episode number, so it was not muxed."),
                    });
                }

                completed++;
                Report(100);
                continue;
            }

            var output = ReleaseInfoWriter.EpisodeOutputPath(droppedRoot, rules.Naming, season, episode, item.Source.EpisodeEnd, item.QualityTagOverride);
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            var plan = TrackPlanner.Plan(item.Probe, rules, item.Source.InputPath, output);
            var fileProgress = new InlineProgress(pct => Report(pct));
            try
            {
                var outcome = await _runner.RemuxDetailedAsync(plan.MkvMergeArguments, item.Source.InputPath, item.EpisodeLabel, fileProgress, cancellationToken).ConfigureAwait(false);
                if (outcome.Canceled)
                {
                    canceled = true;
                    break;
                }

                if (outcome.Issue is { } issue)
                {
                    issues.Add(issue);
                    if (issue.Severity == MuxIssueSeverity.Warning)
                    {
                        warned++;
                        done++;
                    }
                }
                else
                {
                    done++;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                MkvMergeRunner.DeletePartialOutput(output);
                canceled = true;
                break;
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                issues.Add(new MuxIssue
                {
                    Severity = MuxIssueSeverity.Error,
                    Stage = MuxIssueStage.Mux,
                    FilePath = item.Source.InputPath,
                    EpisodeLabel = item.EpisodeLabel,
                    Message = ex.Message,
                });
            }

            completed++;
            Report(100);
        }

        if (!canceled && !cancellationToken.IsCancellationRequested)
        {
            progress?.Report(new MuxProgress(total, total, completed, string.Empty, 100, MuxProgressMath.OverallPercent(completed, 0, total), MuxPhase.WritingReleaseInfo));
            try
            {
                var seasons = items.Where(i => i.Source.Season is not null).Select(i => i.Source.Season!.Value).Distinct().ToList();
                foreach (var season in seasons)
                {
                    var inSeason = items.Where(i => i.Source.Season == season).Select(i => i.Source);
                    await ReleaseInfoWriter.WriteAsync(ReleaseInfoWriter.ReleaseInfoPath(droppedRoot, rules.Naming, season), inSeason, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                canceled = true;
            }
        }

        if (cancellationToken.IsCancellationRequested)
        {
            canceled = true;
        }

        var result = new SeasonMuxResult
        {
            Canceled = canceled,
            Done = done,
            Warned = warned,
            CompletedFiles = completed,
            TotalFiles = total,
        };
        result.Issues.AddRange(issues);

        var finalPhase = canceled ? MuxPhase.Canceled : MuxPhase.Complete;
        var overall = canceled ? MuxProgressMath.OverallPercent(completed, 0, total) : 100;
        progress?.Report(new MuxProgress(Math.Min(completed + (canceled ? 1 : 0), total), total, completed, string.Empty, canceled ? 0 : 100, overall, finalPhase));
        return result;
    }

    /// <summary>Output file name the After preview shows for this episode, or the release name when it cannot be planned.</summary>
    public static string PlannedOutputName(string droppedRoot, MuxRuleConfig rules, EpisodeSource source, string? qualityTag = null)
    {
        if (source.Season is int s && source.Episode is int ep && !string.IsNullOrWhiteSpace(rules.Naming.ShowName))
        {
            return Path.GetFileName(ReleaseInfoWriter.EpisodeOutputPath(droppedRoot, rules.Naming, s, ep, source.EpisodeEnd, qualityTag));
        }

        return source.ReleaseName;
    }

    /// <summary>Reports synchronously on the calling thread so progress order is preserved.</summary>
    private sealed class InlineProgress(Action<int> handler) : IProgress<int>
    {
        public void Report(int value) => handler(value);
    }
}
