using BatchMuxer.Core;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;

namespace BatchMuxer.App;

/// <summary>Unified post-load warnings window, master–detail layout (variant C).</summary>
internal sealed class LoadWarningsDialog
{
    private readonly ContentDialog _dialog;
    private readonly LoadWarningReport _report;
    private readonly ListView _list = new(); // holds the selected warning for repaint
    private readonly StackPanel _detail = new() { Spacing = 0 };
    private readonly List<LoadWarning> _order = [];
    private readonly FrameworkElement _themeSource;
    private Action? _pendingOpened;
    private Action? _pendingTheme;

    public LoadWarningsDialog(LoadWarningReport report, XamlRoot root, FrameworkElement themeSource)
    {
        _report = report;
        _themeSource = themeSource;
        var body = BuildBody();
        _dialog = new ContentDialog
        {
            Content = body,
            XamlRoot = root,
            RequestedTheme = themeSource.RequestedTheme,
        };
        _dialog.Opened += (_, _) => _pendingOpened?.Invoke();
        _dialog.ActualThemeChanged += (_, _) => _pendingTheme?.Invoke();
        body.ActualThemeChanged += (_, _) => _pendingTheme?.Invoke();
        AppAccent.FollowLiveTheme(body);
        AppAccent.LiveThemeChanged += OnLiveTheme;
        _dialog.Closed += (_, _) => AppAccent.LiveThemeChanged -= OnLiveTheme;
        _dialog.Resources["ContentDialogMinWidth"] = 1040.0;
        _dialog.Resources["ContentDialogMaxWidth"] = 1100.0;
        _dialog.Resources["ContentDialogMaxHeight"] = 820.0;
        AutomationProperties.SetName(_dialog, report.Title);
    }

    public Task<ContentDialogResult> ShowAsync() => AppAccent.ShowDialogAsync(_dialog).AsTask();

    private void OnLiveTheme() => _pendingTheme?.Invoke();


    private bool Dark
    {
        get
        {
            var source = _dialog ?? _themeSource;
            var theme = source.RequestedTheme == ElementTheme.Default ? source.ActualTheme : source.RequestedTheme;
            return theme != ElementTheme.Light;
        }
    }

    private static SolidColorBrush Brush(string hex)
    {
        var v = Convert.ToUInt32(hex.TrimStart('#'), 16);
        return new SolidColorBrush(Color.FromArgb(255, (byte)(v >> 16), (byte)(v >> 8), (byte)v));
    }

    private FrameworkElement BuildBody()
    {
        var root = new Grid { Margin = new Thickness(0, 0, 0, 0) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Title row with the app's yellow warning triangle.
        var titleRow = new Grid { ColumnSpacing = 12, Margin = new Thickness(0, 0, 0, 14) };
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var tri = WarningTriangle();
        titleRow.Children.Add(tri);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = _report.Title, FontSize = 20, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        _subtitle = new TextBlock
        {
            Text = _report.Subtitle,
            FontSize = 12,
        };
        titles.Children.Add(_subtitle);
        Grid.SetColumn(titles, 1);
        titleRow.Children.Add(titles);
        root.Children.Add(titleRow);

        var split = new Grid { MinHeight = 260, MaxHeight = 560 };
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(360) });
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var frame = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Child = split,
        };
        Grid.SetRow(frame, 1);
        root.Children.Add(frame);

        _listHost = new StackPanel();
        BuildList();
        var left = new ScrollViewer
        {
            Content = _listHost,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0),
        };
        var leftHost = new Border { Child = left, BorderThickness = new Thickness(0, 0, 1, 0), Padding = new Thickness(6) };
        split.Children.Add(leftHost);

        var detailScroll = new ScrollViewer
        {
            Content = _detail,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(20, 16, 20, 16),
        };
        Grid.SetColumn(detailScroll, 1);
        split.Children.Add(detailScroll);

        // Footer band with an About-style OK button.
        var ok = new Button { Content = "OK", MinWidth = DialogButtonStandard.MinButtonWidth, HorizontalAlignment = HorizontalAlignment.Right };
        if (Application.Current.Resources.TryGetValue("AccentButtonStyle", out var accent) && accent is Style accentStyle)
        {
            ok.Style = accentStyle;
        }

        AppAccent.ApplyToMuxButton(ok);
        ok.Click += (_, _) => _dialog.Hide();
        var footer = new Border
        {
            BorderThickness = new Thickness(1, 1, 1, 1),
            CornerRadius = new CornerRadius(0, 0, 8, 8),
            Padding = new Thickness(24, 16, 24, 16),
            Margin = new Thickness(-24, 16, -24, -24),
            Child = ok,
        };
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);

        void Paint()
        {
            var dark = Dark;
            frame.BorderBrush = AppAccent.BorderBrush(dark);
            leftHost.BorderBrush = AppAccent.BorderBrush(dark);
            leftHost.Background = Brush(dark ? "#2A2A2A" : "#E9E9E9");
            detailScroll.Background = Brush(dark ? "#333333" : "#F7F7F7");
            footer.Background = AppAccent.FooterBrush(dark);
            footer.BorderBrush = AppAccent.FooterBorderBrush(dark);
            if (_subtitle is not null)
            {
                _subtitle.Foreground = Brush(dark ? "#C8C8C8" : "#5E5E5E");
            }

            var keep = _selected;
            BuildList();
            if (keep is not null)
            {
                var index = _order.IndexOf(keep);
                Select(index >= 0 ? keep : _order[0]);
            }
        }

        _pendingOpened = () =>
        {
            Paint();
            _itemButtons.FirstOrDefault(b => ReferenceEquals(b.Tag, _list.SelectedItem))?.Focus(FocusState.Programmatic);
        };
        _pendingTheme = () => Paint();
        Paint();

        // Negative margins cancel the ContentDialog content padding so the footer band reaches the edges.
        root.Margin = new Thickness(0, -4, 0, 0);
        return root;
    }

    private FrameworkElement WarningTriangle()
    {
        var grid = new Grid { Width = 26, Height = 24, VerticalAlignment = VerticalAlignment.Center };
        grid.Children.Add(new Polygon
        {
            Points = [new Windows.Foundation.Point(13, 1), new Windows.Foundation.Point(25, 23), new Windows.Foundation.Point(1, 23)],
            Fill = Brush("#FFD31F"),
            Stroke = Brush("#FFD31F"),
            StrokeThickness = 1.6,
            StrokeLineJoin = PenLineJoin.Round,
        });
        grid.Children.Add(new TextBlock
        {
            Text = "!",
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            FontSize = 13,
            Foreground = new SolidColorBrush(Colors.Black),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 5, 0, 0),
        });
        return grid;
    }

    private readonly List<Button> _itemButtons = [];
    private LoadWarning? _selected;

    private void BuildList()
    {
        _listHost!.Children.Clear();
        _itemButtons.Clear();
        _order.Clear();
        var dark = Dark;
        foreach (var group in _report.Groups)
        {
            var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(10, 8, 10, 4) };
            header.Children.Add(new TextBlock
            {
                Text = group.Key,
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = Brush(dark ? "#A6A6A6" : "#5E5E5E"),
                VerticalAlignment = VerticalAlignment.Center,
            });
            header.Children.Add(new Border
            {
                Background = Brush(dark ? "#3D3D3D" : "#E6E6E6"),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(7, 0, 7, 1),
                Child = new TextBlock { Text = group.Count().ToString(), FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
            });
            _listHost.Children.Add(header);
            foreach (var w in group)
            {
                _order.Add(w);
                _listHost.Children.Add(ItemButton(w));
            }
        }

        if (_order.Count > 0)
        {
            Select(_order[0]);
        }
    }

    private Button ItemButton(LoadWarning w)
    {
        var dark = Dark;
        var content = new Grid { ColumnSpacing = 8 };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var indicator = new Border { Background = Brush("#EFB100"), CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 6, 0, 6), Visibility = Visibility.Collapsed, Tag = "indicator" };
        content.Children.Add(indicator);
        var text = new StackPanel { Spacing = 2 };
        text.Children.Add(new TextBlock { Text = w.ListTitle, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        var second = new Grid();
        second.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        second.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        second.Children.Add(new TextBlock { Text = w.ListSubtitle, FontSize = 12.5, Foreground = Brush(dark ? "#A6A6A6" : "#5E5E5E"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        if (w.Confidence is int c)
        {
            var badge = Badge(c, small: true);
            Grid.SetColumn(badge, 1);
            second.Children.Add(badge);
        }

        text.Children.Add(second);
        Grid.SetColumn(text, 1);
        content.Children.Add(text);

        var button = new Button
        {
            Content = content,
            Tag = w,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = new SolidColorBrush(Colors.Transparent),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(6, 7, 8, 7),
            Margin = new Thickness(0, 0, 0, 2),
            CornerRadius = new CornerRadius(4),
            UseSystemFocusVisuals = false,
        };
        AutomationProperties.SetName(button, $"{w.ListTitle}, {w.ListSubtitle}");
        button.Click += (_, _) => Select(w);
        button.KeyDown += (_, e) =>
        {
            var index = _order.IndexOf(w);
            if (e.Key == Windows.System.VirtualKey.Down && index < _order.Count - 1)
            {
                Select(_order[index + 1]);
                _itemButtons[index + 1].Focus(FocusState.Keyboard);
                e.Handled = true;
            }
            else if (e.Key == Windows.System.VirtualKey.Up && index > 0)
            {
                Select(_order[index - 1]);
                _itemButtons[index - 1].Focus(FocusState.Keyboard);
                e.Handled = true;
            }
        };
        _itemButtons.Add(button);
        return button;
    }

    private void Select(LoadWarning w)
    {
        _selected = w;
        _list.SelectedItem = w;
        var dark = Dark;
        foreach (var b in _itemButtons)
        {
            var on = ReferenceEquals(b.Tag, w);
            b.Background = on ? Brush(dark ? "#3B3B3B" : "#E6E6E6") : new SolidColorBrush(Colors.Transparent);
            if (b.Content is Grid g && g.Children.OfType<Border>().FirstOrDefault(x => (x.Tag as string) == "indicator") is { } ind)
            {
                ind.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        ShowDetail(w);
    }

    public void SelectIndex(int index)
    {
        if (index >= 0 && index < _order.Count)
        {
            Select(_order[index]);
            _itemButtons[index].Focus(FocusState.Programmatic);
        }
    }

    public void CloseOk() => _dialog.Hide();

    public string State()
    {
        var selected = _selected;
        return $"{_report.Title} | items {_order.Count} | selected {(selected is null ? "none" : _order.IndexOf(selected) + ": " + selected.ListTitle)}";
    }

    private StackPanel? _listHost;
    private TextBlock? _subtitle;

    private void ShowDetail(LoadWarning w)
    {
        _detail.Children.Clear();
        var dark = Dark;
        var head = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titles = new StackPanel();
        titles.Children.Add(new TextBlock { Text = w.DetailTitle, FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        titles.Children.Add(new TextBlock { Text = w.GroupTitle, FontSize = 12.5, Foreground = Brush(dark ? "#A6A6A6" : "#5E5E5E"), Margin = new Thickness(0, 2, 0, 0) });
        head.Children.Add(titles);
        if (w.Confidence is int c)
        {
            var badge = Badge(c, small: false);
            badge.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(badge, 1);
            head.Children.Add(badge);
        }

        _detail.Children.Add(head);
        _detail.Children.Add(new Border { Height = 1, Background = Brush(dark ? "#3A3A3A" : "#E6E6E6"), Margin = new Thickness(0, 0, 0, 12) });

        var grid = new Grid { ColumnSpacing = 12, RowSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var row = 0;
        void AddRow(string label, FrameworkElement value)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var k = new TextBlock { Text = label, Foreground = Brush(dark ? "#A0A0A0" : "#616161") };
            Grid.SetRow(k, row);
            Grid.SetColumn(value, 1);
            Grid.SetRow(value, row);
            grid.Children.Add(k);
            grid.Children.Add(value);
            row++;
        }

        AddRow("Episode(s)", EpisodeValue(w, dark));
        foreach (var f in w.Fields)
        {
            if (f.Bullets)
            {
                var stack = new StackPanel { Spacing = 2 };
                foreach (var line in f.Lines)
                {
                    var g = new Grid { ColumnSpacing = 8 };
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    g.Children.Add(new TextBlock { Text = "•", Foreground = Brush(dark ? "#A6A6A6" : "#5E5E5E") });
                    var t = new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap };
                    Grid.SetColumn(t, 1);
                    g.Children.Add(t);
                    stack.Children.Add(g);
                }

                AddRow(f.Label, stack);
            }
            else
            {
                AddRow(f.Label, new TextBlock { Text = string.Join(", ", f.Lines), TextWrapping = TextWrapping.Wrap });
            }
        }

        if (w.Confidence is int score)
        {
            var stack = new StackPanel { Spacing = 2 };
            stack.Children.Add(new TextBlock { Text = $"{score}% · {w.ConfidenceLevel}" });
            stack.Children.Add(new TextBlock { Text = w.BasedOn ?? "", Foreground = Brush(dark ? "#A6A6A6" : "#5E5E5E"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap });
            AddRow("Confidence", stack);
        }

        _detail.Children.Add(grid);
    }

    private FrameworkElement EpisodeValue(LoadWarning w, bool dark)
    {
        if (w.Episodes.Count <= 1)
        {
            return new TextBlock { Text = w.Episodes.Count == 1 ? w.Episodes[0] : w.EpisodeSummary, TextWrapping = TextWrapping.Wrap };
        }

        var stack = new StackPanel { Spacing = 4 };
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        line.Children.Add(new TextBlock { Text = w.EpisodeSummary, VerticalAlignment = VerticalAlignment.Center });
        var expanded = new TextBlock
        {
            Text = string.Join(", ", w.Episodes),
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
            Foreground = Brush(dark ? "#CFCFCF" : "#333333"),
        };
        var toggle = new HyperlinkButton { Content = "Show episodes", Padding = new Thickness(4, 0, 4, 0), FontSize = 12.5 };
        toggle.Click += (_, _) =>
        {
            var show = expanded.Visibility == Visibility.Collapsed;
            expanded.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            toggle.Content = show ? "Hide episodes" : "Show episodes";
        };
        line.Children.Add(toggle);
        stack.Children.Add(line);
        stack.Children.Add(expanded);
        return stack;
    }

    public Border Badge(int score, bool small)
    {
        var level = LanguageConfidence.Level(score);
        var dark = Dark;
        var (fg, bg) = level switch
        {
            "High" => dark ? ("#3FCE4E", "#223A26") : ("#0E7A1E", "#E6F6E8"),
            "Medium" => dark ? ("#EFB100", "#3E3413") : ("#8A6400", "#FFF4CC"),
            _ => dark ? ("#FF5E65", "#492525") : ("#C30425", "#FFE6E9"),
        };
        var border = new Border
        {
            Background = Brush(bg),
            CornerRadius = new CornerRadius(small ? 10 : 12),
            Padding = new Thickness(small ? 7 : 10, 0, small ? 7 : 10, 0),
            Height = small ? 20 : 24,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = $"{score}% · {level}",
                FontSize = small ? 11.5 : 12.5,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = Brush(fg),
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        return border;
    }
}
