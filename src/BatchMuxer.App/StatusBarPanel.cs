using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace BatchMuxer.App;

/// <summary>Keeps the status message on the left and the controls on the right, wrapping when space runs out.</summary>
public sealed class StatusBarPanel : Panel
{
    private const double Spacing = 12.5;
    private const double RowSpacing = 5;

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children)
        {
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        }

        if (Children.Count == 0)
        {
            return new Size(0, 0);
        }

        var message = Children[0];
        if (!double.IsInfinity(availableSize.Width) && message.DesiredSize.Width > availableSize.Width)
        {
            message.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        }

        var layout = Calculate(availableSize.Width);
        return new Size(layout.Width, layout.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var layout = Calculate(finalSize.Width);
        for (var i = 0; i < Children.Count; i++)
        {
            Children[i].Arrange(layout.Rects[i]);
        }

        return finalSize;
    }

    private (Rect[] Rects, double Width, double Height) Calculate(double availableWidth)
    {
        var rects = new Rect[Children.Count];
        if (Children.Count == 0)
        {
            return (rects, 0, 0);
        }

        double total = Children[0].DesiredSize.Width;
        for (var i = 1; i < Children.Count; i++)
        {
            total += Spacing + Children[i].DesiredSize.Width;
        }

        if (total <= availableWidth || double.IsInfinity(availableWidth))
        {
            var width = double.IsInfinity(availableWidth) ? total : availableWidth;
            var height = Children.Max(c => c.DesiredSize.Height);
            rects[0] = new Rect(0, (height - Children[0].DesiredSize.Height) / 2, Children[0].DesiredSize.Width, Children[0].DesiredSize.Height);
            var rightWidth = total - Children[0].DesiredSize.Width - Spacing;
            var x = width - rightWidth;
            for (var i = 1; i < Children.Count; i++)
            {
                var size = Children[i].DesiredSize;
                rects[i] = new Rect(x, (height - size.Height) / 2, size.Width, size.Height);
                x += size.Width + Spacing;
            }

            return (rects, width, height);
        }

        var first = Children[0].DesiredSize;
        rects[0] = new Rect(0, 0, Math.Min(first.Width, availableWidth), first.Height);
        var y = first.Height + RowSpacing;
        var row = new List<int>();
        double rowWidth = 0;

        void Flush()
        {
            // Hide separators at the ends of wrapped rows.
            while (row.Count > 0 && IsSeparator(row[^1]))
            {
                var last = row[^1];
                rowWidth -= Children[last].DesiredSize.Width + (row.Count > 1 ? Spacing : 0);
                rects[last] = new Rect(0, 0, 0, 0);
                row.RemoveAt(row.Count - 1);
            }

            if (row.Count == 0)
            {
                return;
            }

            var height = row.Max(i => Children[i].DesiredSize.Height);
            var x = Math.Max(0, availableWidth - rowWidth);
            foreach (var i in row)
            {
                var size = Children[i].DesiredSize;
                rects[i] = new Rect(x, y + ((height - size.Height) / 2), size.Width, size.Height);
                x += size.Width + Spacing;
            }

            y += height + RowSpacing;
            row.Clear();
            rowWidth = 0;
        }

        for (var i = 1; i < Children.Count; i++)
        {
            var width = Children[i].DesiredSize.Width;
            if (row.Count > 0 && rowWidth + Spacing + width > availableWidth)
            {
                Flush();
            }

            if (row.Count == 0 && IsSeparator(i))
            {
                rects[i] = new Rect(0, 0, 0, 0);
                continue;
            }

            rowWidth += (row.Count > 0 ? Spacing : 0) + width;
            row.Add(i);
        }

        Flush();
        return (rects, availableWidth, Math.Max(first.Height, y - RowSpacing));
    }

    private bool IsSeparator(int index) =>
        Children[index] is FrameworkElement { Tag: "StatusSeparator" };
}
