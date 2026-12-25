using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Quill.Core.Export;
using Windows.Foundation;

namespace Quill.App.Editor;

/// <summary>
/// The page's blocks, top to bottom, like a vertical StackPanel. In page view (<see cref="Paged"/>) it lays them out on
/// separate sheets, Google Docs style: a block that doesn't fit in what's left of a sheet starts the next sheet, with a
/// gap between the two. A heading moves on with the start of what follows it. A block taller than a whole sheet stays
/// in one piece and makes its sheet longer.
/// <para>
/// Coordinates in <see cref="Pages"/> are the page column's (see <see cref="OriginY"/>), so the editor can draw the
/// sheets behind the column and find which sheet a point is on.
/// </para>
/// </summary>
public sealed class PagedBlocksPanel : Panel
{
    private double[] _tops = Array.Empty<double>();

    /// <summary>Page view: lay the blocks out on separate sheets.</summary>
    public bool Paged
    {
        get => _paged;
        set { if (_paged == value) return; _paged = value; InvalidateMeasure(); }
    }
    private bool _paged;

    /// <summary>Where this panel's top is in the page column (the title and date line are above it, on the first sheet).</summary>
    public double OriginY
    {
        get => _originY;
        set { if (Math.Abs(_originY - value) < 0.5) return; _originY = value; if (_paged) InvalidateMeasure(); }
    }
    private double _originY;

    /// <summary>
    /// Blocks that start a sheet, from the PDF export's layout (<see cref="Quill.Core.Export.PdfExporter.PageBreaks"/>),
    /// so the sheets and the PDF's pages break in the same places. A block that overruns its sheet by a lot moves on too.
    /// Null until that layout is known.
    /// </summary>
    public IReadOnlySet<UIElement>? SheetStarts
    {
        get => _sheetStarts;
        set
        {
            if (_sheetStarts is null && value is null) return;
            if (_sheetStarts is not null && value is not null && _sheetStarts.SetEquals(value)) return;
            _sheetStarts = value;
            if (_paged) InvalidateMeasure();
        }
    }
    private IReadOnlySet<UIElement>? _sheetStarts;

    /// <summary>Blocks that move to the next sheet together with the start of the block after them (headings).</summary>
    public Func<UIElement, bool>? KeepsWithNext { get; set; }

    /// <summary>The sheets' writing areas (top and bottom, column coordinates), in page view. Empty in pageless.</summary>
    public IReadOnlyList<(double Top, double Bottom)> Pages => _pages;
    private List<(double Top, double Bottom)> _pages = new();

    /// <summary>The sheets changed (number or size). Raised after layout.</summary>
    public event Action? PagesChanged;

    /// <summary>Space in the column between one sheet's writing area and the next one's: the two margins and the gap.</summary>
    public static double SheetInterval => PageLayout.SheetMarginBottom + PageLayout.SheetGap + PageLayout.SheetMarginTop;

    /// <summary>The sheet (index into <see cref="Pages"/>) whose writing area or margins hold column y, or -1 in a gap.</summary>
    public int PageAt(double y)
    {
        for (var i = 0; i < _pages.Count; i++)
        {
            var (top, bottom) = _pages[i];
            if (y >= top - PageLayout.SheetMarginTop && y <= bottom + PageLayout.SheetMarginBottom) return i;
        }
        // Below the last sheet (the empty space under the note) counts as the last sheet.
        return _pages.Count > 0 && y > _pages[^1].Bottom ? _pages.Count - 1 : -1;
    }

    protected override Size MeasureOverride(Size available)
    {
        var width = 0.0;
        foreach (var child in Children)
        {
            child.Measure(new Size(available.Width, double.PositiveInfinity));
            width = Math.Max(width, child.DesiredSize.Width);
        }
        var height = Layout();
        return new Size(double.IsInfinity(available.Width) ? width : available.Width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        for (var i = 0; i < Children.Count && i < _tops.Length; i++)
        {
            var child = Children[i];
            child.Arrange(new Rect(0, _tops[i], finalSize.Width, child.DesiredSize.Height));
        }
        return finalSize;
    }

    /// <summary>Works out each block's top (panel coordinates) and the sheets. Returns the panel's height.</summary>
    private double Layout()
    {
        var n = Children.Count;
        if (_tops.Length != n) _tops = new double[n];
        var pages = new List<(double Top, double Bottom)>();
        if (!_paged)
        {
            var y = 0.0;
            for (var i = 0; i < n; i++) { _tops[i] = y; y += Children[i].DesiredSize.Height; }
            Publish(pages);
            return y;
        }

        var page = PageLayout.LetterHeight;
        double pageTop = 0, pageBottom = page;
        var at = _originY; // column coordinates
        var onPage = 0;    // blocks on the current sheet
        for (var i = 0; i < n; i++)
        {
            var h = Children[i].DesiredSize.Height;
            var need = h;
            if (i + 1 < n && KeepsWithNext?.Invoke(Children[i]) == true)
                need += Math.Min(Children[i + 1].DesiredSize.Height, 60); // the heading and the start of what follows
            // Starts a page in the PDF, or doesn't fit in what's left: on to the next sheet, unless nothing is on this
            // one yet (the first sheet has the title on it, so even its first block can move on).
            // Once the PDF's layout is known, its page starts decide: a sheet whose blocks come out a little taller on
            // screen than in the PDF grows a little rather than break somewhere the PDF doesn't. Only a block that
            // overruns the sheet by a lot (a quarter of a page) still moves on by itself.
            var starts = _sheetStarts?.Contains(Children[i]) == true;
            var overrun = _sheetStarts is null ? 0.5 : page / 4;
            if (_sheetStarts is not null) need = h; // headings: the PDF's layout already keeps them with what follows
            if ((starts || at + need > pageBottom + overrun) && (onPage > 0 || at > pageTop + 0.5))
            {
                pages.Add((pageTop, pageBottom));
                pageTop = pageBottom + SheetInterval;
                pageBottom = pageTop + page;
                at = pageTop;
                onPage = 0;
            }
            _tops[i] = at - _originY;
            at += h;
            onPage++;
            if (at > pageBottom) pageBottom = at; // taller than a sheet: the sheet grows to hold it
        }
        pages.Add((pageTop, pageBottom));
        Publish(pages);
        return Math.Max(0, at - _originY);
    }

    private void Publish(List<(double Top, double Bottom)> pages)
    {
        if (pages.Count == _pages.Count && pages.Zip(_pages).All(p => Math.Abs(p.First.Top - p.Second.Top) < 0.5 && Math.Abs(p.First.Bottom - p.Second.Bottom) < 0.5))
            return;
        _pages = pages;
        DispatcherQueue?.TryEnqueue(() => PagesChanged?.Invoke());
    }
}
