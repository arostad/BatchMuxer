using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace BatchMuxer.App;

/// <summary>Horizontal wrapping panel for custom-rule chips. Unlike VariableSizedWrapGrid, each chip keeps its own width.</summary>
public sealed class ChipWrapPanel : Panel
{
    private const double HorizontalSpacing = 6;
    private const double VerticalSpacing = 4;

    protected override Size MeasureOverride(Size availableSize)
    {
        double x = 0, y = 0, rowHeight = 0, width = 0;
        foreach (var child in Children)
        {
            child.Measure(availableSize);
            var size = child.DesiredSize;
            if (x > 0 && x + size.Width > availableSize.Width)
            {
                width = Math.Max(width, x - HorizontalSpacing);
                x = 0;
                y += rowHeight + VerticalSpacing;
                rowHeight = 0;
            }

            x += size.Width + HorizontalSpacing;
            rowHeight = Math.Max(rowHeight, size.Height);
        }

        width = Math.Max(width, x > 0 ? x - HorizontalSpacing : 0);
        if (double.IsInfinity(availableSize.Width))
        {
            return new Size(width, y + rowHeight);
        }

        return new Size(Math.Min(width, availableSize.Width), y + rowHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = 0, y = 0, rowHeight = 0;
        foreach (var child in Children)
        {
            var size = child.DesiredSize;
            if (x > 0 && x + size.Width > finalSize.Width)
            {
                x = 0;
                y += rowHeight + VerticalSpacing;
                rowHeight = 0;
            }

            child.Arrange(new Rect(x, y, size.Width, size.Height));
            x += size.Width + HorizontalSpacing;
            rowHeight = Math.Max(rowHeight, size.Height);
        }

        return finalSize;
    }
}
