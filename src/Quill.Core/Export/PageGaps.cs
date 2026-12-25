namespace Quill.Core.Export;

/// <summary>Where a point on the screen is in page view (see <see cref="PageGaps.Locate"/>).</summary>
public enum PageZone
{
    /// <summary>On a page, where its blocks are.</summary>
    Content,
    /// <summary>On the empty paper below a page's last block.</summary>
    Blank,
    /// <summary>Between two sheets, or on the margins next to that.</summary>
    Between,
}

/// <summary>
/// Page view's separate sheets of paper. The note itself stays one continuous column ("flow" coordinates, the same as
/// pageless), so ink and files don't depend on the layout. On screen, everything after a page break sits lower by the
/// gap there. This maps between the two.
/// </summary>
public sealed class PageGaps
{
    /// <summary>A page break.</summary>
    /// <param name="Y">Where the page ends and the next one starts (flow).</param>
    /// <param name="Blank">Empty paper left on the page below its last block.</param>
    /// <param name="CanFill">New blocks can go on that empty paper (false when the break is inside a drawing area).</param>
    public readonly record struct Cut(double Y, double Blank, bool CanFill = true);

    /// <summary>From the end of one page's paper to the start of the next page's text: both margins and the desk between.</summary>
    public const double Between = PageLayout.SheetMarginBottom + PageLayout.SheetGap + PageLayout.SheetMarginTop;

    private readonly double[] _starts, _shifts;
    private readonly Cut[] _cuts;
    private readonly double _end, _lastBlank;

    /// <param name="cuts">The page breaks, top to bottom.</param>
    /// <param name="end">Where the last block ends (flow).</param>
    /// <param name="start">Where the first page starts (flow). What's above it, a title that shows elsewhere, isn't on the paper.</param>
    public PageGaps(IEnumerable<Cut> cuts, double end, double start = 0)
    {
        _cuts = cuts.ToArray();
        _starts = new double[_cuts.Length + 1];
        _starts[0] = start;
        _shifts = new double[_cuts.Length + 1];
        for (var i = 0; i < _cuts.Length; i++)
        {
            _starts[i + 1] = _cuts[i].Y;
            _shifts[i + 1] = _shifts[i] + GapAt(i);
        }
        _end = Math.Max(end, _starts[^1]);
        _lastBlank = Math.Max(48, BlankBelow(_end - _starts[^1])); // always some room to tap below the note
    }

    /// <summary>Empty paper that makes a page with this much on it a full US Letter page.</summary>
    public static double BlankBelow(double content) => Math.Max(0, PageLayout.LetterHeight - content);

    /// <summary>The same page breaks, near enough that nothing on screen moves.</summary>
    public bool SameAs(PageGaps other) => Count == other.Count && Math.Abs(_starts[0] - other._starts[0]) < 0.05 && Math.Abs(_end - other._end) < 0.05
        && _cuts.Zip(other._cuts).All(c => Math.Abs(c.First.Y - c.Second.Y) < 0.05 && Math.Abs(c.First.Blank - c.Second.Blank) < 0.05 && c.First.CanFill == c.Second.CanFill);

    public int Count => _starts.Length;
    public int LastPage => _starts.Length - 1;

    /// <summary>How much further down the screen the page after break <paramref name="cut"/> starts.</summary>
    public double GapAt(int cut) => _cuts[cut].Blank + Between;

    /// <summary>First and last flow position on a page.</summary>
    public (double Start, double End) Page(int page) => (_starts[page], page < _cuts.Length ? _cuts[page].Y : _end);

    /// <summary>Empty paper below the page's last block.</summary>
    public double Blank(int page) => page < _cuts.Length ? _cuts[page].Blank : _lastBlank;

    /// <summary>How far down a stroke that starts on a page can go: its end, and the empty paper below if new ink can go there.</summary>
    public double WritableEnd(int page) => Page(page).End + (page == _cuts.Length || _cuts[page].CanFill ? Blank(page) : 0);

    /// <summary>How much lower a page's content is on screen than in the flow.</summary>
    public double Shift(int page) => _shifts[page];

    /// <summary>The page a flow position is on. A position right at a break is on the new page, or on the old one for a bottom edge.</summary>
    public int PageAt(double flow, bool bottomEdge = false)
    {
        var page = 0;
        while (page < _cuts.Length && (bottomEdge ? _cuts[page].Y < flow - 0.01 : _cuts[page].Y <= flow + 0.01)) page++;
        return page;
    }

    /// <summary>Flow position to screen position.</summary>
    public double ToScreen(double flow, bool bottomEdge = false) => flow + _shifts[PageAt(flow, bottomEdge)];

    /// <summary>
    /// Screen position to flow position, and the page it is on. Outside the blocks of a page it's the page's nearest
    /// edge, so nothing ever lands between two pages.
    /// </summary>
    public (int Page, double Flow, PageZone Zone) Locate(double screen)
    {
        for (var p = 0; ; p++)
        {
            var end = Page(p).End;
            var y = screen - _shifts[p];
            if (y <= end) return y < _starts[p] && p > 0 ? (p, _starts[p], PageZone.Between) : (p, y, PageZone.Content);
            if (p == _cuts.Length) return (p, y, y <= end + _lastBlank ? PageZone.Blank : PageZone.Between);
            if (y <= end + _cuts[p].Blank) return (p, end, _cuts[p].CanFill ? PageZone.Blank : PageZone.Between);
            // In the bottom margin or on the desk: still the end of this page. In the next page's top margin: its start.
            if (y <= end + _cuts[p].Blank + PageLayout.SheetMarginBottom + PageLayout.SheetGap / 2) return (p, end, PageZone.Between);
        }
    }
}
