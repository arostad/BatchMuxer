
using System.Runtime.InteropServices;
using BatchMuxer.Core;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.Storage.Pickers;
using Windows.System;
using WinRT.Interop;

namespace BatchMuxer.App;

public enum SettingsTab
{
    General,
    Rules,
    Dependencies,
}

/// <summary>What the Settings dialog edits. A copy is edited so Cancel leaves the saved settings untouched.</summary>
public sealed class SettingsDraft
{
    public required MuxRuleConfig Rules { get; init; }
    public string? DefaultOutputFolder { get; set; }
    public bool CheckForUpdatesAtLaunch { get; set; }
    public int MaxConcurrentJobs { get; set; } = AppSettings.DefaultConcurrentJobs;
    public bool WarnOnMissingEpisodes { get; set; } = true;
    public ReleaseInfoSource ReleaseInfoSource { get; set; } = ReleaseInfoSource.Auto;
    public bool ReplaceDotsInReleaseInfoFileNames { get; set; } = true;
    public string? MkvMergePathOverride { get; set; }
    public bool Use24HourTime { get; set; }
    public bool MuxHistoryLogEnabled { get; set; }
    public string? MuxHistoryLogFolder { get; set; }

    public static SettingsDraft From(AppSettings settings) => new()
    {
        Rules = CloneRules(settings.Rules),
        DefaultOutputFolder = settings.DefaultOutputFolder,
        CheckForUpdatesAtLaunch = settings.CheckForUpdatesAtLaunch,
        MaxConcurrentJobs = AppSettings.ClampConcurrentJobs(settings.MaxConcurrentJobs),
        WarnOnMissingEpisodes = settings.WarnOnMissingEpisodes,
        ReleaseInfoSource = settings.ReleaseInfoSource,
        ReplaceDotsInReleaseInfoFileNames = settings.ReplaceDotsInReleaseInfoFileNames,
        MkvMergePathOverride = settings.MkvMergePathOverride,
        Use24HourTime = settings.Use24HourTime,
        MuxHistoryLogEnabled = settings.MuxHistoryLogEnabled,
        MuxHistoryLogFolder = settings.MuxHistoryLogFolder,
    };

    public void ApplyTo(AppSettings settings)
    {
        var target = settings.Rules;
        var src = Rules;
        target.Theme = src.Theme;
        target.VideoDefaultLanguage = src.VideoDefaultLanguage;
        target.DropNonEnglishSubtitles = src.DropNonEnglishSubtitles;
        target.PreferredLanguages = src.PreferredLanguages;
        target.DropCommentaryTracks = src.DropCommentaryTracks;
        target.DropAllAttachments = src.DropAllAttachments;
        target.PreferSrtOverPgs = src.PreferSrtOverPgs;
        target.ForcedSubtitleRegex = src.ForcedSubtitleRegex;
        target.SdhSubtitleRegex = src.SdhSubtitleRegex;
        target.OriginalLanguageMode = src.OriginalLanguageMode;
        target.ManualOriginalLanguage = src.ManualOriginalLanguage;
        target.IncludeChapters = src.IncludeChapters;
        target.StripGlobalTags = src.StripGlobalTags;
        target.ClearContainerTitle = src.ClearContainerTitle;
        target.ForcedSubtitleName = src.ForcedSubtitleName;
        target.StandardSubtitleName = src.StandardSubtitleName;
        target.SdhSubtitleName = src.SdhSubtitleName;
        target.SetSdhHearingImpairedFlag = src.SetSdhHearingImpairedFlag;
        settings.DefaultOutputFolder = DefaultOutputFolder;
        settings.CheckForUpdatesAtLaunch = CheckForUpdatesAtLaunch;
        settings.MaxConcurrentJobs = AppSettings.ClampConcurrentJobs(MaxConcurrentJobs);
        settings.WarnOnMissingEpisodes = WarnOnMissingEpisodes;
        settings.ReleaseInfoSource = ReleaseInfoSource;
        settings.ReplaceDotsInReleaseInfoFileNames = ReplaceDotsInReleaseInfoFileNames;
        settings.MkvMergePathOverride = MkvMergePathOverride;
        settings.Use24HourTime = Use24HourTime;
        settings.MuxHistoryLogEnabled = MuxHistoryLogEnabled;
        settings.MuxHistoryLogFolder = MuxHistoryLogFolder;
        settings.Rules.MkvMergePath = MkvMergePathOverride;
    }

    private static MuxRuleConfig CloneRules(MuxRuleConfig r) => new()
    {
        Theme = r.Theme,
        VideoDefaultLanguage = r.VideoDefaultLanguage,
        DropNonEnglishSubtitles = r.DropNonEnglishSubtitles,
        PreferredLanguages = r.PreferredLanguages,
        DropCommentaryTracks = r.DropCommentaryTracks,
        DropAllAttachments = r.DropAllAttachments,
        PreferSrtOverPgs = r.PreferSrtOverPgs,
        ForcedSubtitleRegex = r.ForcedSubtitleRegex,
        SdhSubtitleRegex = r.SdhSubtitleRegex,
        CommentaryNameRegex = r.CommentaryNameRegex,
        OriginalLanguageMode = r.OriginalLanguageMode,
        ManualOriginalLanguage = r.ManualOriginalLanguage,
        IncludeChapters = r.IncludeChapters,
        StripGlobalTags = r.StripGlobalTags,
        ClearContainerTitle = r.ClearContainerTitle,
        ForcedSubtitleName = r.ForcedSubtitleName,
        StandardSubtitleName = r.StandardSubtitleName,
        SdhSubtitleName = r.SdhSubtitleName,
        SetSdhHearingImpairedFlag = r.SetSdhHearingImpairedFlag,
        MkvMergePath = r.MkvMergePath,
    };
}

/// <summary>Tabbed Settings window: General, Rules, Dependencies.</summary>
public sealed class SettingsDialog : Window
{
    private const double ClientWidthDip = 680;

    private readonly IntPtr _owner;
    private readonly IntPtr _hwnd;
    private readonly AppWindow _appWindow;
    private readonly WindowChrome _chrome;
    private readonly SettingsDraft _draft;
    private readonly Action<ThemePreference> _applyTheme;
    private readonly Grid _root = new();
    private readonly Grid _tabHost;
    private readonly Border _footer;
    private readonly Button _saveButton = new() { Content = "Save", MinWidth = DialogButtonStandard.MinButtonWidth };
    private readonly Button _cancelButton = new() { Content = "Cancel", MinWidth = DialogButtonStandard.MinButtonWidth };
    private readonly TaskCompletionSource<bool> _closed = new();
    private readonly TabView _tabs = new() { IsAddTabButtonVisible = false, TabWidthMode = TabViewWidthMode.SizeToContent };
    private bool _saved;
    private bool _ownerDisabled;
    private bool _isClosed;
    private XamlRoot? _xamlRoot;
    private double _lastScale;

    // General
    private readonly ComboBox _theme = new() { Header = "Theme", MinWidth = 160, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _defaultOutput = new() { Header = "Default output folder", PlaceholderText = @"Default: <parent folder>\MUXED" };
    private readonly CheckBox _updates = new() { Content = "Check for updates at launch" };
    private readonly CheckBox _warnMissing = new() { Content = "Warn on missing episodes (E01 to last episode)" };
    private readonly ComboBox _releaseInfoSource = new() { Header = "Release Info source", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly CheckBox _replaceDots = new() { Content = "Replace dots in file names" };
    private readonly ComboBox _concurrentJobs = new() { Header = "Concurrent mux jobs", MinWidth = 180, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ComboBox _timeFormat = new() { Header = "Time format", MinWidth = 180, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly CheckBox _historyLog = new() { Content = "Write mux history log" };
    private readonly TextBlock _historyFolder = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.8, IsTextSelectionEnabled = true };

    // Rules
    private readonly TextBox _preferred = new() { Header = "Preferred language(s) for subtitles", PlaceholderText = "eng" };
    private readonly CheckBox _dropLanguages = new() { Content = "Drop non-preferred languages" };
    private readonly TextBox _videoLanguage = new() { Header = "Default video language when input is und/zxx", PlaceholderText = "eng" };
    private readonly ComboBox _originalMode = new() { Header = "Original language (flag_original)", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _manualLanguage = new() { Header = "Manual language", PlaceholderText = "eng" };
    private readonly CheckBox _dropCommentary = new() { Content = "Drop commentary audio and subtitle tracks" };
    private readonly CheckBox _dropAttachments = new() { Content = "Drop all attachments" };
    private readonly CheckBox _chapters = new() { Content = "Include chapters" };
    private readonly CheckBox _stripTags = new() { Content = "Strip global tags" };
    private readonly CheckBox _clearTitle = new() { Content = "Clear container title" };
    private readonly CheckBox _preferSrt = new() { Content = "Prefer SRT over HDMV PGS when both are present" };
    private readonly TextBox _forcedName = new() { Header = "Forced subtitle track name", PlaceholderText = "Blank: no track name" };
    private readonly TextBox _standardName = new() { Header = "Standard subtitle track name", PlaceholderText = "Blank: no track name" };
    private readonly TextBox _sdhName = new() { Header = "SDH subtitle track name", PlaceholderText = "SDH" };
    private readonly CheckBox _sdhFlag = new() { Content = "Set hearing-impaired flag on SDH subtitles" };
    private readonly TextBox _forcedRegex = new() { Header = "Forced / Signs regex" };
    private readonly TextBox _sdhRegex = new() { Header = "SDH / CC regex" };
    private readonly TextBlock _rulesError = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };

    // Dependencies
    private readonly TextBlock _depStatus = new() { TextWrapping = TextWrapping.Wrap, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    private readonly TextBlock _depDetail = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.85 };
    private readonly TextBox _depPath = new() { Header = "mkvmerge.exe path", IsReadOnly = true };
    private int _depRefresh;
    private readonly TextBlock _depUpdate = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly HyperlinkButton _depLink = new()
    {
        Content = "Download MKVToolNix",
        NavigateUri = new Uri("https://mkvtoolnix.download/"),
        Padding = new Thickness(0, 4, 0, 4),
    };
    private readonly CancellationTokenSource _depCts = new();
    private static readonly HttpClient DepHttp = new() { Timeout = TimeSpan.FromSeconds(5) };
    private bool _depFound;

    public SettingsDialog(Window owner, AppSettings settings, SettingsTab tab, Action<ThemePreference> applyTheme)
    {
        _owner = WindowNative.GetWindowHandle(owner);
        _draft = SettingsDraft.From(settings);
        _applyTheme = applyTheme;

        Title = "Settings";
        _hwnd = WindowNative.GetWindowHandle(this);
        _chrome = WindowChrome.Attach(this);
        _appWindow = _chrome.Window;

        _tabs.TabItems.Add(MakeTab("General"));
        _tabs.TabItems.Add(MakeTab("Rules"));
        _tabs.TabItems.Add(MakeTab("Dependencies"));
        _tabs.SelectedIndex = (int)tab;
        _tabHost = BuildTabHost(BuildGeneral(), BuildRules(), BuildDependencies());

        var body = new Grid { Padding = new Thickness(24, 16, 24, 12) };
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.Children.Add(_tabs);
        Grid.SetRow(_tabHost, 1);
        body.Children.Add(_tabHost);

        if (Application.Current.Resources.TryGetValue("AccentButtonStyle", out var accentStyle) && accentStyle is Style style)
        {
            _saveButton.Style = style;
        }

        AppAccent.ApplyToMuxButton(_saveButton);
        if (Application.Current.Resources.TryGetValue("DefaultButtonStyle", out var normal) && normal is Style normalStyle)
        {
            _cancelButton.Style = normalStyle;
        }

        _saveButton.Click += (_, _) => TrySave();
        _cancelButton.Click += (_, _) => Close();
        _saveButton.KeyboardAccelerators.Add(new KeyboardAccelerator { Key = VirtualKey.Enter });

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        buttons.Children.Add(_cancelButton);
        buttons.Children.Add(_saveButton);
        _footer = new Border
        {
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(24, 14, 24, 14),
            Child = buttons,
        };

        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(_footer, 1);
        _root.Children.Add(body);
        _root.Children.Add(_footer);
        _root.RequestedTheme = ToElementTheme(_draft.Rules.Theme);
        AppAccent.Attach(_root);
        ApplySurfaceBrushes();
        Content = _root;

        _root.ActualThemeChanged += (_, _) =>
        {
            ApplySurfaceBrushes();
            _chrome.SetTitleBarDark(_root.ActualTheme == ElementTheme.Dark);
            ApplyDependencyColors();
        };
        _root.Loaded += (_, _) =>
        {
            ApplySurfaceBrushes();
            _chrome.SetTitleBarDark(_root.ActualTheme == ElementTheme.Dark);
            QueueResize(recenter: true);
            if (_xamlRoot is null && _root.XamlRoot is { } xamlRoot)
            {
                _xamlRoot = xamlRoot;
                _lastScale = xamlRoot.RasterizationScale;
                xamlRoot.Changed += OnXamlRootChanged;
            }

            _saveButton.Focus(FocusState.Pointer);
        };
        _root.KeyDown += OnKeyDown;

        ConfigurePresenter();
        _chrome.InstallTitleBar(this, _root);
        _chrome.SetTitleBarDark(_root.RequestedTheme == ElementTheme.Dark
            || (_root.RequestedTheme == ElementTheme.Default && _root.ActualTheme == ElementTheme.Dark));
        SetIcon();
        Closed += OnClosed;

        LoadDraftIntoControls();
        AppAccent.FollowLiveTheme(_root);
    }

    public SettingsDraft Draft => _draft;

    /// <summary>Shows the window. True when the user clicked Save.</summary>
    public Task<bool> ShowAsync()
    {
        ResizeToContent();
        CenterOverOwner();

        _ = SetWindowLongPtrW(_hwnd, GwlpHwndParent, _owner);
        if (IsWindowEnabled(_owner))
        {
            _ = EnableWindow(_owner, false);
            _ownerDisabled = true;
        }

        Activate();
        _saveButton.Focus(FocusState.Pointer);
        return _closed.Task;
    }

    private static ElementTheme ToElementTheme(ThemePreference theme) => theme switch
    {
        ThemePreference.Light => ElementTheme.Light,
        ThemePreference.Dark => ElementTheme.Dark,
        _ => ElementTheme.Default,
    };

    private void ApplySurfaceBrushes()
    {
        var dark = _root.ActualTheme == ElementTheme.Dark;
        _root.Background = AppAccent.BodyBrush(dark);
        _footer.Background = AppAccent.FooterBrush(dark);
        _footer.BorderBrush = AppAccent.FooterBorderBrush(dark);
    }

    private void ConfigurePresenter()
    {
        OverlappedPresenter presenter;
        try
        {
            presenter = OverlappedPresenter.CreateForDialog();
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or COMException)
        {
            presenter = OverlappedPresenter.Create();
        }

        presenter.IsMinimizable = false;
        presenter.IsMaximizable = false;
        presenter.IsResizable = false;
        presenter.SetBorderAndTitleBar(true, true);
        _appWindow.SetPresenter(presenter);
        _appWindow.IsShownInSwitchers = false;
    }

    private void SetIcon()
    {
        try
        {
            var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "BatchMuxer.ico");
            if (File.Exists(icon))
            {
                _appWindow.SetIcon(icon);
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or COMException or InvalidOperationException)
        {
        }
    }

    private double Scale => GetDpiForWindow(_hwnd) / 96.0;

    private void OnXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        if (sender.RasterizationScale != _lastScale)
        {
            _lastScale = sender.RasterizationScale;
            QueueResize(recenter: false);
        }
    }

    private void QueueResize(bool recenter)
    {
        var initialPosition = _appWindow.Position;
        _root.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (_isClosed)
            {
                return;
            }

            CapTabHeight();
            ResizeToContent();
            if (recenter && _appWindow.Position.Equals(initialPosition))
            {
                CenterOverOwner();
            }
        });
    }

    private void CapTabHeight()
    {
        var ownerHeightDip = GetWindowRect(_owner, out var ownerRect)
            ? (ownerRect.Bottom - ownerRect.Top) / Scale
            : 720;
        const double chrome = 32 + 16 + 12 + 48 + 56;
        var maxHeight = Math.Clamp(Math.Floor(ownerHeightDip - chrome), 200, 520);
        foreach (FrameworkElement child in _tabHost.Children)
        {
            if (Math.Abs(child.MaxHeight - maxHeight) >= 1)
            {
                child.MaxHeight = maxHeight;
            }
        }
    }

    private void ResizeToContent()
    {
        CapTabHeight();
        var scale = _root.XamlRoot is { RasterizationScale: > 0 } xamlRoot ? xamlRoot.RasterizationScale : Scale;
        var available = new Windows.Foundation.Size(ClientWidthDip, double.PositiveInfinity);
        double height = 0;
        foreach (var child in _root.Children)
        {
            InvalidateTree(child);
            child.Measure(available);
            height += child.DesiredSize.Height;
        }

        var size = new SizeInt32(
            (int)Math.Round(ClientWidthDip * scale),
            (int)Math.Ceiling(height * scale));
        if (_appWindow.ClientSize.Width != size.Width || _appWindow.ClientSize.Height != size.Height)
        {
            _appWindow.ResizeClient(size);
        }

        _root.InvalidateMeasure();
        if (_root.IsLoaded)
        {
            _root.UpdateLayout();
        }
    }

    private static void InvalidateTree(UIElement element)
    {
        element.InvalidateMeasure();
        var count = VisualTreeHelper.GetChildrenCount(element);
        for (var i = 0; i < count; i++)
        {
            if (VisualTreeHelper.GetChild(element, i) is UIElement child)
            {
                InvalidateTree(child);
            }
        }
    }

    private void CenterOverOwner()
    {
        if (!GetWindowRect(_owner, out var ownerRect))
        {
            return;
        }

        var size = _appWindow.Size;
        var x = ownerRect.Left + ((ownerRect.Right - ownerRect.Left - size.Width) / 2);
        var y = ownerRect.Top + ((ownerRect.Bottom - ownerRect.Top - size.Height) / 2);
        _appWindow.Move(new PointInt32(x, y));
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _isClosed = true;
        _depCts.Cancel();
        if (_xamlRoot is not null)
        {
            _xamlRoot.Changed -= OnXamlRootChanged;
            _xamlRoot = null;
        }

        if (_ownerDisabled)
        {
            _ownerDisabled = false;
            _ = EnableWindow(_owner, true);
        }

        _ = SetForegroundWindow(_owner);
        _closed.TrySetResult(_saved);
    }

    private const int GwlpHwndParent = -8;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtrW(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnableWindow(IntPtr hWnd, bool enable);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowEnabled(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out Rect rect);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    /// <summary>Header-only tab; the tab bodies live in one shared host so the dialog keeps one size on every tab.</summary>
    private static TabViewItem MakeTab(string header) => new()
    {
        Header = header,
        IsClosable = false,
    };

    private static ScrollViewer MakeTabBody(UIElement content)
    {
        var viewer = new ScrollViewer
        {
            Content = content,
            Template = AlwaysVisibleScrollViewer.Template,
            MaxHeight = 520,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(4, 12, 12, 4),
        };
        AlwaysVisibleScrollViewer.KeepThinIndicator(viewer);
        return viewer;
    }

    /// <summary>
    /// Puts every tab body in the same grid cell. Transparent, non-interactive bodies still take part in layout, so the host
    /// is always as wide and tall as the largest tab and switching tabs never resizes the dialog.
    /// </summary>
    private Grid BuildTabHost(params UIElement[] bodies)
    {
        var host = new Grid();
        foreach (var body in bodies)
        {
            host.Children.Add(MakeTabBody(body));
        }

        _tabs.SelectionChanged += (_, _) => ShowSelectedTab(host);
        ShowSelectedTab(host);
        return host;
    }

    private void ShowSelectedTab(Grid host)
    {
        for (var i = 0; i < host.Children.Count; i++)
        {
            var selected = i == _tabs.SelectedIndex;
            host.Children[i].Opacity = selected ? 1 : 0;
            host.Children[i].IsHitTestVisible = selected;
            ((Control)host.Children[i]).IsEnabled = selected;
        }
    }

    private static TextBlock SectionHeader(string text) => new()
    {
        Text = text,
        Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
        Margin = new Thickness(0, 4, 0, 0),
    };

    private static Border Card(params UIElement[] children)
    {
        var panel = new StackPanel { Spacing = 8 };
        foreach (var child in children)
        {
            panel.Children.Add(child);
        }

        var border = new Border
        {
            Child = panel,
            Padding = new Thickness(12),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
        };
        void Paint()
        {
            var dark = border.ActualTheme == ElementTheme.Dark;
            border.Background = AppAccent.PaneBrush(dark);
            border.BorderBrush = AppAccent.BorderBrush(dark);
        }

        border.Loaded += (_, _) => Paint();
        border.ActualThemeChanged += (_, _) => Paint();
        Paint();
        return border;
    }

    private UIElement BuildGeneral()
    {
        foreach (var name in new[] { "System", "Light", "Dark" })
        {
            _theme.Items.Add(new ComboBoxItem { Content = name });
        }

        _theme.SelectionChanged += (_, _) =>
        {
            if (_theme.SelectedIndex < 0)
            {
                return;
            }

            var theme = (ThemePreference)_theme.SelectedIndex;
            _applyTheme(theme);
            _root.RequestedTheme = ToElementTheme(theme);
        };

        var browse = new Button { Content = "Browse" };
        browse.Click += async (_, _) =>
        {
            var folder = await PickFolderAsync();
            if (folder is not null)
            {
                _defaultOutput.Text = folder;
            }
        };
        var clear = new Button { Content = "Clear" };
        ToolTipService.SetToolTip(clear, @"Use the default: <parent folder>\MUXED");
        clear.Click += (_, _) => _defaultOutput.Text = string.Empty;

        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(browse, 1);
        Grid.SetColumn(clear, 2);
        browse.VerticalAlignment = VerticalAlignment.Bottom;
        clear.VerticalAlignment = VerticalAlignment.Bottom;
        row.Children.Add(_defaultOutput);
        row.Children.Add(browse);
        row.Children.Add(clear);

        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(Card(_theme));
        panel.Children.Add(Card(row, new TextBlock
        {
            Text = @"New season loads use this folder unless you set a different output folder on the main page.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.8,
        }));
        foreach (var opt in new[] { "1 (sequential)", "2", "3", "4" })
        {
            _concurrentJobs.Items.Add(new ComboBoxItem { Content = opt });
        }
        panel.Children.Add(Card(_concurrentJobs, new TextBlock
        {
            Text = "Number of episodes to mux at the same time (1\u20134).",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.8,
        }));
        panel.Children.Add(Card(_updates));
        panel.Children.Add(Card(_warnMissing));

        foreach (var label in new[] { "Auto (subfolder name, or file name if flat)", "Always parent folder name", "Always MKV file name" })
        {
            _releaseInfoSource.Items.Add(new ComboBoxItem { Content = label });
        }

        var dotsPanel = new StackPanel { Spacing = 2 };
        dotsPanel.Children.Add(_replaceDots);
        dotsPanel.Children.Add(new TextBlock
        {
            Text = "Replace dots with spaces in file names.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.8,
            Margin = new Thickness(28, 0, 0, 0),
        });
        foreach (var label in new[] { "12-hour", "24-hour" })
        {
            _timeFormat.Items.Add(new ComboBoxItem { Content = label });
        }

        panel.Children.Add(Card(_timeFormat, new TextBlock
        {
            Text = "Used for Job Queue dates, the Job Log, and the mux history log.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.8,
        }));

        var historyBrowse = new Button { Content = "Browse" };
        historyBrowse.Click += async (_, _) =>
        {
            var folder = await PickFolderAsync();
            if (folder is not null)
            {
                _draft.MuxHistoryLogFolder = folder;
                UpdateHistoryFolderText();
            }
        };
        var historyOpen = new Button { Content = "Open folder" };
        historyOpen.Click += (_, _) =>
        {
            try
            {
                var dir = CurrentHistoryFolder();
                Directory.CreateDirectory(dir);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = dir, UseShellExecute = true });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
            }
        };
        var historyButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        historyButtons.Children.Add(historyBrowse);
        historyButtons.Children.Add(historyOpen);
        panel.Children.Add(Card(_historyLog, new TextBlock
        {
            Text = "When on, each finished job adds a line to mux-history.txt. Jobs with warnings, errors, or failures also list those messages.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.8,
        }, _historyFolder, historyButtons));
        panel.Children.Add(Card(SectionHeader("Release Info.txt"), _releaseInfoSource, dotsPanel, new TextBlock
        {
            Text = "BatchMuxer saves a Release Info.txt in the output season folder, listing each episode's original release name on its own line, so you can always tell which release each file came from.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.8,
        }));
        return panel;
    }

    private UIElement BuildRules()
    {
        foreach (var name in new[] { "Off", "Auto (1st audio track)", "Manual" })
        {
            _originalMode.Items.Add(new ComboBoxItem { Content = name });
        }

        _originalMode.SelectionChanged += (_, _) =>
            _manualLanguage.IsEnabled = _originalMode.SelectedIndex == (int)OriginalLanguageMode.Manual;

        var originalRow = new Grid { ColumnSpacing = 8 };
        originalRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        originalRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(_manualLanguage, 1);
        originalRow.Children.Add(_originalMode);
        originalRow.Children.Add(_manualLanguage);

        _preferred.PlaceholderText = "eng (comma-separated for more, or all)";

        var reset = new Button { Content = "Reset to defaults" };
        ToolTipService.SetToolTip(reset, "Restore BatchMuxer's factory track rules");
        reset.Click += (_, _) =>
        {
            _draft.Rules.ResetRulesToDefaults();
            LoadRulesIntoControls();
            _rulesError.Visibility = Visibility.Collapsed;
        };

        _rulesError.Foreground = (Brush)Application.Current.Resources["SystemFillColorCriticalBrush"];

        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(Card(
            SectionHeader("Languages & video"),
            _preferred,
            _dropLanguages,
            _videoLanguage,
            originalRow));
        panel.Children.Add(Card(
            SectionHeader("Track filtering & preferences"),
            _dropCommentary,
            _dropAttachments,
            _chapters,
            _stripTags,
            _clearTitle,
            _preferSrt,
            new TextBlock
            {
                Text = "Global tags and attachments are always stripped by BatchMuxer's defaults.",
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.8,
            }));
        panel.Children.Add(Card(
            SectionHeader("Subtitle naming & auto-flag regexes"),
            _forcedName,
            _standardName,
            _sdhName,
            _sdhFlag,
            _forcedRegex,
            _sdhRegex,
            new TextBlock
            {
                Text = "Subtitle order is always Forced, then standard, then SDH. The regexes pick which subtitle is Forced or SDH.",
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.8,
            },
            _rulesError));
        panel.Children.Add(reset);
        return panel;
    }

    private UIElement BuildDependencies()
    {
        var browse = new Button { Content = "Browse…" };
        browse.Click += async (_, _) =>
        {
            var file = await PickMkvMergeAsync();
            if (file is not null)
            {
                _draft.MkvMergePathOverride = file;
                await RefreshDependencyAsync();
            }
        };
        var reset = new Button { Content = "Reset to auto-detect" };
        reset.Click += async (_, _) =>
        {
            _draft.MkvMergePathOverride = null;
            await RefreshDependencyAsync();
        };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(browse);
        buttons.Children.Add(reset);

        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(Card(
            SectionHeader("MKVToolNix (mkvmerge.exe)"),
            _depStatus,
            _depDetail,
            _depUpdate,
            _depPath,
            buttons,
            _depLink));
        panel.Loaded += (_, _) => ApplyDependencyColors();
        panel.ActualThemeChanged += (_, _) => ApplyDependencyColors();
        _ = RefreshDependencyAsync();
        return panel;
    }

    private async Task RefreshDependencyAsync()
    {
        var token = ++_depRefresh;
        var over = _draft.MkvMergePathOverride;
        var location = await Task.Run(() => MkvMergeLocator.Resolve(over));
        var version = location.Path is null ? null : await MkvMergeLocator.ReadVersionAsync(location.Path);
        if (token != _depRefresh)
        {
            return;
        }

        _depPath.Text = location.Path ?? string.Empty;
        _depFound = location.Found;
        _depUpdate.Visibility = Visibility.Collapsed;
        if (location.Found)
        {
            _depStatus.Text = $"Found — {location.SourceText}";
            _depDetail.Text = version ?? "Version could not be read.";
        }
        else
        {
            _depStatus.Text = "Not found";
            _depDetail.Text = "Install MKVToolNix, or use Browse… to point BatchMuxer at mkvmerge.exe.";
        }

        ApplyDependencyColors();

        if (location.Found)
        {
            _ = CheckMkvToolNixUpdateAsync(token, version);
        }

        if (location.MissingOverride is { } missing)
        {
            _depDetail.Text += $"\nThe manual override is missing: {missing}"
                + (location.Found ? " — using auto-detect instead." : ".");
        }
    }

    private static SolidColorBrush Rgb(byte r, byte g, byte b) => new(Windows.UI.Color.FromArgb(255, r, g, b));

    /// <summary>Green/red detection status, blue download link, and update notice colors for the current Light/Dark theme.</summary>
    private void ApplyDependencyColors()
    {
        var dark = _root.ActualTheme == ElementTheme.Dark;
        _depStatus.Foreground = _depFound
            ? (dark ? Rgb(0x3F, 0xCE, 0x4E) : Rgb(0x00, 0x7F, 0x25))
            : (dark ? Rgb(0xFF, 0x93, 0xA2) : Rgb(0xD6, 0x07, 0x00));
        _depLink.Foreground = AppAccent.LinkBrush(dark);
        if (_depUpdate.Tag is MkvToolNixUpdateStatus.Outdated)
        {
            _depUpdate.Foreground = dark ? Rgb(0xFF, 0xE0, 0x00) : Rgb(0x90, 0x6C, 0x00);
        }
        else
        {
            _depUpdate.Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];
        }
    }

    /// <summary>Non-blocking check of the latest MKVToolNix release; stays hidden when offline or unreadable.</summary>
    private async Task CheckMkvToolNixUpdateAsync(int token, string? installedVersionText)
    {
        var installed = MkvToolNixUpdateChecker.ParseInstalledVersion(installedVersionText);
        if (installed is null)
        {
            return;
        }

        Version? latest;
        try
        {
            latest = await MkvToolNixUpdateChecker.FetchLatestAsync(DepHttp, _depCts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (token != _depRefresh || _depCts.IsCancellationRequested || latest is null)
        {
            return;
        }

        var status = MkvToolNixUpdateChecker.Compare(installed, latest);
        if (status == MkvToolNixUpdateStatus.Unknown)
        {
            return;
        }

        var latestText = MkvToolNixUpdateChecker.Format(latest);
        _depUpdate.Tag = status;
        _depUpdate.Text = status == MkvToolNixUpdateStatus.Outdated
            ? $"Update available: MKVToolNix v{latestText} — consider upgrading"
            : $"Up to date (latest: v{latestText})";
        _depUpdate.Opacity = status == MkvToolNixUpdateStatus.Outdated ? 1.0 : 0.7;
        _depUpdate.Visibility = Visibility.Visible;
        ApplyDependencyColors();
    }

    private void LoadDraftIntoControls()
    {
        _theme.SelectedIndex = (int)_draft.Rules.Theme;
        _defaultOutput.Text = _draft.DefaultOutputFolder ?? string.Empty;
        _updates.IsChecked = _draft.CheckForUpdatesAtLaunch;
        _warnMissing.IsChecked = _draft.WarnOnMissingEpisodes;
        _releaseInfoSource.SelectedIndex = (int)_draft.ReleaseInfoSource;
        _replaceDots.IsChecked = _draft.ReplaceDotsInReleaseInfoFileNames;
        _concurrentJobs.SelectedIndex = AppSettings.ClampConcurrentJobs(_draft.MaxConcurrentJobs) - 1;
        _timeFormat.SelectedIndex = _draft.Use24HourTime ? 1 : 0;
        _historyLog.IsChecked = _draft.MuxHistoryLogEnabled;
        UpdateHistoryFolderText();
        LoadRulesIntoControls();
    }

    private void LoadRulesIntoControls()
    {
        var r = _draft.Rules;
        _preferred.Text = r.PreferredLanguages;
        _dropLanguages.IsChecked = r.DropNonEnglishSubtitles;
        _videoLanguage.Text = r.VideoDefaultLanguage;
        _originalMode.SelectedIndex = (int)r.OriginalLanguageMode;
        _manualLanguage.Text = r.ManualOriginalLanguage;
        _manualLanguage.IsEnabled = r.OriginalLanguageMode == OriginalLanguageMode.Manual;
        _dropCommentary.IsChecked = r.DropCommentaryTracks;
        _dropAttachments.IsChecked = r.DropAllAttachments;
        _chapters.IsChecked = r.IncludeChapters;
        _stripTags.IsChecked = r.StripGlobalTags;
        _clearTitle.IsChecked = r.ClearContainerTitle;
        _preferSrt.IsChecked = r.PreferSrtOverPgs;
        _forcedName.Text = r.ForcedSubtitleName;
        _standardName.Text = r.StandardSubtitleName;
        _sdhName.Text = r.SdhSubtitleName;
        _sdhFlag.IsChecked = r.SetSdhHearingImpairedFlag;
        _forcedRegex.Text = r.ForcedSubtitleRegex;
        _sdhRegex.Text = r.SdhSubtitleRegex;
    }

    private void ReadControlsIntoDraft()
    {
        var r = _draft.Rules;
        if (_theme.SelectedIndex >= 0)
        {
            r.Theme = (ThemePreference)_theme.SelectedIndex;
        }

        var output = _defaultOutput.Text.Trim().Trim('"');
        _draft.DefaultOutputFolder = output.Length == 0 ? null : output;
        _draft.CheckForUpdatesAtLaunch = _updates.IsChecked == true;
        _draft.WarnOnMissingEpisodes = _warnMissing.IsChecked == true;
        if (_releaseInfoSource.SelectedIndex >= 0)
        {
            _draft.ReleaseInfoSource = (ReleaseInfoSource)_releaseInfoSource.SelectedIndex;
        }

        _draft.ReplaceDotsInReleaseInfoFileNames = _replaceDots.IsChecked == true;
        if (_timeFormat.SelectedIndex >= 0)
        {
            _draft.Use24HourTime = _timeFormat.SelectedIndex == 1;
        }

        _draft.MuxHistoryLogEnabled = _historyLog.IsChecked == true;
        if (_concurrentJobs.SelectedIndex >= 0)
        {
            _draft.MaxConcurrentJobs = AppSettings.ClampConcurrentJobs(_concurrentJobs.SelectedIndex + 1);
        }

        var preferred = _preferred.Text.Trim();
        r.PreferredLanguages = preferred.Length == 0 ? "eng" : preferred;
        r.DropNonEnglishSubtitles = _dropLanguages.IsChecked == true;
        var video = _videoLanguage.Text.Trim();
        r.VideoDefaultLanguage = video.Length == 0 ? "eng" : video;
        if (_originalMode.SelectedIndex >= 0)
        {
            r.OriginalLanguageMode = (OriginalLanguageMode)_originalMode.SelectedIndex;
        }

        r.ManualOriginalLanguage = _manualLanguage.Text.Trim();
        r.DropCommentaryTracks = _dropCommentary.IsChecked == true;
        r.DropAllAttachments = _dropAttachments.IsChecked == true;
        r.IncludeChapters = _chapters.IsChecked == true;
        r.StripGlobalTags = _stripTags.IsChecked == true;
        r.ClearContainerTitle = _clearTitle.IsChecked == true;
        r.PreferSrtOverPgs = _preferSrt.IsChecked == true;
        r.ForcedSubtitleName = _forcedName.Text.Trim();
        r.StandardSubtitleName = _standardName.Text.Trim();
        r.SdhSubtitleName = _sdhName.Text.Trim();
        r.SetSdhHearingImpairedFlag = _sdhFlag.IsChecked == true;
        r.ForcedSubtitleRegex = _forcedRegex.Text.Trim();
        r.SdhSubtitleRegex = _sdhRegex.Text.Trim();
    }

    private void TrySave()
    {
        ReadControlsIntoDraft();
        var error = _draft.Rules.ValidateRegexes();
        if (error is not null)
        {
            _rulesError.Text = error;
            _rulesError.Visibility = Visibility.Visible;
            _tabs.SelectedIndex = (int)SettingsTab.Rules;
            return;
        }

        _saved = true;
        Close();
    }


    private string CurrentHistoryFolder() => MuxHistoryLog.ResolveDirectory(
        _draft.MuxHistoryLogFolder,
        AppContext.BaseDirectory,
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    private void UpdateHistoryFolderText() => _historyFolder.Text = "Log folder: " + CurrentHistoryFolder();
    private async Task<string?> PickFolderAsync()
    {
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder };
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, _hwnd);
        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }

    private async Task<string?> PickMkvMergeAsync()
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.ComputerFolder };
        picker.FileTypeFilter.Add(".exe");
        InitializeWithWindow.Initialize(picker, _hwnd);
        var file = await picker.PickSingleFileAsync();
        return file?.Path;
    }
}

