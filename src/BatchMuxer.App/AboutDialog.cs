using BatchMuxer.Core;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace BatchMuxer.App;

/// <summary>About BatchMuxer dialog (Standards.md v0.1.63).</summary>
public sealed class AboutDialog
{
    public const string Tagline = "Inspect, prune, rename, reorder, and remux MKV tracks across season folders.";

    public const string PrivacyText = UpdateRules.PrivacyDisclaimer;

    private readonly ContentDialog _dialog;
    private readonly AppSettings _settings;
    private readonly CheckBox _launchCheck = new() { Content = "Check for updates at launch (recommended)", MinHeight = 0 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly Button _checkButton = new() { Content = "Check for updates" };
    private readonly Button _closeButton = new() { Content = "Close" };
    private readonly Func<bool> _isMuxing;
    private readonly Func<StagedUpdate, Task> _applyUpdate;
    private AppVersion? _available;
    private bool _busy;

    /// <param name="isMuxing">True while a mux is running; installing is refused then.</param>
    /// <param name="applyUpdate">Starts the update helper and closes the app.</param>
    public AboutDialog(XamlRoot root, AppSettings settings, Func<bool> isMuxing, Func<StagedUpdate, Task> applyUpdate, UpdateCheckResult? known = null)
    {
        _settings = settings;
        _isMuxing = isMuxing;
        _applyUpdate = applyUpdate;

        var version = UpdateInstaller.CurrentVersionText;

        // 1. Header block: icon on left; right column has bold BatchMuxer, bold Version X.Y.Z, underlined GitHub project page link.
        var projectLink = new TextBlock();
        projectLink.Inlines.Add(Link("GitHub project page", "https://github.com/arostad/BatchMuxer", underline: true));

        var headerText = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        headerText.Children.Add(new TextBlock { Text = "BatchMuxer", FontSize = 20, FontWeight = FontWeights.SemiBold });
        headerText.Children.Add(new TextBlock { Text = "Version " + version, FontWeight = FontWeights.SemiBold });
        headerText.Children.Add(projectLink);

        var header = new Grid { ColumnSpacing = 16 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "BatchMuxer.png");
        if (File.Exists(iconPath))
        {
            header.Children.Add(new Image
            {
                Source = new BitmapImage(new Uri(iconPath)),
                Width = 56,
                Height = 56,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }

        Grid.SetColumn(headerText, 1);
        header.Children.Add(headerText);

        // 2. One-line description below the header block.
        var description = new TextBlock
        {
            Text = Tagline,
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.9,
        };

        // 3. Credits & license (no trailing period).
        var credit = new TextBlock();
        credit.Inlines.Add(new Run { Text = "App created by " });
        credit.Inlines.Add(Link("Andy Rostad", "https://github.com/arostad"));
        var license = new TextBlock();
        license.Inlines.Add(new Run { Text = "Released under the " });
        license.Inlines.Add(Link("MIT License", "https://github.com/arostad/BatchMuxer/blob/main/LICENSE"));
        var credits = new StackPanel { Spacing = 4 };
        credits.Children.Add(credit);
        credits.Children.Add(license);

        // 4. Controls + 5. Muted privacy disclaimer.
        _launchCheck.IsChecked = settings.CheckForUpdatesAtLaunch;
        _launchCheck.Checked += LaunchCheckChanged;
        _launchCheck.Unchecked += LaunchCheckChanged;
        var privacy = new TextBlock
        {
            Text = PrivacyText,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Opacity = 0.7,
        };
        var updates = new StackPanel { Spacing = 8 };
        updates.Children.Add(_launchCheck);
        updates.Children.Add(privacy);

        // 6. Footer bar with subtle top divider: Left = secondary Check for updates, Right = primary accent Close.
        if (Application.Current.Resources.TryGetValue("AccentButtonStyle", out var accentStyle) && accentStyle is Style style)
        {
            _closeButton.Style = style;
        }

        _checkButton.Click += OnCheckClick;
        _closeButton.Click += (_, _) => _dialog?.Hide();

        var footerGrid = new Grid { Padding = new Thickness(0, 12, 0, 0) };
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_checkButton, 0);
        Grid.SetColumn(_closeButton, 2);
        footerGrid.Children.Add(_checkButton);
        footerGrid.Children.Add(_closeButton);

        var footer = new Border
        {
            BorderThickness = new Thickness(0, 1, 0, 0),
            BorderBrush = Application.Current.Resources.TryGetValue("DividerStrokeColorDefaultBrush", out var div) && div is Brush b
                ? b
                : new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(40, 128, 128, 128)),
            Margin = new Thickness(0, 4, 0, 0),
            Child = footerGrid,
        };

        var panel = new StackPanel { Spacing = 14, MinWidth = 440 };
        panel.Children.Add(header);
        panel.Children.Add(description);
        panel.Children.Add(credits);
        panel.Children.Add(updates);
        panel.Children.Add(_status);
        panel.Children.Add(footer);

        _dialog = new ContentDialog
        {
            Title = "About BatchMuxer",
            Content = panel,
            XamlRoot = root,
        };
        _dialog.Resources["ContentDialogMaxWidth"] = 580.0;

        if (known is { Succeeded: true })
        {
            ShowCheckResult(known);
        }
    }

    public Task<ContentDialogResult> ShowAsync() => _dialog.ShowAsync().AsTask();

    public void SetTheme(ElementTheme theme) => _dialog.RequestedTheme = theme;

    private static Hyperlink Link(string text, string url, bool underline = false)
    {
        var link = new Hyperlink
        {
            NavigateUri = new Uri(url),
            UnderlineStyle = underline ? UnderlineStyle.Single : UnderlineStyle.None,
        };
        link.Inlines.Add(new Run { Text = text });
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
            using var client = new UpdateClient(UpdateInstaller.CurrentVersionText);
            var result = await client.CheckAsync(UpdateInstaller.CurrentVersionText);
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
        if (_available is null)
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
}


