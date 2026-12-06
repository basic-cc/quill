namespace Quill.Core.Ink;

/// <summary>What a block in the page's vertical stream is, as far as joining new ink goes.</summary>
public enum SlotKind
{
    /// <summary>A drawing area.</summary>
    Ink,
    /// <summary>An empty plain paragraph: new ink may cover it (it moves out of the way).</summary>
    EmptyText,
    /// <summary>Anything else (text, images, dividers...): new ink never reaches across it.</summary>
    Other,
}

/// <summary>One block of the page, in column coordinates (DIPs, y grows downwards).</summary>
public readonly record struct BlockSlot(float Top, float Bottom, SlotKind Kind, bool HasBackground = false);

/// <summary>
/// Where a new stroke goes. The stroke joins the drawing area at <see cref="First"/>. Every other drawing area
/// up to <see cref="Last"/> is merged into it, and the empty paragraphs from <see cref="Lead"/> to
/// <see cref="Last"/> move below the merged area (so the area can grow up to the ink without moving any writing).
/// </summary>
public readonly record struct JoinPlan(int Lead, int First, int Last)
{
    /// <summary>True when blocks have to be merged or moved (not just one area taking the stroke).</summary>
    public bool Restructures => Lead < First || Last > First;
}

/// <summary>Decides whether ink written near a drawing area joins it instead of opening a new one.</summary>
public static class InkJoin
{
    /// <summary>A stroke that starts this close above or below a drawing area joins it.</summary>
    public const float JoinDistance = 96;

    /// <summary>A stroke that reaches this close to a second drawing area joins the two into one.</summary>
    public const float BridgeDistance = 48;

    /// <summary>
    /// Plans where a stroke goes. <paramref name="startY"/> is where the pen came down,
    /// <paramref name="strokeTop"/> and <paramref name="strokeBottom"/> its vertical extent.
    /// Returns null when no drawing area is close enough (the editor opens a new one).
    /// </summary>
    public static JoinPlan? Plan(IReadOnlyList<BlockSlot> slots, float startY, float strokeTop, float strokeBottom,
        float joinDistance = JoinDistance, float bridgeDistance = BridgeDistance)
    {
        int target = -1, lead = -1;

        // 1) Started inside a drawing area.
        for (int i = 0; i < slots.Count; i++)
            if (slots[i].Kind == SlotKind.Ink && startY >= slots[i].Top && startY <= slots[i].Bottom) { target = i; break; }

        // 2) Started a little below one, with only empty paragraphs (or nothing) in between: the area grows down.
        if (target < 0)
        {
            for (int i = slots.Count - 1; i >= 0; i--)
            {
                if (slots[i].Top > startY || slots[i].Kind == SlotKind.EmptyText) continue;
                if (slots[i].Kind == SlotKind.Ink && slots[i].Bottom < startY && startY - slots[i].Bottom <= joinDistance)
                    target = i;
                break;
            }
        }

        // 3) Started a little above one (no PDF page behind it), with only empty paragraphs in between:
        //    those paragraphs move below the area, so the area reaches up to the ink.
        if (target < 0)
        {
            for (int k = 0; k < slots.Count; k++)
            {
                if (slots[k].Top <= startY) continue;
                if (slots[k].Kind == SlotKind.EmptyText) continue;
                if (slots[k].Kind == SlotKind.Ink && !slots[k].HasBackground && slots[k].Top - startY <= joinDistance)
                {
                    var l = k;
                    while (l > 0 && slots[l - 1].Bottom >= startY && slots[l - 1].Kind == SlotKind.EmptyText) l--;
                    // The pen must be on one of those empty paragraphs (or in the gap just above the area).
                    if (l == 0 || slots[l - 1].Bottom < startY)
                    {
                        target = k;
                        lead = l;
                    }
                }
                break;
            }
        }

        if (target < 0) return null;
        if (lead < 0) lead = target;
        int first = target, last = target;

        // 4) The stroke reaches the next drawing area down: merge it in.
        while (!slots[first].HasBackground)
        {
            var n = NextInk(slots, last, +1);
            if (n < 0 || slots[n].HasBackground || slots[n].Top - strokeBottom > bridgeDistance) break;
            last = n;
        }
        // ...or the one above.
        while (!slots[first].HasBackground)
        {
            var p = NextInk(slots, first, -1);
            if (p < 0 || slots[p].HasBackground || strokeTop - slots[p].Bottom > bridgeDistance) break;
            first = p;
        }
        if (first < lead) lead = first;
        return new JoinPlan(lead, first, last);
    }

    /// <summary>The next drawing area from <paramref name="i"/> in direction <paramref name="dir"/>, across empty paragraphs only.</summary>
    private static int NextInk(IReadOnlyList<BlockSlot> slots, int i, int dir)
    {
        for (int j = i + dir; j >= 0 && j < slots.Count; j += dir)
        {
            if (slots[j].Kind == SlotKind.Ink) return j;
            if (slots[j].Kind != SlotKind.EmptyText) return -1;
        }
        return -1;
    }
}
