using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Quill.Core.Model;
using Windows.Foundation;

namespace Quill.App.Editor;

/// <summary>
/// The page's blocks from top to bottom, like a StackPanel, with room for the gap between two sheets of paper above the
/// blocks that start a new page in page view. The gaps go by block, so they survive a block getting a fresh view.
/// </summary>
public sealed class BlockStack : Panel
{
    private IReadOnlyDictionary<Block, double> _gaps = new Dictionary<Block, double>();

    /// <summary>Sets the gaps above blocks. Returns false if they were like that already.</summary>
    public bool SetGaps(IReadOnlyDictionary<Block, double> gaps)
    {
        if (gaps.Count == _gaps.Count && gaps.All(g => _gaps.TryGetValue(g.Key, out var old) && Math.Abs(old - g.Value) < 0.25)) return false;
        _gaps = gaps;
        InvalidateMeasure();
        InvalidateArrange();
        return true;
    }

    private double GapAbove(UIElement child) =>
        _gaps.Count > 0 && child is IBlockView view && _gaps.TryGetValue(view.Block, out var gap) ? gap : 0;

    protected override Size MeasureOverride(Size availableSize)
    {
        using var prof = Prof.Time("measure");
        double width = 0, height = 0;
        foreach (var child in Children)
        {
            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            width = Math.Max(width, child.DesiredSize.Width);
            height += GapAbove(child) + child.DesiredSize.Height;
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        using var prof = Prof.Time("arrange");
        double y = 0;
        foreach (var child in Children)
        {
            y += GapAbove(child);
            child.Arrange(new Rect(0, y, finalSize.Width, child.DesiredSize.Height));
            y += child.DesiredSize.Height;
        }
        return finalSize;
    }
}
