namespace Quill.Core.Text;

/// <summary>A place in a page's text: a block (its index on the page) and a character offset in it.</summary>
public readonly record struct BlockPosition(int Block, int Offset) : IComparable<BlockPosition>
{
    public int CompareTo(BlockPosition other) => Block != other.Block ? Block.CompareTo(other.Block) : Offset.CompareTo(other.Offset);
}

/// <summary>
/// Text selected across several blocks of a page (a mouse drag from one block into another, or Ctrl+A).
/// Blocks are given as their texts, with null for blocks that hold no text (drawings, images, dividers):
/// those are skipped.
/// </summary>
public static class CrossBlockSelection
{
    /// <summary>
    /// Puts the two ends in page order and onto text blocks: an end on a block without text moves to the nearest
    /// text inside the selection. Null when that leaves nothing selected.
    /// </summary>
    public static (BlockPosition Start, BlockPosition End)? Normalize(IReadOnlyList<string?> texts, BlockPosition a, BlockPosition b)
    {
        if (texts.Count == 0) return null;
        if (b.CompareTo(a) < 0) (a, b) = (b, a);
        var first = Math.Clamp(a.Block, 0, texts.Count - 1);
        var last = Math.Clamp(b.Block, 0, texts.Count - 1);

        BlockPosition? start = null, end = null;
        if (texts[first] is { } ft) start = new BlockPosition(first, Math.Clamp(a.Offset, 0, ft.Length));
        else
            for (int i = first + 1; i <= last && start is null; i++)
                if (texts[i] is not null) start = new BlockPosition(i, 0);
        if (texts[last] is { } lt) end = new BlockPosition(last, Math.Clamp(b.Offset, 0, lt.Length));
        else
            for (int i = last - 1; i >= first && end is null; i--)
                if (texts[i] is { } t) end = new BlockPosition(i, t.Length);

        if (start is not { } s || end is not { } e || e.CompareTo(s) <= 0) return null;
        return (s, e);
    }

    /// <summary>The part [start, end) of block <paramref name="block"/> (text length <paramref name="length"/>) that is selected.</summary>
    public static (int Start, int End) RangeIn(BlockPosition start, BlockPosition end, int block, int length)
    {
        if (block < start.Block || block > end.Block) return (0, 0);
        var a = block == start.Block ? Math.Clamp(start.Offset, 0, length) : 0;
        var b = block == end.Block ? Math.Clamp(end.Offset, 0, length) : length;
        return (a, Math.Max(a, b));
    }

    /// <summary>The selected text, one line per block.</summary>
    public static string Text(IReadOnlyList<string?> texts, BlockPosition start, BlockPosition end)
    {
        var lines = new List<string>();
        for (int i = Math.Max(0, start.Block); i <= end.Block && i < texts.Count; i++)
        {
            if (texts[i] is not { } t) continue;
            var (a, b) = RangeIn(start, end, i, t.Length);
            lines.Add(t[a..b]);
        }
        return string.Join("\n", lines);
    }

    /// <summary>
    /// Joins the first selected block with what follows the selection in the last one, as deleting the selection
    /// does: the result is the whole first block (its selected part still there, for the editor to replace or
    /// delete) followed by the last block's text after <paramref name="endOffset"/>.
    /// </summary>
    public static (string Text, List<TextSpan> Spans) Join(
        string firstText, IReadOnlyList<TextSpan> firstSpans, bool firstRich,
        string lastText, IReadOnlyList<TextSpan> lastSpans, bool lastRich, int endOffset)
    {
        endOffset = Math.Clamp(endOffset, 0, lastText.Length);
        var text = firstText + lastText[endOffset..];
        if (!firstRich) return (text, new List<TextSpan>());
        var tail = lastRich ? RichText.Slice(lastSpans, endOffset, lastText.Length) : new List<TextSpan>();
        return (text, RichText.Normalize(RichText.Concat(firstSpans, firstText.Length, tail), text.Length));
    }
}
