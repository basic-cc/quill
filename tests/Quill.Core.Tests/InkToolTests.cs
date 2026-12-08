using Quill.Core.Ink;
using Quill.Core.Model;

namespace Quill.Core.Tests;

public sealed class InkToolTests
{
    [Fact]
    public void DarkModeFlipsDarkInkOnly()
    {
        // Black shows as near-white, alpha is kept.
        var black = InkTheme.ForDarkBackground(0xFF000000);
        Assert.Equal(0xFFu, black >> 24);
        Assert.True(((black >> 16) & 0xFF) > 230);
        Assert.Equal(0x80u, InkTheme.ForDarkBackground(0x80000000) >> 24);

        // Bright colours are untouched.
        Assert.Equal(0xFF1F5FE0u, InkTheme.ForDarkBackground(0xFF1F5FE0));
        Assert.Equal(0xFFE02020u, InkTheme.ForDarkBackground(0xFFE02020));
        Assert.Equal(0xFFFFE600u, InkTheme.ForDarkBackground(0xFFFFE600));

        // Navy keeps its hue: blue stays the strongest channel.
        var navy = InkTheme.ForDarkBackground(0xFF101040);
        Assert.True((navy & 0xFF) > ((navy >> 16) & 0xFF));
        Assert.True((navy & 0xFF) > 0xB0);
    }

    [Fact]
    public void LinesSnapToHorizontalVerticalAndDiagonal()
    {
        // 3° off horizontal snaps flat, keeping the length.
        var (x, y) = InkGeometry.SnapLineEnd(10, 10, 10 + 100 * MathF.Cos(0.0524f), 10 + 100 * MathF.Sin(0.0524f));
        Assert.Equal(10f, y);
        Assert.Equal(110f, x, 3);

        // Nearly vertical, drawn upwards.
        (x, y) = InkGeometry.SnapLineEnd(0, 0, 4, -80);
        Assert.Equal(0f, x);
        Assert.True(y < -79);

        // Close to 45° lands on the exact diagonal.
        (x, y) = InkGeometry.SnapLineEnd(0, 0, 50, 46);
        Assert.Equal(x, y, 3);

        // Clearly angled lines (20°, 30°) are left alone.
        Assert.Equal((100f, 36f), InkGeometry.SnapLineEnd(0, 0, 100, 36));
        Assert.Equal((-50f, 29f), InkGeometry.SnapLineEnd(0, 0, -50, 29));

        // A zero-length line is unchanged.
        Assert.Equal((5f, 5f), InkGeometry.SnapLineEnd(5, 5, 5, 5));
    }

    [Fact]
    public void ScaleFromAnchorsTheOppositeCorner()
    {
        var src = new List<StrokePoint> { new(10, 10, 0.3f), new(30, 50, 0.7f) };
        var s = new Stroke();
        InkGeometry.ScaleFrom(s, src, 10, 10, 2, 0.5f);
        Assert.Equal(new StrokePoint(10, 10, 0.3f), s.Points[0]);
        Assert.Equal(new StrokePoint(50, 30, 0.7f), s.Points[1]);
        Assert.Equal(30, src[1].X); // the snapshot is not modified
    }

    [Fact]
    public void TrimmedHeightKeepsMarginBelowLastStroke()
    {
        var strokes = new List<Stroke> { new() { Width = 2, Points = { new(0, 100), new(10, 300) } } };
        Assert.Equal(302 + 48, InkGeometry.TrimmedHeight(strokes, 48), 3);
        Assert.Equal(80, InkGeometry.TrimmedHeight(new List<Stroke>(), 48));
        Assert.Equal(80, InkGeometry.TrimmedHeight(new List<Stroke> { new() { Points = { new(0, 5) } } }, 10));
    }

    [Fact]
    public void TopTrimOffsetLeavesMarginAboveFirstStroke()
    {
        var strokes = new List<Stroke>
        {
            new() { Width = 2, Points = { new(0, 200), new(10, 260) } },
            new() { Width = 4, Points = { new(5, 150), new(20, 400) } },
        };
        // Topmost ink is at 150 - 4 = 146; keep 48 above it.
        Assert.Equal(146 - 48, InkGeometry.TopTrimOffset(strokes, 48), 3);
        Assert.Equal(146f, InkGeometry.MinY(strokes)!.Value, 3);

        // Ink already near the top is never pushed down.
        Assert.Equal(0, InkGeometry.TopTrimOffset(new List<Stroke> { new() { Width = 2, Points = { new(0, 10) } } }, 48));
        Assert.Equal(0, InkGeometry.TopTrimOffset(new List<Stroke>(), 48));
        Assert.Null(InkGeometry.MinY(new List<Stroke> { new() }));

        // Shifting by the offset then trimming the bottom leaves the margin on both sides.
        var dy = InkGeometry.TopTrimOffset(strokes, 48);
        foreach (var s in strokes) InkGeometry.Translate(s, 0, -dy);
        Assert.Equal(48f, InkGeometry.MinY(strokes)!.Value, 3);
        Assert.Equal(404 - dy + 48, InkGeometry.TrimmedHeight(strokes, 48), 3);
    }

    [Fact]
    public void OverlapsWhenAnyPointIsInside()
    {
        var area = new RectF(0, 100, 500, 200);
        Assert.True(InkGeometry.Overlaps(new Stroke { Points = { new(10, 50), new(10, 150) } }, area));
        Assert.False(InkGeometry.Overlaps(new Stroke { Points = { new(10, 20), new(10, 80) } }, area));
        Assert.False(InkGeometry.Overlaps(new Stroke(), area));
    }

    [Fact]
    public void PlanTrimWithoutAdoptedInkMatchesPlainTrim()
    {
        var own = new List<Stroke> { new() { Width = 2, Points = { new(0, 200), new(10, 300) } } };
        var (dy, h) = InkGeometry.PlanTrim(own, new List<Stroke>(), 48);
        Assert.Equal(InkGeometry.TopTrimOffset(own, 48), dy, 3);
        Assert.Equal(InkGeometry.TrimmedHeight(own, 48) - dy, h, 3);
    }

    [Fact]
    public void PlanTrimKeepsInkCrossingTheBottomWhole()
    {
        // Area ink ends at 202; write-over-text ink starts inside and runs on to 452, below the area's old bottom.
        var own = new List<Stroke> { new() { Width = 2, Points = { new(0, 150), new(10, 200) } } };
        var crossing = new List<Stroke> { new() { Width = 2, Points = { new(0, 180), new(10, 450) } } };
        var (dy, h) = InkGeometry.PlanTrim(own, crossing, 48);
        Assert.Equal(148 - 48, dy, 3);
        Assert.Equal(452 - dy + 48, h, 3); // the bottom of the crossing ink is inside the trimmed area
    }

    [Fact]
    public void PlanTrimMovesInkDownJustEnoughForInkCrossingTheTop()
    {
        // Write-over-text ink starts 30 above the area's top (y = -32 with its width) and ends inside it.
        var own = new List<Stroke> { new() { Width = 2, Points = { new(0, 150), new(10, 200) } } };
        var crossing = new List<Stroke> { new() { Width = 2, Points = { new(0, -30), new(10, 60) } } };
        var (dy, h) = InkGeometry.PlanTrim(own, crossing, 48);
        Assert.Equal(-32, dy, 3);          // everything moves down 32, so the crossing ink's top lands on the area's top
        Assert.Equal(202 + 32 + 48, h, 3);

        // An area with a background never moves its ink.
        var (dy2, h2) = InkGeometry.PlanTrim(own, new List<Stroke>(), 48, canMoveInk: false);
        Assert.Equal(0, dy2);
        Assert.Equal(202 + 48, h2, 3);
    }

    [Fact]
    public void EaseOutCubicRunsFromZeroToOneAndFrontLoads()
    {
        Assert.Equal(0, Motion.EaseOutCubic(0), 6);
        Assert.Equal(1, Motion.EaseOutCubic(1), 6);
        Assert.Equal(1, Motion.EaseOutCubic(2), 6);
        Assert.Equal(0, Motion.EaseOutCubic(-1), 6);
        Assert.True(Motion.EaseOutCubic(0.5) > 0.8);
    }

    [Fact]
    public void IsMostlyInsideNeedsHalfThePoints()
    {
        var area = new RectF(0, 100, 800, 200); // y 100..300
        Assert.True(InkGeometry.IsMostlyInside(new Stroke { Points = { new(10, 150), new(20, 160), new(30, 400) } }, area));
        Assert.True(InkGeometry.IsMostlyInside(new Stroke { Points = { new(10, 150), new(30, 400) } }, area));
        Assert.False(InkGeometry.IsMostlyInside(new Stroke { Points = { new(10, 50), new(20, 60), new(30, 150) } }, area));
        Assert.False(InkGeometry.IsMostlyInside(new Stroke(), area));
    }

    [Fact]
    public void ShapeFillRoundTripsAndOnlyClosedShapesFill()
    {
        var rect = new Stroke { Color = 0xFF000000, Fill = 0x40808080, Uniform = true, Points = InkGeometry.Shape(ShapeKind.Rectangle, 0, 0, 40, 20) };
        Assert.True(rect.IsClosedShape);
        Assert.False(new Stroke { Points = InkGeometry.Shape(ShapeKind.Line, 0, 0, 40, 20) }.IsClosedShape);

        var back = Quill.Core.Storage.StrokeSerializer.Deserialize(Quill.Core.Storage.StrokeSerializer.Serialize(new List<Stroke> { rect, new() { Points = { new(1, 1) } } }));
        Assert.Equal(0x40808080u, back[0].Fill);
        Assert.Equal(0u, back[1].Fill);
        Assert.Equal(0x40808080u, rect.Clone().Fill);
        Assert.Contains("<polygon", Quill.Core.Export.SvgInk.Render(new List<Stroke> { rect }, 100, 100));
    }

    [Fact]
    public void OnlyFreehandStrokesCountAsHandwriting()
    {
        Assert.True(InkGeometry.IsHandwriting(new Stroke { Tool = StrokeTool.Pen }));
        Assert.True(InkGeometry.IsHandwriting(new Stroke { Tool = StrokeTool.Pencil }));
        Assert.False(InkGeometry.IsHandwriting(new Stroke { Tool = StrokeTool.Pen, Uniform = true })); // shapes and lines
        Assert.False(InkGeometry.IsHandwriting(new Stroke { Tool = StrokeTool.Highlighter }));
    }

    [Fact]
    public void SelectionMenuNeverCoversTheHandles()
    {
        const float menuW = 300, menuH = 120, viewW = 1200, viewH = 800;
        bool Overlaps(RectF keep, (float X, float Y) at) =>
            at.X < keep.Right && at.X + menuW > keep.X && at.Y < keep.Bottom && at.Y + menuH > keep.Y;

        // Room below: the menu goes under the selection, centred on it.
        var keep = new RectF(400, 100, 200, 150);
        var at = InkGeometry.PlaceMenuOutside(keep, menuW, menuH, viewW, viewH);
        Assert.False(Overlaps(keep, at));
        Assert.True(at.Y >= keep.Bottom);
        Assert.Equal(350f, at.X);

        // Near the bottom of the screen: above instead.
        keep = new RectF(400, 600, 200, 150);
        at = InkGeometry.PlaceMenuOutside(keep, menuW, menuH, viewW, viewH);
        Assert.False(Overlaps(keep, at));
        Assert.True(at.Y + menuH <= keep.Y);

        // Tall selection filling the height: beside it.
        keep = new RectF(100, 20, 300, 760);
        at = InkGeometry.PlaceMenuOutside(keep, menuW, menuH, viewW, viewH);
        Assert.False(Overlaps(keep, at));
        Assert.True(at.X >= keep.Right);

        // Tall selection at the right edge: to its left.
        keep = new RectF(800, 20, 380, 760);
        at = InkGeometry.PlaceMenuOutside(keep, menuW, menuH, viewW, viewH);
        Assert.False(Overlaps(keep, at));
        Assert.True(at.X + menuW <= keep.X);

        // Selection near the left edge: the menu is clamped on screen, still clear of the handles.
        keep = new RectF(-50, 100, 120, 100);
        at = InkGeometry.PlaceMenuOutside(keep, menuW, menuH, viewW, viewH);
        Assert.False(Overlaps(keep, at));
        Assert.True(at.X >= 0);
    }

    [Fact]
    public void RotateFromTurnsAroundTheCentre()
    {
        var src = new List<StrokePoint> { new(10, 0), new(0, 10) };
        var s = new Stroke { Points = new List<StrokePoint>(src) };
        InkGeometry.RotateFrom(s, src, 0, 0, MathF.PI / 2); // a quarter turn clockwise (y points down)
        Assert.Equal(0, s.Points[0].X, 3);
        Assert.Equal(10, s.Points[0].Y, 3);
        Assert.Equal(-10, s.Points[1].X, 3);
        Assert.Equal(0, s.Points[1].Y, 3);
        Assert.Equal(10, src[0].X); // the snapshot is untouched

        Assert.Equal(MathF.PI / 4, InkGeometry.SnapAngle(MathF.PI / 4 + 0.03f), 4);
        Assert.Equal(0.35f, InkGeometry.SnapAngle(0.35f), 4);
    }

    [Fact]
    public void ScaleFromRotatedStretchesAlongTheTurnedAxes()
    {
        // A point 10 along a 90° turned x axis (that is, straight down) doubles along that axis only.
        var src = new List<StrokePoint> { new(0, 10), new(-5, 0) };
        var s = new Stroke { Points = new List<StrokePoint>(src) };
        InkGeometry.ScaleFromRotated(s, src, 0, 0, 2, 1, MathF.PI / 2);
        Assert.Equal(0, s.Points[0].X, 3);
        Assert.Equal(20, s.Points[0].Y, 3);
        Assert.Equal(-5, s.Points[1].X, 3); // on the turned y axis: unchanged
        Assert.Equal(0, s.Points[1].Y, 3);

        // Angle 0 is plain ScaleFrom.
        var t = new Stroke();
        InkGeometry.ScaleFromRotated(t, src, 0, 0, 2, 3, 0);
        Assert.Equal(0, t.Points[0].X, 3);
        Assert.Equal(30, t.Points[0].Y, 3);
        Assert.Equal(-10, t.Points[1].X, 3);
    }
}
