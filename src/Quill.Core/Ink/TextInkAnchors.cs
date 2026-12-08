using Quill.Core.Export;
using Quill.Core.Model;

namespace Quill.Core.Ink;

/// <summary>A block's place in the editor column, by block id (see <see cref="TextInkAnchors"/>).</summary>
/// <param name="Linkable">True for blocks that writing over text can merge across (everything but drawing areas).</param>
public readonly record struct AnchorSlot(string Id, EditorSlot Slot, bool Linkable = true);

/// <summary>
/// Keeps "write over text" ink (<see cref="Page.Annotations"/>) on the text it was written over.
/// <para>
/// The ink stays stored in column coordinates, so files, exports and older versions of Quill read it as before. Each
/// stroke is tied to an anchor block: the one under its middle, as in <see cref="OverTextInk.Locate"/>. Whenever the
/// blocks move (typing above, a block growing or shrinking, blocks dragged or deleted), <see cref="Update"/> shifts
/// every stroke by however far its anchor block moved since the last update.
/// </para>
/// <para>
/// Ink above the first block (over the page title) has no anchor and never moves. Ink on a block that is deleted
/// on purpose is set aside and comes back if that block does (undo); ink on a block that disappears any other way
/// (merged into the block above, replaced) stays where it is and is tied to whatever block is under it now.
/// </para>
/// </summary>
public sealed class TextInkAnchors
{
    /// <summary>How far (DIPs) ink has to reach into a neighbouring block to merge with it: keeps descenders from linking lines.</summary>
    public const float MergeDepth = 6;

    private readonly Dictionary<Stroke, string?> _anchors = new(ReferenceEqualityComparer.Instance);
    private readonly List<Detached> _detached = new();
    private List<AnchorSlot>? _last;
    /// <summary>True until the first update after starting from a saved layout (see <see cref="SavedLayoutTolerance"/>).</summary>
    private bool _fromSaved;

    /// <summary>
    /// Saved layouts are rounded (to 0.1 DIP in the file) and only re-saved once a block moves by half a DIP, so when a
    /// page opens, smaller differences from the saved layout are taken as rounding and don't move the ink.
    /// </summary>
    public const double SavedLayoutTolerance = 0.5;

    private sealed record Detached(Stroke Stroke, int Index, string BlockId, double Top);

    /// <summary>The block layout the ink currently matches, or null before the first <see cref="Update"/>.</summary>
    public IReadOnlyList<AnchorSlot>? Layout => _last;

    /// <summary>True while ink from a deleted block is waiting in case the block comes back.</summary>
    public bool HasDetached => _detached.Count > 0;

    /// <summary>
    /// Starts over for a newly opened page. <paramref name="saved"/> is the layout the page's ink was saved with
    /// (<see cref="Block.Layout"/>), or null if unknown: then the first update takes the layout as it is.
    /// </summary>
    public void Reset(IReadOnlyList<AnchorSlot>? saved = null)
    {
        _anchors.Clear();
        _detached.Clear();
        _last = saved?.ToList();
        _fromSaved = saved is not null;
    }

    /// <summary>The anchor of a stroke: index of the block under its middle, or -1 for ink above the first block.</summary>
    public static int Locate(Stroke s, IReadOnlyList<EditorSlot> slots)
    {
        if (slots.Count == 0 || s.Points.Count == 0) return -1;
        var a = OverTextInk.Locate(s, slots);
        return a.Block == 0 && a.Beyond < 0 ? -1 : a.Block;
    }

    /// <summary>The anchor block id of a stroke (located against the current layout if it has none yet), or null.</summary>
    public string? AnchorOf(Stroke s)
    {
        if (_anchors.TryGetValue(s, out var id)) return id;
        if (_last is null) return null;
        id = LocateId(s, _last);
        _anchors[s] = id;
        return id;
    }

    /// <summary>Ties strokes to the block under them now: after they were drawn, moved, resized or pasted.</summary>
    public void Relocate(IEnumerable<Stroke> strokes)
    {
        foreach (var s in strokes)
        {
            if (_last is null) _anchors.Remove(s);
            else _anchors[s] = LocateId(s, _last);
        }
    }

    /// <summary>True when any stroke in <paramref name="ink"/> is tied to the block.</summary>
    public bool HasInk(string blockId, IEnumerable<Stroke> ink) => ink.Any(s => AnchorOf(s) == blockId);

    /// <summary>
    /// Brings the ink in line with the blocks' new layout. Strokes move by how far their anchor block moved;
    /// strokes on blocks in <paramref name="deleted"/> are set aside, and set-aside strokes whose block is back are
    /// restored. Returns true if any stroke moved, left or came back.
    /// </summary>
    public bool Update(List<Stroke> ink, IReadOnlyList<AnchorSlot> current, IReadOnlyCollection<string>? deleted = null)
    {
        if (_last is null)
        {
            _last = current.ToList();
            return false;
        }
        if ((deleted is null || deleted.Count == 0) && SameLayout(_last, current)) return false;

        var oldById = new Dictionary<string, EditorSlot>();
        foreach (var s in _last) oldById[s.Id] = s.Slot;
        var newById = new Dictionary<string, EditorSlot>();
        foreach (var s in current) newById[s.Id] = s.Slot;
        var structural = current.Count != _last.Count || current.Where((s, i) => s.Id != _last[i].Id).Any();
        var tolerance = _fromSaved ? SavedLayoutTolerance : 0.01;
        _fromSaved = false;

        var changed = false;
        for (int i = ink.Count - 1; i >= 0; i--)
        {
            var s = ink[i];
            var id = AnchorOf(s);
            if (id is null) continue;
            if (newById.TryGetValue(id, out var now))
            {
                var dy = oldById.TryGetValue(id, out var was) ? now.Top - was.Top : 0;
                if (Math.Abs(dy) >= tolerance) { InkGeometry.Translate(s, 0, (float)dy); changed = true; }
            }
            else if (deleted?.Contains(id) == true && oldById.TryGetValue(id, out var was))
            {
                _detached.Add(new Detached(s, i, id, was.Top));
                ink.RemoveAt(i);
                _anchors.Remove(s);
                changed = true;
            }
            // Otherwise the block went some other way (merged, replaced): the stroke stays put and is re-tied below.
        }

        // Ink set aside with a deleted block comes back with it (undo puts back the same block).
        if (_detached.Count > 0)
        {
            foreach (var d in _detached.Where(d => newById.ContainsKey(d.BlockId)).OrderBy(d => d.Index).ToList())
            {
                InkGeometry.Translate(d.Stroke, 0, (float)(newById[d.BlockId].Top - d.Top));
                ink.Insert(Math.Min(d.Index, ink.Count), d.Stroke);
                _anchors[d.Stroke] = d.BlockId;
                _detached.Remove(d);
                changed = true;
            }
        }

        _last = current.ToList();

        // Blocks were added, removed or reordered: tie every stroke to the block under it now (a block split with
        // Enter hands the ink over its second half to the new block, merged blocks' ink goes to the block above).
        if (structural)
        {
            _anchors.Clear();
            foreach (var s in ink) _anchors[s] = LocateId(s, _last);
        }
        return changed;
    }

    /// <summary>
    /// The groups of blocks that writing over text has joined: blocks are in one group when ink tied to one reaches
    /// more than <see cref="MergeDepth"/> into the next, or when the area was stretched over the next block by hand
    /// (<paramref name="joinNext"/>, from <see cref="Block.JoinNext"/>). Returns a group number per block (-1 for
    /// blocks in none). Drawing areas (not <see cref="AnchorSlot.Linkable"/>) never join a group. A group with no
    /// writing left in it (all erased) is no group: its blocks get -1, whatever <paramref name="joinNext"/> says.
    /// </summary>
    public int[] Groups(IReadOnlyList<Stroke> ink, IReadOnlyList<AnchorSlot> slots, IReadOnlyList<bool>? joinNext = null)
    {
        var links = new bool[Math.Max(0, slots.Count - 1)]; // links[i]: block i and i + 1 are joined
        if (joinNext is not null)
            for (int i = 0; i < links.Length && i < joinNext.Count; i++)
                if (joinNext[i] && slots[i].Linkable && slots[i + 1].Linkable) links[i] = true;
        var hasInk = new bool[slots.Count];
        var index = new Dictionary<string, int>();
        for (int i = 0; i < slots.Count; i++) index[slots[i].Id] = i;
        var plain = slots.Select(s => s.Slot).ToList();
        foreach (var s in ink)
        {
            if (AnchorOf(s) is not { } id || !index.TryGetValue(id, out var a) || !slots[a].Linkable) continue;
            hasInk[a] = true;
            if (Reach(s, plain) is not { } r) continue;
            for (int i = Math.Min(a, r.First); i < Math.Max(a, r.Last); i++)
                if (slots[i].Linkable && slots[i + 1].Linkable) links[i] = true;
        }
        var groups = Number(links, hasInk, slots.Count);
        var withInk = new HashSet<int>();
        for (int i = 0; i < groups.Length; i++) if (hasInk[i]) withInk.Add(groups[i]);
        for (int i = 0; i < groups.Length; i++) if (groups[i] >= 0 && !withInk.Contains(groups[i])) groups[i] = -1;
        return groups;
    }

    /// <summary>
    /// Blocks whose <see cref="Block.JoinNext"/> no longer joins anything because the area's writing is all gone
    /// (indices, given the <paramref name="groups"/> from <see cref="Groups"/>). Clearing them keeps an old, emptied
    /// area from coming back when something new is written there.
    /// </summary>
    public static List<int> StaleJoins(int[] groups, IReadOnlyList<bool> joinNext)
    {
        var stale = new List<int>();
        for (int i = 0; i < joinNext.Count && i < groups.Length; i++)
            if (joinNext[i] && !(i + 1 < groups.Length && groups[i] >= 0 && groups[i] == groups[i + 1])) stale.Add(i);
        return stale;
    }

    /// <summary>Widens the run of blocks <paramref name="first"/>..<paramref name="last"/> to the whole groups at its ends, for the border.</summary>
    public static (int First, int Last) Extend(int[] groups, int first, int last)
    {
        if (first < 0 || last >= groups.Length || first > last) return (first, last);
        while (first > 0 && groups[first] >= 0 && groups[first - 1] == groups[first]) first--;
        while (last < groups.Length - 1 && groups[last] >= 0 && groups[last + 1] == groups[last]) last++;
        return (first, last);
    }

    /// <summary>
    /// The runs of blocks that form writing areas (a group with ink or stretched by hand), first to last index.
    /// </summary>
    public static List<(int First, int Last)> Areas(int[] groups)
    {
        var areas = new List<(int, int)>();
        for (int i = 0; i < groups.Length; i++)
        {
            if (groups[i] < 0) continue;
            var j = i;
            while (j + 1 < groups.Length && groups[j + 1] == groups[i]) j++;
            areas.Add((i, j));
            i = j;
        }
        return areas;
    }

    /// <summary>
    /// Where an area's edge can go when it's dragged: block indices the top edge (<paramref name="top"/> true) can
    /// sit above, or the bottom edge below. It grows over neighbouring blocks up to a drawing area, and shrinks
    /// as long as it keeps at least one block and doesn't cut through writing that joins two blocks
    /// (<paramref name="inkGroups"/>: groups from the ink alone).
    /// </summary>
    public static List<int> EdgeStops(IReadOnlyList<AnchorSlot> slots, int[] inkGroups, int first, int last, bool top)
    {
        bool InkLinked(int i) => inkGroups[i] >= 0 && inkGroups[i] == inkGroups[i + 1];
        var stops = new List<int>();
        if (top)
        {
            var lo = first;
            while (lo > 0 && slots[lo - 1].Linkable) lo--;
            for (int k = lo; k <= last; k++)
                if (k <= first || !InkLinked(k - 1)) stops.Add(k);
        }
        else
        {
            var hi = last;
            while (hi < slots.Count - 1 && slots[hi + 1].Linkable) hi++;
            for (int k = first; k <= hi; k++)
                if (k >= last || !InkLinked(k)) stops.Add(k);
        }
        return stops;
    }

    /// <summary>The first and last block a stroke reaches into by more than <see cref="MergeDepth"/>, or null.</summary>
    public static (int First, int Last)? Reach(Stroke s, IReadOnlyList<EditorSlot> slots) =>
        s.Points.Count == 0 ? null : Reach(s.Points.Min(p => p.Y), s.Points.Max(p => p.Y), slots);

    /// <summary>The first and last block that the span <paramref name="top"/>..<paramref name="bottom"/> reaches into by more than <see cref="MergeDepth"/>.</summary>
    public static (int First, int Last)? Reach(double top, double bottom, IReadOnlyList<EditorSlot> slots)
    {
        int first = -1, last = -1;
        for (int i = 0; i < slots.Count; i++)
        {
            var sl = slots[i];
            if (sl.Height <= 0) continue;
            var overlap = Math.Min(bottom, sl.Bottom) - Math.Max(top, sl.Top);
            // A block shorter than twice the depth only has to be reached halfway.
            var need = Math.Min(MergeDepth, sl.Height / 2);
            if (overlap < need && !(top >= sl.Top && bottom <= sl.Bottom)) continue;
            if (first < 0) first = i;
            last = i;
        }
        return first < 0 ? null : (first, last);
    }

    /// <summary>True when both layouts hold the same blocks in the same places (to within a hundredth of a DIP).</summary>
    public static bool SameLayout(IReadOnlyList<AnchorSlot>? a, IReadOnlyList<AnchorSlot>? b)
    {
        if (a is null || b is null) return a is null && b is null;
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if (a[i].Id != b[i].Id || Math.Abs(a[i].Slot.Top - b[i].Slot.Top) > 0.01 || Math.Abs(a[i].Slot.Height - b[i].Slot.Height) > 0.01)
                return false;
        return true;
    }

    private static int[] Number(bool[] links, bool[] hasInk, int count)
    {
        var groups = new int[count];
        int next = 0;
        for (int i = 0; i < count; i++)
        {
            var joinedAbove = i > 0 && links[i - 1];
            var joinedBelow = i < count - 1 && links[i];
            if (joinedAbove) groups[i] = groups[i - 1];
            else if (joinedBelow || hasInk[i]) groups[i] = next++;
            else groups[i] = -1;
        }
        return groups;
    }

    private static string? LocateId(Stroke s, IReadOnlyList<AnchorSlot> layout)
    {
        var i = Locate(s, layout.Select(x => x.Slot).ToList());
        return i < 0 ? null : layout[i].Id;
    }
}
