using System.Collections.ObjectModel;
using System.Globalization;
using BatchMuxer.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace BatchMuxer.App;

public sealed class EpisodeItem
{
    public required EpisodeSource Source { get; init; }
    public MkvIdentification? Probe { get; set; }
    public EpisodeMuxPlan? Plan { get; set; }
    public string? Error { get; set; }

    public string Display =>
        Source.Season is int s && Source.Episode is int e
            ? $"S{s:00}E{e:00}  {Source.ReleaseName}"
            : Source.ReleaseName;
}

public sealed class TrackRow
{
    public required string Header { get; init; }
    public required string Detail { get; init; }

    public static TrackRow From(PlannedTrack t, bool showStatus)
    {
        var name = string.IsNullOrEmpty(t.Name) ? "(no name)" : t.Name;
        var channels = t.AudioChannels is int ch ? $", {ch} ch" : string.Empty;
        var flags = t.FlagsText.Length == 0 ? string.Empty : $"  [{t.FlagsText}]";
        var status = showStatus ? $"  -  {t.StatusText}" : string.Empty;
        return new TrackRow
        {
            Header = $"[{t.SourceId}] {t.Type}  {name}{status}",
            Detail = $"{t.Codec}, {t.Language}{channels}{flags}",
        };
    }
}

public partial class MainWindow : Window
{
    private readonly AppSettings _settings = SettingsStore.Load();
    private readonly ObservableCollection<EpisodeItem> _episodes = [];
    private readonly ObservableCollection<string> _customRules = [];
    private SeasonScan? _scan;
    private WindowChrome? _chrome;
    private bool _loading = true;
    private bool _busy;

    public MainWindow()
    {
        InitializeComponent();
        Title = "BatchMuxer";

        EpisodeList.ItemsSource = _episodes;
        CustomRulesList.ItemsSource = _customRules;

        LoadSettingsIntoUi();
        _loading = false;
        ApplyTheme(_settings.Rules.Theme);

        Activated += OnFirstActivated;
        Closed += (_, _) => SaveSettings();
    }

    private MuxRuleConfig Rules => _settings.Rules;

    private void OnFirstActivated(object sender, WindowActivatedEventArgs args)
    {
        Activated -= OnFirstActivated;
        _chrome = WindowChrome.Attach(this);
    }

    private void LoadSettingsIntoUi()
    {
        ShowBox.Text = Rules.Naming.ShowName;
        YearBox.Text = Rules.Naming.Year?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        TagBox.Text = Rules.Naming.QualityTag;
        OriginalBox.SelectedIndex = (int)Rules.OriginalLanguageMode;
        ManualLangBox.Text = Rules.ManualOriginalLanguage;
        ManualLangBox.IsEnabled = Rules.OriginalLanguageMode == OriginalLanguageMode.Manual;
        ChaptersBox.IsChecked = Rules.IncludeChapters;
        ThemeBox.SelectedIndex = (int)Rules.Theme;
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
        if (OriginalBox.SelectedIndex >= 0)
        {
            Rules.OriginalLanguageMode = (OriginalLanguageMode)OriginalBox.SelectedIndex;
        }

        Rules.ManualOriginalLanguage = ManualLangBox.Text.Trim();
        Rules.IncludeChapters = ChaptersBox.IsChecked == true;
        ManualLangBox.IsEnabled = Rules.OriginalLanguageMode == OriginalLanguageMode.Manual;
    }

    private void SaveSettings()
    {
        ReadSettingsFromUi();
        SettingsStore.Save(_settings);
    }

    private void Settings_Changed(object sender, object e)
    {
        if (_loading)
        {
            return;
        }

        ReadSettingsFromUi();
        ReplanAll();
        SettingsStore.Save(_settings);
    }

    private void ThemeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ThemeBox.SelectedIndex < 0)
        {
            return;
        }

        Rules.Theme = (ThemePreference)ThemeBox.SelectedIndex;
        ApplyTheme(Rules.Theme);
        SettingsStore.Save(_settings);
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

        _busy = true;
        Progress.Visibility = Visibility.Visible;
        Progress.IsIndeterminate = true;
        _episodes.Clear();
        BeforeList.ItemsSource = null;
        AfterList.ItemsSource = null;
        FolderText.Text = path;

        try
        {
            _scan = await Task.Run(() => ReleaseInfoWriter.Scan(path));
            var runner = new MkvMergeRunner(Rules.MkvMergePath);
            var mkvmerge = runner.Locate();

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
                        item.Probe = await runner.ProbeAsync(source.InputPath);
                    }
                    catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException or System.Text.Json.JsonException)
                    {
                        item.Error = ex.Message;
                    }
                }

                _episodes.Add(item);
            }

            if (mkvmerge is null)
            {
                FolderText.Text = $"{path}  (mkvmerge.exe not found; install MKVToolNix to read tracks)";
            }

            ReplanAll();
            if (_episodes.Count > 0)
            {
                EpisodeList.SelectedIndex = 0;
            }

            MuxButton.IsEnabled = _episodes.Any(i => i.Probe is not null) && mkvmerge is not null;
        }
        finally
        {
            Progress.IsIndeterminate = false;
            Progress.Visibility = Visibility.Collapsed;
            _busy = false;
        }
    }

    private void ReplanAll()
    {
        if (_scan is null)
        {
            return;
        }

        foreach (var item in _episodes)
        {
            if (item.Probe is null)
            {
                continue;
            }

            item.Plan = TrackPlanner.Plan(item.Probe, Rules, item.Source.InputPath, OutputPathFor(item.Source));
        }

        ShowSelected();
    }

    private string? OutputPathFor(EpisodeSource source)
    {
        if (_scan is null || source.Season is not int s || source.Episode is not int ep || string.IsNullOrWhiteSpace(Rules.Naming.ShowName))
        {
            return null;
        }

        return ReleaseInfoWriter.EpisodeOutputPath(_scan.DroppedRoot, Rules.Naming, s, ep);
    }

    private void EpisodeList_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowSelected();

    private void ShowSelected()
    {
        if (EpisodeList.SelectedItem is not EpisodeItem item)
        {
            return;
        }

        if (item.Plan is null)
        {
            var message = item.Error ?? "Not read";
            BeforeList.ItemsSource = new[] { new TrackRow { Header = message, Detail = item.Source.InputPath } };
            AfterList.ItemsSource = null;
            return;
        }

        BeforeList.ItemsSource = item.Plan.Before.Select(t => TrackRow.From(t, showStatus: true)).ToList();
        var after = item.Plan.After.Select(t => TrackRow.From(t, showStatus: true)).ToList();
        if (item.Plan.OutputPath is { } output)
        {
            after.Insert(0, new TrackRow { Header = Path.GetFileName(output), Detail = Path.GetDirectoryName(output) ?? string.Empty });
        }

        AfterList.ItemsSource = after;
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

    private void RemoveRule_Click(object sender, RoutedEventArgs e)
    {
        if (CustomRulesList.SelectedItem is not string name)
        {
            return;
        }

        _customRules.Remove(name);
        Rules.CustomRules.RemoveAll(r => string.Equals(r.NamePattern, name, StringComparison.OrdinalIgnoreCase));
        ReplanAll();
        SettingsStore.Save(_settings);
    }

    private async void MuxSeason_Click(object sender, RoutedEventArgs e)
    {
        if (_scan is null || _busy)
        {
            return;
        }

        ReadSettingsFromUi();
        if (string.IsNullOrWhiteSpace(Rules.Naming.ShowName))
        {
            await ShowMessageAsync("Mux Season", "Enter the show name first.");
            return;
        }

        var missing = _episodes.Where(i => i.Source.Season is null || i.Source.Episode is null).ToList();
        if (missing.Count > 0)
        {
            await ShowMessageAsync("Mux Season", "Could not read a season/episode number from: " + string.Join(", ", missing.Select(m => m.Source.ReleaseName)));
            return;
        }

        _busy = true;
        MuxButton.IsEnabled = false;
        Progress.Visibility = Visibility.Visible;
        var runner = new MkvMergeRunner(Rules.MkvMergePath);
        var done = 0;
        var failures = new List<string>();
        try
        {
            foreach (var item in _episodes)
            {
                if (item.Probe is null || item.Source.Season is not int s || item.Source.Episode is not int ep)
                {
                    failures.Add($"{item.Source.ReleaseName}: {item.Error ?? "not read"}");
                    continue;
                }

                var output = ReleaseInfoWriter.EpisodeOutputPath(_scan.DroppedRoot, Rules.Naming, s, ep);
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                var plan = TrackPlanner.Plan(item.Probe, Rules, item.Source.InputPath, output);
                try
                {
                    await runner.RemuxAsync(plan.MkvMergeArguments);
                    done++;
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException)
                {
                    failures.Add($"{item.Source.ReleaseName}: {ex.Message}");
                }

                Progress.Value = 100.0 * (done + failures.Count) / _episodes.Count;
            }

            var seasons = _episodes.Where(i => i.Source.Season is not null).Select(i => i.Source.Season!.Value).Distinct().ToList();
            foreach (var season in seasons)
            {
                var inSeason = _episodes.Where(i => i.Source.Season == season).Select(i => i.Source);
                await ReleaseInfoWriter.WriteAsync(ReleaseInfoWriter.ReleaseInfoPath(_scan.DroppedRoot, Rules.Naming, season), inSeason);
            }
        }
        finally
        {
            Progress.Visibility = Visibility.Collapsed;
            Progress.Value = 0;
            MuxButton.IsEnabled = true;
            _busy = false;
        }

        var summary = $"Muxed {done} of {_episodes.Count} episodes.";
        if (failures.Count > 0)
        {
            summary += "\n\n" + string.Join("\n", failures);
        }

        await ShowMessageAsync("Mux Season", summary);
    }

    private async void About_Click(object sender, RoutedEventArgs e)
    {
        var panel = new StackPanel { Spacing = 8 };
        var credit = new TextBlock();
        credit.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = "App created by " });
        credit.Inlines.Add(Link("Andy Rostad", "https://github.com/arostad"));
        panel.Children.Add(credit);

        var source = new TextBlock();
        source.Inlines.Add(Link("Source", "https://github.com/arostad/BatchMuxer"));
        panel.Children.Add(source);

        var license = new TextBlock();
        license.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = "Released under the " });
        license.Inlines.Add(Link("MIT License", "https://github.com/arostad/BatchMuxer/blob/main/LICENSE"));
        panel.Children.Add(license);

        var dialog = new ContentDialog
        {
            Title = "About BatchMuxer",
            Content = panel,
            CloseButtonText = "Close",
            XamlRoot = RootGrid.XamlRoot,
            RequestedTheme = RootGrid.RequestedTheme,
        };
        await dialog.ShowAsync();
    }

    private static Microsoft.UI.Xaml.Documents.Hyperlink Link(string text, string url)
    {
        var link = new Microsoft.UI.Xaml.Documents.Hyperlink { NavigateUri = new Uri(url) };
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
            RequestedTheme = RootGrid.RequestedTheme,
        };
        await dialog.ShowAsync();
    }
}
