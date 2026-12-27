using BatchMuxer.Core;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace BatchMuxer.App;

/// <summary>About BatchMuxer: icon + name/version/tagline, credit and links, launch-check setting with privacy note, status, Check for updates / Close.</summary>
public sealed class AboutDialog
{
    public const string Tagline = "Inspect, prune, rename, reorder, and remux MKV tracks across season folders.";

    public const string PrivacyText =
        "Each update check fetches the latest version number from batchmuxer-update-pings.dataspike.workers.dev (falling back to GitHub Releases). "
        + "It records only an anonymous daily count by country and state/province \u2014 never your IP address or personal data.";

    private readonly ContentDialog _dialog;
    private readonly AppSettings _settings;
    private readonly CheckBox _launchCheck = new() { Content = "Check for updates at launch (recommended)", MinHeight = 0 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, MinHeight = 20 };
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
        var headerText = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        headerText.Children.Add(new TextBlock { Text = "BatchMuxer", FontSize = 20, FontWeight = FontWeights.SemiBold });
        headerText.Children.Add(new TextBlock { Text = "Version " + version });
        headerText.Children.Add(new TextBlock { Text = Tagline, TextWrapping = TextWrapping.Wrap, Opacity = 0.85 });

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
                VerticalAlignment = VerticalAlignment.Top,
            });
        }

        Grid.SetColumn(headerText, 1);
        header.Children.Add(headerText);

        var credit = new TextBlock();
        credit.Inlines.Add(new Run { Text = "App created by " });
        credit.Inlines.Add(Link("Andy Rostad", "https://github.com/arostad"));
        var license = new TextBlock();
        license.Inlines.Add(new Run { Text = "Released under the " });
        license.Inlines.Add(Link("MIT License", "https://github.com/arostad/BatchMuxer/blob/main/LICENSE"));
        var project = new TextBlock();
        project.Inlines.Add(Link("GitHub project page", "https://github.com/arostad/BatchMuxer"));
        var credits = new StackPanel { Spacing = 4 };
        credits.Children.Add(credit);
        credits.Children.Add(license);
        credits.Children.Add(project);

        _launchCheck.IsChecked = settings.CheckForUpdatesAtLaunch;
        _launchCheck.Checked += LaunchCheckChanged;
        _launchCheck.Unchecked += LaunchCheckChanged;
        var privacy = new TextBlock
        {
            Text = PrivacyText,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Opacity = 0.7,
            Margin = new Thickness(28, 0, 0, 0),
        };
        var updates = new StackPanel { Spacing = 4 };
        updates.Children.Add(_launchCheck);
        updates.Children.Add(privacy);

        var panel = new StackPanel { Spacing = 16, MinWidth = 420 };
        panel.Children.Add(header);
        panel.Children.Add(credits);
        panel.Children.Add(updates);
        panel.Children.Add(_status);

        _dialog = new ContentDialog
        {
            Title = "About BatchMuxer",
            Content = panel,
            PrimaryButtonText = "Check for updates",
            CloseButtonText = "Close",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = root,
        };
        _dialog.Resources["ContentDialogMaxWidth"] = 640.0;
        _dialog.PrimaryButtonClick += OnPrimaryClick;

        if (known is { Succeeded: true })
        {
            ShowCheckResult(known);
        }
    }

    public Task<ContentDialogResult> ShowAsync() => _dialog.ShowAsync().AsTask();

    public void SetTheme(ElementTheme theme) => _dialog.RequestedTheme = theme;

    private static Hyperlink Link(string text, string url)
    {
        var link = new Hyperlink { NavigateUri = new Uri(url) };
        link.Inlines.Add(new Run { Text = text });
        return link;
    }

    private void LaunchCheckChanged(object sender, RoutedEventArgs e)
    {
        _settings.CheckForUpdatesAtLaunch = _launchCheck.IsChecked == true;
        SettingsStore.Save(_settings);
    }

    private async void OnPrimaryClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        // Keep the dialog open for both checking and installing.
        args.Cancel = true;
        if (_busy)
        {
            return;
        }

        if (_available is not null)
        {
            await DownloadAndInstallAsync(sender);
            return;
        }

        _busy = true;
        sender.IsPrimaryButtonEnabled = false;
        _status.Text = "Checking\u2026";
        try
        {
            using var client = new UpdateClient(UpdateInstaller.CurrentVersionText);
            var result = await client.CheckAsync(UpdateInstaller.CurrentVersionText);
            ShowCheckResult(result);
        }
        finally
        {
            _busy = false;
            sender.IsPrimaryButtonEnabled = true;
        }
    }

    private void ShowCheckResult(UpdateCheckResult result)
    {
        var current = UpdateInstaller.CurrentVersionText;
        if (!result.Succeeded || result.RemoteVersion is null)
        {
            _status.Text = "Couldn't check for updates. " + (result.Error ?? string.Empty);
            return;
        }

        if (result.IsNewer)
        {
            _available = result.RemoteVersion;
            _status.Text = $"Update available: v{result.RemoteVersion}";
            _dialog.PrimaryButtonText = "Update now";
        }
        else
        {
            _status.Text = $"You're up to date (v{current}).";
        }
    }

    private async Task DownloadAndInstallAsync(ContentDialog sender)
    {
        if (_available is null)
        {
            return;
        }

        if (_isMuxing())
        {
            _status.Text = "A mux is running. Install the update after it finishes.";
            return;
        }

        _busy = true;
        sender.IsPrimaryButtonEnabled = false;
        try
        {
            var progress = new Progress<double>(p => _status.Text = $"Downloading v{_available}\u2026 {p:P0}");
            _status.Text = $"Downloading v{_available}\u2026";
            var staged = await UpdateInstaller.DownloadAsync(_available, progress, CancellationToken.None);
            if (_isMuxing())
            {
                _status.Text = "A mux is running. Install the update after it finishes.";
                return;
            }

            _status.Text = "Installing\u2026 BatchMuxer will restart.";
            await _applyUpdate(staged);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or UnauthorizedAccessException or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            _status.Text = "Update failed: " + UpdateClient.Describe(ex);
        }
        finally
        {
            _busy = false;
            sender.IsPrimaryButtonEnabled = true;
        }
    }
}
