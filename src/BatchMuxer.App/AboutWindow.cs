using System.Runtime.InteropServices;
using BatchMuxer.Core;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using Windows.System;
using WinRT.Interop;

namespace BatchMuxer.App;

/// <summary>About BatchMuxer window (Standards.md v0.1.63), laid out like the fleet About window.</summary>
public sealed class AboutWindow : Window
{
    public const string Tagline = "Inspect, prune, rename, and remux MKV tracks across television season folders.";

    private const string Description = "BatchMuxer drops unwanted languages, commentary, and attachments, then names and flags your subtitle tracks consistently. It reads show and episode numbers from messy release names and turns them into clean, standardized file and folder names, ready for your media server of choice, all in one pass. Every change is lossless, powered by MKVToolNix.";

    public const string PrivacyText = UpdateRules.PrivacyDisclaimer;

    private const double ClientWidthDip = 540;

    private readonly IntPtr _owner;
    private readonly IntPtr _hwnd;
    private readonly AppWindow _appWindow;
    private readonly WindowChrome _chrome;
    private readonly AppSettings _settings;
    private readonly Grid _root = new();
    private readonly List<Hyperlink> _links = [];
    private readonly CheckBox _launchCheck = new()
    {
        Content = "Check for updates at launch (recommended)",
        MinHeight = 24,
        FontSize = 14,
        Padding = new Thickness(8, 0, 0, 0),
        VerticalContentAlignment = VerticalAlignment.Center,
    };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Visibility = Visibility.Collapsed };
    private readonly Button _checkButton = new() { Content = "Check for updates", MinWidth = 132 };
    private readonly Button _closeButton = new() { Content = "Close", MinWidth = 100 };
    private readonly Func<bool> _isMuxing;
    private readonly Func<StagedUpdate, Task> _applyUpdate;
    private readonly TaskCompletionSource _closed = new();
    private AppVersion? _available;
    private bool _busy;
    private bool _autoStartUpdate;
    private bool _ownerDisabled;

    /// <param name="owner">Main window that owns this modal window.</param>
    /// <param name="isMuxing">True while a mux is running; installing is refused then.</param>
    /// <param name="applyUpdate">Starts the update helper and closes the app.</param>
    public AboutWindow(Window owner, ElementTheme theme, AppSettings settings, Func<bool> isMuxing, Func<StagedUpdate, Task> applyUpdate, UpdateCheckResult? known = null, bool autoStartUpdate = false)
    {
        _owner = WindowNative.GetWindowHandle(owner);
        _settings = settings;
        _isMuxing = isMuxing;
        _applyUpdate = applyUpdate;

        Title = "About BatchMuxer";
        _hwnd = WindowNative.GetWindowHandle(this);
        _chrome = WindowChrome.Attach(this);
        _appWindow = _chrome.Window;

        var version = UpdateInstaller.CurrentVersionText;

        // 1. Header block: icon on left; right column has BatchMuxer, Version X.Y.Z, underlined GitHub project page link.
        var projectLink = new TextBlock { FontSize = 14 };
        projectLink.Inlines.Add(Link("GitHub project page", "https://github.com/arostad/BatchMuxer", underline: true));

        var headerText = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        headerText.Children.Add(new TextBlock { Text = "BatchMuxer", FontSize = 24, FontWeight = FontWeights.SemiBold });
        headerText.Children.Add(new TextBlock { Text = "Version " + version, FontSize = 15, FontWeight = FontWeights.SemiBold });
        headerText.Children.Add(projectLink);

        var header = new Grid { ColumnSpacing = 18 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "BatchMuxer.png");
        if (File.Exists(iconPath))
        {
            header.Children.Add(new Image
            {
                Source = new BitmapImage(new Uri(iconPath)),
                Width = 58,
                Height = 58,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }

        Grid.SetColumn(headerText, 1);
        header.Children.Add(headerText);

        // 2. Description.
        var description = new StackPanel { Spacing = 18, Opacity = 0.9 };
        foreach (var paragraph in new[] { Tagline, Description })
        {
            description.Children.Add(new TextBlock
            {
                Text = paragraph,
                FontSize = 14,
                TextWrapping = TextWrapping.Wrap,
            });
        }

        // 3. Credits & license (no trailing period).
        var credit = new TextBlock { FontSize = 14 };
        credit.Inlines.Add(new Run { Text = "App created by " });
        credit.Inlines.Add(Link("Andy Rostad", "https://github.com/arostad"));
        var license = new TextBlock { FontSize = 14 };
        license.Inlines.Add(new Run { Text = "Released under the " });
        license.Inlines.Add(Link("MIT License", "https://github.com/arostad/BatchMuxer/blob/main/LICENSE"));
        var muxCredit = new TextBlock { FontSize = 14 };
        muxCredit.Inlines.Add(new Run { Text = "Multiplexing by " });
        muxCredit.Inlines.Add(Link("MKVToolNix", "https://mkvtoolnix.download/"));
        muxCredit.Inlines.Add(new Run { Text = " by Moritz Bunkus (GPL v2), installed separately" });
        var credits = new StackPanel { Spacing = 6 };
        credits.Children.Add(credit);
        credits.Children.Add(license);
        credits.Children.Add(muxCredit);

        // 4. Launch-check option + 5. Muted privacy disclaimer (approved wording, unchanged).
        _launchCheck.IsChecked = settings.CheckForUpdatesAtLaunch;
        _launchCheck.Checked += LaunchCheckChanged;
        _launchCheck.Unchecked += LaunchCheckChanged;
        var privacy = new TextBlock
        {
            Text = PrivacyText,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Opacity = 0.62,
        };
        var updates = new StackPanel { Spacing = 12 };
        updates.Children.Add(_launchCheck);
        updates.Children.Add(privacy);

        var body = new StackPanel { Spacing = 18, Padding = new Thickness(24, 22, 24, 20) };
        body.Children.Add(header);
        body.Children.Add(description);
        body.Children.Add(credits);
        body.Children.Add(updates);

        // 6. Footer strip: Left = Check for updates (+ status), Right = accent Close.
        if (Application.Current.Resources.TryGetValue("AccentButtonStyle", out var accentStyle) && accentStyle is Style style)
        {
            _closeButton.Style = style;
        }

        _checkButton.Click += OnCheckClick;
        _closeButton.Click += (_, _) => Close();

        var buttons = new Grid { ColumnSpacing = 12 };
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_closeButton, 2);
        buttons.Children.Add(_checkButton);
        buttons.Children.Add(_closeButton);

        var footerStack = new StackPanel { Spacing = 8 };
        footerStack.Children.Add(_status);
        footerStack.Children.Add(buttons);

        var footer = new Border
        {
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(24, 14, 24, 14),
            Child = footerStack,
        };

        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(footer, 1);
        _root.Children.Add(body);
        _root.Children.Add(footer);
        _root.RequestedTheme = theme;
        AppAccent.Attach(_root);
        ApplySurfaceBrushes(footer);
        Content = _root;

        _root.ActualThemeChanged += (_, _) =>
        {
            ApplySurfaceBrushes(footer);
            _chrome.SetTitleBarDark(_root.ActualTheme == ElementTheme.Dark);
        };
        _root.Loaded += (_, _) =>
        {
            ApplySurfaceBrushes(footer);
            _chrome.SetTitleBarDark(_root.ActualTheme == ElementTheme.Dark);
            QueueResize(recenter: true);
            if (_xamlRoot is null && _root.XamlRoot is { } xamlRoot)
            {
                _xamlRoot = xamlRoot;
                _lastScale = xamlRoot.RasterizationScale;
                xamlRoot.Changed += OnXamlRootChanged;
            }
            _closeButton.Focus(FocusState.Pointer);
        };
        _root.KeyDown += OnKeyDown;

        ConfigurePresenter();
        SetIcon();

        if (known is { Succeeded: true })
        {
            ShowCheckResult(known);
        }

        _autoStartUpdate = autoStartUpdate && _available is not null;

        Closed += OnClosed;
    }

    public Task ShowAsync()
    {
        ResizeToContent();
        CenterOverOwner();

        // Owned + modal: the owner stays behind and cannot be activated until this window closes.
        _ = SetWindowLongPtrW(_hwnd, GwlpHwndParent, _owner);
        if (IsWindowEnabled(_owner))
        {
            _ = EnableWindow(_owner, false);
            _ownerDisabled = true;
        }

        Activate();
        _closeButton.Focus(FocusState.Pointer);
        if (_autoStartUpdate)
        {
            _autoStartUpdate = false;
            _ = DownloadAndInstallAsync();
        }

        return _closed.Task;
    }

    private void ConfigurePresenter()
    {
        OverlappedPresenter presenter;
        try
        {
            presenter = OverlappedPresenter.CreateForDialog();
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or System.Runtime.InteropServices.COMException)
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
            // The embedded exe icon still shows if the runtime icon cannot be set.
        }
    }

    private void ApplySurfaceBrushes(Border footer)
    {
        var dark = _root.ActualTheme == ElementTheme.Dark;
        _root.Background = new SolidColorBrush(dark ? ColorHelper.FromArgb(255, 43, 43, 43) : ColorHelper.FromArgb(255, 243, 243, 243));
        footer.Background = new SolidColorBrush(dark ? ColorHelper.FromArgb(255, 32, 32, 32) : ColorHelper.FromArgb(255, 234, 234, 234));
        footer.BorderBrush = new SolidColorBrush(dark ? ColorHelper.FromArgb(255, 56, 56, 56) : ColorHelper.FromArgb(255, 214, 214, 214));
        var linkBrush = AppAccent.LinkBrush(dark);
        foreach (var link in _links)
        {
            link.Foreground = linkBrush;
        }

        // Match the About footer in arostad/IPbind.
        footer.Background = new SolidColorBrush(dark ? ColorHelper.FromArgb(255, 32, 32, 32) : ColorHelper.FromArgb(255, 243, 243, 243));
        footer.BorderBrush = new SolidColorBrush(dark ? ColorHelper.FromArgb(255, 26, 26, 26) : ColorHelper.FromArgb(255, 229, 229, 229));
    }

    private double Scale => GetDpiForWindow(_hwnd) / 96.0;

    private XamlRoot? _xamlRoot;
    private double _lastScale;
    private bool _isClosed;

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
        // Measuring before the window is shown can underestimate the wrapped text.
        var initialPosition = _appWindow.Position;
        _root.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (_isClosed)
            {
                return;
            }

            ResizeToContent();
            if (recenter && _appWindow.Position.Equals(initialPosition))
            {
                CenterOverOwner();
            }
        });
    }

    private void ResizeToContent()
    {
        var scale = _root.XamlRoot is { RasterizationScale: > 0 } xamlRoot ? xamlRoot.RasterizationScale : Scale;
        var available = new Windows.Foundation.Size(ClientWidthDip, double.PositiveInfinity);
        double height = 0;

        // The body includes the padding below the privacy note; the footer includes any update status.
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
        if (_xamlRoot is not null)
        {
            _xamlRoot.Changed -= OnXamlRootChanged;
            _xamlRoot = null;
        }
        _settings.CheckForUpdatesAtLaunch = _launchCheck.IsChecked == true;
        SettingsStore.Save(_settings);
        if (_ownerDisabled)
        {
            _ownerDisabled = false;
            _ = EnableWindow(_owner, true);
        }

        _ = SetForegroundWindow(_owner);
        _closed.TrySetResult();
    }

    private Hyperlink Link(string text, string url, bool underline = false)
    {
        var link = new Hyperlink
        {
            NavigateUri = new Uri(url),
            UnderlineStyle = UnderlineStyle.Single,
        };
        link.Inlines.Add(new Run { Text = text });
        _links.Add(link);
        return link;
    }

    private void LaunchCheckChanged(object sender, RoutedEventArgs e)
    {
        _settings.CheckForUpdatesAtLaunch = _launchCheck.IsChecked == true;
        SettingsStore.Save(_settings);
    }

    private async void OnCheckClick(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        if (_available is not null)
        {
            await DownloadAndInstallAsync();
            return;
        }

        _busy = true;
        _checkButton.IsEnabled = false;
        SetStatus("Checking…");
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
            var result = await client.CheckAsync(UpdateInstaller.CurrentVersionText, countState);
            ShowCheckResult(result);
        }
        finally
        {
            _busy = false;
            _checkButton.IsEnabled = true;
        }
    }

    private void SetStatus(string text)
    {
        _status.Text = text;
        _status.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        _root.DispatcherQueue.TryEnqueue(() =>
        {
            if (_isClosed)
            {
                return;
            }

            _root.UpdateLayout();
            ResizeToContent();
            _closeButton.Focus(FocusState.Pointer);
        });
    }

    private void ShowCheckResult(UpdateCheckResult result)
    {
        var current = UpdateInstaller.CurrentVersionText;
        if (!result.Succeeded || result.RemoteVersion is null)
        {
            SetStatus("Couldn't check for updates. " + (result.Error ?? string.Empty));
            return;
        }

        if (result.IsNewer)
        {
            _available = result.RemoteVersion;
            SetStatus($"Update available: v{result.RemoteVersion}");
            _checkButton.Content = "Update now";
        }
        else
        {
            SetStatus($"You're up to date (v{current}).");
        }
    }

    private async Task DownloadAndInstallAsync()
    {
        if (_busy || _available is null)
        {
            return;
        }

        if (_isMuxing())
        {
            SetStatus("A mux is running. Install the update after it finishes.");
            return;
        }

        _busy = true;
        _checkButton.IsEnabled = false;
        try
        {
            var progress = new Progress<double>(p => SetStatus($"Downloading v{_available}… {p:P0}"));
            SetStatus($"Downloading v{_available}…");
            var staged = await UpdateInstaller.DownloadAsync(_available, progress, CancellationToken.None);
            if (_isMuxing())
            {
                SetStatus("A mux is running. Install the update after it finishes.");
                return;
            }

            SetStatus("Installing… BatchMuxer will restart.");
            await _applyUpdate(staged);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or UnauthorizedAccessException or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            SetStatus("Update failed: " + UpdateClient.Describe(ex));
        }
        finally
        {
            _busy = false;
            _checkButton.IsEnabled = true;
        }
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
}
