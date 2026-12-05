namespace Quill.Core.Import;

/// <summary>Parses page selections like "1-3, 5, 8-" (1-based, as people type them).</summary>
public static class PageRanges
{
    /// <summary>
    /// Returns the selected pages as sorted, distinct 0-based indexes below <paramref name="pageCount"/>.
    /// "8-" means page 8 to the end, "-3" means pages 1 to 3. Returns null if the text isn't a valid selection.
    /// </summary>
    public static List<int>? Parse(string text, int pageCount)
    {
        var result = new SortedSet<int>();
        foreach (var raw in (text ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var part = raw.Trim().Replace('–', '-').Replace('—', '-');
            int from, to;
            var dash = part.IndexOf('-');
            if (dash < 0)
            {
                if (!int.TryParse(part, out from)) return null;
                to = from;
            }
            else
            {
                var a = part[..dash].Trim();
                var b = part[(dash + 1)..].Trim();
                if (a.Length == 0) from = 1; else if (!int.TryParse(a, out from)) return null;
                if (b.Length == 0) to = pageCount; else if (!int.TryParse(b, out to)) return null;
            }
            if (from > to) (from, to) = (to, from);
            from = Math.Max(1, from);
            to = Math.Min(pageCount, to);
            for (int p = from; p <= to; p++) result.Add(p - 1);
        }
        return result.ToList();
    }

    /// <summary>Formats 0-based indexes compactly as 1-based ranges, e.g. [0,1,2,4] → "1-3, 5".</summary>
    public static string Format(IEnumerable<int> indexes)
    {
        var sorted = indexes.Distinct().OrderBy(i => i).ToList();
        var parts = new List<string>();
        for (int i = 0; i < sorted.Count;)
        {
            int j = i;
            while (j + 1 < sorted.Count && sorted[j + 1] == sorted[j] + 1) j++;
            parts.Add(i == j ? $"{sorted[i] + 1}" : $"{sorted[i] + 1}-{sorted[j] + 1}");
            i = j + 1;
        }
        return string.Join(", ", parts);
    }
}
