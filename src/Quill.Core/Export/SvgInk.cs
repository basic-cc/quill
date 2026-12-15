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

    /// <summary>Page layout (see <see cref="Page.Paged"/>): the white space around the column on each side of the sheet.</summary>
    public const double SheetMarginX = 48, SheetMarginTop = 40, SheetMarginBottom = 24;

    /// <summary>Width of a sheet in page layout: the column plus its side margins.</summary>
    public const double SheetWidth = ContentWidth + 2 * SheetMarginX;

    /// <summary>Height of one sheet in page layout: US Letter proportions (8.5 × 11 in, as PDF export uses).</summary>
    public const double SheetHeight = SheetWidth * 11 / 8.5;

    /// <summary>Where page breaks fall on a sheet <paramref name="totalHeight"/> tall, measured from its top.</summary>
    public static IEnumerable<double> PageBreaks(double totalHeight)
    {
        if (double.IsNaN(totalHeight) || double.IsInfinity(totalHeight)) yield break;
        for (var y = SheetHeight; y < totalHeight - 1; y += SheetHeight) yield return y;
    }

    public static double InkHeight(Block b) =>
        Math.Max(b.Height, InkGeometry.MaxY(b.Strokes) + 8);
}
