using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace BatchMuxer.App;

internal sealed partial class WindowChrome
{
    private Grid? _wrapper;
    private Grid? _customTitle;
    private TextBlock? _titleText;

    public static Brush ContentBackground(bool dark) => AppAccent.BodyBrush(dark);

    public void InstallTitleBar(Window window, FrameworkElement content)
    {
        if (!AppWindowTitleBar.IsCustomizationSupported() || _customTitle is not null)
        {
            return;
        }

        var icon = new Image
        {
            Width = 16,
            Height = 16,
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "BatchMuxer.png");
        if (File.Exists(iconPath))
        {
            icon.Source = new BitmapImage(new Uri(iconPath));
        }

        _titleText = new TextBlock
        {
            Text = window.Title,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1,
            RenderTransform = new TranslateTransform { Y = -0.5 },
        };
        AutomationProperties.SetAccessibilityView(icon, AccessibilityView.Raw);

        var row = new Grid { ColumnSpacing = 5, VerticalAlignment = VerticalAlignment.Center };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(icon);
        Grid.SetColumn(_titleText, 1);
        row.Children.Add(_titleText);

        _customTitle = new Grid { Height = 32, Padding = new Thickness(10, 0, 138, 0) };
        _customTitle.Children.Add(row);
        _wrapper = new Grid { RequestedTheme = content.RequestedTheme };
        _wrapper.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _wrapper.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        window.Content = null;
        Grid.SetRow(content, 1);
        _wrapper.Children.Add(_customTitle);
        _wrapper.Children.Add(content);
        window.Content = _wrapper;

        window.ExtendsContentIntoTitleBar = true;
        window.SetTitleBar(_customTitle);

        void UpdateLayoutMetrics()
        {
            if (_customTitle is null || _wrapper is null)
            {
                return;
            }
            var scale = _wrapper.XamlRoot?.RasterizationScale ?? GetDpiForWindow(_hwnd) / 96.0;
            if (scale <= 0)
            {
                scale = 1;
            }
            var bar = _appWindow.TitleBar;
            _customTitle.Padding = new Thickness(10 + bar.LeftInset / scale, 0, bar.RightInset / scale, 0);
            if (_titleText is not null)
            {
                _titleText.Text = window.Title;
            }
        }

        _wrapper.Loaded += (_, _) =>
        {
            window.SetTitleBar(_customTitle);
            UpdateLayoutMetrics();
        };
        _wrapper.SizeChanged += (_, _) => UpdateLayoutMetrics();
        content.ActualThemeChanged += (_, _) =>
        {
            if (_wrapper is not null)
            {
                _wrapper.RequestedTheme = content.RequestedTheme;
            }
        };
        _appWindow.Changed += (_, args) =>
        {
            if (args.DidSizeChange || args.DidPresenterChange)
            {
                UpdateLayoutMetrics();
            }
        };

        if (_darkTitleBar is bool dark)
        {
            PaintCustomTitle(dark);
        }
    }

    private void PaintCustomTitle(bool dark)
    {
        if (_customTitle is null || _titleText is null)
        {
            return;
        }
        var background = AppAccent.TitleBarBrush(dark);
        _customTitle.Background = background;
        _titleText.Foreground = new SolidColorBrush(dark ? Colors.White : Colors.Black);
        if (_wrapper is not null)
        {
            _wrapper.Background = background;
            if (_wrapper.Children.Count > 1 && _wrapper.Children[1] is FrameworkElement content)
            {
                _wrapper.RequestedTheme = content.RequestedTheme;
            }
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
