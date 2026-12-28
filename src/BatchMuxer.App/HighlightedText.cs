using System.Text.RegularExpressions;
using BatchMuxer.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI.ViewManagement;

namespace BatchMuxer.App;

/// <summary>A wrapping comparison line with rounded backgrounds behind individual changed values.</summary>
public sealed partial class HighlightedText : Grid
{
    public static readonly DependencyProperty LineProperty = DependencyProperty.Register(
        nameof(Line),
        typeof(object),
        typeof(HighlightedText),
        new PropertyMetadata(null, (d, _) => ((HighlightedText)d).Rebuild()));

    private static readonly Regex Tokens = new(@"\r\n|\r|\n|[ \t]+|[^ \t\r\n]+", RegexOptions.CultureInvariant);
    private bool _isHeader;
    private bool _isDetail;
    private readonly List<Border> _highlighted = [];

    public HighlightedText()
    {
        ActualThemeChanged += (_, _) => ApplyColors();
        Loaded += (_, _) => ApplyColors();
    }

    public object? Line
    {
        get => GetValue(LineProperty);
        set => SetValue(LineProperty, value);
    }

    public bool IsHeader
    {
        get => _isHeader;
        set
        {
            _isHeader = value;
            Rebuild();
        }
    }

    public bool IsDetail
    {
        get => _isDetail;
        set
        {
            _isDetail = value;
            Rebuild();
        }
    }

    public string Side { get; set; } = "Before";

    protected override AutomationPeer OnCreateAutomationPeer() => new LineAutomationPeer(this);

    private sealed class LineAutomationPeer : FrameworkElementAutomationPeer
    {
        private readonly HighlightedText _owner;

        public LineAutomationPeer(HighlightedText owner) : base(owner)
        {
            _owner = owner;
        }

        protected override string GetNameCore() => (_owner.Line as ComparisonLine)?.Text ?? string.Empty;

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;

        protected override bool IsControlElementCore() => true;

        protected override bool IsContentElementCore() => true;

        protected override IList<AutomationPeer> GetChildrenCore() => Array.Empty<AutomationPeer>();
    }

    private TextBlock NewText(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        FontWeight = _isHeader ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
        Opacity = _isDetail ? 0.8 : 1.0,
    };

    private void Rebuild()
    {
        Children.Clear();
        _highlighted.Clear();
        var line = Line as ComparisonLine ?? ComparisonLine.Plain(string.Empty);
        if (line.Highlights.Count == 0)
        {
            Children.Add(NewText(line.Text));
            return;
        }

        var flow = new FlowPanel();
        var ranges = line.Highlights;
        var boundaries = new List<(int Start, int End, bool Highlight)>();
        var position = 0;
        foreach (var range in ranges)
        {
            if (range.Start > position)
            {
                boundaries.Add((position, range.Start, false));
            }

            boundaries.Add((range.Start, range.Start + range.Length, true));
            position = range.Start + range.Length;
        }

        if (position < line.Text.Length)
        {
            boundaries.Add((position, line.Text.Length, false));
        }

        foreach (var part in boundaries)
        {
            var text = line.Text.Substring(part.Start, part.End - part.Start);
            if (part.Highlight)
            {
                var highlight = new Border
                {
                    Child = NewText(text),
                    CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(1, 0, 1, 0),
                };
                _highlighted.Add(highlight);
                flow.Add(highlight, FlowKind.Word);
                continue;
            }

            foreach (Match match in Tokens.Matches(text))
            {
                var token = match.Value;
                if (token[0] is '\r' or '\n')
                {
                    flow.Add(NewText(string.Empty), FlowKind.NewLine);
                }
                else if (token[0] is ' ' or '\t')
                {
                    var probe = NewText("x" + token.Replace("\t", "    ", StringComparison.Ordinal) + "x");
                    var single = NewText("xx");
                    probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    single.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    var spacer = new Border { Width = Math.Max(0, probe.DesiredSize.Width - single.DesiredSize.Width) };
                    flow.Add(spacer, FlowKind.Space);
                }
                else
                {
                    flow.Add(NewText(token), FlowKind.Word);
                }
            }
        }

        Children.Add(flow);
        ApplyColors();
    }

    private void ApplyColors()
    {
        var highContrast = new AccessibilitySettings().HighContrast;
        Brush brush;
        if (highContrast)
        {
            brush = new SolidColorBrush(new UISettings().GetColorValue(UIColorType.Background));
        }
        else if (Side == "After")
        {
            brush = Brush(ActualTheme == ElementTheme.Dark ? 0xFF8E2D35 : 0xFFF7B8BC);
        }
        else
        {
            brush = Brush(ActualTheme == ElementTheme.Dark ? 0xFF705A00 : 0xFFFFE066);
        }

        foreach (var border in _highlighted)
        {
            border.Background = brush;
            if (highContrast)
            {
                border.BorderBrush = new SolidColorBrush(new UISettings().GetColorValue(UIColorType.Foreground));
                border.BorderThickness = new Thickness(1);
            }
        }
    }

    private static SolidColorBrush Brush(uint argb) => new(Windows.UI.Color.FromArgb(
        (byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));

    private enum FlowKind
    {
        Word,
        Space,
        NewLine,
    }

    private sealed class FlowPanel : Panel
    {
        private readonly List<(UIElement Element, FlowKind Kind)> _items = [];

        public void Add(UIElement element, FlowKind kind)
        {
            _items.Add((element, kind));
            Children.Add(element);
        }

        protected override Size MeasureOverride(Size availableSize) => Layout(availableSize.Width, false);

        protected override Size ArrangeOverride(Size finalSize)
        {
            Layout(finalSize.Width, true);
            return finalSize;
        }

        private Size Layout(double availableWidth, bool arrange)
        {
            double x = 0, y = 0, lineHeight = 0, maxWidth = 0;
            var hasWord = false;
            foreach (var (element, kind) in _items)
            {
                if (kind == FlowKind.NewLine)
                {
                    element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    y += Math.Max(lineHeight, element.DesiredSize.Height);
                    x = 0;
                    lineHeight = 0;
                    hasWord = false;
                    if (arrange)
                    {
                        element.Arrange(new Rect(0, y, 0, 0));
                    }

                    continue;
                }

                element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                var size = element.DesiredSize;
                var width = size.Width;
                if (kind == FlowKind.Word)
                {
                    if (width > availableWidth && !double.IsInfinity(availableWidth))
                    {
                        element.Measure(new Size(Math.Max(0, availableWidth), double.PositiveInfinity));
                        size = element.DesiredSize;
                        width = size.Width;
                    }

                    if (hasWord && x + width > availableWidth + 0.5)
                    {
                        y += lineHeight;
                        x = 0;
                        lineHeight = 0;
                    }

                    hasWord = true;
                }
                else if (!hasWord && y > 0)
                {
                    width = 0;
                }

                if (arrange)
                {
                    element.Arrange(new Rect(x, y, width, size.Height));
                }

                x += width;
                if (kind != FlowKind.Space)
                {
                    maxWidth = Math.Max(maxWidth, x);
                }

                lineHeight = Math.Max(lineHeight, size.Height);
            }

            return new Size(double.IsInfinity(availableWidth) ? maxWidth : Math.Min(maxWidth, availableWidth), y + lineHeight);
        }
    }
}
