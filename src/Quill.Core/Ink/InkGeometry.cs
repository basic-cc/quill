using Quill.Core.Model;

namespace Quill.Core.Ink;

public readonly record struct RectF(float X, float Y, float Width, float Height)
{
    public float Right => X + Width;
    public float Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 && Height <= 0;

    public static RectF FromPoints(float x1, float y1, float x2, float y2) =>
        new(MathF.Min(x1, x2), MathF.Min(y1, y2), MathF.Abs(x2 - x1), MathF.Abs(y2 - y1));

    public RectF Inflate(float d) => new(X - d, Y - d, Width + 2 * d, Height + 2 * d);
    public bool Contains(float x, float y) => x >= X && x <= Right && y >= Y && y <= Bottom;
    public bool Intersects(RectF o) => X <= o.Right && o.X <= Right && Y <= o.Bottom && o.Y <= Bottom;

    public RectF Union(RectF o)
    {
        if (IsEmpty) return o;
        if (o.IsEmpty) return this;
        var x = MathF.Min(X, o.X);
        var y = MathF.Min(Y, o.Y);
        return new RectF(x, y, MathF.Max(Right, o.Right) - x, MathF.Max(Bottom, o.Bottom) - y);
    }
}

public enum ShapeKind
{
    Line,
    Rectangle,
    Ellipse,
    Triangle,
    Arrow,
}

public static class InkGeometry
{
    public static RectF Bounds(Stroke s)
    {
        if (s.Points.Count == 0) return default;
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        foreach (var p in s.Points)
        {
            minX = MathF.Min(minX, p.X); minY = MathF.Min(minY, p.Y);
            maxX = MathF.Max(maxX, p.X); maxY = MathF.Max(maxY, p.Y);
        }
        var pad = s.Width;
        return new RectF(minX - pad, minY - pad, maxX - minX + 2 * pad, maxY - minY + 2 * pad);
    }

    public static RectF Bounds(IEnumerable<Stroke> strokes)
    {
        RectF r = default;
        foreach (var s in strokes) r = r.Union(Bounds(s));
        return r;
    }

    /// <summary>Lowest y coordinate used by any stroke (0 if none).</summary>
    public static float MaxY(IEnumerable<Stroke> strokes)
    {
        float max = 0;
        foreach (var s in strokes)
            foreach (var p in s.Points)
                max = MathF.Max(max, p.Y + s.Width);
        return max;
    }

    public static float DistanceToSegment(float px, float py, StrokePoint a, StrokePoint b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var len2 = dx * dx + dy * dy;
        float t = len2 <= 1e-6f ? 0 : Math.Clamp(((px - a.X) * dx + (py - a.Y) * dy) / len2, 0, 1);
        var cx = a.X + t * dx - px;
        var cy = a.Y + t * dy - py;
        return MathF.Sqrt(cx * cx + cy * cy);
    }

    /// <summary>True if a circle at (x,y) with the given radius touches the stroke.</summary>
    public static bool HitTest(Stroke s, float x, float y, float radius)
    {
        if (s.Points.Count == 0) return false;
        var r = radius + s.Width / 2f;
        if (!Bounds(s).Inflate(radius).Contains(x, y)) return false;
        if (s.Points.Count == 1)
        {
            var p = s.Points[0];
            return MathF.Sqrt((p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y)) <= r;
        }
        for (int i = 1; i < s.Points.Count; i++)
            if (DistanceToSegment(x, y, s.Points[i - 1], s.Points[i]) <= r)
                return true;
        return false;
    }

    /// <summary>Even-odd point in polygon test.</summary>
    public static bool PointInPolygon(IReadOnlyList<StrokePoint> poly, float x, float y)
    {
        bool inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            var a = poly[i];
            var b = poly[j];
            if ((a.Y > y) != (b.Y > y) && x < (b.X - a.X) * (y - a.Y) / (b.Y - a.Y + 1e-9f) + a.X)
                inside = !inside;
        }
        return inside;
    }

    /// <summary>A stroke counts as lassoed when most of its points are inside the lasso polygon.</summary>
    public static bool IsInLasso(Stroke s, IReadOnlyList<StrokePoint> lasso, double threshold = 0.6)
    {
        if (lasso.Count < 3 || s.Points.Count == 0) return false;
        int inside = s.Points.Count(p => PointInPolygon(lasso, p.X, p.Y));
        return inside >= Math.Max(1, s.Points.Count * threshold);
    }

    /// <summary>True when at least <paramref name="threshold"/> of the stroke's points lie inside <paramref name="r"/>.</summary>
    public static bool IsMostlyInside(Stroke s, RectF r, double threshold = 0.5)
    {
        if (s.Points.Count == 0) return false;
        int inside = s.Points.Count(p => r.Contains(p.X, p.Y));
        return inside >= Math.Max(1, s.Points.Count * threshold);
    }

    public static void Translate(Stroke s, float dx, float dy)
    {
        for (int i = 0; i < s.Points.Count; i++)
        {
            var p = s.Points[i];
            s.Points[i] = p with { X = p.X + dx, Y = p.Y + dy };
        }
    }

    /// <summary>
    /// Sets <paramref name="target"/>'s points to <paramref name="source"/> scaled by (sx, sy) around (ax, ay).
    /// Used by the selection's resize handles (source is the snapshot taken when the drag began).
    /// </summary>
    public static void ScaleFrom(Stroke target, IReadOnlyList<StrokePoint> source, float ax, float ay, float sx, float sy)
    {
        var pts = new List<StrokePoint>(source.Count);
        foreach (var p in source) pts.Add(p with { X = ax + (p.X - ax) * sx, Y = ay + (p.Y - ay) * sy });
        target.Points = pts;
    }

    /// <summary>
    /// Sets <paramref name="target"/>'s points to <paramref name="source"/> rotated by <paramref name="radians"/>
    /// (clockwise on screen) around (cx, cy). Used by the selection's rotate handle.
    /// </summary>
    public static void RotateFrom(Stroke target, IReadOnlyList<StrokePoint> source, float cx, float cy, float radians)
    {
        float cos = MathF.Cos(radians), sin = MathF.Sin(radians);
        var pts = new List<StrokePoint>(source.Count);
        foreach (var p in source)
        {
            float dx = p.X - cx, dy = p.Y - cy;
            pts.Add(p with { X = cx + dx * cos - dy * sin, Y = cy + dx * sin + dy * cos });
        }
        target.Points = pts;
    }

    /// <summary>(x, y) turned by <paramref name="radians"/> around the origin (clockwise on screen).</summary>
    public static (float X, float Y) Rotate(float x, float y, float radians)
    {
        float cos = MathF.Cos(radians), sin = MathF.Sin(radians);
        return (x * cos - y * sin, x * sin + y * cos);
    }

    /// <summary>
    /// Like <see cref="ScaleFrom"/>, but along axes turned by <paramref name="radians"/>: how a rotated selection's
    /// frame resizes along its own edges. With an angle of 0 it is exactly ScaleFrom.
    /// </summary>
    public static void ScaleFromRotated(Stroke target, IReadOnlyList<StrokePoint> source, float ax, float ay,
        float sx, float sy, float radians)
    {
        var pts = new List<StrokePoint>(source.Count);
        foreach (var p in source)
        {
            var (ux, uy) = Rotate(p.X - ax, p.Y - ay, -radians);
            var (wx, wy) = Rotate(ux * sx, uy * sy, radians);
            pts.Add(p with { X = ax + wx, Y = ay + wy });
        }
        target.Points = pts;
    }

    /// <summary>Snaps an angle to the nearest multiple of 15° when it is within <paramref name="tolerance"/> of it.</summary>
    public static float SnapAngle(float radians, float tolerance = 0.06f)
    {
        const float step = MathF.PI / 12;
        var nearest = MathF.Round(radians / step) * step;
        return MathF.Abs(radians - nearest) <= tolerance ? nearest : radians;
    }

    /// <summary>Height a drawing area is trimmed to: <paramref name="margin"/> below the lowest stroke, never below <paramref name="minimum"/>.</summary>
    public static double TrimmedHeight(IEnumerable<Stroke> strokes, double margin, double minimum = 80)
    {
        var any = strokes.Any(s => s.Points.Count > 0);
        return any ? Math.Max(minimum, MaxY(strokes) + margin) : minimum;
    }

    /// <summary>Highest y coordinate used by any stroke, including its width (null if there is no ink).</summary>
    public static float? MinY(IEnumerable<Stroke> strokes)
    {
        float? min = null;
        foreach (var s in strokes)
            foreach (var p in s.Points)
                min = MathF.Min(min ?? float.MaxValue, p.Y - s.Width);
        return min;
    }

    /// <summary>
    /// How far to shift all strokes up so that <paramref name="margin"/> of empty space is left above the topmost one.
    /// Never negative: ink that is already close to the top is not pushed down.
    /// </summary>
    public static float TopTrimOffset(IEnumerable<Stroke> strokes, double margin)
    {
        var top = MinY(strokes);
        return top is null ? 0 : MathF.Max(0, top.Value - (float)margin);
    }

    /// <summary>True when any point of the stroke lies inside <paramref name="r"/>: the stroke touches the area at least partly.</summary>
    public static bool Overlaps(Stroke s, RectF r) => s.Points.Any(p => r.Contains(p.X, p.Y));

    /// <summary>
    /// Plans trimming a drawing area. <paramref name="own"/> is the area's ink and <paramref name="adopted"/> is ink that
    /// sits partly inside the area (e.g. write-over-text ink crossing its edge), both in area coordinates. Both are kept
    /// whole: the usual <paramref name="margin"/> is left above and below the ink, and when adopted ink reaches above the
    /// area's top the offset goes negative (all ink moves down) just far enough for that ink to fit.
    /// Returns how far to shift all ink up, and the new height (measured after that shift).
    /// With <paramref name="canMoveInk"/> false (an area with a background) the offset is always 0.
    /// </summary>
    public static (float Offset, double Height) PlanTrim(IReadOnlyCollection<Stroke> own, IReadOnlyCollection<Stroke> adopted,
        double margin, bool canMoveInk = true, double minimum = 80)
    {
        var all = own.Concat(adopted).ToList();
        float offset = 0;
        if (canMoveInk)
        {
            offset = TopTrimOffset(all, margin);
            if (MinY(adopted) is { } adoptedTop && adoptedTop < offset) offset = adoptedTop;
        }
        var height = all.Any(s => s.Points.Count > 0) ? Math.Max(minimum, MaxY(all) - offset + margin) : minimum;
        return (offset, height);
    }

    /// <summary>Freehand writing (pressure strokes), as opposed to shapes, straight lines and highlights.</summary>
    public static bool IsHandwriting(Stroke s) => !s.Uniform && s.Tool != StrokeTool.Highlighter;

    /// <summary>How close (degrees) a line must be to horizontal, vertical or 45° before it snaps there.</summary>
    public const float LineSnapDegrees = 6f;

    /// <summary>
    /// Snaps the end of a line from (x1,y1) to the nearest multiple of 45° when it is within
    /// <see cref="LineSnapDegrees"/> of it, keeping the line's length. Otherwise returns the end unchanged.
    /// </summary>
    public static (float X, float Y) SnapLineEnd(float x1, float y1, float x2, float y2, float toleranceDegrees = LineSnapDegrees)
    {
        float dx = x2 - x1, dy = y2 - y1;
        var len = MathF.Sqrt(dx * dx + dy * dy);
        if (len < 1e-3f) return (x2, y2);
        var step = MathF.PI / 4;
        var ang = MathF.Atan2(dy, dx);
        var snapped = MathF.Round(ang / step) * step;
        if (MathF.Abs(ang - snapped) > toleranceDegrees * MathF.PI / 180) return (x2, y2);
        // Exact axis values for 0/90/180/270 so the line is pixel-straight.
        var cos = MathF.Round(MathF.Cos(snapped), 6);
        var sin = MathF.Round(MathF.Sin(snapped), 6);
        return (x1 + len * cos, y1 + len * sin);
    }

    /// <summary>Builds the point list for a shape dragged from (x1,y1) to (x2,y2).</summary>
    public static List<StrokePoint> Shape(ShapeKind kind, float x1, float y1, float x2, float y2)
    {
        var r = RectF.FromPoints(x1, y1, x2, y2);
        var pts = new List<StrokePoint>();
        switch (kind)
        {
            case ShapeKind.Line:
                pts.Add(new(x1, y1)); pts.Add(new(x2, y2));
                break;
            case ShapeKind.Rectangle:
                pts.Add(new(r.X, r.Y)); pts.Add(new(r.Right, r.Y)); pts.Add(new(r.Right, r.Bottom));
                pts.Add(new(r.X, r.Bottom)); pts.Add(new(r.X, r.Y));
                break;
            case ShapeKind.Triangle:
                pts.Add(new(r.X + r.Width / 2, r.Y)); pts.Add(new(r.Right, r.Bottom));
                pts.Add(new(r.X, r.Bottom)); pts.Add(new(r.X + r.Width / 2, r.Y));
                break;
            case ShapeKind.Ellipse:
                {
                    const int n = 64;
                    float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
                    for (int i = 0; i <= n; i++)
                    {
                        var a = i * MathF.Tau / n;
                        pts.Add(new(cx + MathF.Cos(a) * r.Width / 2, cy + MathF.Sin(a) * r.Height / 2));
                    }
                    break;
                }
            case ShapeKind.Arrow:
                {
                    pts.Add(new(x1, y1)); pts.Add(new(x2, y2));
                    var ang = MathF.Atan2(y2 - y1, x2 - x1);
                    var len = MathF.Min(18, MathF.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1)) * 0.35f);
                    const float spread = 0.45f;
                    pts.Add(new(x2 - len * MathF.Cos(ang - spread), y2 - len * MathF.Sin(ang - spread)));
                    pts.Add(new(x2, y2));
                    pts.Add(new(x2 - len * MathF.Cos(ang + spread), y2 - len * MathF.Sin(ang + spread)));
                    break;
                }
        }
        return pts;
    }

    /// <summary>Drops points closer than <paramref name="minDistance"/> to the previous kept point (keeps the last point).</summary>
    public static List<StrokePoint> Simplify(IReadOnlyList<StrokePoint> pts, float minDistance = 0.75f)
    {
        var result = new List<StrokePoint>(pts.Count);
        foreach (var p in pts)
        {
            if (result.Count == 0) { result.Add(p); continue; }
            var last = result[^1];
            var dx = p.X - last.X; var dy = p.Y - last.Y;
            if (dx * dx + dy * dy >= minDistance * minDistance) result.Add(p);
        }
        if (pts.Count > 1 && !result[^1].Equals(pts[^1])) result.Add(pts[^1]);
        return result;
    }

    /// <summary>
    /// Where to put a floating menu (top-left corner) so it never covers <paramref name="keepOut"/>, the selection
    /// frame plus its handles' grab zones. Tries below, above, right, then left of it, each fully inside the
    /// view; when none fits (a selection bigger than the screen), uses the roomier of below and above.
    /// </summary>
    public static (float X, float Y) PlaceMenuOutside(RectF keepOut, float menuWidth, float menuHeight,
        float viewWidth, float viewHeight, float margin = 8)
    {
        float ClampX(float x) => MathF.Max(margin, MathF.Min(x, viewWidth - menuWidth - margin));
        float ClampY(float y) => MathF.Max(margin, MathF.Min(y, viewHeight - menuHeight - margin));
        var centeredX = ClampX(keepOut.X + keepOut.Width / 2 - menuWidth / 2);
        var centeredY = ClampY(keepOut.Y + keepOut.Height / 2 - menuHeight / 2);

        var below = keepOut.Bottom + margin;
        if (below + menuHeight <= viewHeight - margin) return (centeredX, below);
        var above = keepOut.Y - margin - menuHeight;
        if (above >= margin) return (centeredX, above);
        var right = keepOut.Right + margin;
        if (right + menuWidth <= viewWidth - margin) return (right, centeredY);
        var left = keepOut.X - margin - menuWidth;
        if (left >= margin) return (left, centeredY);

        // Nothing fits outside: some handles are off screen anyway. Pick the side with more room.
        return viewHeight - keepOut.Bottom >= keepOut.Y
            ? (centeredX, MathF.Min(below, viewHeight - menuHeight - margin))
            : (centeredX, MathF.Max(above, margin));
    }
}
