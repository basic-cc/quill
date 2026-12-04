using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Quill.Core.Ink;
using Quill.Core.Model;
using Windows.UI;

namespace Quill.App.Ink;

/// <summary>Draws strokes with Win2D. Pressure strokes are drawn segment by segment with round caps.</summary>
public static class InkRenderer
{
    private static CanvasStrokeStyle? _round;
    private static CanvasStrokeStyle? _dash;

    private static CanvasStrokeStyle Round => _round ??= new CanvasStrokeStyle
    {
        StartCap = CanvasCapStyle.Round,
        EndCap = CanvasCapStyle.Round,
        LineJoin = CanvasLineJoin.Round,
    };

    public static CanvasStrokeStyle Dash => _dash ??= new CanvasStrokeStyle
    {
        DashStyle = CanvasDashStyle.Dash,
        StartCap = CanvasCapStyle.Round,
        EndCap = CanvasCapStyle.Round,
    };

    public static Color ToColor(uint argb) =>
        Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    public static void DrawStrokes(CanvasDrawingSession ds, IEnumerable<Stroke> strokes, Vector2 offset = default)
    {
        foreach (var s in strokes) DrawStroke(ds, s, offset);
    }

    public static void DrawStroke(CanvasDrawingSession ds, Stroke s, Vector2 offset = default, float extraOpacity = 1f)
    {
        if (s.Points.Count == 0) return;
        var color = ToColor(s.Color | 0xFF000000);
        var opacity = s.Opacity * ((s.Color >> 24) / 255f) * extraOpacity;

        // Draw opaque inside a layer so overlapping segments don't build up darker spots.
        using var layer = opacity < 0.999f ? ds.CreateLayer(opacity) : null;

        if (s.Points.Count == 1)
        {
            var p = s.Points[0];
            ds.FillCircle(p.X + offset.X, p.Y + offset.Y, Math.Max(0.5f, s.WidthAt(p) / 2), color);
            return;
        }

        if (s.Uniform || s.Tool == StrokeTool.Highlighter)
        {
            using var builder = new CanvasPathBuilder(ds);
            builder.BeginFigure(s.Points[0].X + offset.X, s.Points[0].Y + offset.Y);
            for (int i = 1; i < s.Points.Count; i++) builder.AddLine(s.Points[i].X + offset.X, s.Points[i].Y + offset.Y);
            builder.EndFigure(CanvasFigureLoop.Open);
            using var geo = CanvasGeometry.CreatePath(builder);
            ds.DrawGeometry(geo, color, s.Width, Round);
            return;
        }

        for (int i = 1; i < s.Points.Count; i++)
        {
            var a = s.Points[i - 1];
            var b = s.Points[i];
            ds.DrawLine(a.X + offset.X, a.Y + offset.Y, b.X + offset.X, b.Y + offset.Y, color, s.WidthAt(b), Round);
        }
    }

    public static void DrawSelection(CanvasDrawingSession ds, RectF r, Vector2 offset)
    {
        var accent = Color.FromArgb(255, 31, 95, 224);
        ds.DrawRectangle(r.X + offset.X - 4, r.Y + offset.Y - 4, r.Width + 8, r.Height + 8, accent, 1.2f, Dash);
    }

    public static void DrawLasso(CanvasDrawingSession ds, IReadOnlyList<StrokePoint> pts, Vector2 offset)
    {
        var c = Color.FromArgb(255, 90, 90, 90);
        for (int i = 1; i < pts.Count; i++)
            ds.DrawLine(pts[i - 1].X + offset.X, pts[i - 1].Y + offset.Y, pts[i].X + offset.X, pts[i].Y + offset.Y, c, 1.2f, Dash);
    }
}
