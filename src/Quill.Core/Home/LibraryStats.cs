using System.Globalization;
using Quill.Core.Model;
using Quill.Core.Storage;

namespace Quill.Core.Home;

/// <summary>
/// Totals over the whole library for the Home page's Statistics widget. Counts what is in your notes now, so ink you
/// erased or pages you deleted no longer count.
/// </summary>
public sealed class LibraryStats
{
    /// <summary>Device-independent pixels per metre (WinUI uses 96 DIPs per inch).</summary>
    public const double DipsPerMetre = 96 / 0.0254;

    /// <summary>Length of every pen, pencil and fountain pen stroke, in DIPs.</summary>
    public double InkLength { get; private set; }

    /// <summary>Length of every highlighter stroke, in DIPs.</summary>
    public double HighlighterLength { get; private set; }

    /// <summary>Pen, pencil and fountain pen strokes (highlighter strokes are left out).</summary>
    public int Strokes { get; private set; }
    public int Pages { get; private set; }
    public int Notebooks { get; set; }
    public int Words { get; private set; }

    /// <summary>Pages with any ink on them (drawing areas or writing over text).</summary>
    public int HandwrittenPages { get; private set; }
    public int ChecklistItems { get; private set; }
    public int ChecklistDone { get; private set; }

    public double InkMetres => InkLength / DipsPerMetre;
    public double HighlighterMetres => HighlighterLength / DipsPerMetre;

    /// <summary>Adds up every page in the store. Safe to call off the UI thread (the store locks).</summary>
    public static LibraryStats Compute(NotebookStore store)
    {
        var stats = new LibraryStats();
        var notebooks = store.GetNotebooks();
        stats.Notebooks = notebooks.Count;
        foreach (var nb in notebooks)
            foreach (var s in store.GetSections(nb.Id))
                foreach (var header in store.GetPages(s.Id))
                    if (store.LoadPage(header.Id) is { } page) stats.Add(page);
        return stats;
    }

    public void Add(Page page)
    {
        Pages++;
        var hasInk = false;
        foreach (var stroke in page.Annotations) { AddStroke(stroke); hasInk = true; }
        foreach (var block in page.Blocks)
        {
            if (block.Type == BlockType.Ink)
            {
                foreach (var stroke in block.Strokes) { AddStroke(stroke); hasInk = true; }
            }
            else if (block.IsText && block.Type != BlockType.Math)
            {
                Words += CountWords(block.Text);
                if (block.Type == BlockType.Checklist)
                {
                    ChecklistItems++;
                    if (block.Checked) ChecklistDone++;
                }
            }
        }
        if (hasInk) HandwrittenPages++;
    }

    private void AddStroke(Stroke stroke)
    {
        var length = Length(stroke);
        if (stroke.Tool == StrokeTool.Highlighter) HighlighterLength += length;
        else
        {
            InkLength += length;
            Strokes++;
        }
    }

    /// <summary>Length of the path through a stroke's points, in DIPs.</summary>
    public static double Length(Stroke stroke)
    {
        double total = 0;
        var pts = stroke.Points;
        for (int i = 1; i < pts.Count; i++)
        {
            double dx = pts[i].X - pts[i - 1].X, dy = pts[i].Y - pts[i - 1].Y;
            total += Math.Sqrt(dx * dx + dy * dy);
        }
        return total;
    }

    public static int CountWords(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int words = 0;
        var inWord = false;
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c)) inWord = false;
            else if (!inWord) { inWord = true; words++; }
        }
        return words;
    }

    /// <summary>"8 mm", "42 cm", "12.4 m", "1.35 km".</summary>
    public static string FormatLength(double metres)
    {
        var c = CultureInfo.CurrentCulture;
        return metres switch
        {
            < 0.01 => (metres * 1000).ToString("0", c) + " mm",
            < 1 => (metres * 100).ToString("0", c) + " cm",
            < 100 => metres.ToString("0.0", c) + " m",
            < 1000 => metres.ToString("0", c) + " m",
            _ => (metres / 1000).ToString("0.00", c) + " km",
        };
    }

    /// <summary>A friendly sense of scale for the ink length, e.g. "About 3 A4 pages laid end to end".</summary>
    public static string Comparison(double metres)
    {
        const double a4 = 0.297, tennisCourt = 23.77, footballPitch = 105, marathon = 42_195;
        var c = CultureInfo.CurrentCulture;
        string Times(double n, string one, string many) => n < 1.5 ? $"About one {one}" : $"About {n.ToString("#,0", c)} {many}";
        return metres switch
        {
            < a4 / 2 => "Pick up your pen and it starts counting",
            < tennisCourt => Times(metres / a4, "A4 page, top to bottom", "A4 pages laid end to end"),
            < footballPitch * 2 => Times(metres / tennisCourt, "tennis court long", "tennis courts long"),
            < marathon => Times(metres / footballPitch, "football pitch long", "football pitches long"),
            _ => Times(metres / marathon, "marathon", "marathons"),
        };
    }
}
