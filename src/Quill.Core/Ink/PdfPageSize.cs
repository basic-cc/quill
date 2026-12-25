using Quill.Core.Export;
using Quill.Core.Model;

namespace Quill.Core.Ink;

/// <summary>
/// How big the PDF page behind a drawing area is shown, in the area's own coordinates. It's as wide as the page column
/// until it's resized (<see cref="Block.DisplayWidth"/>), and always centered in it; the height follows its proportions.
/// </summary>
public static class PdfPageSize
{
    public const double MinWidth = 240;
    public const double MaxWidth = PageLayout.ContentWidth;

    public static double Clamp(double width) => Math.Clamp(width, MinWidth, MaxWidth);

    public static double Width(Block b) => b.DisplayWidth > 0 ? Clamp(b.DisplayWidth) : MaxWidth;

    /// <summary>Left edge of the page.</summary>
    public static double Left(Block b) => (PageLayout.ContentWidth - Width(b)) / 2;

    /// <summary>Height of the page, or 0 without one (or if its shape isn't known).</summary>
    public static double Height(Block b) =>
        b.ImagePath is not null && b.ImageWidth > 0 ? Width(b) * b.ImageHeight / b.ImageWidth : 0;

    /// <summary>True for a point on the page itself, false for one beside or below it (or with no page).</summary>
    public static bool Contains(Block b, float x, float y) =>
        b.ImagePath is not null && x >= Left(b) && x <= Left(b) + Width(b) && y <= Height(b);
}

/// <summary>
/// One resize of a PDF page, from its size when this was created: show any number of widths with <see cref="Apply"/>,
/// or go back with <see cref="Revert"/>. Ink on the page scales with it, so writing stays over the same words. Notes
/// beside the page keep their size and stay next to the same line; notes below it keep their distance from its edge.
/// </summary>
public sealed class PdfPageResize
{
    private readonly record struct Saved(List<StrokePoint> Points, float Width);
    private enum Part { OnPage, Beside, Below }

    private readonly double _oldDisplayWidth, _oldHeight, _pageHeight, _extra;
    private readonly float _oldLeft;
    private readonly List<(Saved Ink, Part Part, float MiddleY)> _own;
    private readonly List<(Stroke Stroke, Saved Ink)> _over;

    public Block Block { get; }
    /// <summary>The width it was shown at.</summary>
    public double StartWidth { get; }

    /// <param name="block">The drawing area with the page.</param>
    /// <param name="over">Write-over-text ink lying on the page, in column coordinates.</param>
    /// <param name="x">Left edge of the drawing area in the column.</param>
    /// <param name="y">Top edge of the drawing area in the column.</param>
    public PdfPageResize(Block block, IEnumerable<Stroke>? over = null, float x = 0, float y = 0)
    {
        Block = block;
        StartWidth = PdfPageSize.Width(block);
        _oldLeft = (float)PdfPageSize.Left(block);
        _oldDisplayWidth = block.DisplayWidth;
        _oldHeight = block.Height;
        _pageHeight = PdfPageSize.Height(block);
        _extra = Math.Max(0, block.Height - _pageHeight); // room added below the page
        _own = block.Strokes.Select(s =>
        {
            var b = InkGeometry.Bounds(s);
            float mx = b.X + b.Width / 2, my = b.Y + b.Height / 2;
            var part = my > _pageHeight ? Part.Below : PdfPageSize.Contains(block, mx, my) ? Part.OnPage : Part.Beside;
            return (new Saved(s.Points.ToList(), s.Width), part, my);
        }).ToList();
        // Kept relative to the area, which may sit somewhere else in the column by the time this is undone.
        _over = (over ?? []).Select(s => (s, new Saved(s.Points.Select(p => p with { X = p.X - x, Y = p.Y - y }).ToList(), s.Width))).ToList();
    }

    /// <summary>
    /// Shows the page <paramref name="width"/> DIPs wide (kept within the limits). <paramref name="x"/> and
    /// <paramref name="y"/> are the area's top left corner in the column now, for the write-over-text ink on it.
    /// </summary>
    public void Apply(double width, float x = 0, float y = 0)
    {
        Block.DisplayWidth = PdfPageSize.Clamp(width);
        var scale = (float)(Block.DisplayWidth / StartWidth);
        var left = (float)PdfPageSize.Left(Block) - _oldLeft * scale;
        foreach (var (stroke, ink) in _over) Place(stroke, ink, scale, x + left, y);

        var page = PdfPageSize.Height(Block);
        // By position in the list: undoing other edits can put copies of the strokes back.
        for (int i = 0; i < _own.Count && i < Block.Strokes.Count; i++)
        {
            var (ink, part, middle) = _own[i];
            if (part == Part.OnPage) Place(Block.Strokes[i], ink, scale, left, 0);
            else Place(Block.Strokes[i], ink, 1, 0, part == Part.Below ? (float)(page - _pageHeight) : middle * (scale - 1));
        }
        var inkBottom = Block.Strokes.Count > 0 ? InkGeometry.MaxY(Block.Strokes) + 8 : 0;
        Block.Height = Math.Max(80, Math.Max(page + _extra, inkBottom));
    }

    /// <summary>Puts the size and the ink back as they were.</summary>
    public void Revert(float x = 0, float y = 0)
    {
        Block.DisplayWidth = _oldDisplayWidth;
        Block.Height = _oldHeight;
        for (int i = 0; i < _own.Count && i < Block.Strokes.Count; i++) Place(Block.Strokes[i], _own[i].Ink, 1, 0, 0);
        foreach (var (stroke, ink) in _over) Place(stroke, ink, 1, x, y);
    }

    private static void Place(Stroke s, Saved from, float scale, float x, float y)
    {
        s.Points = from.Points.Select(p => p with { X = x + p.X * scale, Y = y + p.Y * scale }).ToList();
        s.Width = from.Width * scale;
    }
}
