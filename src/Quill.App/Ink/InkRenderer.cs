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

    /// <summary>
    /// True while the app shows the dark theme. Ink is always stored in its light-paper colour (so exports print
    /// black ink on white), and dark colours are shown inverted on screen, like Apple Notes.
    /// </summary>
    public static bool DarkMode { get; set; }

    /// <summary>The colour a stroke is shown in on screen (alpha kept).</summary>
    public static uint DisplayColor(uint argb, bool adaptive = true) =>
        adaptive && DarkMode ? Core.Ink.InkTheme.ForDarkBackground(argb) : argb;

    public static void DrawStrokes(CanvasDrawingSession ds, IEnumerable<Stroke> strokes, Vector2 offset = default, bool adaptive = true)
    {
        foreach (var s in strokes) DrawStroke(ds, s, offset, adaptive: adaptive);
    }

    /// <param name="adaptive">Invert dark ink in dark mode (false on top of a light background such as a PDF page).</param>
    /// <param name="clip">Only segments touching this rectangle (stroke coordinates) are drawn; the rest would be clipped away anyway.</param>
    public static void DrawStroke(CanvasDrawingSession ds, Stroke s, Vector2 offset = default, float extraOpacity = 1f, bool adaptive = true,
        RectF? clip = null)
    {
        if (s.Points.Count == 0) return;
        var color = ToColor(DisplayColor(s.Color, adaptive) | 0xFF000000);
        if (s.Fill != 0 && s.IsClosedShape && extraOpacity >= 0.999f)
        {
            using var fb = new CanvasPathBuilder(ds);
            fb.BeginFigure(s.Points[0].X + offset.X, s.Points[0].Y + offset.Y);
            for (int i = 1; i < s.Points.Count; i++) fb.AddLine(s.Points[i].X + offset.X, s.Points[i].Y + offset.Y);
            fb.EndFigure(CanvasFigureLoop.Closed);
            using var fill = CanvasGeometry.CreatePath(fb);
            ds.FillGeometry(fill, ToColor(DisplayColor(s.Fill, adaptive)));
        }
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

        // A clip padded by the widest a pressure stroke gets (2x nominal), so a segment's round cap is never cut short.
        var c = clip?.Inflate(s.Width + 1);
        for (int i = 1; i < s.Points.Count; i++)
        {
            var a = s.Points[i - 1];
            var b = s.Points[i];
            if (c is { } r && (MathF.Max(a.X, b.X) < r.X || MathF.Min(a.X, b.X) > r.Right
                               || MathF.Max(a.Y, b.Y) < r.Y || MathF.Min(a.Y, b.Y) > r.Bottom)) continue;
            ds.DrawLine(a.X + offset.X, a.Y + offset.Y, b.X + offset.X, b.Y + offset.Y, color, s.WidthAt(b), Round);
        }
    }

    /// <summary>Gap between the selected ink and the dashed selection frame.</summary>
    public const float SelectionPad = 6;

    /// <summary>Dashed frame around the selection with eight resize handles (corners and edge midpoints).</summary>
    public static void DrawSelection(CanvasDrawingSession ds, RectF r, Vector2 offset, bool frame = true)
    {
        var accent = Color.FromArgb(255, 31, 95, 224);
        var f = SelectionFrame(r);
        if (frame) ds.DrawRectangle(f.X + offset.X, f.Y + offset.Y, f.Width, f.Height, accent, 1.2f, Dash);
        else ds.DrawRectangle(f.X + offset.X, f.Y + offset.Y, f.Width, f.Height, Color.FromArgb(110, 31, 95, 224), 1f);
        DrawHandles(ds, SelectionHandles(r), offset);
    }

    public static void DrawHandles(CanvasDrawingSession ds, IEnumerable<(float X, float Y)> handles, Vector2 offset)
    {
        var accent = Color.FromArgb(255, 31, 95, 224);
        var fill = DarkMode ? Color.FromArgb(255, 40, 40, 40) : Color.FromArgb(255, 255, 255, 255);
        foreach (var (hx, hy) in handles)
        {
            ds.FillCircle(hx + offset.X, hy + offset.Y, 7f, fill);
            ds.DrawCircle(hx + offset.X, hy + offset.Y, 7f, accent, 1.8f);
        }
    }

    /// <summary>A turned selection: dashed outline through four corners, plus its handles.</summary>
    public static void DrawSelection(CanvasDrawingSession ds, (float X, float Y)[] corners, IEnumerable<(float X, float Y)> handles,
        Vector2 offset, bool frame = true)
    {
        var color = frame ? Color.FromArgb(255, 31, 95, 224) : Color.FromArgb(110, 31, 95, 224);
        for (int i = 0; i < corners.Length; i++)
        {
            var (x1, y1) = corners[i];
            var (x2, y2) = corners[(i + 1) % corners.Length];
            if (frame) ds.DrawLine(x1 + offset.X, y1 + offset.Y, x2 + offset.X, y2 + offset.Y, color, 1.2f, Dash);
            else ds.DrawLine(x1 + offset.X, y1 + offset.Y, x2 + offset.X, y2 + offset.Y, color, 1f);
        }
        DrawHandles(ds, handles, offset);
    }

    /// <summary>The rotate handle: a stem from the frame's top edge to a filled circle with a turning arrow.</summary>
    public static void DrawRotateHandle(CanvasDrawingSession ds, (float X, float Y) from, (float X, float Y) at, Vector2 offset)
    {
        var accent = Color.FromArgb(255, 31, 95, 224);
        float x = at.X + offset.X, y = at.Y + offset.Y;
        // Stem from just outside the top handle to the edge of the circle.
        var dir = new Vector2(at.X - from.X, at.Y - from.Y);
        if (dir.LengthSquared() > 1) dir = Vector2.Normalize(dir);
        var start = new Vector2(from.X + offset.X, from.Y + offset.Y) + dir * 7f;
        var end = new Vector2(x, y) - dir * 9f;
        ds.DrawLine(start, end, accent, 1.2f);
        ds.FillCircle(x, y, 9f, accent);
        // A three-quarter arc with an arrowhead.
        var white = Color.FromArgb(255, 255, 255, 255);
        using var builder = new CanvasPathBuilder(ds);
        builder.BeginFigure(x + 4.5f, y);
        builder.AddArc(new Vector2(x, y), 4.5f, 4.5f, 0, 3 * MathF.PI / 2);
        builder.EndFigure(CanvasFigureLoop.Open);
        using var arc = CanvasGeometry.CreatePath(builder);
        ds.DrawGeometry(arc, white, 1.4f);
        ds.DrawLine(x + 4.5f, y, x + 2.5f, y - 2.5f, white, 1.4f);
        ds.DrawLine(x + 4.5f, y, x + 6.5f, y - 2.5f, white, 1.4f);
    }

    public static RectF SelectionFrame(RectF r) => r.Inflate(SelectionPad);

    /// <summary>Handle positions, in order: top-left, top, top-right, right, bottom-right, bottom, bottom-left, left.</summary>
    public static (float X, float Y)[] SelectionHandles(RectF r)
    {
        var f = SelectionFrame(r);
        float cx = f.X + f.Width / 2, cy = f.Y + f.Height / 2;
        return new[]
        {
            (f.X, f.Y), (cx, f.Y), (f.Right, f.Y), (f.Right, cy),
            (f.Right, f.Bottom), (cx, f.Bottom), (f.X, f.Bottom), (f.X, cy),
        };
    }

    public static void DrawLasso(CanvasDrawingSession ds, IReadOnlyList<StrokePoint> pts, Vector2 offset)
    {
        var c = Color.FromArgb(255, 90, 90, 90);
        for (int i = 1; i < pts.Count; i++)
            ds.DrawLine(pts[i - 1].X + offset.X, pts[i - 1].Y + offset.Y, pts[i].X + offset.X, pts[i].Y + offset.Y, c, 1.2f, Dash);
    }
}
