using System.Globalization;
using System.Text;
using Quill.Core.Ink;
using Quill.Core.Model;

namespace Quill.Core.Export;

/// <summary>Renders strokes to a standalone SVG document (used by Markdown export).</summary>
public static class SvgInk
{
    public static string Render(IReadOnlyList<Stroke> strokes, double width, double height)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.Append(inv, $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{width:0.##}\" height=\"{height:0.##}\" viewBox=\"0 0 {width:0.##} {height:0.##}\">\n");
        foreach (var s in strokes)
        {
            if (s.Points.Count == 0) continue;
            var color = InkColors.ToHex(s.Color);
            var opacity = s.Opacity * ((s.Color >> 24) / 255f);
            if (s.Fill != 0 && s.IsClosedShape)
            {
                sb.Append(inv, $"<polygon stroke=\"none\" fill=\"{InkColors.ToHex(s.Fill)}\" fill-opacity=\"{(s.Fill >> 24) / 255f:0.###}\" points=\"");
                foreach (var p in s.Points) sb.Append(inv, $"{p.X:0.##},{p.Y:0.##} ");
                sb.Append("\"/>\n");
            }
            if (s.Points.Count == 1)
            {
                var p = s.Points[0];
                sb.Append(inv, $"<circle cx=\"{p.X:0.##}\" cy=\"{p.Y:0.##}\" r=\"{s.WidthAt(p) / 2:0.##}\" fill=\"{color}\" fill-opacity=\"{opacity:0.###}\"/>\n");
                continue;
            }
            // Pressure-varying strokes are emitted as a group of short segments; uniform ones as one polyline.
            if (s.Uniform || s.Tool == StrokeTool.Highlighter)
            {
                sb.Append(inv, $"<polyline fill=\"none\" stroke=\"{color}\" stroke-opacity=\"{opacity:0.###}\" stroke-width=\"{s.Width:0.##}\" stroke-linecap=\"round\" stroke-linejoin=\"round\" points=\"");
                foreach (var p in s.Points) sb.Append(inv, $"{p.X:0.##},{p.Y:0.##} ");
                sb.Append("\"/>\n");
            }
            else
            {
                sb.Append(inv, $"<g fill=\"none\" stroke=\"{color}\" stroke-opacity=\"{opacity:0.###}\" stroke-linecap=\"round\">");
                for (int i = 1; i < s.Points.Count; i++)
                {
                    var a = s.Points[i - 1];
                    var b = s.Points[i];
                    sb.Append(inv, $"<line x1=\"{a.X:0.##}\" y1=\"{a.Y:0.##}\" x2=\"{b.X:0.##}\" y2=\"{b.Y:0.##}\" stroke-width=\"{s.WidthAt(b):0.##}\"/>");
                }
                sb.Append("</g>\n");
            }
        }
        sb.Append("</svg>\n");
        return sb.ToString();
    }
}

public static class InkColors
{
    public static string ToHex(uint argb) => $"#{(argb >> 16) & 0xFF:X2}{(argb >> 8) & 0xFF:X2}{argb & 0xFF:X2}";

    public static (byte A, byte R, byte G, byte B) Split(uint argb) =>
        ((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    public static uint Join(byte a, byte r, byte g, byte b) => ((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | b;
}

public static class PageLayout
{
    /// <summary>Width (DIPs) of the page column in the editor. Ink coordinates are relative to this width.</summary>
    public const double ContentWidth = 800;

    /// <summary>Page view (see <see cref="Page.Paged"/>): the paper around the column, in DIPs. The sides leave room for the page numbers.</summary>
    public const double SheetMarginX = 64, SheetMarginTop = 56, SheetMarginBottom = 56;

    /// <summary>Page view: the desk showing between two sheets, and around them.</summary>
    public const double SheetGap = 20;

    /// <summary>Settings key for the layout of notes that haven't picked one themselves: "page" or "pageless".</summary>
    public const string PagedSetting = "page.layout";

    /// <summary>Width of the sheet of paper in page view: the column plus its side margins.</summary>
    public const double SheetWidth = ContentWidth + 2 * SheetMarginX;

    /// <summary>How much of the column (DIPs) fits on one US Letter page of a PDF export: 11 in less the margins, at export scale.</summary>
    public const double LetterHeight = (792 - 2 * 54) * ContentWidth / (612 - 2 * 54);

    /// <summary>
    /// Which page of a note is on screen, and how many it has. A note that is mostly an imported PDF counts the PDF's
    /// pages; any other note counts Letter pages. <paramref name="blocks"/> are the blocks from top to bottom, and
    /// <paramref name="viewTop"/> and <paramref name="viewHeight"/> the visible part, all in column coordinates.
    /// <paramref name="scrolled"/> runs from 0 (top of the note) to 1 (its end).
    /// <paramref name="breaks"/> is where the page dividers are, if they're showing: then it's their pages that count.
    /// </summary>
    public static (int Page, int Count) PageAt(IReadOnlyList<(double Top, double Height, bool PdfPage)> blocks, double viewTop, double viewHeight, double scrolled,
        IReadOnlyList<double>? breaks = null)
    {
        if (blocks.Count == 0) return (1, 1);
        // Look near the top of the view at the start of the note and near its bottom at the end, so scrolling always
        // goes from the first page to the last.
        var at = viewTop + viewHeight * Math.Clamp(scrolled, 0, 1);
        if (breaks is not null) return (1 + breaks.Count(y => y <= at), 1 + breaks.Count);
        var pdf = blocks.Where(b => b.PdfPage).ToList();
        if (pdf.Sum(b => b.Height) > blocks.Sum(b => b.Height) / 2)
            return (Math.Max(1, pdf.Count(b => b.Top <= at)), pdf.Count);
        var end = blocks[^1].Top + blocks[^1].Height;
        var count = Math.Max(1, (int)Math.Ceiling((end - 1) / LetterHeight));
        return (Math.Clamp((int)Math.Floor(at / LetterHeight) + 1, 1, count), count);
    }

    public static double InkHeight(Block b) =>
        Math.Max(b.Height, InkGeometry.MaxY(b.Strokes) + 8);
}
