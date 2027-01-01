using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace BatchMuxer.App;

/// <summary>Draws the Light theme's gold underline separately from the link text.</summary>
public sealed partial class HyperlinkUnderlineHost : Grid
{
    private readonly Canvas _lines = new() { IsHitTestVisible = false };

    private Hyperlink? _link;
    private TextBlock? _block;
    private bool _darkContent;
    private object? _originalDecorations;
    private bool _initialized;

    public HyperlinkUnderlineHost()
    {
        Loaded += (_, _) => Refresh();
        LayoutUpdated += OnLayoutUpdated;
        ActualThemeChanged += (_, _) => DispatcherQueue.TryEnqueue(Refresh);
    }

    public static FrameworkElement Wrap(TextBlock block)
    {
        var link = block.Inlines.OfType<Hyperlink>().Single();
        var host = new HyperlinkUnderlineHost { _link = link, _block = block };
        host.Children.Add(host._lines);
        host.Children.Add(block);
        return host;
    }

    private void OnLayoutUpdated(object? sender, object e)
    {
        if (IsLoaded) Refresh();
    }

    private void Refresh()
    {
        if (!IsLoaded) return;

        if (!_initialized)
        {
            if (!Children.Contains(_lines)) Children.Insert(0, _lines);
            // A button's ContentPresenter can paint a background over anything behind it.
            if (_link is null) Canvas.SetZIndex(_lines, 1);
            _initialized = true;
        }

        var block = _block ?? FindText(this);
        if (block is null) return;

        var light = ActualTheme == ElementTheme.Light &&
            !new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast;

        if (_link is not null)
        {
            var style = light ? UnderlineStyle.None : UnderlineStyle.Single;
            if (_link.UnderlineStyle != style) _link.UnderlineStyle = style;
        }
        else if (light)
        {
            if (!_darkContent)
                _originalDecorations = block.ReadLocalValue(TextBlock.TextDecorationsProperty);
            if (block.TextDecorations != Windows.UI.Text.TextDecorations.None)
                block.TextDecorations = Windows.UI.Text.TextDecorations.None;
            _darkContent = true;
        }
        else if (_darkContent)
        {
            if (_originalDecorations == DependencyProperty.UnsetValue || _originalDecorations is null)
                block.ClearValue(TextBlock.TextDecorationsProperty);
            else
                block.SetValue(TextBlock.TextDecorationsProperty, _originalDecorations);
            _darkContent = false;
        }

        var segments = new List<(double X, double Y, double Width)>();
        if (light && block.ActualWidth > 0)
        {
            var transform = block.TransformToVisual(this);
            TextPointer? start = _link is not null ? _link.ContentStart :
                block.Inlines.Count > 0 ? block.Inlines[0].ContentStart : null;
            TextPointer? finish = _link is not null ? _link.ContentEnd :
                block.Inlines.Count > 0 ? block.Inlines[^1].ContentEnd : null;
            if (start is not null && finish is not null)
            {
                for (var i = 0; i < finish.Offset - start.Offset; i++)
                {
                    var from = start.GetPositionAtOffset(i, LogicalDirection.Forward);
                    var to = start.GetPositionAtOffset(i + 1, LogicalDirection.Backward);
                    if (from is null || to is null) continue;
                    var a = from.GetCharacterRect(LogicalDirection.Forward);
                    var b = to.GetCharacterRect(LogicalDirection.Backward);
                    if (Math.Abs(a.Y - b.Y) > 1) continue;
                    var p = transform.TransformPoint(new Windows.Foundation.Point(a.X, a.Y));
                    var q = transform.TransformPoint(new Windows.Foundation.Point(b.Right, b.Y));
                    AddSegment(segments, p.X, q.X, p.Y);
                }
            }

            if (_link is null && segments.Count == 0 && !string.IsNullOrEmpty(block.Text))
            {
                var measure = new TextBlock
                {
                    Text = block.Text,
                    FontFamily = block.FontFamily,
                    FontSize = block.FontSize,
                    FontWeight = block.FontWeight,
                    FontStyle = block.FontStyle,
                    FontStretch = block.FontStretch,
                    CharacterSpacing = block.CharacterSpacing,
                };
                measure.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
                var width = Math.Min(block.ActualWidth, measure.DesiredSize.Width);
                var p = transform.TransformPoint(new Windows.Foundation.Point(0, 0));
                var q = transform.TransformPoint(new Windows.Foundation.Point(width, 0));
                AddSegment(segments, p.X, q.X, p.Y);
            }

            var origin = transform.TransformPoint(new Windows.Foundation.Point(0, 0));
            var firstTop = segments.Count > 0 ? segments[0].Y : origin.Y;
            var scale = XamlRoot?.RasterizationScale ?? 1;
            for (var i = 0; i < segments.Count; i++)
            {
                var s = segments[i];
                var y = origin.Y + block.BaselineOffset + (s.Y - firstTop) + 1;
                segments[i] = (Math.Round(s.X * scale) / scale, Math.Round(y * scale) / scale,
                    Math.Round((s.X + s.Width) * scale) / scale - Math.Round(s.X * scale) / scale);
            }
        }

        var changed = _lines.Children.Count != segments.Count;
        for (var i = 0; !changed && i < segments.Count; i++)
        {
            var r = (Rectangle)_lines.Children[i];
            changed = Math.Abs(Canvas.GetLeft(r) - segments[i].X) > 0.01 ||
                Math.Abs(Canvas.GetTop(r) - segments[i].Y) > 0.01 ||
                Math.Abs(r.Width - segments[i].Width) > 0.01;
        }
        if (!changed) return;

        _lines.Children.Clear();
        foreach (var s in segments)
        {
            var line = new Rectangle
            {
                Width = Math.Max(0, s.Width),
                Height = 2,
                Fill = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0xEF, 0xB1, 0x00)),
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(line, s.X);
            Canvas.SetTop(line, s.Y);
            _lines.Children.Add(line);
        }
    }

    private static void AddSegment(List<(double X, double Y, double Width)> segments, double x, double end, double y)
    {
        if (end <= x) return;
        if (segments.Count > 0)
        {
            var last = segments[^1];
            if (Math.Abs(last.Y - y) < 1)
            {
                segments[^1] = (Math.Min(last.X, x), last.Y, Math.Max(last.X + last.Width, end) - Math.Min(last.X, x));
                return;
            }
        }
        segments.Add((x, y, end - x));
    }

    private static TextBlock? FindText(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBlock text) return text;
            if (FindText(child) is { } nested) return nested;
        }
        return null;
    }
}
