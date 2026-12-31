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

    /// <summary>Before-pane keep/drop overrides for this episode, keyed by source track id; null when none.</summary>
    public IReadOnlyDictionary<int, bool>? TrackOverrides { get; init; }

    /// <summary>Before-pane chapters keep/drop override for this episode; null follows the global Include chapters setting.</summary>
    public bool? KeepChaptersOverride { get; init; }

    /// <summary>After-pane track name overrides for this episode, keyed by source track id; blank clears the name.</summary>
    public IReadOnlyDictionary<int, string>? TrackNameOverrides { get; init; }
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

/// <summary>Muxes a season sequentially or concurrently (up to <c>maxConcurrentJobs</c>), reporting per-file and overall progress, and supports cancellation.</summary>
public sealed class SeasonMuxer
{
    private readonly MkvMergeRunner _runner;

    public SeasonMuxer(MkvMergeRunner runner)
    {
        _runner = runner;
    }

    public Task<SeasonMuxResult> RunAsync(
        string droppedRoot,
        MuxRuleConfig rules,
        IReadOnlyList<SeasonMuxItem> items,
        IReadOnlySet<string>? alreadyReportedProbeFailures = null,
        IProgress<MuxProgress>? progress = null,
        CancellationToken cancellationToken = default)
        => RunAsync(droppedRoot, rules, items, alreadyReportedProbeFailures, progress, maxConcurrentJobs: 1, onJobEvent: null, cancellationToken);

    public async Task<SeasonMuxResult> RunAsync(
        string droppedRoot,
        MuxRuleConfig rules,
        IReadOnlyList<SeasonMuxItem> items,
        IReadOnlySet<string>? alreadyReportedProbeFailures,
        IProgress<MuxProgress>? progress,
        int maxConcurrentJobs,
        Action<SeasonJobEvent>? onJobEvent = null,
        CancellationToken cancellationToken = default,
        ReleaseInfoSource releaseInfoSource = ReleaseInfoSource.Auto,
        bool replaceDotsInReleaseInfoFileNames = true)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(items);

        // Freeze the rules and naming for this batch: the caller's config is the live main-screen state.
        rules = rules.Clone();

        var total = items.Count;
        var concurrency = AppSettings.ClampConcurrentJobs(maxConcurrentJobs);
        var done = 0;
        var warned = 0;
        var completed = 0;
        var issues = new List<MuxIssue>();
        var canceled = false;
        var itemPercents = new double[total];
        var sync = new object();
        var createdDirs = new CreatedOutputDirectories();

        double ComputeOverallLocked()
        {
            if (total <= 0)
            {
                return 0;
            }

            double sum = 0;
            for (var i = 0; i < total; i++)
            {
                sum += itemPercents[i];
            }

            return Math.Clamp(sum / total, 0, 100);
        }

        void ReportProgress(int fileIndex, string outputName, double filePercent, MuxPhase phase = MuxPhase.Muxing)
        {
            int completedSnapshot;
            double overall;
            lock (sync)
            {
                completedSnapshot = completed;
                overall = concurrency == 1
                    ? MuxProgressMath.OverallPercent(completed, filePercent, total)
                    : ComputeOverallLocked();
            }

            progress?.Report(new MuxProgress(
                fileIndex,
                total,
                completedSnapshot,
                outputName,
                filePercent,
                overall,
                phase));
        }

        using var semaphore = new SemaphoreSlim(concurrency, concurrency);
        var tasks = new List<Task>(total);

        for (var i = 0; i < total; i++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                lock (sync)
                {
                    canceled = true;
                }

                break;
            }

            try
            {
                await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                lock (sync)
                {
                    canceled = true;
                }

                break;
            }

            var index = i;
            var item = items[index];
            var fileIndex = index + 1;
            var outputName = PlannedOutputName(droppedRoot, rules, item.Source, item.QualityTagOverride);

            var task = Task.Run(async () =>
            {
                try
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        lock (sync)
                        {
                            canceled = true;
                        }

                        return;
                    }

                    var plannedOutputPath = item.Source.Season is int ps && item.Source.Episode is int pe && !string.IsNullOrWhiteSpace(rules.Naming.ShowName)
                        ? ReleaseInfoWriter.EpisodeOutputPath(droppedRoot, rules.Naming, ps, pe, item.Source.EpisodeEnd, item.QualityTagOverride)
                        : outputName;

                    var cliLog = new MuxCliLog();
                    onJobEvent?.Invoke(new SeasonJobEvent(index, SeasonJobEventKind.Started, 0, JobStatus.Running, plannedOutputPath, CliLog: cliLog));
                    ReportProgress(fileIndex, outputName, 0);

                    if (item.Probe is null || item.Source.Season is not int season || item.Source.Episode is not int episode)
                    {
                        var issue = new MuxIssue
                        {
                            Severity = MuxIssueSeverity.Error,
                            Stage = MuxIssueStage.Probe,
                            FilePath = item.Source.InputPath,
                            EpisodeLabel = item.EpisodeLabel,
                            Message = item.ProbeError ?? (item.Probe is null
                                ? "Episode was not read, so it was not muxed."
                                : "Could not read a season/episode number, so it was not muxed."),
                        };
                        var alreadyReported = alreadyReportedProbeFailures?.Contains(item.Source.InputPath) == true;
                        lock (sync)
                        {
                            if (!alreadyReported)
                            {
                                issues.Add(issue);
                            }

                            itemPercents[index] = 100;
                            completed++;
                        }

                        cliLog.AddNote("BatchMuxer: " + issue.Message);
                        cliLog.Finish(null, null);
                        onJobEvent?.Invoke(new SeasonJobEvent(index, SeasonJobEventKind.Completed, 100, JobStatus.Failed, plannedOutputPath, issue, cliLog));
                        ReportProgress(fileIndex, outputName, 100);
                        return;
                    }

                    var output = ReleaseInfoWriter.EpisodeOutputPath(droppedRoot, rules.Naming, season, episode, item.Source.EpisodeEnd, item.QualityTagOverride);
                    createdDirs.EnsureCreated(Path.GetDirectoryName(output)!);
                    var plan = TrackPlanner.Plan(item.Probe, rules, item.Source.InputPath, output, item.TrackOverrides, item.KeepChaptersOverride, item.TrackNameOverrides);
                    var fileProgress = new InlineProgress(pct =>
                    {
                        lock (sync)
                        {
                            itemPercents[index] = pct;
                        }

                        onJobEvent?.Invoke(new SeasonJobEvent(index, SeasonJobEventKind.Progress, pct, JobStatus.Running, output));
                        ReportProgress(fileIndex, outputName, pct);
                    });

                    try
                    {
                        var outcome = await _runner.RemuxDetailedAsync(plan.MkvMergeArguments, item.Source.InputPath, item.EpisodeLabel, fileProgress, cancellationToken, cliLog).ConfigureAwait(false);
                        if (outcome.Canceled)
                        {
                            double pct;
                            lock (sync)
                            {
                                canceled = true;
                                pct = itemPercents[index];
                            }

                            onJobEvent?.Invoke(new SeasonJobEvent(index, SeasonJobEventKind.Completed, pct, JobStatus.Canceled, output, CliLog: cliLog));
                            return;
                        }

                        JobStatus finalStatus;
                        MuxIssue? finalIssue = outcome.Issue;
                        lock (sync)
                        {
                            if (outcome.Issue is { } issue)
                            {
                                issues.Add(issue);
                                if (issue.Severity == MuxIssueSeverity.Warning)
                                {
                                    warned++;
                                    done++;
                                    finalStatus = JobStatus.CompletedWithWarnings;
                                }
                                else
                                {
                                    finalStatus = JobStatus.Failed;
                                }
                            }
                            else
                            {
                                done++;
                                finalStatus = JobStatus.CompletedOk;
                            }

                            itemPercents[index] = 100;
                            completed++;
                        }

                        onJobEvent?.Invoke(new SeasonJobEvent(index, SeasonJobEventKind.Completed, 100, finalStatus, output, finalIssue, cliLog));
                        ReportProgress(fileIndex, outputName, 100);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        MkvMergeRunner.DeletePartialOutput(output);
                        double pct;
                        lock (sync)
                        {
                            canceled = true;
                            pct = itemPercents[index];
                        }

                        cliLog.AddNote("BatchMuxer: canceled; the partial output file was deleted.");
                        onJobEvent?.Invoke(new SeasonJobEvent(index, SeasonJobEventKind.Completed, pct, JobStatus.Canceled, output, CliLog: cliLog));
                    }
                    catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
                    {
                        var issue = new MuxIssue
                        {
                            Severity = MuxIssueSeverity.Error,
                            Stage = MuxIssueStage.Mux,
                            FilePath = item.Source.InputPath,
                            EpisodeLabel = item.EpisodeLabel,
                            Message = ex.Message,
                        };
                        lock (sync)
                        {
                            issues.Add(issue);
                            itemPercents[index] = 100;
                            completed++;
                        }

                        cliLog.AddNote("BatchMuxer: " + ex.Message);
                        cliLog.Finish(null, null);
                        onJobEvent?.Invoke(new SeasonJobEvent(index, SeasonJobEventKind.Completed, 100, JobStatus.Failed, output, issue, cliLog));
                        ReportProgress(fileIndex, outputName, 100);
                    }
                }
                finally
                {
                    semaphore.Release();
                }
            }, CancellationToken.None);

            if (concurrency == 1)
            {
                await task.ConfigureAwait(false);
            }
            else
            {
                tasks.Add(task);
            }
        }

        if (tasks.Count > 0)
        {
            await Task.WhenAll(tasks).ConfigureAwait(false);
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
                    await ReleaseInfoWriter.WriteAsync(ReleaseInfoWriter.ReleaseInfoPath(droppedRoot, rules.Naming, season), inSeason, releaseInfoSource, replaceDotsInReleaseInfoFileNames, cancellationToken).ConfigureAwait(false);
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

        if (canceled)
        {
            // All jobs have stopped; remove only output folders this run created that are now completely empty.
            createdDirs.PruneEmptyCreated();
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
