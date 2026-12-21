using Quill.Core.Export;
using Quill.Core.Model;

namespace Quill.Core.Ink;

/// <summary>
/// How big a picture, or the PDF page behind a drawing area, is shown. Its width is <see cref="Block.DisplayWidth"/>
/// (0 until it's resized: a picture's own size, a PDF page's full width); the height always follows its proportions.
/// </summary>
public static class PictureSize
{
    private const double Smallest = 80;

    /// <summary>Pictures start 28 DIPs in, lined up with the text.</summary>
    public const double ImageIndent = 28;

    /// <summary>True for a picture or a drawing area with a PDF page behind it.</summary>
    public static bool CanResize(Block b) => b.ImagePath is not null && b.Type is (BlockType.Image or BlockType.Ink);

    /// <summary>The widest it can be shown.</summary>
    public static double MaxWidth(Block b) => b.Type == BlockType.Image ? PageLayout.ContentWidth - ImageIndent : PageLayout.ContentWidth;

    /// <summary>The narrowest it can be shown (a picture that is tiny to begin with can stay that small).</summary>
    public static double MinWidth(Block b) =>
        b.Type == BlockType.Image && b.ImageWidth > 0 ? Math.Clamp(b.ImageWidth, 16, Smallest) : Smallest;

    public static double Clamp(Block b, double width) => Math.Clamp(width, MinWidth(b), MaxWidth(b));

    /// <summary>Width of the PDF page behind a drawing area.</summary>
    public static double PageWidth(Block b) => b.DisplayWidth > 0 ? Clamp(b, b.DisplayWidth) : PageLayout.ContentWidth;

    /// <summary>Height of the PDF page behind a drawing area (0 without one).</summary>
    public static double PageHeight(Block b) =>
        b.ImagePath is not null && b.ImageWidth > 0 ? PageWidth(b) * b.ImageHeight / b.ImageWidth : 0;

    /// <summary>
    /// Width of a picture in an export, in editor DIPs. Exports have no indent, so a picture as wide as it goes in the
    /// editor fills the export's text width. <paramref name="natural"/> is used until the picture is resized.
    /// </summary>
    public static double ExportWidth(Block b, double natural)
    {
        if (b.DisplayWidth <= 0) return Math.Min(PageLayout.ContentWidth, natural);
        return b.DisplayWidth >= MaxWidth(b) - 0.5 ? PageLayout.ContentWidth : Clamp(b, b.DisplayWidth);
    }

    /// <summary>True for ink written on the PDF page itself, false for ink beside or below it (or with no page).</summary>
    public static bool IsOnPage(Block b, float x, float y) =>
        b.ImagePath is not null && x >= 0 && x <= PageWidth(b) && y <= PageHeight(b);
}

/// <summary>
/// One resize of a picture or PDF page, from its size when this was created: preview any number of widths with
/// <see cref="Apply"/>, or go back with <see cref="Revert"/>. Ink written on it scales with it, so writing stays over
/// the same words. In a drawing area, notes below the PDF page keep their distance from its bottom edge and notes
/// beside it stay where they are.
/// </summary>
public sealed class PictureResize
{
    private readonly record struct Saved(List<StrokePoint> Points, float Width);
    private enum Part { OnPage, Beside, Below }

    private readonly double _oldDisplayWidth, _oldHeight, _pageHeight, _extra;
    private readonly List<(Saved Ink, Part Part)> _own;
    private readonly List<(Stroke Stroke, Saved Ink)> _over;

    public Block Block { get; }
    /// <summary>The width it was shown at.</summary>
    public double StartWidth { get; }

    /// <param name="block">The picture or drawing area.</param>
    /// <param name="shownWidth">The width it's shown at now.</param>
    /// <param name="over">Write-over-text ink lying on it, in column coordinates.</param>
    /// <param name="x">Left edge of the picture in the column.</param>
    /// <param name="y">Top edge of the picture in the column.</param>
    public PictureResize(Block block, double shownWidth, IEnumerable<Stroke>? over = null, float x = 0, float y = 0)
    {
        Block = block;
        StartWidth = Math.Max(1, shownWidth);
        _oldDisplayWidth = block.DisplayWidth;
        _oldHeight = block.Height;
        _pageHeight = PictureSize.PageHeight(block);
        _extra = Math.Max(0, block.Height - _pageHeight); // room added below the page
        _own = block.Strokes.Select(s => (new Saved(s.Points.ToList(), s.Width), PartOf(s))).ToList();
        // Kept relative to the picture, which may sit somewhere else in the column by the time this is undone.
        _over = (over ?? []).Select(s => (s, new Saved(s.Points.Select(p => p with { X = p.X - x, Y = p.Y - y }).ToList(), s.Width))).ToList();
    }

    private Part PartOf(Stroke s)
    {
        var b = InkGeometry.Bounds(s);
        if (b.Y + b.Height / 2 > _pageHeight) return Part.Below;
        return b.X + b.Width / 2 > StartWidth ? Part.Beside : Part.OnPage;
    }

    /// <summary>
    /// Shows it <paramref name="width"/> DIPs wide (kept within the limits). <paramref name="x"/> and
    /// <paramref name="y"/> are its top left corner in the column now, for the write-over-text ink on it.
    /// </summary>
    public void Apply(double width, float x = 0, float y = 0)
    {
        width = PictureSize.Clamp(Block, width);
        var scale = (float)(width / StartWidth);
        Block.DisplayWidth = width;
        foreach (var (stroke, ink) in _over) Place(stroke, ink, scale, x, y);
        if (Block.Type != BlockType.Ink) return;

        var page = PictureSize.PageHeight(Block);
        var dy = (float)(page - _pageHeight);
        // By position in the list: undoing other edits can put copies of the strokes back.
        for (int i = 0; i < _own.Count && i < Block.Strokes.Count; i++)
        {
            var (ink, part) = _own[i];
            var s = Block.Strokes[i];
            if (part == Part.OnPage) { Place(s, ink, scale); continue; }
            Place(s, ink, 1, 0, part == Part.Below ? dy : 0);
        }
        var inkBottom = Block.Strokes.Count > 0 ? InkGeometry.MaxY(Block.Strokes) + 8 : 0;
        Block.Height = Math.Max(80, Math.Max(page + _extra, inkBottom));
    }

    /// <summary>Puts the size and the ink back as they were.</summary>
    public void Revert(float x = 0, float y = 0)
    {
        Block.DisplayWidth = _oldDisplayWidth;
        Block.Height = _oldHeight;
        for (int i = 0; i < _own.Count && i < Block.Strokes.Count; i++) Place(Block.Strokes[i], _own[i].Ink, 1);
        foreach (var (stroke, ink) in _over) Place(stroke, ink, 1, x, y);
    }

    private static void Place(Stroke s, Saved from, float scale, float x = 0, float y = 0)
    {
        s.Points = from.Points.Select(p => p with { X = x + p.X * scale, Y = y + p.Y * scale }).ToList();
        s.Width = from.Width * scale;
    }
}
