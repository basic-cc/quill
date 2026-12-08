using Quill.Core.Model;

namespace Quill.Core.Export;

/// <summary>
/// Puts "write over text" ink (<see cref="Page.Annotations"/>) back over the right text in an export.
/// <para>
/// That ink is stored in editor page coordinates, but an export lays text out with its own fonts and page breaks,
/// so the same paragraph sits somewhere else. Each stroke is tied to the block under its middle, at the same
/// relative height inside that block, and is drawn there at the export's scale, keeping its shape. Where the editor
/// laid each block out comes from <see cref="Block.Layout"/> (saved by the editor); for pages without it (not opened
/// since this was added) it is estimated from the export's own block heights.
/// </para>
/// </summary>
public static class OverTextInk
{
    /// <summary>
    /// Roughly where the editor's first block starts (column padding, title and date line), for estimated layouts.
    /// </summary>
    public const double EstimatedBlocksTop = 110;

    /// <summary>Where a stroke goes: the block it belongs to, how far down that block its middle is (0..1), and any overhang.</summary>
    /// <param name="Block">Index into the page's blocks, or -1 if the page has none.</param>
    /// <param name="Fraction">Middle of the stroke as a fraction of the block's height (0 = top, 1 = bottom).</param>
    /// <param name="Beyond">Editor DIPs above the block's top (negative) or below its bottom (positive) when the middle is outside it.</param>
    public readonly record struct Anchor(int Block, double Fraction, double Beyond);

    /// <summary>
    /// The editor slot of each block: the saved layout if every block has one, otherwise an estimate that stacks the
    /// blocks from <see cref="EstimatedBlocksTop"/> using <paramref name="exportHeights"/> divided by <paramref name="scale"/>.
    /// </summary>
    public static IReadOnlyList<EditorSlot> EditorSlots(Page page, IReadOnlyList<double> exportHeights, double scale)
    {
        if (page.Blocks.Count > 0 && page.Blocks.All(b => b.Layout is not null))
            return page.Blocks.Select(b => b.Layout!.Value).ToList();
        var slots = new List<EditorSlot>(page.Blocks.Count);
        var y = EstimatedBlocksTop;
        for (int i = 0; i < page.Blocks.Count; i++)
        {
            var h = (i < exportHeights.Count ? exportHeights[i] : 0) / Math.Max(1e-6, scale);
            slots.Add(new EditorSlot(y, h));
            y += h;
        }
        return slots;
    }

    /// <summary>The vertical middle of a stroke's points, in editor DIPs.</summary>
    public static double MiddleY(Stroke s)
    {
        if (s.Points.Count == 0) return 0;
        float min = float.MaxValue, max = float.MinValue;
        foreach (var p in s.Points) { min = MathF.Min(min, p.Y); max = MathF.Max(max, p.Y); }
        return (min + max) / 2.0;
    }

    /// <summary>Ties a stroke to the block whose slot holds its middle, or the nearest one.</summary>
    public static Anchor Locate(Stroke s, IReadOnlyList<EditorSlot> slots)
    {
        if (slots.Count == 0) return new Anchor(-1, 0, 0);
        var y = MiddleY(s);
        int best = 0;
        double bestDistance = double.MaxValue;
        for (int i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            if (y >= slot.Top && y <= slot.Bottom && slot.Height > 0)
                return new Anchor(i, (y - slot.Top) / slot.Height, 0);
            var d = y < slot.Top ? slot.Top - y : y - slot.Bottom;
            if (d < bestDistance) { bestDistance = d; best = i; }
        }
        var b = slots[best];
        return y < b.Top ? new Anchor(best, 0, y - b.Top) : new Anchor(best, 1, y - b.Bottom);
    }

    /// <summary>The strokes worth drawing (non-empty), each with its anchor.</summary>
    public static IEnumerable<(Stroke Stroke, Anchor Anchor)> Place(Page page, IReadOnlyList<EditorSlot> slots)
    {
        foreach (var s in page.Annotations)
            if (s.Points.Count > 0) yield return (s, Locate(s, slots));
    }
}
