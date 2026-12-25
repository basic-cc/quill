using Quill.Core.Export;
using Quill.Core.Model;

namespace Quill.Core.Ink;

/// <summary>
/// Page view: cuts a drawing area that is taller than a sheet into one area per sheet, so no stroke runs from one sheet
/// onto the next. Strokes that cross a cut become two strokes, one ending and one starting on the cut.
/// </summary>
public static class InkSplit
{
    /// <summary>The tallest a drawing area can be on one sheet: a sheet's writing area less the area's margins and the room under its ink.</summary>
    public static double SheetRoom => PageLayout.LetterHeight - 16;

    /// <summary>
    /// A drawing area that page view cuts up: plain ink (not on an imported PDF page) taller than a sheet. Counts the
    /// ink's points, not the room an area keeps under its lowest ink, so ink cut at a piece's bottom edge still fits.
    /// </summary>
    public static bool NeedsSplit(Block b) =>
        b.Type == BlockType.Ink && b.ImagePath is null && b.PdfPath is null
        && Math.Max(b.Height, b.Strokes.SelectMany(s => s.Points).Select(p => (double)p.Y).DefaultIfEmpty(0).Max()) > SheetRoom + 0.5;

    /// <summary>
    /// Cuts <paramref name="b"/> into pieces: the first <paramref name="first"/> tall (what's left of its sheet, or a
    /// whole sheet), the rest a sheet each. <paramref name="b"/> keeps the first piece; the others are returned, in order.
    /// </summary>
    public static List<Block> Split(Block b, double first)
    {
        var pieces = new List<Block>();
        var total = Math.Max(b.Height, b.Strokes.SelectMany(s => s.Points).Select(p => (double)p.Y + 8).DefaultIfEmpty(0).Max());
        var room = SheetRoom;
        first = Math.Clamp(first, 80, room);
        if (total <= first + 0.5) return pieces;
        var (keep, rest) = SplitAt(b.Strokes, (float)first);
        b.Strokes = keep;
        b.Height = first;
        b.JoinNext = false;
        total -= first;
        while (total > 0.5)
        {
            var h = Math.Min(room, total);
            List<Stroke> mine;
            if (total > room + 0.5) (mine, rest) = SplitAt(rest, (float)h);
            else (mine, rest) = (rest, new List<Stroke>());
            pieces.Add(new Block { Type = BlockType.Ink, PageId = b.PageId, Height = Math.Max(80, h), Strokes = mine });
            total -= h;
        }
        return pieces;
    }

    /// <summary>
    /// Splits strokes at <paramref name="y"/>: what's above stays where it is, what's below moves up by
    /// <paramref name="y"/> (into the next area's own coordinates). A stroke that crosses is cut on the line.
    /// </summary>
    public static (List<Stroke> Above, List<Stroke> Below) SplitAt(IEnumerable<Stroke> strokes, float y)
    {
        var above = new List<Stroke>();
        var below = new List<Stroke>();
        foreach (var s in strokes)
        {
            if (s.Points.Count == 0) continue;
            if (s.Points.All(p => p.Y <= y)) { above.Add(s); continue; }
            if (s.Points.All(p => p.Y > y)) { below.Add(Shift(s, s.Points, y)); continue; }
            // Runs of points on each side, with a point on the line wherever the stroke crosses it.
            var run = new List<StrokePoint> { s.Points[0] };
            var up = s.Points[0].Y <= y;
            for (var i = 1; i < s.Points.Count; i++)
            {
                var p = s.Points[i];
                var pUp = p.Y <= y;
                if (pUp != up)
                {
                    var q = s.Points[i - 1];
                    var t = (y - q.Y) / (p.Y - q.Y);
                    var cut = new StrokePoint(q.X + (p.X - q.X) * t, y, q.Pressure + (p.Pressure - q.Pressure) * t);
                    run.Add(cut);
                    if (up) above.Add(Copy(s, run)); else below.Add(Shift(s, run, y));
                    run = new List<StrokePoint> { cut };
                    up = pUp;
                }
                run.Add(p);
            }
            if (up) above.Add(Copy(s, run)); else below.Add(Shift(s, run, y));
        }
        return (above, below);
    }

    private static Stroke Copy(Stroke s, List<StrokePoint> points)
    {
        var c = s.Clone();
        c.Points = new List<StrokePoint>(points);
        // Half a shape is an open line: a fill would close it across the cut.
        if (!c.IsClosedShape) c.Fill = 0;
        return c;
    }

    private static Stroke Shift(Stroke s, IEnumerable<StrokePoint> points, float y)
    {
        var c = Copy(s, points.ToList());
        c.Points = c.Points.Select(p => p with { Y = p.Y - y }).ToList();
        return c;
    }
}
