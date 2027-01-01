using System.Collections.ObjectModel;
using System.Globalization;
using BatchMuxer.Core;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace BatchMuxer.App;

public sealed class EpisodeItem : System.ComponentModel.INotifyPropertyChanged
{
    private bool _isIncluded = true;

    /// <summary>Checked by default; unchecked episodes are dimmed and left out of the multiplex job.</summary>
    public bool IsIncluded
    {
        get => _isIncluded;
        set
        {
            if (_isIncluded == value)
            {
                return;
            }

            _isIncluded = value;
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(IsIncluded)));
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(IncludeOpacity)));
        }
    }

    /// <summary>Dimmed like an unchecked Before row when the episode is excluded.</summary>
    public double IncludeOpacity => _isIncluded ? 1.0 : 0.45;

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    public required EpisodeSource Source { get; init; }
    public MkvIdentification? Probe { get; set; }
    public EpisodeMuxPlan? Plan { get; set; }
    public string? Error { get; set; }

    public string Label => EpisodeItem.LabelFor(Source);

    public string Display => EpisodeLabels.Format(Source.Season, Source.Episode, Source.EpisodeEnd, Source.ReleaseName, "  ");

    public static string LabelFor(EpisodeSource source) =>
        EpisodeLabels.Format(source.Season, source.Episode, source.EpisodeEnd, source.ReleaseName);
}

/// <summary>One aligned row: the Before track on the left, the same track after muxing (new number) on the right.</summary>
public sealed class CompareRow
{
    public required string BeforeHeader { get; init; }
    public required string BeforeDetail { get; init; }
    public required string AfterHeader { get; init; }
    public required string AfterDetail { get; init; }

    /// <summary>Dimmed for dropped tracks, whose After cell is an empty slot.</summary>
    public double AfterOpacity { get; init; } = 1.0;

    /// <summary>Dimmed on the Before side when the track or Chapters row is unchecked (dropped).</summary>
    public double BeforeOpacity { get; init; } = 1.0;

    /// <summary>Source track id of the Before track; -1 for message rows.</summary>
    public int SourceId { get; init; } = -1;

    /// <summary>True for the Chapters row shown at the bottom of the comparison.</summary>
    public bool IsChaptersRow { get; init; }

    /// <summary>Checked when the track is kept in the plan.</summary>
    public bool IsKept { get; init; }

    public Visibility CheckBoxVisibility { get; init; } = Visibility.Collapsed;

    /// <summary>True for a kept output track, which can be renamed on the After side.</summary>
    public bool CanRename { get; init; }

    public Visibility RenameVisibility => CanRename ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Planned output track name; null or empty when the output track is unnamed.</summary>
    public string? OutputName { get; init; }

    /// <summary>Alternating band behind this row on both the Before and After sides; transparent on even rows.</summary>
    public Brush RowBackground { get; set; } = new SolidColorBrush(Microsoft.UI.Colors.Transparent);

    public static CompareRow Message(string header, string detail) => new()
    {
        BeforeHeader = header,
        BeforeDetail = detail,
        AfterHeader = string.Empty,
        AfterDetail = string.Empty,
    };

    public static CompareRow Chapters(int entries, bool kept)
    {
        var label = $"Chapters — {entries} {(entries == 1 ? "entry" : "entries")}";
        return new CompareRow
        {
            BeforeHeader = $"{label}  —  {(kept ? "Kept" : "Dropped")}",
            BeforeDetail = string.Empty,
            AfterHeader = kept ? label : "—",
            AfterDetail = kept ? string.Empty : "Dropped",
            AfterOpacity = kept ? 1.0 : 0.45,
            BeforeOpacity = kept ? 1.0 : 0.45,
            IsKept = kept,
            CheckBoxVisibility = Visibility.Visible,
            IsChaptersRow = true,
        };
    }

    public ComparisonLine? BeforeHeaderHighlight { get; init; }
    public ComparisonLine? BeforeDetailHighlight { get; init; }
    public ComparisonLine? AfterHeaderHighlight { get; init; }
    public ComparisonLine? AfterDetailHighlight { get; init; }

    public ComparisonLine BeforeHeaderLine => BeforeHeaderHighlight ?? ComparisonLine.Plain(BeforeHeader);
    public ComparisonLine BeforeDetailLine => BeforeDetailHighlight ?? ComparisonLine.Plain(BeforeDetail);
    public ComparisonLine AfterHeaderLine => AfterHeaderHighlight ?? ComparisonLine.Plain(AfterHeader);
    public ComparisonLine AfterDetailLine => AfterDetailHighlight ?? ComparisonLine.Plain(AfterDetail);

    public static CompareRow From(ComparisonRow row)
    {
        var text = ComparisonText.Build(row);
        if (row.After is not { } after)
        {
            return new CompareRow
            {
                BeforeHeader = text.BeforeHeader.Text,
                BeforeDetail = text.BeforeDetail.Text,
                AfterHeader = text.AfterHeader.Text,
                AfterDetail = text.AfterDetail.Text,
                AfterOpacity = 0.45,
                BeforeOpacity = 0.45,
                SourceId = row.Before.SourceId,
                IsKept = false,
                CheckBoxVisibility = Visibility.Visible,
            };
        }

        return new CompareRow
        {
            BeforeHeader = text.BeforeHeader.Text,
            BeforeDetail = text.BeforeDetail.Text,
            AfterHeader = text.AfterHeader.Text,
            AfterDetail = text.AfterDetail.Text,
            BeforeHeaderHighlight = text.BeforeHeader,
            BeforeDetailHighlight = text.BeforeDetail,
            AfterHeaderHighlight = text.AfterHeader,
            AfterDetailHighlight = text.AfterDetail,
            SourceId = row.Before.SourceId,
            IsKept = true,
            CheckBoxVisibility = Visibility.Visible,
            CanRename = true,
            OutputName = after.Name,
        };
    }
}

public partial class MainWindow : Window
{
    private readonly AppSettings _settings = SettingsStore.Load();
    private readonly ObservableCollection<EpisodeItem> _episodes = [];
    private readonly List<LanguageCorrection> _languageCorrections = [];
    private readonly ObservableCollection<string> _customRules = [];
    private SeasonScan? _scan;
    private readonly IssueAckTracker _issues = new();
    private WindowChrome? _chrome;
    private AppWindow? _appWindow;
    private bool _loading = true;
    private bool _busy;
    private readonly ImdbYearLookup _imdb = new();
    private CancellationTokenSource? _imdbCts;
    private bool _applyingLookup;
    private readonly ObservableCollection<JobQueueRowItem> _jobQueue = [];
    private readonly HashSet<string> _activeBatchJobIds = [];
    private readonly DispatcherTimer _blinkTimer = new() { Interval = TimeSpan.FromMilliseconds(650) };
    private bool _blinkLit = true;
    private bool _scanning;
    private bool _onJobQueueTab;
    private JobQueueSummary _queueSummary = new(0, 0, 0, 0, 0, 0);

    public MainWindow()
    {
        InitializeComponent();
        AppAccent.Attach(RootGrid);
        AppAccent.ApplyToMuxButton(MuxButton);
        Title = "BatchMuxer";

        EpisodeList.ItemsSource = _episodes;
        CustomRulesList.ItemsSource = _customRules;
        JobQueueList.ItemsSource = _jobQueue;
        InitializeEpisodeMultiSelect();

        foreach (var entry in JobQueueStore.Load())
        {
            _jobQueue.Add(new JobQueueRowItem(entry));
        }

        _blinkTimer.Tick += (_, _) =>
        {
            _blinkLit = !_blinkLit;
            ApplyStatusBarBlinkVisuals();
        };

        JobQueueRowItem.Use24HourTime = _settings.Use24HourTime;
        LoadSettingsIntoUi();
        _loading = false;
        ApplyTheme(_settings.Rules.Theme);
        _issues.Changed += (_, _) => DispatcherQueue.TryEnqueue(UpdateIssueBanner);
        RefreshQueueUi();

        Activated += OnFirstActivated;
        RootGrid.Loaded += (_, _) =>
        {
            SyncTitleBar();
            UpdateTabVisuals();
            ApplyStatusBarBlinkVisuals();
            var args = Environment.GetCommandLineArgs().Skip(1).ToArray();
            if (args.Any(a => string.Equals(a, "--tab=queue", StringComparison.OrdinalIgnoreCase)))
            {
                SelectTab(jobQueue: true);
            }
            if (args.Any(a => string.Equals(a, "--about", StringComparison.OrdinalIgnoreCase)))
            {
                _ = ShowAboutAsync(null);
            }
        };
        LoadStartupFolderIfRequested();
        StartTestHookIfRequested();

        RootGrid.ActualThemeChanged += (_, _) =>
        {
            RefreshQueueUi();
            SyncTitleBar();
            UpdateIssueBanner();
            UpdateTabVisuals();
            ApplyStatusBarBlinkVisuals();
            RefreshCompareStripes();
            ApplyQueueStatusColors();
        };
        Closed += (_, _) =>
        {
            _blinkTimer.Stop();
            SaveSettings();
            JobQueueStore.Save(_jobQueue.Select(r => r.Entry));
        };
    }

    private MuxRuleConfig Rules => _settings.Rules;

    private void OnFirstActivated(object sender, WindowActivatedEventArgs args)
    {
        Activated -= OnFirstActivated;
        _chrome = WindowChrome.Attach(this);
        _appWindow = _chrome.Window;
        _appWindow.Closing += OnAppWindowClosing;
        SetWindowIcon();
        SyncTitleBar();
        RunNotificationSelfTestIfRequested();
        _ = RunStartupUpdateTasksAsync();
    }

    /// <summary>Verification hook: a season folder path on the command line is loaded at startup.</summary>
    private async void LoadStartupFolderIfRequested()
    {
        var folder = Environment.GetCommandLineArgs().Skip(1).FirstOrDefault(Directory.Exists);
        if (folder is not null)
        {
            await LoadSeasonAsync(folder);
        }
    }
    private void SetWindowIcon()
    {
        try
        {
            var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "BatchMuxer.ico");
            if (_appWindow is not null && File.Exists(icon))
            {
                _appWindow.SetIcon(icon);
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            // The embedded exe icon still shows if the runtime icon cannot be set.
        }
    }

    private void SyncTitleBar()
    {
        _chrome?.SetTitleBarDark(RootGrid.ActualTheme == ElementTheme.Dark);
    }

    /// <summary>Verification hook: BATCHMUXER_NOTIFY_SELFTEST=&lt;file&gt; fires one notification and writes the result.</summary>
    private static void RunNotificationSelfTestIfRequested()
    {
        var path = Environment.GetEnvironmentVariable("BATCHMUXER_NOTIFY_SELFTEST");
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var result = DesktopNotifier.Show("BatchMuxer notification test", "Notifications are working.");
        try
        {
            File.WriteAllText(path, result + Environment.NewLine);
        }
        catch (IOException)
        {
        }
    }

    private void LoadSettingsIntoUi()
    {
        // Show, IMDb year, and quality tag describe the loaded season, so every launch starts blank until a folder is loaded.
        Rules.Naming.ShowName = string.Empty;
        Rules.Naming.Year = null;
        Rules.Naming.QualityTag = string.Empty;
        ShowBox.Text = string.Empty;
        YearBox.Text = string.Empty;
        TagBox.Text = string.Empty;
        Rules.Naming.OutputRootOverride = null;
        OutputFolderBox.Text = _settings.DefaultOutputFolder ?? string.Empty;
        UpdateOutputFolderPlaceholder();
        foreach (var rule in Rules.CustomRules)
        {
            _customRules.Add(rule.NamePattern);
        }
    }

    private void ReadSettingsFromUi()
    {
        Rules.Naming.ShowName = ShowBox.Text.Trim();
        Rules.Naming.Year = int.TryParse(YearBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var y) ? y : null;
        Rules.Naming.QualityTag = TagBox.Text.Trim();
        var outputFolder = OutputFolderBox.Text.Trim().Trim('"');
        // The default output folder is stored separately; only a different folder typed here is a per-season override.
        Rules.Naming.OutputRootOverride = outputFolder.Length == 0 || PathsEqual(outputFolder, _settings.DefaultOutputFolder) ? null : outputFolder;
    }

    private void SaveSettings()
    {
        ReadSettingsFromUi();
        SettingsStore.Save(_settings);
    }

    private void TagBox_TextChanged(object sender, object e)
    {
        if (!_applyingAutoTag)
        {
            var typed = TagBox.Text.Trim();
            // An emptied box means "no tag" for this season; a mixed-resolution season leaves it blank on purpose.
            _qualityTagClearedByUser = typed.Length == 0;
            if (_autoQualityTag is not null && !string.Equals(typed, _autoQualityTag, StringComparison.OrdinalIgnoreCase))
            {
                // The user changed the auto-filled tag; later season loads must not replace their choice.
                _autoQualityTag = null;
            }
        }

        Settings_Changed(sender, e);
    }

    private void Settings_Changed(object sender, object e)
    {
        if (_loading)
        {
            return;
        }

        if (!_applyingLookup && (ReferenceEquals(sender, YearBox) || ReferenceEquals(sender, ShowBox)))
        {
            _imdbCts?.Cancel();
        }

        ReadSettingsFromUi();
        ReplanAll();
        SettingsStore.Save(_settings);
    }


    private static bool PathsEqual(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b)
        && string.Equals(a.Trim().TrimEnd('\\', '/'), b.Trim().TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    private void UpdateOutputFolderPlaceholder()
    {
        OutputFolderBox.PlaceholderText = _settings.DefaultOutputFolder is { } d
            ? $"Default: {d}"
            : @"Default: <parent folder>\MUXED";
    }

    private bool _settingsOpen;

    private async void Settings_Click(object sender, RoutedEventArgs e) => await ShowSettingsAsync(SettingsTab.General);

    private async Task ShowSettingsAsync(SettingsTab tab)
    {
        if (_settingsOpen)
        {
            return;
        }

        _settingsOpen = true;
        try
        {
            var previousTheme = Rules.Theme;
            var previousDefaultOutput = _settings.DefaultOutputFolder;
            var dialog = new SettingsDialog(
                RootGrid.XamlRoot,
                WindowNative.GetWindowHandle(this),
                _settings,
                tab,
                theme =>
                {
                    ApplyTheme(theme);
                    SyncTitleBar();
                },
                () => RootGrid.ActualTheme);
            var saved = await dialog.ShowAsync();
            if (!saved)
            {
                // Theme is previewed live; Cancel puts back the saved theme.
                ApplyTheme(previousTheme);
                SyncTitleBar();
                return;
            }

            var mainOutput = OutputFolderBox.Text.Trim().Trim('"');
            var followedDefault = mainOutput.Length == 0 || PathsEqual(mainOutput, previousDefaultOutput);
            dialog.Draft.ApplyTo(_settings);
            JobQueueRowItem.Use24HourTime = _settings.Use24HourTime;
            foreach (var queueRow in _jobQueue)
            {
                queueRow.NotifyChanged();
            }
            if (followedDefault)
            {
                _loading = true;
                OutputFolderBox.Text = _settings.DefaultOutputFolder ?? string.Empty;
                _loading = false;
            }

            UpdateOutputFolderPlaceholder();
            ApplyTheme(Rules.Theme);
            SyncTitleBar();
            ReadSettingsFromUi();
            SettingsStore.Save(_settings);

            if (_scan is not null)
            {
                MuxButton.IsEnabled = IncludedEpisodes().Any(i => i.Probe is not null)
                    && !_busy
                    && MkvMergeLocator.Resolve(_settings.MkvMergePathOverride).Found;
            }

            ReplanAll();
        }
        finally
        {
            _settingsOpen = false;
        }
    }

    private async Task PromptMkvMergeMissingAsync()
    {
        var dialog = new ContentDialog
        {
            Title = "mkvmerge.exe not found",
            Content = new TextBlock
            {
                Text = "BatchMuxer needs MKVToolNix (mkvmerge.exe) to read and mux files. Open Settings → Dependencies to install it or choose its location.",
                TextWrapping = TextWrapping.Wrap,
            },
            PrimaryButtonText = "Open Settings",
            CloseButtonText = "Close",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = RootGrid.XamlRoot,
            RequestedTheme = RootGrid.ActualTheme,
        };
        ContentDialogResult result;
        try
        {
            result = await AppAccent.ShowDialogAsync(dialog);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            return;
        }

        if (result == ContentDialogResult.Primary)
        {
            await ShowSettingsAsync(SettingsTab.Dependencies);
        }
    }

    private void ApplyTheme(ThemePreference theme)
    {
        RootGrid.RequestedTheme = theme switch
        {
            ThemePreference.Light => ElementTheme.Light,
            ThemePreference.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
    }

    private async void PickFolder_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker
        {
            SuggestedStartLocation = PickerLocationId.ComputerFolder,
        };
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        var folder = await picker.PickSingleFolderAsync();
        if (folder is not null)
        {
            await LoadSeasonAsync(folder.Path);
        }
    }

    private void RootGrid_DragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Link;
            e.DragUIOverride.Caption = "Load season folder";
        }
    }

    private async void RootGrid_Drop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        var items = await e.DataView.GetStorageItemsAsync();
        if (items.OfType<StorageFolder>().FirstOrDefault() is { } folder)
        {
            await LoadSeasonAsync(folder.Path);
        }
    }

    private async Task LoadSeasonAsync(string path)
    {
        if (_busy)
        {
            return;
        }

        var loaded = false;

        _busy = true;
        SetScanningState(true, "Scanning season folder...");
        _episodes.Clear();
        _trackOverrides.Clear();
        _chapterOverrides.Clear();
        _trackNameOverrides.Clear();
        CompareList.ItemsSource = null;
        SetAfterOutputHeader(null);
        FolderText.Text = path;

        try
        {
            _imdbCts?.Cancel();
            // A newly loaded season starts from the default output folder; a per-season override does not carry over.
            _loading = true;
            OutputFolderBox.Text = _settings.DefaultOutputFolder ?? string.Empty;
            Rules.Naming.OutputRootOverride = null;
            _loading = false;
            _languageCorrections.Clear();
            _scan = await Task.Run(() => ReleaseInfoWriter.Scan(path));
            loaded = true;
            var mkvLocation = MkvMergeLocator.Resolve(_settings.MkvMergePathOverride);
            var mkvmerge = mkvLocation.Path;
            var runner = new MkvMergeRunner(mkvmerge);

            var scanIssues = new List<MuxIssue>();
            foreach (var source in _scan.Episodes)
            {
                var item = new EpisodeItem { Source = source };
                if (mkvmerge is null)
                {
                    item.Error = "mkvmerge.exe not found";
                }
                else
                {
                    try
                    {
                        var outcome = await runner.ProbeDetailedAsync(source.InputPath, item.Label);
                        item.Probe = outcome.Identification;
                        if (item.Probe is not null)
                        {
                            _languageCorrections.AddRange(await UndefinedLanguageDetector.ApplyAsync(item.Probe, source.InputPath, item.Label, mkvmerge));
                        }
                        if (outcome.Issue is { } issue)
                        {
                            scanIssues.Add(issue);
                            if (item.Probe is null)
                            {
                                item.Error = issue.Message;
                            }
                        }
                    }
                    catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException or System.Text.Json.JsonException or FileNotFoundException)
                    {
                        item.Error = ex.Message;
                        scanIssues.Add(new MuxIssue
                        {
                            Severity = MuxIssueSeverity.Error,
                            Stage = MuxIssueStage.Probe,
                            FilePath = source.InputPath,
                            EpisodeLabel = item.Label,
                            Message = ex.Message,
                        });
                    }
                }

                _episodes.Add(item);
            }

            if (scanIssues.Count > 0)
            {
                ReportIssues(scanIssues, "scan");
            }

            if (mkvmerge is null)
            {
                FolderText.Text = $"{path}  (mkvmerge.exe not found; see Settings → Dependencies)";
            }

            AutoFillQualityTag(_scan);
            ReplanAll();
            if (_episodes.Count > 0)
            {
                EpisodeList.SelectedIndex = 0;
            }

        }
        finally
        {
            SetScanningState(false, LoadedEpisodesStatus());
            _busy = false;
            UpdateEpisodeInclusionUi();
        }

        if (loaded && _scan is not null && !MkvMergeLocator.Resolve(_settings.MkvMergePathOverride).Found)
        {
            await PromptMkvMergeMissingAsync();
        }

        if (loaded && _scan is not null)
        {
            await LookUpYearForLoadedFolderAsync(_scan);
            await ShowLoadWarningsAsync();
            await PromptNamedExtraSubtitlesAsync();
            await PromptInconsistentChaptersAsync();
        }
    }

    /// <summary>Per-episode chapters keep/drop overrides from the Before-pane Chapters checkbox or the season chapters prompt.</summary>
    private readonly Dictionary<EpisodeItem, bool> _chapterOverrides = [];

    private bool? ChapterOverrideFor(EpisodeItem item) =>
        _chapterOverrides.TryGetValue(item, out var keep) ? keep : null;

    private static bool HasChapters(EpisodeItem item) => item.Probe is { ChapterEntries: > 0 };

    private static string ChapterEpisodeLabel(EpisodeItem item) =>
        item.Source.Season is int s && item.Source.Episode is int e
            ? EpisodeNumberParser.Token(s, e, item.Source.EpisodeEnd)
            : item.Source.ReleaseName;

    /// <summary>
    /// After a season loads with Include chapters on, warn when chapters are missing from some or all episodes.
    /// When chapters are inconsistent, offer to drop them from the whole season (without changing the global setting).
    /// </summary>
    private async Task PromptInconsistentChaptersAsync()
    {
        if (!Rules.IncludeChapters)
        {
            return;
        }

        var readable = _episodes.Where(e => e.Probe is not null).ToList();
        var report = SeasonChapterCheck.Classify(readable.Select(e => (ChapterEpisodeLabel(e), e.Probe!.ChapterEntries)));
        if (report.Status != SeasonChapterStatus.Inconsistent)
        {
            return;
        }

        await WaitForDialogSlotAsync();
        _dialogOpen = true;
        ContentDialogResult result;
        try
        {
            var inconsistent = report.Status == SeasonChapterStatus.Inconsistent;
            var dialog = new ContentDialog
            {
                Title = inconsistent ? "Chapters missing from some episodes" : "No chapters found",
                Content = new TextBlock
                {
                    Text = inconsistent
                        ? report.BuildInconsistentText()
                        : $"None of the {report.TotalEpisodes} loaded episode{(report.TotalEpisodes == 1 ? "" : "s")} contain{(report.TotalEpisodes == 1 ? "s" : "")} chapters.",
                    TextWrapping = TextWrapping.Wrap,
                },
                XamlRoot = RootGrid.XamlRoot,
                RequestedTheme = RootGrid.ActualTheme,
            };
            if (inconsistent)
            {
                dialog.PrimaryButtonText = "Drop chapters for this season";
                dialog.CloseButtonText = "Keep chapters where present";
                dialog.DefaultButton = ContentDialogButton.Close;
            }
            else
            {
                dialog.CloseButtonText = "OK";
            }

            result = await AppAccent.ShowDialogAsync(dialog);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            return;
        }
        finally
        {
            _dialogOpen = false;
        }

        if (report.Status == SeasonChapterStatus.Inconsistent && result == ContentDialogResult.Primary)
        {
            foreach (var episode in _episodes)
            {
                _chapterOverrides[episode] = false;
            }

            ReplanAll();
        }
    }

    private async Task PromptNamedExtraSubtitlesAsync()
    {
        var extras = TrackPlanner.FindUnmatchedNamedExtraSubtitles(_episodes.Where(e => e.Probe is not null).Select(e => e.Probe!), Rules);
        if (extras.Count == 0)
        {
            return;
        }

        var total = _episodes.Count;
        var lines = extras.Select(x => $"\"{x.Name}\" ({x.EpisodeCount} of {total} episode{(total == 1 ? "" : "s")})");
        var body = (extras.Count == 1
            ? "This folder has a named English subtitle track that is not in Custom track rules:"
            : "This folder has named English subtitle tracks that are not in Custom track rules:")
            + "\n\n" + string.Join("\n", lines)
            + "\n\nAdd " + (extras.Count == 1 ? "it" : "them") + " to Custom track rules? Otherwise " + (extras.Count == 1 ? "it stays" : "they stay") + " dropped.";

        await WaitForDialogSlotAsync();
        _dialogOpen = true;
        ContentDialogResult result;
        try
        {
            var dialog = new ContentDialog
            {
                Title = extras.Count == 1 ? "Named subtitle track found" : "Named subtitle tracks found",
                Content = new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap },
                PrimaryButtonText = "Yes, add to custom rules",
                CloseButtonText = "No, drop them",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = RootGrid.XamlRoot,
                RequestedTheme = RootGrid.ActualTheme,
            };
            result = await AppAccent.ShowDialogAsync(dialog);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            return;
        }
        finally
        {
            _dialogOpen = false;
        }

        if (result != ContentDialogResult.Primary)
        {
            return;
        }

        foreach (var extra in extras)
        {
            if (_customRules.Contains(extra.Name, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            _customRules.Add(extra.Name);
            Rules.CustomRules.Add(new CustomTrackRule(extra.Name));
        }

        ReplanAll();
        SettingsStore.Save(_settings);
    }

    /// <summary>Per-episode Before-pane keep/drop overrides, keyed by source track id.</summary>
    private readonly Dictionary<EpisodeItem, Dictionary<int, bool>> _trackOverrides = [];
    private bool _updatingCompare;

    private IReadOnlyDictionary<int, bool>? OverridesFor(EpisodeItem item) =>
        _trackOverrides.TryGetValue(item, out var map) && map.Count > 0 ? map : null;

    private void SetOverride(EpisodeItem item, int sourceId, bool keep)
    {
        if (!_trackOverrides.TryGetValue(item, out var map))
        {
            map = [];
            _trackOverrides[item] = map;
        }

        map[sourceId] = keep;
    }

    private async void BeforeKeep_Click(object sender, RoutedEventArgs e)
    {
        if (_updatingCompare || sender is not CheckBox { DataContext: CompareRow row } box || (row.SourceId < 0 && !row.IsChaptersRow))
        {
            return;
        }

        if (row.IsChaptersRow)
        {
            await ToggleChaptersAsync(box, row);
            return;
        }


        if (PreviewEpisode is not EpisodeItem item || item.Probe is null || item.Plan is null || _muxing)
        {
            ShowSelected();
            return;
        }

        var keep = box.IsChecked == true;
        var track = item.Probe.Tracks.FirstOrDefault(t => t.Id == row.SourceId);
        if (track is null || keep == row.IsKept)
        {
            ShowSelected();
            return;
        }

        var episodeIndex = _episodes.IndexOf(item);
        var matches = TrackPlanner.FindMatchingTracksInOtherEpisodes(_episodes.Select(x => x.Probe).ToList(), episodeIndex, track, Rules);
        var targets = new List<(EpisodeItem Episode, int SourceId)> { (item, track.Id) };

        if (matches.Count > 0)
        {
            var matchedEpisodes = matches.Select(m => m.EpisodeIndex).Distinct().Count() + 1;
            var kind = track.Type switch
            {
                "subtitles" => "subtitles",
                "audio" => "audio",
                "video" => "video",
                _ => "tracks",
            };
            var name = track.Properties.TrackName?.Trim();
            var label = string.IsNullOrEmpty(name)
                ? $"{track.Codec}, {LanguageCodes.Normalize(track.Properties.LanguageIetf ?? track.Properties.Language)}"
                : $"\"{name}\"";
            var verb = keep ? "Keep" : "Drop";

            await WaitForDialogSlotAsync();
            _dialogOpen = true;
            ContentDialogResult choice;
            try
            {
                var dialog = new ContentDialog
                {
                    Title = "Apply track change across season?",
                    Content = new TextBlock
                    {
                        Text = $"{verb} {kind} {label} for all {matchedEpisodes} matching episodes, or only this episode?",
                        TextWrapping = TextWrapping.Wrap,
                    },
                    PrimaryButtonText = $"All matching episodes ({matchedEpisodes})",
                    SecondaryButtonText = "Only this episode",
                    CloseButtonText = "Cancel",
                    DefaultButton = ContentDialogButton.Primary,
                    XamlRoot = RootGrid.XamlRoot,
                    RequestedTheme = RootGrid.ActualTheme,
                };
                choice = await AppAccent.ShowDialogAsync(dialog);
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
            {
                choice = ContentDialogResult.None;
            }
            finally
            {
                _dialogOpen = false;
            }

            if (choice == ContentDialogResult.None)
            {
                ShowSelected();
                return;
            }

            if (choice == ContentDialogResult.Primary)
            {
                foreach (var m in matches)
                {
                    targets.Add((_episodes[m.EpisodeIndex], m.SourceId));
                }
            }
        }

        foreach (var (episode, sourceId) in targets)
        {
            SetOverride(episode, sourceId, keep);
        }

        ReplanAll();
    }



    /// <summary>Per-episode After-pane track name overrides, keyed by source track id. A blank value clears the output name.</summary>
    private readonly Dictionary<EpisodeItem, Dictionary<int, string>> _trackNameOverrides = [];
    private bool _renameBusy;

    private IReadOnlyDictionary<int, string>? NameOverridesFor(EpisodeItem item) =>
        _trackNameOverrides.TryGetValue(item, out var map) && map.Count > 0 ? map : null;

    private void SetNameOverride(EpisodeItem item, int sourceId, string name)
    {
        if (!_trackNameOverrides.TryGetValue(item, out var map))
        {
            map = [];
            _trackNameOverrides[item] = map;
        }

        map[sourceId] = name;
    }

    private static (HighlightedText Header, TextBox Box)? RenameEditors(DependencyObject start)
    {
        // The pencil is a sibling of the StackPanel; the TextBox is inside it.
        // Walk ancestors so cancel/commit from the TextBox can restore the header.
        DependencyObject? current = start;
        while (current is not null)
        {
            if (current is Grid grid && grid.Children.Count > 0 && grid.Children[0] is StackPanel panel
                && panel.Children.Count >= 2
                && panel.Children[0] is HighlightedText header
                && panel.Children[1] is TextBox box)
            {
                return (header, box);
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }

    private void AfterRename_Click(object sender, RoutedEventArgs e)
    {
        if (_muxing || _renameBusy || sender is not Button { DataContext: CompareRow row } button || !row.CanRename)
        {
            return;
        }

        if (RenameEditors(button) is not { } editors)
        {
            return;
        }

        editors.Header.Visibility = Visibility.Collapsed;
        editors.Box.Visibility = Visibility.Visible;
        editors.Box.Text = row.OutputName ?? string.Empty;
        editors.Box.Focus(FocusState.Programmatic);
        editors.Box.SelectAll();
    }

    private async void AfterName_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (sender is not TextBox box)
        {
            return;
        }

        if (e.Key == Windows.System.VirtualKey.Escape)
        {
            e.Handled = true;
            CancelRenameEdit(box);
            return;
        }

        if (e.Key == Windows.System.VirtualKey.Enter)
        {
            e.Handled = true;
            await CommitRenameAsync(box);
        }
    }

    private async void AfterName_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox { Visibility: Visibility.Visible } box)
        {
            await CommitRenameAsync(box);
        }
    }

    private static void CancelRenameEdit(TextBox box)
    {
        box.Visibility = Visibility.Collapsed;
        if (RenameEditors(box) is { } editors)
        {
            editors.Header.Visibility = Visibility.Visible;
        }
    }

    private async Task CommitRenameAsync(TextBox box)
    {
        if (_renameBusy || box.Visibility != Visibility.Visible)
        {
            return;
        }

        if (box.DataContext is not CompareRow row || !row.CanRename)
        {
            CancelRenameEdit(box);
            return;
        }

        var newName = box.Text.Trim();
        var current = row.OutputName ?? string.Empty;
        if (string.Equals(newName, current, StringComparison.Ordinal))
        {
            CancelRenameEdit(box);
            return;
        }

        if (PreviewEpisode is not EpisodeItem item || item.Probe is null || item.Plan is null || _muxing)
        {
            CancelRenameEdit(box);
            return;
        }

        var track = item.Probe.Tracks.FirstOrDefault(t => t.Id == row.SourceId);
        if (track is null)
        {
            CancelRenameEdit(box);
            return;
        }

        _renameBusy = true;
        try
        {
            var episodeIndex = _episodes.IndexOf(item);
            var language = LanguageCodes.Normalize(track.Properties.LanguageIetf ?? track.Properties.Language);
            var matches = TrackPlanner.FindMatchingTracksInOtherEpisodes(_episodes.Select(x => x.Probe).ToList(), episodeIndex, track, Rules)
                .Where(match =>
                {
                    var other = _episodes[match.EpisodeIndex];
                    if (other.Probe is null || other.Plan is null || !other.Plan.After.Any(a => a.SourceId == match.SourceId))
                    {
                        return false;
                    }

                    var candidate = other.Probe.Tracks.FirstOrDefault(t => t.Id == match.SourceId);
                    return candidate is not null
                        && LanguageCodes.Normalize(candidate.Properties.LanguageIetf ?? candidate.Properties.Language) == language;
                })
                .ToList();

            var targets = new List<(EpisodeItem Episode, int SourceId)> { (item, track.Id) };
            if (matches.Count > 0)
            {
                var matchedEpisodes = matches.Select(match => match.EpisodeIndex).Distinct().Count() + 1;
                var kind = track.Type switch
                {
                    "subtitles" => "subtitles",
                    "audio" => "audio",
                    "video" => "video",
                    _ => "tracks",
                };
                var label = string.IsNullOrEmpty(current) ? $"{track.Codec}, {language}" : $"\"{current}\"";
                var action = newName.Length == 0
                    ? $"Clear the name of {kind} {label}"
                    : $"Rename {kind} {label} to \"{newName}\"";

                await WaitForDialogSlotAsync();
                _dialogOpen = true;
                ContentDialogResult choice;
                try
                {
                    var dialog = new ContentDialog
                    {
                        Title = "Apply track name across season?",
                        Content = new TextBlock
                        {
                            Text = $"{action} for all {matchedEpisodes} matching episodes, or only this episode?",
                            TextWrapping = TextWrapping.Wrap,
                        },
                        PrimaryButtonText = $"All matching episodes ({matchedEpisodes})",
                        SecondaryButtonText = "Only this episode",
                        CloseButtonText = "Cancel",
                        DefaultButton = ContentDialogButton.Primary,
                        XamlRoot = RootGrid.XamlRoot,
                        RequestedTheme = RootGrid.ActualTheme,
                    };
                    choice = await AppAccent.ShowDialogAsync(dialog);
                }
                catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
                {
                    choice = ContentDialogResult.None;
                }
                finally
                {
                    _dialogOpen = false;
                }

                if (choice == ContentDialogResult.None)
                {
                    CancelRenameEdit(box);
                    ShowSelected();
                    return;
                }

                if (choice == ContentDialogResult.Primary)
                {
                    foreach (var match in matches)
                    {
                        targets.Add((_episodes[match.EpisodeIndex], match.SourceId));
                    }
                }
            }

            foreach (var (episode, sourceId) in targets)
            {
                SetNameOverride(episode, sourceId, newName);
            }

            ReplanAll();
        }
        finally
        {
            _renameBusy = false;
        }
    }

    private async Task ToggleChaptersAsync(CheckBox box, CompareRow row)
    {
        if (PreviewEpisode is not EpisodeItem item || item.Plan is null || !HasChapters(item) || _muxing)
        {
            ShowSelected();
            return;
        }

        var keep = box.IsChecked == true;
        if (keep == row.IsKept)
        {
            ShowSelected();
            return;
        }

        var withChapters = _episodes.Where(HasChapters).ToList();
        var targets = new List<EpisodeItem> { item };

        if (withChapters.Count > 1)
        {
            var verb = keep ? "Keep" : "Drop";
            await WaitForDialogSlotAsync();
            _dialogOpen = true;
            ContentDialogResult choice;
            try
            {
                var dialog = new ContentDialog
                {
                    Title = "Apply chapters change across season?",
                    Content = new TextBlock
                    {
                        Text = $"{verb} chapters for all {withChapters.Count} episodes with chapters, or only this episode?",
                        TextWrapping = TextWrapping.Wrap,
                    },
                    PrimaryButtonText = $"All episodes with chapters ({withChapters.Count})",
                    SecondaryButtonText = "Only this episode",
                    CloseButtonText = "Cancel",
                    DefaultButton = ContentDialogButton.Primary,
                    XamlRoot = RootGrid.XamlRoot,
                    RequestedTheme = RootGrid.ActualTheme,
                };
                choice = await AppAccent.ShowDialogAsync(dialog);
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
            {
                choice = ContentDialogResult.None;
            }
            finally
            {
                _dialogOpen = false;
            }

            if (choice == ContentDialogResult.None)
            {
                ShowSelected();
                return;
            }

            if (choice == ContentDialogResult.Primary)
            {
                targets = withChapters;
            }
        }

        foreach (var episode in targets)
        {
            _chapterOverrides[episode] = keep;
        }

        ReplanAll();
    }

    /// <summary>Quality tag filled automatically for the last loaded season, so the next season can replace it.</summary>
    private string? _autoQualityTag;
    private bool _applyingAutoTag;

    /// <summary>True after the user empties the Quality tag box, so a blank box means "no tag" rather than per-episode tags.</summary>
    private bool _qualityTagClearedByUser;

    /// <summary>
    /// When the quality tag is blank (or still the tag auto-filled for the previous season), fill it from the loaded
    /// season: the video tracks' actual resolution (3840x2160 -> "4k"), or the release/folder names when the
    /// dimensions are unknown. Mixed resolutions leave the box blank and each episode gets its own tag.
    /// A tag the user typed is never replaced.
    /// </summary>
    private void AutoFillQualityTag(SeasonScan scan)
    {
        _qualityTagClearedByUser = false;
        var current = TagBox.Text.Trim();
        var replaceable = current.Length == 0
            || (_autoQualityTag is not null && string.Equals(current, _autoQualityTag, StringComparison.OrdinalIgnoreCase));
        if (!replaceable)
        {
            return;
        }

        var detected = QualityTagDetector.SharedSeasonTag(
            scan.DroppedRoot,
            _episodes.Select(e => new QualityTagSource(e.Probe, e.Source.ReleaseName)));
        if (detected is null && current.Length == 0)
        {
            return;
        }

        _autoQualityTag = detected;
        _applyingAutoTag = true;
        try
        {
            TagBox.Text = detected ?? string.Empty;
        }
        finally
        {
            _applyingAutoTag = false;
        }
        ReadSettingsFromUi();
    }


    private void AppendMuxHistory(JobQueueEntry entry)
    {
        if (!_settings.MuxHistoryLogEnabled)
        {
            return;
        }

        var dir = MuxHistoryLog.ResolveDirectory(
            _settings.MuxHistoryLogFolder,
            AppContext.BaseDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        MuxHistoryLog.TryAppend(true, dir, entry, _settings.Use24HourTime);
    }
    private void ReplanAll()
    {
        if (_scan is null)
        {
            return;
        }

        // The After preview and the mux both name files from Rules.Naming, so read the visible Quality tag first.
        Rules.Naming.QualityTag = TagBox.Text.Trim();

        foreach (var item in _episodes)
        {
            if (item.Probe is null)
            {
                continue;
            }

            item.Plan = TrackPlanner.Plan(item.Probe, Rules, item.Source.InputPath, OutputPathFor(item), OverridesFor(item), ChapterOverrideFor(item), NameOverridesFor(item));
        }

        ShowSelected();
    }

    /// <summary>Quality tag for one episode's output name (see <see cref="QualityTagDetector.EffectiveEpisodeTag"/>).</summary>
    private string EffectiveQualityTag(EpisodeItem item) =>
        QualityTagDetector.EffectiveEpisodeTag(TagBox.Text, _qualityTagClearedByUser, _scan?.DroppedRoot, item.Probe, item.Source.ReleaseName);

    private string? OutputPathFor(EpisodeItem item)
    {
        var source = item.Source;
        if (_scan is null || source.Season is not int s || source.Episode is not int ep || string.IsNullOrWhiteSpace(Rules.Naming.ShowName))
        {
            return null;
        }

        return ReleaseInfoWriter.EpisodeOutputPath(_scan.DroppedRoot, Rules.Naming, s, ep, source.EpisodeEnd, EffectiveQualityTag(item));
    }

    private async void BrowseOutputFolder_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker
        {
            SuggestedStartLocation = PickerLocationId.ComputerFolder,
        };
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        var folder = await picker.PickSingleFolderAsync();
        if (folder is not null)
        {
            OutputFolderBox.Text = folder.Path;
        }
    }

    private void ClearOutputFolder_Click(object sender, RoutedEventArgs e)
    {
        // Back to the default output folder from Settings, or <parent folder>\MUXED when none is set.
        OutputFolderBox.Text = _settings.DefaultOutputFolder ?? string.Empty;
    }


    private static Brush StripeBrush(int index, ElementTheme theme)
    {
        if (index % 2 == 0)
        {
            return new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        }

        return theme == ElementTheme.Dark
            ? new SolidColorBrush(Windows.UI.Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF))
            : new SolidColorBrush(Windows.UI.Color.FromArgb(0x0E, 0x00, 0x00, 0x00));
    }

    /// <summary>Re-tints the Before/After bands for the current theme; bindings read RowBackground when the rows are realized.</summary>
    private void RefreshCompareStripes()
    {
        if (CompareList.ItemsSource is not IReadOnlyList<CompareRow> rows)
        {
            return;
        }

        for (var i = 0; i < rows.Count; i++)
        {
            rows[i].RowBackground = StripeBrush(i, RootGrid.ActualTheme);
        }

        CompareList.ItemsSource = null;
        CompareList.ItemsSource = rows;
    }


    /// <summary>Checked episodes in list order; unchecked episodes are skipped by the multiplex job.</summary>
    private List<EpisodeItem> IncludedEpisodes() =>
        EpisodeInclusion.IncludedInOrder(_episodes, e => e.IsIncluded);

    private string LoadedEpisodesStatus()
    {
        if (_episodes.Count == 0)
        {
            return "Ready";
        }

        var loaded = $"Loaded {_episodes.Count} episode{(_episodes.Count == 1 ? "" : "s")}";
        var included = IncludedEpisodes().Count;
        return included == _episodes.Count ? loaded : $"{loaded}, {included} checked";
    }

    /// <summary>Start Multiplexing needs a checked, readable episode; Clear needs a loaded list and no scan in progress.</summary>
    private void UpdateEpisodeInclusionUi()
    {
        MuxButton.IsEnabled = !_busy
            && IncludedEpisodes().Any(i => i.Probe is not null)
            && MkvMergeLocator.Resolve(_settings.MkvMergePathOverride).Found;
        ClearEpisodesButton.IsEnabled = !_scanning && (_episodes.Count > 0 || _scan is not null);
    }

    private void EpisodeInclude_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: EpisodeItem item })
        {
            return;
        }

        var gesture = _checkboxGesture is { } g && ReferenceEquals(g.Item, item) ? g : null;
        var selection = gesture?.Selection ?? SelectedEpisodes();
        var included = item.IsIncluded;
        if (selection.Contains(item))
        {
            foreach (var episode in selection)
            {
                if (_episodes.Contains(episode))
                {
                    episode.IsIncluded = included;
                }
            }
        }

        if (gesture is not null)
        {
            RestoreCheckboxSelection(gesture);
            EndCheckboxGesture(gesture);
        }

        RefreshEpisodeInclusionStatus();
    }

    /// <summary>
    /// Clears the loaded season back to the fresh startup state. Queued and running jobs in the Job Queue are untouched.
    /// </summary>
    private void ClearEpisodes_Click(object sender, RoutedEventArgs e)
    {
        if (_scanning)
        {
            return;
        }

        // Stop a pending IMDb lookup so it cannot refill Show or the year after the clear.
        _imdbCts?.Cancel();
        _imdbCts = null;
        LookupButton.IsEnabled = true;
        ImdbCandidatesFlyout.Items.Clear();
        ImdbPickButton.Visibility = Visibility.Collapsed;

        _episodes.Clear();
        _scan = null;
        _trackOverrides.Clear();
        _chapterOverrides.Clear();
        _trackNameOverrides.Clear();
        EpisodeList.SelectedItem = null;
        CompareList.ItemsSource = null;
        SetAfterOutputHeader(null);

        _loading = true;
        _applyingAutoTag = true;
        try
        {
            ShowBox.Text = string.Empty;
            YearBox.Text = string.Empty;
            TagBox.Text = string.Empty;
            Rules.Naming.ShowName = string.Empty;
            Rules.Naming.Year = null;
            Rules.Naming.QualityTag = string.Empty;
            Rules.Naming.OutputRootOverride = null;
            OutputFolderBox.Text = _settings.DefaultOutputFolder ?? string.Empty;
        }
        finally
        {
            _applyingAutoTag = false;
            _loading = false;
        }

        _autoQualityTag = null;
        _qualityTagClearedByUser = false;
        FolderText.Text = "Drop a season folder here";
        UpdateOutputFolderPlaceholder();
        UpdateEpisodeInclusionUi();
        if (!_muxing)
        {
            StatusBarMessageText.Text = "Ready";
        }
    }

    private bool _showSelectedQueued;

    /// <summary>
    /// Rebuilds the Before/After rows. TextChanged (e.g. the IMDb lookup filling Show) can be delivered while the
    /// comparison list is still realizing rows inside measure/arrange, and replacing ItemsSource there throws
    /// "Child collection must not be modified during measure or arrange". Queue the rebuild so it runs after layout,
    /// and coalesce repeated requests into one.
    /// </summary>
    private void ShowSelected()
    {
        if (_showSelectedQueued)
        {
            return;
        }

        _showSelectedQueued = true;
        if (!DispatcherQueue.TryEnqueue(() =>
            {
                _showSelectedQueued = false;
                ShowSelectedNow();
            }))
        {
            _showSelectedQueued = false;
            ShowSelectedNow();
        }
    }

    private void ShowSelectedNow()
    {
        if (PreviewEpisode is not EpisodeItem item)
        {
            return;
        }

        if (item.Plan is null)
        {
            var message = item.Error ?? "Not read";
            CompareList.ItemsSource = new[] { CompareRow.Message(message, item.Source.InputPath) };
            SetAfterOutputHeader(null);
            return;
        }

        _updatingCompare = true;
        try
        {
            var rows = ComparisonRows.Build(item.Plan).Select(CompareRow.From).ToList();
            if (item.Plan.ChapterEntriesBefore > 0)
            {
                rows.Add(CompareRow.Chapters(item.Plan.ChapterEntriesBefore, item.Plan.ChaptersIncluded));
            }

            CompareList.ItemsSource = rows;
            RefreshCompareStripes();
        }
        finally
        {
            _updatingCompare = false;
        }
        SetAfterOutputHeader(item.Plan.OutputPath);
    }

    private void SetAfterOutputHeader(string? output)
    {
        AfterOutputName.Text = output is null ? string.Empty : Path.GetFileName(output);
        AfterOutputFolder.Text = output is null ? string.Empty : Path.GetDirectoryName(output) ?? string.Empty;
        var visibility = output is null ? Visibility.Collapsed : Visibility.Visible;
        AfterOutputName.Visibility = visibility;
        AfterOutputFolder.Visibility = visibility;
    }

    private void AddRule_Click(object sender, RoutedEventArgs e)
    {
        var name = CustomRuleBox.Text.Trim();
        if (name.Length == 0 || _customRules.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        _customRules.Add(name);
        Rules.CustomRules.Add(new CustomTrackRule(name));
        CustomRuleBox.Text = string.Empty;
        ReplanAll();
        SettingsStore.Save(_settings);
    }

    private void RemoveRuleChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: string name })
        {
            return;
        }

        _customRules.Remove(name);
        Rules.CustomRules.RemoveAll(r => string.Equals(r.NamePattern, name, StringComparison.OrdinalIgnoreCase));
        ReplanAll();
        SettingsStore.Save(_settings);
    }

    private CancellationTokenSource? _muxCts;
    private bool _muxing;

    /// <summary>
    /// While a batch runs the button stays visually active (not grayed out) and shows a spinner with "Multiplexing…".
    /// Clicks are ignored meanwhile because MuxSeason_Click returns while _busy is set.
    /// </summary>
    private void SetMuxButtonRunning(bool running)
    {
        if (MuxButton.Content is StackPanel previous)
        {
            previous.Children.Clear();
        }

        MuxButton.Content = null;
        if (!running)
        {
            MuxButtonLabel.Text = "Start Multiplexing";
            MuxButton.Content = MuxButtonLabel;
            return;
        }

        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        panel.Children.Add(new ProgressRing
        {
            Width = 14,
            Height = 14,
            IsActive = true,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = AppAccent.ProgressTextBrush(),
        });
        MuxButtonLabel.Text = "Multiplexing…";
        panel.Children.Add(MuxButtonLabel);
        MuxButton.Content = panel;
    }

    private void SetScanningState(bool scanning, string message)
    {
        _scanning = scanning;
        StatusBarMessageText.Text = message;
        UpdateActivitySpinner();
    }

    private void UpdateActivitySpinner()
    {
        var active = _scanning || _queueSummary.IsRunning;
        StatusActivityRing.IsActive = active;
        StatusActivityRing.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SelectTab(bool jobQueue)
    {
        _onJobQueueTab = jobQueue;
        MultiplexerView.Visibility = jobQueue ? Visibility.Collapsed : Visibility.Visible;
        JobQueueView.Visibility = jobQueue ? Visibility.Visible : Visibility.Collapsed;
        UpdateTabVisuals();
    }

    private void UpdateTabVisuals()
    {
        var accent = LookupBrush("TabActiveIndicatorBrush") ?? new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(255, 0xEF, 0xB1, 0x00));
        var transparent = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        MultiplexerTabIndicator.Background = _onJobQueueTab ? transparent : accent;
        JobQueueTabIndicator.Background = _onJobQueueTab ? accent : transparent;
        MultiplexerTabLabel.FontWeight = _onJobQueueTab ? Microsoft.UI.Text.FontWeights.Normal : Microsoft.UI.Text.FontWeights.SemiBold;
        MultiplexerTabLabel.Opacity = _onJobQueueTab ? 0.75 : 1.0;
        JobQueueTabLabel.FontWeight = _onJobQueueTab ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        JobQueueTabLabel.Opacity = _onJobQueueTab ? 1.0 : 0.75;
    }

    private void MultiplexerTab_Click(object sender, RoutedEventArgs e) => SelectTab(jobQueue: false);

    private void JobQueueTab_Click(object sender, RoutedEventArgs e) => SelectTab(jobQueue: true);

    private void WarningIndicator_Click(object sender, RoutedEventArgs e)
    {
        SelectTab(jobQueue: true);
        var firstWarning = _jobQueue.FirstOrDefault(r => JobQueueLogic.HasWarning(r.Entry));
        if (firstWarning is not null)
        {
            JobQueueList.SelectedItem = firstWarning;
            JobQueueList.ScrollIntoView(firstWarning);
        }
    }

    private void ErrorIndicator_Click(object sender, RoutedEventArgs e)
    {
        SelectTab(jobQueue: true);
        var firstError = _jobQueue.FirstOrDefault(r => JobQueueLogic.HasError(r.Entry));
        if (firstError is not null)
        {
            JobQueueList.SelectedItem = firstError;
            JobQueueList.ScrollIntoView(firstError);
        }
    }

    private void JobQueueList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateSelectedJobDetail();
        UpdateQueueActionButtons();
    }

    private List<JobQueueRowItem> SelectedJobs()
    {
        var selected = JobQueueList.SelectedItems.OfType<JobQueueRowItem>().ToHashSet();
        return _jobQueue.Where(selected.Contains).ToList();
    }

    private void UpdateSelectedJobDetail()
    {
        var selectedCount = JobQueueList.SelectedItems.Count;
        if (selectedCount > 1)
        {
            JobDetailHeader.Text = $"{selectedCount} jobs selected";
            JobDetailPath.Visibility = Visibility.Collapsed;
            JobDetailMessageScroll.Visibility = Visibility.Collapsed;
            return;
        }

        if (JobQueueList.SelectedItem is not JobQueueRowItem row)
        {
            JobDetailHeader.Text = "Select a job to inspect its output path, warnings, or errors.";
            JobDetailPath.Visibility = Visibility.Collapsed;
            JobDetailMessageScroll.Visibility = Visibility.Collapsed;
            return;
        }

        var entry = row.Entry;
        var label = string.IsNullOrWhiteSpace(entry.EpisodeLabel) ? string.Empty : $" — {entry.EpisodeLabel}";
        var exit = entry.ExitCode is int code ? $" (exit code {code})" : string.Empty;
        JobDetailHeader.Text = $"{row.StatusText}{label}{exit}";

        if (!string.IsNullOrWhiteSpace(entry.OutputPath))
        {
            JobDetailPath.Text = $"Output: {entry.OutputPath}";
            JobDetailPath.Visibility = Visibility.Visible;
        }
        else
        {
            JobDetailPath.Visibility = Visibility.Collapsed;
        }

        var details = string.IsNullOrWhiteSpace(entry.IssueDetails) ? entry.IssueMessage : entry.IssueDetails;
        if (!string.IsNullOrWhiteSpace(entry.IssueMessage) && !string.IsNullOrWhiteSpace(details) && !details.Contains(entry.IssueMessage, StringComparison.Ordinal))
        {
            details = entry.IssueMessage + "\n" + details;
        }

        if (!string.IsNullOrWhiteSpace(details))
        {
            JobDetailMessage.Text = details;
            JobDetailMessageScroll.Visibility = Visibility.Visible;
        }
        else
        {
            JobDetailMessageScroll.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateQueueActionButtons()
    {
        var selected = JobQueueList.SelectedItems.OfType<JobQueueRowItem>().ToList();
        ClearSelectedJobButton.IsEnabled = selected.Any(r => JobQueueLogic.CanClearEntry(r.Entry));
        ViewJobLogButton.IsEnabled = selected.Count == 1;
        ClearCompletedJobsButton.IsEnabled = _jobQueue.Any(r => JobQueueLogic.IsCompletedOkOrCanceled(r.Entry));
        ClearIssuesJobsButton.IsEnabled = _jobQueue.Any(r => JobQueueLogic.ShouldPersistOnClose(r.Entry));
        CancelActiveJobsButton.IsEnabled = _muxCts is { IsCancellationRequested: false } && (_queueSummary.PendingCount > 0 || _queueSummary.RunningCount > 0);
    }

    private void ClearSelectedJob_Click(object sender, RoutedEventArgs e) => RemoveQueueJobs(SelectedJobs());

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _queueRemovalMessageTimer;
    private string? _queueRemovalMessage;
    private string _beforeQueueRemovalMessage = string.Empty;

    private void RemoveQueueJobs(IEnumerable<JobQueueRowItem> rows)
    {
        var result = JobQueueLogic.RemoveSelectedJobs(_jobQueue, rows, r => r.Entry);
        foreach (var row in result.Removed)
        {
            _activeBatchJobIds.Remove(row.Entry.Id);
        }

        if (result.Removed.Count > 0)
        {
            JobQueueStore.Save(_jobQueue.Select(r => r.Entry));
        }

        RefreshQueueUi();

        if (result.Retained > 0)
        {
            var message = result.Retained == 1
                ? "1 active job was left in the queue."
                : $"{result.Retained} active jobs were left in the queue.";
            _queueRemovalMessageTimer?.Stop();
            if (_queueRemovalMessage is null || StatusBarMessageText.Text != _queueRemovalMessage)
            {
                _beforeQueueRemovalMessage = StatusBarMessageText.Text;
            }
            _queueRemovalMessage = message;
            StatusBarMessageText.Text = message;
            var timer = DispatcherQueue.CreateTimer();
            timer.Interval = TimeSpan.FromSeconds(4);
            timer.IsRepeating = false;
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                if (StatusBarMessageText.Text == message)
                {
                    StatusBarMessageText.Text = _beforeQueueRemovalMessage;
                }
                _queueRemovalMessage = null;
            };
            _queueRemovalMessageTimer = timer;
            timer.Start();
        }
    }

    private static void SelectContextItem(ListView list, object item)
    {
        if (!list.SelectedItems.Contains(item))
        {
            list.SelectedItems.Clear();
            list.SelectedItems.Add(item);
        }
    }

    private void ClearCompletedJobs_Click(object sender, RoutedEventArgs e)
    {
        for (var i = _jobQueue.Count - 1; i >= 0; i--)
        {
            if (JobQueueLogic.IsCompletedOkOrCanceled(_jobQueue[i].Entry))
            {
                _activeBatchJobIds.Remove(_jobQueue[i].Entry.Id);
                _jobQueue.RemoveAt(i);
            }
        }

        RefreshQueueUi();
    }

    private void ClearIssuesJobs_Click(object sender, RoutedEventArgs e)
    {
        for (var i = _jobQueue.Count - 1; i >= 0; i--)
        {
            if (JobQueueLogic.ShouldPersistOnClose(_jobQueue[i].Entry))
            {
                _activeBatchJobIds.Remove(_jobQueue[i].Entry.Id);
                _jobQueue.RemoveAt(i);
            }
        }

        JobQueueStore.Save(_jobQueue.Select(r => r.Entry));
        RefreshQueueUi();
    }

    private void RefreshQueueUi()
    {
        var summary = JobQueueLogic.ComputeSummary(_jobQueue.Select(r => r.Entry), _activeBatchJobIds);
        _queueSummary = summary;

        JobQueueEmptyText.Visibility = _jobQueue.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ApplyQueueStatusColors();

        StatusJobsText.Text = $"Jobs to execute: {summary.PendingCount} pending, {summary.RunningCount} running";
        StatusWarningsText.Text = $"{summary.WarningCount} {(summary.WarningCount == 1 ? "warning" : "warnings")}";
        StatusErrorsText.Text = $"{summary.ErrorCount} {(summary.ErrorCount == 1 ? "error" : "errors")}";

        const double maxFillWidth = 93.0;
        ActiveProgressFill.Width = Math.Round(Math.Clamp(summary.ActiveJobsPercent, 0, 100) / 100.0 * maxFillWidth);
        ActiveProgressText.Text = $"{Math.Round(summary.ActiveJobsPercent):0}%";
        TotalProgressFill.Width = Math.Round(Math.Clamp(summary.TotalQueuePercent, 0, 100) / 100.0 * maxFillWidth);
        TotalProgressText.Text = $"{Math.Round(summary.TotalQueuePercent):0}%";
        AppAccent.SetProgressText(ActiveProgressText, summary.ActiveJobsPercent, RootGrid.ActualTheme != ElementTheme.Light);
        AppAccent.SetProgressText(TotalProgressText, summary.TotalQueuePercent, RootGrid.ActualTheme != ElementTheme.Light);

        var activeCount = summary.PendingCount + summary.RunningCount;
        var issueCount = summary.WarningCount + summary.ErrorCount;
        if (activeCount > 0)
        {
            JobQueueTabBadgeText.Text = activeCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
            JobQueueTabBadge.Background = LookupBrush("StatusProgressFillBrush") ?? JobQueueTabBadge.Background;
            JobQueueTabBadgeText.Foreground = AppAccent.ProgressTextBrush();
            JobQueueTabBadge.Visibility = Visibility.Visible;
        }
        else if (issueCount > 0)
        {
            JobQueueTabBadgeText.Text = issueCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
            JobQueueTabBadge.Background = LookupBrush(summary.HasErrors ? "ErrorBlinkOnBrush" : "WarningBlinkOnBrush") ?? JobQueueTabBadge.Background;
            JobQueueTabBadgeText.Foreground = new SolidColorBrush(Microsoft.UI.Colors.White);
            JobQueueTabBadge.Visibility = Visibility.Visible;
        }
        else
        {
            JobQueueTabBadge.Visibility = Visibility.Collapsed;
        }

        if (summary.HasWarnings || summary.HasErrors)
        {
            if (!_blinkTimer.IsEnabled)
            {
                _blinkLit = true;
                _blinkTimer.Start();
            }
        }
        else
        {
            _blinkTimer.Stop();
            _blinkLit = true;
        }

        ApplyStatusBarBlinkVisuals();
        UpdateActivitySpinner();
        UpdateQueueActionButtons();
        UpdateSelectedJobDetail();
    }

    /// <summary>Colors the Job Queue Status column by outcome, using brushes for the current Light/Dark theme.</summary>
    private void ApplyQueueStatusColors()
    {
        foreach (var row in _jobQueue)
        {
            var brush = LookupBrush(JobQueueLogic.StatusResourceKey(row.Entry.Status));
            if (!ReferenceEquals(row.StatusForeground, brush))
            {
                row.StatusForeground = brush;
                row.NotifyChanged();
            }
        }
    }
    private void ApplyStatusBarBlinkVisuals()
    {
        var idle = LookupBrush("IdleStatusIconBrush") ?? new SolidColorBrush(Microsoft.UI.Colors.Gray);

        if (_queueSummary.HasWarnings)
        {
            WarningTrianglePath.Fill = LookupBrush(_blinkLit ? "WarningBlinkOnBrush" : "WarningBlinkOffBrush") ?? idle;
            WarningTriangleBang.Foreground = new SolidColorBrush(_blinkLit ? Microsoft.UI.ColorHelper.FromArgb(255, 30, 30, 30) : Microsoft.UI.Colors.White);
        }
        else
        {
            WarningTrianglePath.Fill = idle;
            WarningTriangleBang.Foreground = new SolidColorBrush(Microsoft.UI.Colors.White);
        }

        if (_queueSummary.HasErrors)
        {
            ErrorSquareBadge.Background = LookupBrush(_blinkLit ? "ErrorBlinkOnBrush" : "ErrorBlinkOffBrush") ?? idle;
        }
        else
        {
            ErrorSquareBadge.Background = idle;
        }
    }

    private bool _allowCloseWhileMuxing;
    private bool _closePromptOpen;

    /// <summary>
    /// Closing the window while a multiplex batch is running asks first. The close is canceled immediately so the
    /// running mkvmerge processes keep going untouched while the warning dialog is shown.
    /// </summary>
    private void OnAppWindowClosing(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowClosingEventArgs args)
    {
        if (_allowCloseWhileMuxing || !_muxing)
        {
            return;
        }

        args.Cancel = true;
        if (_closePromptOpen)
        {
            return;
        }

        _ = ConfirmCloseWhileMuxingAsync();
    }

    private async Task ConfirmCloseWhileMuxingAsync()
    {
        _closePromptOpen = true;
        try
        {
            // Another dialog (chapters, update offer, log, ...) may be open; wait for it rather than failing to show.
            await WaitForDialogSlotAsync();
            if (!_muxing)
            {
                _allowCloseWhileMuxing = true;
                Close();
                return;
            }

            var dialog = new ContentDialog
            {
                Title = "Multiplexing in progress",
                Content = new TextBlock
                {
                    Text = "Multiplexing is still running. If you close BatchMuxer now, the active multiplex job(s) will be canceled and any in-progress partial output files will be deleted. Completed output files are kept.",
                    TextWrapping = TextWrapping.Wrap,
                },
                PrimaryButtonText = "Cancel jobs & close",
                CloseButtonText = "Keep running",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = RootGrid.XamlRoot,
                RequestedTheme = RootGrid.ActualTheme,
            };

            _dialogOpen = true;
            ContentDialogResult result;
            try
            {
                result = await AppAccent.ShowDialogAsync(dialog);
            }
            finally
            {
                _dialogOpen = false;
            }

            if (result != ContentDialogResult.Primary)
            {
                return;
            }

            if (_muxing)
            {
                if (_muxCts is { IsCancellationRequested: false })
                {
                    CancelActiveJobsButton.IsEnabled = false;
                    StatusBarMessageText.Text = "Canceling active mux jobs...";
                    _muxCts.Cancel();
                }

                // Let the existing cancellation path stop mkvmerge and delete partial output before the window closes.
                var deadline = DateTime.UtcNow.AddSeconds(30);
                while (_muxing && DateTime.UtcNow < deadline)
                {
                    await Task.Delay(100);
                }
            }

            _allowCloseWhileMuxing = true;
            Close();
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            // Could not show the prompt; leave the app and the running jobs as they are.
        }
        finally
        {
            _closePromptOpen = false;
        }
    }

    private void CancelMux_Click(object sender, RoutedEventArgs e)
    {
        if (_muxCts is { IsCancellationRequested: false })
        {
            CancelActiveJobsButton.IsEnabled = false;
            StatusBarMessageText.Text = "Canceling active mux jobs...";
            _muxCts.Cancel();
        }
    }

    /// <summary>
    /// Warns before muxing when the target season output folder already has .mkv files for the same episodes.
    /// Returns false when the user cancels. Existing non-overlapping episodes and sibling seasons do not warn.
    /// </summary>
    private async Task<bool> ConfirmExistingOutputsAsync()
    {
        if (_scan is null)
        {
            return true;
        }

        var planned = new List<PlannedEpisodeOutput>();
        foreach (var item in IncludedEpisodes())
        {
            if (item.Source.Season is int season && item.Source.Episode is int episode && OutputPathFor(item) is { } path)
            {
                planned.Add(new PlannedEpisodeOutput(path, season, episode, item.Source.EpisodeEnd));
            }
        }

        IReadOnlyList<SeasonOutputConflict> conflicts;
        try
        {
            conflicts = ExistingOutputCheck.FindConflicts(planned);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }

        if (conflicts.Count == 0)
        {
            return true;
        }

        await WaitForDialogSlotAsync();
        _dialogOpen = true;
        try
        {
            var dialog = new ContentDialog
            {
                Title = "Episodes already in the output folder",
                Content = new ScrollViewer
                {
                    Content = new TextBlock { Text = ExistingOutputCheck.BuildDialogText(conflicts), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true },
                    MaxHeight = 480,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                },
                PrimaryButtonText = "Continue",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = RootGrid.XamlRoot,
                RequestedTheme = RootGrid.ActualTheme,
            };
            return await AppAccent.ShowDialogAsync(dialog) == ContentDialogResult.Primary;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            return false;
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    private async void MuxSeason_Click(object sender, RoutedEventArgs e)
    {
        if (_scan is null || _busy)
        {
            return;
        }

        ReadSettingsFromUi();
        if (!MkvMergeLocator.Resolve(_settings.MkvMergePathOverride).Found)
        {
            await PromptMkvMergeMissingAsync();
            return;
        }

        if (string.IsNullOrWhiteSpace(Rules.Naming.ShowName))
        {
            await ShowMessageAsync("Start Multiplexing", "Enter the show name first.");
            return;
        }

        var included = IncludedEpisodes();
        if (included.Count == 0)
        {
            await ShowMessageAsync("Start Multiplexing", "Check at least one episode in Input Episode Files.");
            return;
        }

        var missing = included.Where(i => i.Source.Season is null || i.Source.Episode is null).ToList();
        if (missing.Count > 0)
        {
            await ShowMessageAsync("Start Multiplexing", "Could not read a season/episode number from: " + string.Join(", ", missing.Select(m => m.Source.ReleaseName)));
            return;
        }

        if (!await ConfirmExistingOutputsAsync())
        {
            return;
        }

        _busy = true;
        _muxing = true;
        SetMuxButtonRunning(true);

        var cts = new CancellationTokenSource();
        _muxCts = cts;
        var scan = _scan;
        var items = IncludedEpisodes().Select(i => new SeasonMuxItem
        {
            Source = i.Source,
            EpisodeLabel = i.Label,
            Probe = i.Probe,
            ProbeError = i.Error,
            QualityTagOverride = EffectiveQualityTag(i),
            TrackOverrides = OverridesFor(i) is { } o ? new Dictionary<int, bool>(o) : null,
            KeepChaptersOverride = ChapterOverrideFor(i),
            TrackNameOverrides = NameOverridesFor(i) is { } names ? new Dictionary<int, string>(names) : null,
        }).ToList();

        var batchRows = new List<JobQueueRowItem>(items.Count);
        _activeBatchJobIds.Clear();
        var addedAt = DateTimeOffset.Now;
        foreach (var item in items)
        {
            var plannedOutput = item.Source.Season is int s && item.Source.Episode is int ep
                ? ReleaseInfoWriter.EpisodeOutputPath(scan.DroppedRoot, Rules.Naming, s, ep, item.Source.EpisodeEnd, item.QualityTagOverride)
                : SeasonMuxer.PlannedOutputName(scan.DroppedRoot, Rules, item.Source, item.QualityTagOverride);
            var entry = new JobQueueEntry
            {
                Status = JobStatus.Pending,
                Description = JobQueueLogic.FormatDescription(plannedOutput),
                Type = "Multiplex job",
                Progress = 0,
                DateAdded = addedAt,
                OutputPath = plannedOutput,
                InputPath = item.Source.InputPath,
                EpisodeLabel = item.EpisodeLabel,
                Snapshot = new QueuedJobSnapshot
                {
                    DroppedRoot = scan.DroppedRoot,
                    Source = item.Source,
                    OutputPath = plannedOutput,
                    ShowName = Rules.Naming.ShowName,
                    Year = Rules.Naming.Year,
                    QualityTag = TagBox.Text.Trim(),
                    OutputRootOverride = Rules.Naming.OutputRootOverride,
                    Rules = Rules.Clone(),
                    TrackOverrides = item.TrackOverrides is { } to ? new Dictionary<int, bool>(to) : null,
                    KeepChaptersOverride = item.KeepChaptersOverride,
                    TrackNameOverrides = item.TrackNameOverrides is { } tno ? new Dictionary<int, string>(tno) : null,
                },
            };
            var row = new JobQueueRowItem(entry);
            batchRows.Add(row);
            _activeBatchJobIds.Add(entry.Id);
            _jobQueue.Add(row);
        }

        StatusBarMessageText.Text = $"Muxing {items.Count} file{(items.Count == 1 ? "" : "s")}...";
        RefreshQueueUi();

        var reportedProbeFailures = _issues.UnacknowledgedIssues
            .Where(i => i.Stage == MuxIssueStage.Probe)
            .Select(i => i.FilePath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        void HandleJobEvent(SeasonJobEvent ev)
        {
            if (ev.ItemIndex < 0 || ev.ItemIndex >= batchRows.Count)
            {
                return;
            }

            DispatcherQueue.TryEnqueue(() =>
            {
                var row = batchRows[ev.ItemIndex];
                var entry = row.Entry;
                switch (ev.Kind)
                {
                    case SeasonJobEventKind.Started:
                        entry.LiveLog = ev.CliLog;
                        entry.Status = JobStatus.Running;
                        entry.DateStarted = DateTimeOffset.Now;
                        entry.Progress = 0;
                        if (!string.IsNullOrWhiteSpace(ev.OutputPath))
                        {
                            entry.OutputPath = ev.OutputPath;
                            entry.Description = JobQueueLogic.FormatDescription(ev.OutputPath);
                        }
                        break;
                    case SeasonJobEventKind.Progress:
                        entry.Status = JobStatus.Running;
                        entry.Progress = ev.Percent;
                        break;
                    case SeasonJobEventKind.Completed:
                        entry.Status = ev.Status;
                        entry.Progress = ev.Percent;
                        entry.DateEnded = DateTimeOffset.Now;
                        if (ev.CliLog is { } finishedLog)
                        {
                            entry.LiveLog = finishedLog;
                            entry.CliLog = MuxCliLog.Cap(finishedLog.FormatBody());
                        }

                        if (ev.Issue is { } issue)
                        {
                            if (issue.Severity == MuxIssueSeverity.Warning)
                            {
                                entry.WarningCount = Math.Max(1, entry.WarningCount);
                            }
                            else
                            {
                                entry.ErrorCount = Math.Max(1, entry.ErrorCount);
                            }

                            entry.IssueMessage = issue.Message;
                            entry.IssueDetails = issue.Details;
                            entry.ExitCode = issue.ExitCode;
                        }

                        AppendMuxHistory(entry);
                        if (JobQueueLogic.ShouldPersistOnClose(entry))
                        {
                            JobQueueStore.Save(_jobQueue.Select(r => r.Entry));
                        }
                        break;
                }

                row.NotifyChanged();
                RefreshQueueUi();
            });
        }

        var progress = new Progress<MuxProgress>(p =>
        {
            if (p.Phase == MuxPhase.WritingReleaseInfo)
            {
                StatusBarMessageText.Text = "Writing Release Info.txt...";
            }
        });
        var muxer = new SeasonMuxer(new MkvMergeRunner(_settings.MkvMergePathOverride));
        var maxConcurrent = AppSettings.ClampConcurrentJobs(_settings.MaxConcurrentJobs);

        SeasonMuxResult result;
        try
        {
            result = await Task.Run(() => muxer.RunAsync(scan.DroppedRoot, Rules, items, reportedProbeFailures, progress, maxConcurrent, HandleJobEvent, cts.Token, _settings.ReleaseInfoSource, _settings.ReplaceDotsInReleaseInfoFileNames));
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            result = new SeasonMuxResult { TotalFiles = items.Count };
            var issue = new MuxIssue
            {
                Severity = MuxIssueSeverity.Error,
                Stage = MuxIssueStage.Mux,
                FilePath = scan.DroppedRoot,
                EpisodeLabel = string.Empty,
                Message = ex.Message,
            };
            result.Issues.Add(issue);
            var errEntry = new JobQueueEntry
            {
                Status = JobStatus.Failed,
                Description = $"Multiplexing season in \"{scan.DroppedRoot}\"",
                Type = "Multiplex job",
                Progress = 100,
                DateAdded = addedAt,
                DateStarted = addedAt,
                DateEnded = DateTimeOffset.Now,
                OutputPath = scan.DroppedRoot,
                ErrorCount = 1,
                IssueMessage = ex.Message,
            };
            _jobQueue.Add(new JobQueueRowItem(errEntry));
        }
        finally
        {
            _muxCts = null;
            cts.Dispose();
            _muxing = false;
            _busy = false;
            MuxButton.IsEnabled = IncludedEpisodes().Any(i => i.Probe is not null);
            SetMuxButtonRunning(false);
        }

        if (result.Canceled)
        {
            foreach (var row in batchRows)
            {
                if (row.Entry.Status == JobStatus.Pending)
                {
                    row.Entry.Status = JobStatus.Canceled;
                    row.Entry.DateEnded ??= DateTimeOffset.Now;
                    AppendMuxHistory(row.Entry);
                    row.NotifyChanged();
                }
            }
        }

        JobQueueStore.Save(_jobQueue.Select(r => r.Entry));
        RefreshQueueUi();

        string summaryText;
        if (result.Canceled)
        {
            summaryText = $"Canceled. Muxed {result.Done} of {result.TotalFiles} files; unfinished output was deleted.";
        }
        else
        {
            summaryText = $"Done. Muxed {result.Done} of {result.TotalFiles} files."
                + (result.Warned > 0 ? $" {result.Warned} finished with warnings." : string.Empty)
                + (result.Issues.Count > result.Warned ? $" {result.Issues.Count - result.Warned} failed." : string.Empty);
        }

        StatusBarMessageText.Text = summaryText;

        var errorCount = result.Issues.Count(i => i.Severity == MuxIssueSeverity.Error);
        var warningCount = result.Issues.Count - errorCount;

        if (result.Canceled)
        {
            var notCompleted = Math.Max(0, result.TotalFiles - result.Done);
            await ShowMuxResultAsync(
                "\uE946",
                null,
                "Multiplexing canceled",
                $"Completed {result.Done} of {result.TotalFiles} {Files(result.TotalFiles)}; {notCompleted} canceled.");
            return;
        }

        if (result.Issues.Count > 0)
        {
            var episodes = result.Issues.Select(i => i.FilePath).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            var title = errorCount > 0 ? "BatchMuxer: mux finished with errors" : "BatchMuxer: mux finished with warnings";
            var body = $"{episodes} episode{(episodes == 1 ? "" : "s")}: {errorCount} error{(errorCount == 1 ? "" : "s")}, {warningCount} warning{(warningCount == 1 ? "" : "s")}. Open the Job Queue tab to review.";
            DesktopNotifier.Show(title, body);

            // The issue banner stays until the user clicks Acknowledge; this dialog does not clear it.
            if (errorCount > 0)
            {
                var failed = result.Issues.Where(i => i.Severity == MuxIssueSeverity.Error).Select(i => i.FilePath).Distinct(StringComparer.OrdinalIgnoreCase).Count();
                await ShowMuxResultAsync(
                    "\uEA39",
                    ColorHelper.FromArgb(255, 0xFF, 0x2B, 0x3A),
                    "Multiplexing finished with errors",
                    $"{result.Done} of {result.TotalFiles} {Files(result.TotalFiles)} multiplexed successfully. {failed} failed. Review the details, then click Acknowledge.");
            }
            else
            {
                await ShowMuxResultAsync(
                    "\uE7BA",
                    ColorHelper.FromArgb(255, 0xFF, 0x99, 0x00),
                    "Multiplexing completed with warnings",
                    $"{result.Done} of {result.TotalFiles} {Files(result.TotalFiles)} multiplexed. {warningCount} warning{(warningCount == 1 ? "" : "s")}. Review the details, then click Acknowledge.");
            }

            return;
        }

        if (_issues.HasUnacknowledgedIssues)
        {
            return;
        }

        var successBody = result.Done == 1
            ? "1 file multiplexed successfully."
            : $"All {result.Done} files multiplexed successfully.";
        await ShowMuxResultAsync("\uE73E", ColorHelper.FromArgb(255, 0x00, 0xC9, 0x4F), "Multiplexing complete!", successBody);
    }

    private static string Files(int count) => count == 1 ? "file" : "files";

    /// <summary>Post-mux result dialog: status icon beside the title, summary below, OK to close.</summary>
    private async Task ShowMuxResultAsync(string glyph, Windows.UI.Color? iconColor, string title, string message)
    {
        var icon = new FontIcon
        {
            Glyph = glyph,
            FontSize = 24,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (iconColor is { } color)
        {
            icon.Foreground = new SolidColorBrush(color);
        }

        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        header.Children.Add(icon);
        header.Children.Add(new TextBlock
        {
            Text = title,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 20,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        });

        var dialog = new ContentDialog
        {
            Title = header,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            CloseButtonText = "OK",
            XamlRoot = RootGrid.XamlRoot,
            RequestedTheme = RootGrid.ActualTheme,
        };
        try
        {
            await AppAccent.ShowDialogAsync(dialog);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            // Another dialog is open; the message is not worth crashing the app.
        }
    }

    private void ReportIssues(IReadOnlyList<MuxIssue> issues, string stage)
    {
        _issues.AddRange(issues);
        var errors = issues.Count(i => i.Severity == MuxIssueSeverity.Error);
        var warnings = issues.Count - errors;
        var episodes = issues.Select(i => i.FilePath).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var title = errors > 0
            ? (stage == "scan" ? "BatchMuxer: files could not be read" : "BatchMuxer: mux finished with errors")
            : (stage == "scan" ? "BatchMuxer: files read with warnings" : "BatchMuxer: mux finished with warnings");
        var body = $"{episodes} episode{(episodes == 1 ? "" : "s")}: {errors} error{(errors == 1 ? "" : "s")}, {warnings} warning{(warnings == 1 ? "" : "s")}. Open BatchMuxer to review and acknowledge.";
        DesktopNotifier.Show(title, body);
    }

    private void UpdateIssueBanner()
    {
        if (!_issues.HasUnacknowledgedIssues)
        {
            IssueBanner.Visibility = Visibility.Collapsed;
            return;
        }

        var errors = _issues.UnacknowledgedErrorCount;
        var warnings = _issues.UnacknowledgedWarningCount;
        var episodes = _issues.AffectedEpisodeCount;
        var errorStyle = errors > 0;
        // Theme dictionary brushes are resolved for the root's actual theme, so the banner follows Light/Dark overrides.
        IssueBanner.Background = LookupBrush(errorStyle ? "IssueErrorBackgroundBrush" : "IssueWarningBackgroundBrush") ?? IssueBanner.Background;
        IssueBanner.BorderBrush = LookupBrush(errorStyle ? "IssueErrorBorderBrush" : "IssueWarningBorderBrush") ?? IssueBanner.BorderBrush;
        IssueBannerTitle.Text = errorStyle ? "Errors need your acknowledgement" : "Warnings need your acknowledgement";
        var parts = new List<string>();
        if (errors > 0)
        {
            parts.Add($"{errors} error{(errors == 1 ? "" : "s")}");
        }

        if (warnings > 0)
        {
            parts.Add($"{warnings} warning{(warnings == 1 ? "" : "s")}");
        }

        IssueBannerText.Text = $"{string.Join(", ", parts)} in {episodes} episode{(episodes == 1 ? "" : "s")}. Review the details, then click Acknowledge.";
        IssueBanner.Visibility = Visibility.Visible;
    }

    private Brush? LookupBrush(string key)
    {
        var themeKey = RootGrid.ActualTheme == ElementTheme.Dark ? "Dark" : RootGrid.ActualTheme == ElementTheme.Light ? "Light" : "Default";
        if (Application.Current.Resources.ThemeDictionaries.TryGetValue(themeKey, out var dict)
            && dict is ResourceDictionary rd
            && rd.TryGetValue(key, out var brush)
            && brush is Brush b)
        {
            return b;
        }

        return null;
    }

    private void AcknowledgeIssues_Click(object sender, RoutedEventArgs e) => _issues.AcknowledgeAll();

    private async void ViewIssues_Click(object sender, RoutedEventArgs e)
    {
        var panel = new StackPanel { Spacing = 12 };
        foreach (var issue in _issues.UnacknowledgedIssues)
        {
            var block = new StackPanel { Spacing = 2 };
            block.Children.Add(new TextBlock
            {
                Text = $"{issue.SeverityText}: {issue.EpisodeLabel}",
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
            });
            block.Children.Add(new TextBlock { Text = issue.FilePath, Opacity = 0.8, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
            block.Children.Add(new TextBlock { Text = $"{issue.StageText}, {issue.ExitCodeText}", Opacity = 0.8, TextWrapping = TextWrapping.Wrap });
            var details = string.IsNullOrWhiteSpace(issue.Details) ? issue.Message : issue.Details;
            if (!string.IsNullOrWhiteSpace(issue.Message) && !details.Contains(issue.Message, StringComparison.Ordinal))
            {
                details = issue.Message + "\n" + details;
            }

            block.Children.Add(new TextBlock { Text = details, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, FontFamily = new FontFamily("Consolas") });
            panel.Children.Add(block);
        }

        var dialog = new ContentDialog
        {
            Title = "Warnings and errors",
            Content = new ScrollViewer { Content = panel, MaxHeight = 480, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            CloseButtonText = "Close",
            XamlRoot = RootGrid.XamlRoot,
            RequestedTheme = RootGrid.ActualTheme,
        };
        dialog.Resources["ContentDialogMaxWidth"] = 1000.0;
        dialog.Resources["ContentDialogMinWidth"] = 760.0;
        await AppAccent.ShowDialogAsync(dialog);
    }

    private bool _dialogOpen;

    private async void About_Click(object sender, RoutedEventArgs e)
    {
        if (_dialogOpen)
        {
            return;
        }

        _dialogOpen = true;
        try
        {
            await ShowAboutAsync(null);
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    private async Task ShowAboutAsync(UpdateCheckResult? known, bool autoStartUpdate = false)
    {
        var about = new AboutWindow(this, RootGrid.ActualTheme, _settings, () => _muxing || _busy, ApplyUpdateAsync, known, autoStartUpdate);
        await about.ShowAsync();
    }


    /// <summary>Test hook only: checks the configured update source, downloads, and applies a newer version.</summary>
    private async Task ApplyUpdateFromTestHookAsync()
    {
        using var client = new UpdateClient(UpdateInstaller.CurrentVersionText);
        var result = await client.CheckAsync(UpdateInstaller.CurrentVersionText);
        if (!result.IsNewer || result.RemoteVersion is null)
        {
            return;
        }

        var staged = await UpdateInstaller.DownloadAsync(result.RemoteVersion, null, CancellationToken.None);
        await ApplyUpdateAsync(staged);
    }
    private async Task ApplyUpdateAsync(StagedUpdate staged)
    {
        UpdateInstaller.LaunchHelper(staged);
        SaveSettings();
        Close();
        Application.Current.Exit();
    }

    /// <summary>Startup: shows a failed update from the last run, then runs the optional non-blocking launch check.</summary>
    private async Task RunStartupUpdateTasksAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        var error = UpdateInstaller.TakeUpdateError();
        if (error is not null)
        {
            await WaitForDialogSlotAsync();
            _dialogOpen = true;
            try
            {
                await ShowMessageAsync("Update failed", error);
            }
            finally
            {
                _dialogOpen = false;
            }
        }

        if (!_settings.CheckForUpdatesAtLaunch || UpdateRules.ShouldSkipUpdatePing())
        {
            return;
        }

        UpdateCheckResult result;
        try
        {
            var countState = new UpdateClient.UpdateCountState
            {
                GetLastCountedLocalDate = () => _settings.LastCountedUpdateCheckDate,
                RecordCountedLocalDate = date =>
                {
                    _settings.LastCountedUpdateCheckDate = date;
                    SettingsStore.Save(_settings);
                },
            };
            using var client = new UpdateClient(UpdateInstaller.CurrentVersionText);
            result = await client.CheckAsync(UpdateInstaller.CurrentVersionText, countState);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or InvalidOperationException)
        {
            return;
        }

        // Silent on launch: failures never pop up, and only a newer version is offered.
        if (!result.Succeeded || !result.IsNewer || result.RemoteVersion is null)
        {
            return;
        }

        while (_muxing || _busy)
        {
            await Task.Delay(TimeSpan.FromSeconds(2));
        }

        await WaitForDialogSlotAsync();
        _dialogOpen = true;
        try
        {
            var offer = new ContentDialog
            {
                Title = "Update available",
                Content = new TextBlock
                {
                    Text = $"BatchMuxer v{result.RemoteVersion} is available (you have v{UpdateInstaller.CurrentVersionText}). Download and install it now?",
                    TextWrapping = TextWrapping.Wrap,
                },
                PrimaryButtonText = "Update",
                CloseButtonText = "Later",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = RootGrid.XamlRoot,
                RequestedTheme = RootGrid.ActualTheme,
            };
            if (await AppAccent.ShowDialogAsync(offer) != ContentDialogResult.Primary || _muxing || _busy)
            {
                return;
            }
        }
        finally
        {
            _dialogOpen = false;
        }

        _dialogOpen = true;
        try
        {
            await ShowAboutAsync(result, autoStartUpdate: true);
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    /// <summary>Shows a context menu in the app's current Light/Dark theme (flyouts are not in the page tree, so they do not inherit it).</summary>
    private void ShowThemedFlyout(MenuFlyout flyout, FrameworkElement target, Windows.Foundation.Point position)
    {
        flyout.XamlRoot = RootGrid.XamlRoot;
        flyout.Opened += (_, _) =>
        {
            if (target.XamlRoot is null)
            {
                return;
            }

            foreach (var popup in Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(target.XamlRoot))
            {
                if (popup.Child is MenuFlyoutPresenter presenter)
                {
                    presenter.RequestedTheme = RootGrid.ActualTheme;
                    if (presenter.Resources.ThemeDictionaries.Count == 0)
                    {
                        AppAccent.Attach(presenter);
                    }
                }
            }
        };
        _lastShownFlyout = flyout;
        flyout.ShowAt(target, position);
    }

    /// <summary>Walks up from the right-tapped element to its list item container, or null for empty list space.</summary>
    private static TContainer? ContainerFromSource<TContainer>(object? source, DependencyObject list) where TContainer : DependencyObject
    {
        var current = source as DependencyObject;
        while (current is not null && !ReferenceEquals(current, list))
        {
            if (current is TContainer container)
            {
                return container;
            }

            current = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(current);
        }

        return null;
    }

    private static void CopyTextToClipboard(string text)
    {
        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);
    }

    private static void ShowInExplorer(string path, bool selectFile)
    {
        try
        {
            if (selectFile && File.Exists(path))
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
                return;
            }

            var folder = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            // Explorer could not be started; nothing else to do.
        }
    }

    /// <summary>Jobs selected in the queue whose snapshot episode is not currently in the Multiplexer input list.</summary>
    private List<QueuedJobSnapshot> SendBackCandidates(IEnumerable<JobQueueRowItem> targets) =>
        _scanning
            ? []
            : SendBackToMultiplexer.Qualifying(targets.Select(t => t.Entry), _episodes.Select(e => e.Source.InputPath));

    private async Task SendBackToMultiplexerAsync(IEnumerable<JobQueueRowItem> targets)
    {
        var qualifying = SendBackCandidates(targets);
        var placement = SendBackToMultiplexer.Placement(qualifying, _scan?.DroppedRoot, _episodes.Count);
        if (placement == SendBackPlacement.None)
        {
            return;
        }

        var chosen = SendBackToMultiplexer.SameFolder(qualifying);
        if (placement == SendBackPlacement.Replace)
        {
            var dialog = new ContentDialog
            {
                Title = "Replace loaded episodes?",
                Content = $"The Multiplexer is showing \"{_scan?.DroppedRoot}\". Replace it with {chosen.Count} episode{(chosen.Count == 1 ? "" : "s")} from \"{chosen[0].DroppedRoot}\"?",
                PrimaryButtonText = "Replace",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = RootGrid.XamlRoot,
                RequestedTheme = RootGrid.ActualTheme,
            };
            if (await AppAccent.ShowDialogAsync(dialog) != ContentDialogResult.Primary)
            {
                return;
            }

            ClearEpisodes_Click(ClearEpisodesButton, new RoutedEventArgs());
        }

        await RestoreSnapshotsAsync(chosen);
        SelectTab(jobQueue: false);
        var skipped = qualifying.Count - chosen.Count;
        if (skipped > 0)
        {
            var folders = qualifying.Select(s => s.DroppedRoot).Distinct(StringComparer.OrdinalIgnoreCase).Count() - 1;
            await ShowMessageAsync(
                "Send back to Multiplexer",
                $"The selected jobs come from {folders + 1} season folders. Only {chosen.Count} episode{(chosen.Count == 1 ? "" : "s")} from \"{chosen[0].DroppedRoot}\" {(chosen.Count == 1 ? "was" : "were")} restored; {skipped} from the other folder{(folders == 1 ? "" : "s")} {(skipped == 1 ? "was" : "were")} not.");
        }
    }

    /// <summary>Adds the snapshot episodes to the input list with their enqueue-time naming, output folder, and per-episode choices.</summary>
    private async Task RestoreSnapshotsAsync(IReadOnlyList<QueuedJobSnapshot> snapshots)
    {
        var first = snapshots[0];
        var root = first.DroppedRoot;
        if (!Directory.Exists(root))
        {
            await ShowMessageAsync("Send back to Multiplexer", $"The season folder no longer exists: {root}");
            return;
        }

        _busy = true;
        SetScanningState(true, "Restoring episodes...");
        var restored = new List<EpisodeItem>();
        try
        {
            var scan = ReleaseInfoWriter.Scan(root);
            _scan ??= scan;
            FolderText.Text = root;
            var runner = new MkvMergeRunner(_settings.MkvMergePathOverride);
            foreach (var snapshot in snapshots)
            {
                if (_episodes.Any(e => SendBackToMultiplexer.SamePath(e.Source.InputPath, snapshot.InputPath)))
                {
                    continue;
                }

                var source = scan.Episodes.FirstOrDefault(s => SendBackToMultiplexer.SamePath(s.InputPath, snapshot.InputPath)) ?? snapshot.Source;
                if (!File.Exists(source.InputPath))
                {
                    continue;
                }

                var item = new EpisodeItem { Source = source };
                try
                {
                    item.Probe = (await runner.ProbeDetailedAsync(source.InputPath, item.Label)).Identification;
                    if (item.Probe is not null)
                    {
                        await UndefinedLanguageDetector.ApplyAsync(item.Probe, source.InputPath, item.Label, _settings.MkvMergePathOverride);
                    }
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException or System.Text.Json.JsonException)
                {
                    item.Error = ex.Message;
                }

                if (snapshot.TrackOverrides is { Count: > 0 } tracks)
                {
                    _trackOverrides[item] = new Dictionary<int, bool>(tracks);
                }

                if (snapshot.KeepChaptersOverride is bool keepChapters)
                {
                    _chapterOverrides[item] = keepChapters;
                }

                if (snapshot.TrackNameOverrides is { Count: > 0 } names)
                {
                    _trackNameOverrides[item] = new Dictionary<int, string>(names);
                }

                _episodes.Add(item);
                restored.Add(item);
            }

            // Naming and output folder as they were when the jobs were queued.
            _loading = true;
            _applyingAutoTag = true;
            try
            {
                ShowBox.Text = first.ShowName;
                YearBox.Text = first.Year?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
                TagBox.Text = first.QualityTag;
                Rules.Naming.ShowName = first.ShowName;
                Rules.Naming.Year = first.Year;
                Rules.Naming.QualityTag = first.QualityTag;
                Rules.Naming.OutputRootOverride = first.OutputRootOverride;
                OutputFolderBox.Text = first.OutputRootOverride ?? _settings.DefaultOutputFolder ?? string.Empty;
            }
            finally
            {
                _applyingAutoTag = false;
                _loading = false;
            }

            var order = _episodes.OrderBy(e => e.Source.Season ?? int.MaxValue).ThenBy(e => e.Source.Episode ?? int.MaxValue).ThenBy(e => e.Source.EpisodeEnd ?? 0).ToList();
            for (var i = 0; i < order.Count; i++)
            {
                var from = _episodes.IndexOf(order[i]);
                if (from != i)
                {
                    _episodes.Move(from, i);
                }
            }
            _qualityTagClearedByUser = first.QualityTag.Length == 0;
            UpdateOutputFolderPlaceholder();
            ReplanAll();
        }
        finally
        {
            SetScanningState(false, LoadedEpisodesStatus());
            _busy = _muxing;
            UpdateEpisodeInclusionUi();
        }

        if (restored.Count > 0)
        {
            EpisodeList.SelectedItem = restored[0];
            EpisodeList.ScrollIntoView(restored[0]);
        }

        StatusBarMessageText.Text = restored.Count == 0
            ? "No episodes could be restored; their input files were not found."
            : $"Sent {restored.Count} episode{(restored.Count == 1 ? "" : "s")} back to the Multiplexer";
    }

private MenuFlyout? _testQueueFlyout;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _testHookTimer;

    /// <summary>
    /// Test-only automation hook, inert unless BATCHMUXER_TEST_HOOK names a command file. Each new line written to that
    /// file is one command: "queue-select N[,N...]" (queue row indexes), "queue-menu" (open the Job Queue context menu
    /// for the selection), "queue-menu-state" (append each menu item and whether it is enabled to &lt;file&gt;.result),
    /// "queue-menu-invoke TEXT" (invoke an enabled menu item), or "queue-menu-close".
    /// </summary>
    private void StartTestHookIfRequested()
    {
        var path = Environment.GetEnvironmentVariable("BATCHMUXER_TEST_HOOK");
        path ??= Environment.GetCommandLineArgs().Skip(1).FirstOrDefault(a => a.StartsWith("--test-hook=", StringComparison.OrdinalIgnoreCase))?["--test-hook=".Length..].Trim('"');
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var processed = 0;
        _testHookTimer = DispatcherQueue.CreateTimer();
        var timer = _testHookTimer;
        timer.Interval = TimeSpan.FromMilliseconds(300);
        timer.Tick += (_, _) =>
        {
            string[] lines;
            try
            {
                if (!File.Exists(path))
                {
                    return;
                }

                lines = File.ReadAllLines(path);
            }
            catch (IOException)
            {
                return;
            }

            for (; processed < lines.Length; processed++)
            {
                var result = RunTestHookCommand(lines[processed].Trim());
                try
                {
                    File.AppendAllText(path + ".result", lines[processed].Trim() + " => " + result + Environment.NewLine);
                }
                catch (IOException)
                {
                }
            }
        };
        timer.Start();
    }

    private string RunTestHookCommand(string command)
    {
        try
        {
            if (command.StartsWith("queue-select ", StringComparison.Ordinal))
            {
                JobQueueList.SelectedItems.Clear();
                foreach (var part in command["queue-select ".Length..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (int.TryParse(part, out var index) && index >= 0 && index < _jobQueue.Count)
                    {
                        JobQueueList.SelectedItems.Add(_jobQueue[index]);
                    }
                }

                return "selected " + JobQueueList.SelectedItems.Count;
            }

            if (command == "queue-menu")
            {
                SelectTab(jobQueue: true);
                JobQueueList.UpdateLayout();
                if (JobQueueList.SelectedItems.Count == 0 || JobQueueList.SelectedItems[0] is not JobQueueRowItem row
                    || JobQueueList.ContainerFromItem(row) is not ListViewItem container)
                {
                    return "no selected queue row";
                }

                SelectTab(jobQueue: true);
                ShowJobQueueMenu(container, row, new Windows.Foundation.Point(40, 10));
                _testQueueFlyout = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(RootGrid.XamlRoot)
                    .Select(p => p.Child)
                    .OfType<MenuFlyoutPresenter>()
                    .Select(p => p.Tag as MenuFlyout)
                    .FirstOrDefault(f => f is not null) ?? _lastShownFlyout;
                return "menu opened";
            }

            if (command == "queue-menu-state")
            {
                return _testQueueFlyout is null
                    ? "no menu"
                    : string.Join("; ", _testQueueFlyout.Items.OfType<MenuFlyoutItem>().Select(i => $"{i.Text}={(i.IsEnabled ? "enabled" : "grayed")}"));
            }

            if (command.StartsWith("queue-menu-invoke ", StringComparison.Ordinal))
            {
                var text = command["queue-menu-invoke ".Length..];
                var item = _testQueueFlyout?.Items.OfType<MenuFlyoutItem>().FirstOrDefault(i => i.Text == text);
                if (item is null)
                {
                    return "no such item";
                }

                if (!item.IsEnabled)
                {
                    return "item grayed";
                }

                _testQueueFlyout!.Hide();
                item.GetType();
                AutomationInvokeMenuItem(item);
                return "invoked";
            }

            if (command.StartsWith("load-folder ", StringComparison.Ordinal))
            {
                var folder = command["load-folder ".Length..].Trim().Trim('"');
                if (!Directory.Exists(folder))
                {
                    return "folder not found";
                }

                _ = LoadSeasonAsync(folder);
                return "loading " + folder;
            }
            if (command.StartsWith("warnings-select ", StringComparison.Ordinal))
            {
                if (_loadWarningsDialog is null)
                {
                    return "no warnings dialog";
                }

                if (int.TryParse(command["warnings-select ".Length..], out var wi))
                {
                    _loadWarningsDialog.SelectIndex(wi);
                }

                return _loadWarningsDialog.State();
            }

            if (command == "warnings-state")
            {
                return _loadWarningsDialog?.State() ?? "no warnings dialog";
            }

            if (command == "open-settings")
            {
                _ = ShowSettingsAsync(SettingsTab.General);
                return "settings requested";
            }

            if (command == "warnings-ok")
            {
                _loadWarningsDialog?.CloseOk();
                return "warnings closed";
            }

            if (command == "apply-update")
            {
                _ = ApplyUpdateFromTestHookAsync();
                return "update requested";
            }

            if (command == "open-about")
            {
                _ = ShowAboutAsync(null);
                return "about requested";
            }

            if (command.StartsWith("theme ", StringComparison.Ordinal))
            {
                var name = command["theme ".Length..].Trim();
                ApplyTheme(name.Equals("light", StringComparison.OrdinalIgnoreCase) ? ThemePreference.Light : ThemePreference.Dark);
                return "theme " + name;
            }

            if (command == "queue-menu-close")
            {
                _testQueueFlyout?.Hide();
                return "closed";
            }

            return "unknown command";
        }
        catch (Exception ex)
        {
            return "error: " + ex.Message;
        }
    }

    private MenuFlyout? _lastShownFlyout;

    private static void AutomationInvokeMenuItem(MenuFlyoutItem item)
    {
        // Raise the same Click event a user click raises.
        var peer = new Microsoft.UI.Xaml.Automation.Peers.MenuFlyoutItemAutomationPeer(item);
        ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer).Invoke();
    }

    private LoadWarningsDialog? _loadWarningsDialog;

    /// <summary>
    /// One warnings window after a season loads, replacing the separate missing-episodes, no-chapters,
    /// double-episode, and undefined-language popups. Shown only when there is at least one warning.
    /// </summary>
    private async Task ShowLoadWarningsAsync()
    {
        if (_scan is null)
        {
            return;
        }

        var language = new List<LanguageWarningSource>();
        foreach (var c in _languageCorrections)
        {
            var item = _episodes.FirstOrDefault(e => e.Label == c.EpisodeLabel && e.Probe?.Tracks.Any(tr => tr.Id == c.TrackId) == true)
                ?? _episodes.FirstOrDefault(e => e.Probe?.Tracks.Any(tr => tr.Id == c.TrackId && tr.LanguageInferenceNote == c.Note) == true);
            language.Add(new LanguageWarningSource(c, DescribeLanguageAction(item, c), c.EpisodeLabel));
        }

        var missing = _settings.WarnOnMissingEpisodes ? MissingEpisodeDetector.FindMissing(_scan.Episodes) : [];

        var measurements = new List<EpisodeMeasurement>();
        foreach (var item in _episodes)
        {
            TimeSpan? duration = item.Probe?.Container?.Properties.Duration is long ns && ns > 0
                ? TimeSpan.FromTicks(ns / 100)
                : null;
            long? size = null;
            try
            {
                var info = new FileInfo(item.Source.InputPath);
                size = info.Exists ? info.Length : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }

            measurements.Add(new EpisodeMeasurement(item.Source.Season, item.Source.Episode, item.Source.EpisodeEnd, item.Source.ReleaseName, duration, size));
        }

        var doubles = DoubleEpisodeValidator.FindAnomalies(measurements);

        SeasonChapterReport? chapters = null;
        if (Rules.IncludeChapters)
        {
            var readable = _episodes.Where(e => e.Probe is not null).ToList();
            chapters = SeasonChapterCheck.Classify(readable.Select(e => (ChapterEpisodeLabel(e), e.Probe!.ChapterEntries)));
        }

        var seasons = _episodes.Select(e => e.Source.Season).Where(s => s is not null).Distinct().ToList();
        var report = LoadWarningBuilder.Build(
            ShowBox.Text,
            YearBox.Text,
            seasons.Count == 1 ? seasons[0] : null,
            _episodes.Count,
            language,
            missing,
            chapters,
            doubles);
        if (report.Count == 0)
        {
            return;
        }

        await WaitForDialogSlotAsync();
        _dialogOpen = true;
        try
        {
            var dialog = new LoadWarningsDialog(report, RootGrid.XamlRoot, RootGrid);
            _loadWarningsDialog = dialog;
            await dialog.ShowAsync();
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
        }
        finally
        {
            _loadWarningsDialog = null;
            _dialogOpen = false;
        }
    }

    /// <summary>What the planner did with an undefined-language track, e.g. "Set language to English; renamed SDH; hearing-impaired flag on".</summary>
    private static string DescribeLanguageAction(EpisodeItem? item, LanguageCorrection c)
    {
        var planned = item?.Plan?.After.FirstOrDefault(a => a.SourceId == c.TrackId);
        if (planned is null)
        {
            var dropped = item?.Plan?.Before.FirstOrDefault(b => b.SourceId == c.TrackId && b.Status == TrackStatus.Dropped);
            return dropped is null ? "Set language to English" : "Treated as English, but the track is dropped" + (string.IsNullOrWhiteSpace(dropped.DropReason) ? "" : $" ({dropped.DropReason})");
        }

        var source = item!.Probe?.Tracks.FirstOrDefault(tr => tr.Id == c.TrackId);
        var parts = new List<string> { "Set language to English" };
        var sourceName = string.IsNullOrEmpty(source?.Properties.TrackName) ? null : source!.Properties.TrackName;
        if (!string.Equals(sourceName, planned.Name, StringComparison.Ordinal))
        {
            parts.Add(string.IsNullOrEmpty(planned.Name) ? "removed track name" : $"renamed {planned.Name}");
        }

        if (planned.HearingImpaired && source?.Properties.FlagHearingImpaired != true)
        {
            parts.Add("hearing-impaired flag on");
        }

        if (planned.Forced && source?.Properties.ForcedTrack != true)
        {
            parts.Add("forced flag on");
        }

        return string.Join("; ", parts);
    }

    private void JobQueueList_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (ContainerFromSource<ListViewItem>(e.OriginalSource, JobQueueList) is not { } container
            || JobQueueList.ItemFromContainer(container) is not JobQueueRowItem row)
        {
            return;
        }

        ShowJobQueueMenu(container, row, e.GetPosition(container));
        e.Handled = true;
    }

    private void ShowJobQueueMenu(ListViewItem container, JobQueueRowItem row, Windows.Foundation.Point position)
    {
        SelectContextItem(JobQueueList, row);
        var targets = SelectedJobs();
        var single = targets.Count == 1;
        var entry = row.Entry;
        var flyout = new MenuFlyout { XamlRoot = RootGrid.XamlRoot };

        var viewLog = new MenuFlyoutItem { Text = "View Log", IsEnabled = single };
        viewLog.Click += (_, _) => ViewJobLog_Click(ViewJobLogButton, new RoutedEventArgs());
        flyout.Items.Add(viewLog);

        var hasOutput = single && !string.IsNullOrWhiteSpace(entry.OutputPath);
        var openFolder = new MenuFlyoutItem { Text = "Open Output Folder", IsEnabled = hasOutput };
        openFolder.Click += (_, _) => ShowInExplorer(entry.OutputPath, selectFile: true);
        flyout.Items.Add(openFolder);

        var copyPath = new MenuFlyoutItem { Text = "Copy Output Path", IsEnabled = hasOutput };
        copyPath.Click += (_, _) =>
        {
            try
            {
                CopyTextToClipboard(entry.OutputPath);
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
            {
            }
        };
        flyout.Items.Add(copyPath);

        var sendBackTargets = SendBackCandidates(targets);
        var sendBack = new MenuFlyoutItem { Text = "Send back to Multiplexer", IsEnabled = sendBackTargets.Count > 0 };
        sendBack.Click += async (_, _) => await SendBackToMultiplexerAsync(targets);
        flyout.Items.Add(sendBack);

        flyout.Items.Add(new MenuFlyoutSeparator());

        var remove = new MenuFlyoutItem { Text = "Remove from Queue", IsEnabled = targets.Any(r => JobQueueLogic.CanClearEntry(r.Entry)) };
        remove.Click += (_, _) => RemoveQueueJobs(targets);
        flyout.Items.Add(remove);

        ShowThemedFlyout(flyout, container, position);
    }

    private void EpisodeList_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (ContainerFromSource<ListViewItem>(e.OriginalSource, EpisodeList) is not { } container
            || EpisodeList.ItemFromContainer(container) is not EpisodeItem item)
        {
            return;
        }

        ShowEpisodeMenu(container, item, e.GetPosition(container));
        e.Handled = true;
    }

    private void ShowEpisodeMenu(ListViewItem container, EpisodeItem item, Windows.Foundation.Point position)
    {
        _checkboxGesture = null;
        SelectContextItem(EpisodeList, item);
        SetPreviewEpisode(item);
        var targets = SelectedEpisodes();
        var flyout = new MenuFlyout { XamlRoot = RootGrid.XamlRoot };

        if (targets.Count > 1)
        {
            var check = new MenuFlyoutItem { Text = "Check Selected", IsEnabled = targets.Any(x => !x.IsIncluded) };
            check.Click += (_, _) => SetEpisodesIncluded(targets, true);
            flyout.Items.Add(check);

            var uncheck = new MenuFlyoutItem { Text = "Uncheck Selected", IsEnabled = targets.Any(x => x.IsIncluded) };
            uncheck.Click += (_, _) => SetEpisodesIncluded(targets, false);
            flyout.Items.Add(uncheck);
        }
        else
        {
            var toggle = new MenuFlyoutItem { Text = item.IsIncluded ? "Uncheck Episode" : "Check Episode" };
            toggle.Click += (_, _) => SetEpisodesIncluded(new[] { item }, !item.IsIncluded);
            flyout.Items.Add(toggle);
        }

        var checkAll = new MenuFlyoutItem { Text = "Check All", IsEnabled = _episodes.Any(x => !x.IsIncluded) };
        checkAll.Click += (_, _) => SetAllEpisodesIncluded(true);
        flyout.Items.Add(checkAll);

        var uncheckAll = new MenuFlyoutItem { Text = "Uncheck All", IsEnabled = _episodes.Any(x => x.IsIncluded) };
        uncheckAll.Click += (_, _) => SetAllEpisodesIncluded(false);
        flyout.Items.Add(uncheckAll);

        flyout.Items.Add(new MenuFlyoutSeparator());

        var inputPath = item.Source.InputPath;
        var openLocation = new MenuFlyoutItem { Text = "Open File Location", IsEnabled = !string.IsNullOrWhiteSpace(inputPath) && File.Exists(inputPath) };
        openLocation.Click += (_, _) => ShowInExplorer(inputPath, selectFile: true);
        flyout.Items.Add(openLocation);

        var remove = new MenuFlyoutItem { Text = "Remove from List", IsEnabled = !_scanning && !_muxing };
        remove.Click += (_, _) => RemoveEpisodesFromList(targets);
        flyout.Items.Add(remove);

        ShowThemedFlyout(flyout, container, position);
    }

    private void SetEpisodesIncluded(IEnumerable<EpisodeItem> targets, bool included)
    {
        foreach (var episode in targets)
        {
            episode.IsIncluded = included;
        }

        RefreshEpisodeInclusionStatus();
    }

    private void SetAllEpisodesIncluded(bool included)
    {
        foreach (var episode in _episodes)
        {
            episode.IsIncluded = included;
        }

        RefreshEpisodeInclusionStatus();
    }

    private void RefreshEpisodeInclusionStatus()
    {
        UpdateEpisodeInclusionUi();
        if (!_busy && !_scanning)
        {
            var included = IncludedEpisodes().Count;
            StatusBarMessageText.Text = _episodes.Count > 0 && included == 0
                ? "No episodes checked. Check at least one episode to multiplex."
                : LoadedEpisodesStatus();
        }
    }

    /// <summary>Removes episodes from the loaded list, keeping selection, preview, and status consistent.</summary>
    private void RemoveEpisodesFromList(IEnumerable<EpisodeItem> items)
    {
        if (_scanning || _muxing)
        {
            return;
        }

        var targets = items.Where(_episodes.Contains).ToHashSet();
        if (targets.Count == 0)
        {
            return;
        }

        if (targets.Count == _episodes.Count)
        {
            ClearEpisodes_Click(ClearEpisodesButton, new RoutedEventArgs());
            return;
        }

        var previous = PreviewEpisode;
        var index = previous is null ? _episodes.IndexOf(_episodes.First(targets.Contains)) : _episodes.IndexOf(previous);
        var remainingSelection = SelectedEpisodes().Where(x => !targets.Contains(x)).ToList();

        _checkboxGesture = null;
        _removingEpisodes = true;
        try
        {
            for (var i = _episodes.Count - 1; i >= 0; i--)
            {
                var item = _episodes[i];
                if (!targets.Contains(item))
                {
                    continue;
                }

                _episodes.RemoveAt(i);
                _trackOverrides.Remove(item);
                _chapterOverrides.Remove(item);
                _trackNameOverrides.Remove(item);
            }

            EpisodeList.SelectedItems.Clear();
            if (previous is not null && !targets.Contains(previous))
            {
                foreach (var item in remainingSelection)
                {
                    EpisodeList.SelectedItems.Add(item);
                }
                _previewEpisode = previous;
            }
            else if (remainingSelection.Count > 0)
            {
                foreach (var item in remainingSelection)
                {
                    EpisodeList.SelectedItems.Add(item);
                }
                _previewEpisode = remainingSelection[^1];
                EpisodeList.ScrollIntoView(_previewEpisode);
            }
            else
            {
                _previewEpisode = _episodes[Math.Clamp(index, 0, _episodes.Count - 1)];
                EpisodeList.SelectedItems.Add(_previewEpisode);
                EpisodeList.ScrollIntoView(_previewEpisode);
            }
        }
        finally
        {
            _removingEpisodes = false;
        }

        ShowSelected();
        UpdateEpisodeInclusionUi();
        if (!_busy)
        {
            StatusBarMessageText.Text = LoadedEpisodesStatus();
        }
    }

    private async void ViewJobLog_Click(object sender, RoutedEventArgs e)
    {
        if (JobQueueList.SelectedItems.Count > 1 || JobQueueList.SelectedItem is not JobQueueRowItem row || _dialogOpen || _settingsOpen)
        {
            return;
        }

        var entry = row.Entry;
        var logBox = new TextBox
        {
            Text = JobQueueLogic.FormatJobLog(entry, _settings.Use24HourTime),
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            BorderThickness = new Thickness(0),
            Background = new SolidColorBrush(Colors.Transparent),
        };
        ScrollViewer.SetVerticalScrollBarVisibility(logBox, ScrollBarVisibility.Auto);
        ScrollViewer.SetHorizontalScrollBarVisibility(logBox, ScrollBarVisibility.Disabled);

        var scroll = new ScrollViewer
        {
            Content = logBox,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = 520,
            MinHeight = 280,
        };

        var title = string.IsNullOrWhiteSpace(entry.EpisodeLabel) ? "Job Log" : $"Job Log — {entry.EpisodeLabel}";
        var dialog = new ContentDialog
        {
            Title = title,
            Content = scroll,
            PrimaryButtonText = "Copy Log",
            CloseButtonText = "Close",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = RootGrid.XamlRoot,
            RequestedTheme = RootGrid.ActualTheme,
        };
        dialog.Resources["ContentDialogMinWidth"] = 680.0;
        dialog.Resources["ContentDialogMaxWidth"] = 920.0;

        // Copying keeps the popup open.
        dialog.PrimaryButtonClick += (_, args) =>
        {
            args.Cancel = true;
            try
            {
                var package = new DataPackage();
                package.SetText(logBox.Text ?? string.Empty);
                Clipboard.SetContent(package);
                dialog.PrimaryButtonText = "Copied";
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
            {
                dialog.PrimaryButtonText = "Copy failed";
            }
        };

        // Keep the text current while the job is pending or running.
        var refresh = DispatcherQueue.CreateTimer();
        refresh.Interval = TimeSpan.FromMilliseconds(500);
        refresh.Tick += (_, _) =>
        {
            var latest = JobQueueLogic.FormatJobLog(entry, _settings.Use24HourTime);
            if (!string.Equals(latest, logBox.Text, StringComparison.Ordinal))
            {
                logBox.Text = latest;
            }
        };

        _dialogOpen = true;
        refresh.Start();
        try
        {
            await AppAccent.ShowDialogAsync(dialog);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            // Another dialog is open.
        }
        finally
        {
            refresh.Stop();
            _dialogOpen = false;
        }
    }

    private async Task WaitForDialogSlotAsync()
    {
        while (_dialogOpen || _settingsOpen)
        {
            await Task.Delay(500);
        }
    }

    private async void Lookup_Click(object sender, RoutedEventArgs e)
    {
        var title = ShowBox.Text.Trim();
        if (title.Length == 0 && _scan is not null)
        {
            title = ShowTitleDetector.Detect(_scan.DroppedRoot, _scan.Episodes.Select(x => x.ReleaseName))?.Title ?? string.Empty;
        }

        if (title.Length == 0)
        {
            LookupButton.Content = "Lookup";
            ToolTipService.SetToolTip(YearBox, "Enter the show name first.");
            return;
        }

        await RunImdbLookupAsync(title, PreferSeries(), filenameYear: null, updateShowName: false);
    }

    private async Task LookUpYearForLoadedFolderAsync(SeasonScan scan)
    {
        var detected = ShowTitleDetector.Detect(scan.DroppedRoot, scan.Episodes.Select(x => x.ReleaseName));
        var title = detected?.Title;
        if (string.IsNullOrWhiteSpace(title))
        {
            title = ShowBox.Text.Trim();
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            return;
        }

        var preferSeries = scan.Episodes.Any(x => x.Season is not null && x.Episode is not null);
        await RunImdbLookupAsync(title, preferSeries, detected?.Year, updateShowName: detected is not null);
    }

    private bool PreferSeries() =>
        _scan is null || _scan.Episodes.Count == 0 || _scan.Episodes.Any(x => x.Season is not null && x.Episode is not null);

    private async Task RunImdbLookupAsync(string title, bool preferSeries, int? filenameYear, bool updateShowName)
    {
        _imdbCts?.Cancel();
        var cts = new CancellationTokenSource();
        _imdbCts = cts;
        LookupButton.IsEnabled = false;
        try
        {
            var ranked = await _imdb.LookupAsync(title, preferSeries, cts.Token);
            if (cts.IsCancellationRequested || !ReferenceEquals(_imdbCts, cts))
            {
                return;
            }

            var resolved = ImdbYearLookup.ResolveYear(ranked, title, preferSeries, filenameYear);
            _applyingLookup = true;
            try
            {
                if (updateShowName && !string.Equals(ShowBox.Text.Trim(), title, StringComparison.Ordinal))
                {
                    ShowBox.Text = title;
                }

                if (resolved is int year)
                {
                    YearBox.Text = year.ToString(CultureInfo.InvariantCulture);
                }
            }
            finally
            {
                _applyingLookup = false;
            }

            ReadSettingsFromUi();
            ReplanAll();
            SettingsStore.Save(_settings);
            ShowImdbCandidates(ImdbYearLookup.PlausibleCandidates(ranked, title));
        }
        catch (OperationCanceledException)
        {
            // A newer folder or lookup replaced this one.
        }
        finally
        {
            if (ReferenceEquals(_imdbCts, cts))
            {
                LookupButton.IsEnabled = true;
            }
        }
    }

    private void ShowImdbCandidates(IReadOnlyList<ImdbCandidate> candidates)
    {
        ImdbCandidatesFlyout.Items.Clear();
        var distinct = candidates
            .GroupBy(c => (ImdbYearLookup.NormalizeTitle(c.Title), c.Year, c.IsSeries))
            .Select(g => g.First())
            .Take(8)
            .ToList();
        if (distinct.Count < 2)
        {
            ImdbPickButton.Visibility = Visibility.Collapsed;
            return;
        }

        foreach (var candidate in distinct)
        {
            var item = new MenuFlyoutItem { Text = candidate.DisplayText };
            item.Click += (_, _) =>
            {
                _applyingLookup = true;
                try
                {
                    YearBox.Text = candidate.Year.ToString(CultureInfo.InvariantCulture);
                    if (string.IsNullOrWhiteSpace(ShowBox.Text))
                    {
                        ShowBox.Text = candidate.Title;
                    }
                }
                finally
                {
                    _applyingLookup = false;
                }

                ReadSettingsFromUi();
                ReplanAll();
                SettingsStore.Save(_settings);
            };
            ImdbCandidatesFlyout.Items.Add(item);
        }

        ImdbPickButton.Visibility = Visibility.Visible;
    }

    private Microsoft.UI.Xaml.Documents.Hyperlink Link(string text, string url)
    {
        var link = new Microsoft.UI.Xaml.Documents.Hyperlink
        {
            NavigateUri = new Uri(url),
            Foreground = AppAccent.LinkBrush(RootGrid.ActualTheme != ElementTheme.Light),
            TextDecorations = Windows.UI.Text.TextDecorations.Underline,
        };
        link.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = text });
        return link;
    }

    private async Task ShowMessageAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            CloseButtonText = "OK",
            XamlRoot = RootGrid.XamlRoot,
            RequestedTheme = RootGrid.ActualTheme,
        };
        try
        {
            await AppAccent.ShowDialogAsync(dialog);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            // Another dialog is open; the message is not worth crashing the app.
        }
    }

}
