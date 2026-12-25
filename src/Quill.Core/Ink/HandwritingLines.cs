using System.Runtime.InteropServices;
using Quill.Core.Model;

namespace Quill.Core.Ink;

/// <summary>
/// Splits handwriting into lines, so that only the lines that changed have to be read again. A line is a run of strokes
/// whose heights overlap (or nearly do); a line of space above and below separates it from the next.
/// </summary>
public static class HandwritingLines
{
    /// <summary>Strokes this close vertically (DIPs) still belong together: the dot of an i, a comma below the line.</summary>
    public const float JoinGap = 10f;

    /// <summary>One line: copies of its strokes in the order they were written, and a key that changes when any of them does.</summary>
    public sealed record Line(ulong Key, IReadOnlyList<Stroke> Strokes);

    /// <summary>
    /// The lines from top to bottom. Highlighter strokes aren't writing and are left out. The strokes are copied, so the
    /// result can be read on another thread while the page goes on changing.
    /// </summary>
    public static List<Line> Split(IEnumerable<Stroke> strokes)
    {
        var items = new List<(int Order, Stroke Stroke, float Top, float Bottom)>();
        foreach (var s in strokes)
        {
            if (s.Tool == StrokeTool.Highlighter || s.Points.Count == 0) continue;
            items.Add((items.Count, s, s.Points.Min(p => p.Y), s.Points.Max(p => p.Y)));
        }
        items.Sort((a, b) => a.Top != b.Top ? a.Top.CompareTo(b.Top) : a.Order.CompareTo(b.Order));

        var lines = new List<Line>();
        for (var i = 0; i < items.Count;)
        {
            var bottom = items[i].Bottom;
            var end = i + 1;
            while (end < items.Count && items[end].Top <= bottom + JoinGap) bottom = Math.Max(bottom, items[end++].Bottom);
            var line = items.GetRange(i, end - i).OrderBy(x => x.Order).Select(x => x.Stroke.Clone()).ToList();
            lines.Add(new Line(KeyOf(line), line));
            i = end;
        }
        return lines;
    }

    private static ulong KeyOf(List<Stroke> strokes)
    {
        var key = 14695981039346656037UL; // FNV-1a, 64 bits
        void Add(uint v) { key ^= v; key *= 1099511628211UL; }
        foreach (var s in strokes)
        {
            Add((uint)s.Points.Count);
            foreach (var v in MemoryMarshal.Cast<StrokePoint, uint>(CollectionsMarshal.AsSpan(s.Points))) Add(v);
        }
        return key;
    }
}
