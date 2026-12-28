using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Quill.Core.Navigation;
using Windows.Foundation;

namespace Quill.App.Controls;

/// <summary>
/// The page picker at the window's left edge: a big wheel whose hub is off screen, so only part of its right side shows.
/// The open page is the highlighted slice in the middle, its neighbours fan out above and below, and the gap where
/// another folder starts carries its name (the notebook's at either end). The page being scrolled to fills with colour.
/// It turns with the mouse wheel or by dragging it, and a click on a slice picks that page. It fades away after a moment,
/// unless the pointer is on it.
///
/// The turning and filling run on the compositor, at the screen's own pace, so they stay smooth while this thread opens
/// a page. A flip leaves the slices where they are on the wheel and turns it on: only the page that was open, the one
/// that is now, and those coming into reach are drawn again.
/// </summary>
public sealed class PageWheel : Canvas
{
    /// <summary>Pages shown on each side of the open one. The outermost are off screen until the wheel turns.</summary>
    public const int Reach = 4;

    private const double Outer = 400, Inner = 190, HubX = -150;
    /// <summary>Movement in mouse wheel units per pixel dragged: about one slice of the wheel flips one page.</summary>
    private const double DragScale = PageFlip.PageStep / 110.0;
    /// <summary>A press that moves less than this is a click.</summary>
    private const double ClickSlop = 6;
    private const double SliceAngle = 22, FolderGap = 14;
    /// <summary>Half of what is drawn of a slice, in degrees: a thin gap stays between two.</summary>
    private const double HalfSlice = SliceAngle / 2 - 0.7;
    /// <summary>Window height the wheel needs at full size; it shrinks to fit below that.</summary>
    private const double FullHeight = 800;

    /// <summary>How long the wheel takes to catch up with the scrolling.</summary>
    private static readonly TimeSpan TurnTime = TimeSpan.FromMilliseconds(260);

    private readonly Canvas _dial;
    private readonly Canvas _rotor = new() { IsHitTestVisible = false };
    private readonly Visual _turn;
    /// <summary>"Fill": how far along the pages the colour is, counted in flips since the wheel appeared.</summary>
    private readonly CompositionPropertySet _state;
    private readonly CompositionEasingFunction _ease;
    private readonly ScaleTransform _scale = new();
    private readonly DispatcherQueueTimer _hide;
    private IReadOnlyList<PageFlip.Slice> _slices = Array.Empty<PageFlip.Slice>();
    private readonly Dictionary<int, SliceView> _views = new();
    private readonly Dictionary<(int Angle, string Title, string? Above), Canvas> _gaps = new();
    /// <summary>Where the open page is on the wheel, in degrees and in flips since the wheel appeared.</summary>
    private double _openAngle;
    private int _openIndex;
    /// <summary>What the wheel is turning to: the angle that comes to the middle, and how far the colour gets.</summary>
    private double _angle, _fill;
    private bool _over, _dragging;
    private (double Y, PageFlip.Slice? Slice)? _press;
    /// <summary>Where the pointer is over the wheel, and the slice under it.</summary>
    private Point? _pointer;
    private SliceView? _hovered;

    /// <summary>A page drawn on the wheel, at a fixed angle.</summary>
    private sealed record SliceView(PageFlip.Slice Slice, double Angle, bool Open, Canvas Element, UIElement? Hover);

    /// <summary>A slice was clicked.</summary>
    public event Action<PageFlip.Slice>? PageChosen;
    /// <summary>The wheel was dragged this far, in mouse wheel units (positive towards the next page).</summary>
    public event Action<int>? Dragged;
    public event Action? DragEnded;

    public PageWheel()
    {
        // No size of its own: everything is drawn around the hub, and a Canvas doesn't clip.
        Width = Height = 0;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
        Opacity = 0;
        OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(150) };
        // WinUI refuses a RenderTransform beside a transition, so the scaling sits on a canvas inside.
        _dial = new Canvas { RenderTransform = _scale };
        Children.Add(_dial);

        const double back = Outer + 26;
        var disc = new Ellipse
        {
            Width = back * 2, Height = back * 2, Opacity = 0.7,
            Fill = Palette.Get("LayerSolidBrush"), Stroke = Palette.Get("CardStrokeColorDefaultBrush"), StrokeThickness = 1,
        };
        SetLeft(disc, HubX - back);
        SetTop(disc, -back);
        _dial.Children.Add(disc);
        SetLeft(_rotor, HubX);
        _dial.Children.Add(_rotor);
        _turn = ElementCompositionPreview.GetElementVisual(_rotor);
        _state = _turn.Compositor.CreatePropertySet();
        _state.InsertScalar("Fill", 0);
        _ease = _turn.Compositor.CreateCubicBezierEasingFunction(new Vector2(0.215f, 0.61f), new Vector2(0.355f, 1));

        _hide = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _hide.IsRepeating = false;
        _hide.Tick += (_, _) =>
        {
            if (_over || _press is not null)
            {
                if (_press is null) Settle();
                else _hide.Start();
            }
            else if (Opacity > 0)
            {
                Opacity = 0;
                IsHitTestVisible = false;
                TurnTo(_openAngle, _openIndex);
                _hide.Interval = TimeSpan.FromMilliseconds(200);
                _hide.Start();
            }
            else Dismiss();
        };
        // The slices are drawn in the colours of the moment.
        Palette.Changed += Dismiss;

        ManipulationMode = ManipulationModes.None;
        PointerEntered += (_, _) => _over = true;
        PointerExited += (_, _) => { _over = false; _pointer = null; ShowHover(); };
        PointerPressed += OnPressed;
        PointerMoved += OnMoved;
        PointerReleased += OnReleased;
        PointerCaptureLost += (_, _) => EndPress();
    }

    // ------------------------------------------------------------------ dragging and clicking

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        var at = e.GetCurrentPoint(null);
        if (_press is not null || !at.Properties.IsLeftButtonPressed || !CapturePointer(e.Pointer)) return;
        e.Handled = true;
        _press = (at.Position.Y, ViewAt(e.GetCurrentPoint(_dial).Position)?.Slice);
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        _pointer = e.GetCurrentPoint(_dial).Position;
        ShowHover();
        if (_press is not { } press) return;
        var y = e.GetCurrentPoint(null).Position.Y;
        if (!_dragging && Math.Abs(y - press.Y) < ClickSlop) return;
        _dragging = true;
        var delta = (int)((press.Y - y) * DragScale);
        if (delta == 0) return; // too small to count yet: keep measuring from the same spot
        _press = (y, null);
        Dragged?.Invoke(delta);
    }

    private void OnReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_press is null) return;
        OnMoved(sender, e); // a quick drag while this thread was busy can end without a move of its own
        var chosen = _dragging ? null : _press?.Slice;
        e.Handled = true;
        EndPress();
        ReleasePointerCapture(e.Pointer);
        if (chosen is not null) PageChosen?.Invoke(chosen);
    }

    private void EndPress()
    {
        if (_press is null) return;
        _press = null;
        if (!_dragging) return;
        _dragging = false;
        DragEnded?.Invoke();
    }

    /// <summary>
    /// The slice at a point on the dial. Worked out here because XAML doesn't know how far the compositor has turned the wheel.
    /// </summary>
    private SliceView? ViewAt(Point at)
    {
        var (x, y) = (at.X - HubX, at.Y);
        var radius = Math.Sqrt(x * x + y * y);
        var angle = Math.Atan2(y, x) * 180 / Math.PI + _angle;
        return _views.Values.FirstOrDefault(v => radius >= Inner && radius <= OuterOf(v.Open) && Math.Abs(angle - v.Angle) <= SliceAngle / 2);
    }

    private void ShowHover()
    {
        var on = _pointer is { } at && ViewAt(at) is { Open: false } view ? view : null;
        if (on == _hovered) return;
        if (_hovered?.Hover is { } old) old.Opacity = 0;
        if (on?.Hover is { } now) now.Opacity = 1;
        _hovered = on;
        ProtectedCursor = on is null ? null : InputSystemCursor.Create(InputSystemCursorShape.Hand);
    }

    /// <summary>Turns back to rest on the open page, after a scroll or drag that stopped part-way.</summary>
    public void Settle()
    {
        if (Visibility != Visibility.Visible) return;
        TurnTo(_openAngle, _openIndex);
        Appear();
    }

    /// <summary>Hides it at once.</summary>
    public void Dismiss()
    {
        _hide.Stop();
        Opacity = 0;
        IsHitTestVisible = _over = false;
        Visibility = Visibility.Collapsed;
        _pointer = null;
        ShowHover();
        _slices = Array.Empty<PageFlip.Slice>();
        _views.Clear();
        _gaps.Clear();
        _rotor.Children.Clear();
        _openAngle = _angle = _fill = _openIndex = 0;
        _turn.StopAnimation(nameof(Visual.RotationAngleInDegrees));
        _turn.RotationAngleInDegrees = 0;
        _state.StopAnimation("Fill");
        _state.InsertScalar("Fill", 0);
    }

    public void FitHeight(double available) => _scale.ScaleX = _scale.ScaleY = Math.Clamp(available / FullHeight, 0.4, 1);

    /// <summary>Shows the pages around the open one, part-way turned towards the next.</summary>
    /// <param name="progress">How far the scroll is towards the next page: 0 to 1 forward, 0 to -1 back.</param>
    public void Turn(IReadOnlyList<PageFlip.Slice> slices, double progress)
    {
        if (!_slices.SequenceEqual(slices)) Build(slices);
        var step = Math.Sign(progress);
        // At the notebook's end there is nothing to turn to: it gives a little and springs back when it hides.
        var more = _slices.Any(s => s.Offset == step);
        TurnTo(_openAngle + Math.Abs(progress) * (more ? AngleOf(step) * 0.6 : step * 6), _openIndex + (more ? progress : 0));
        Appear();
    }

    /// <summary>The page <paramref name="step"/> flips away (negative for back) was opened: turns it into the middle.</summary>
    public void Flip(IReadOnlyList<PageFlip.Slice> slices, int step)
    {
        _openAngle += AngleOf(step);
        _openIndex += step;
        Build(slices);
        TurnTo(_openAngle, _openIndex);
        Appear();
    }

    private void Appear()
    {
        Visibility = Visibility.Visible;
        Opacity = 1;
        IsHitTestVisible = true;
        _hide.Stop();
        _hide.Interval = TimeSpan.FromSeconds(1.3);
        _hide.Start();
    }

    /// <summary>Eases the wheel, from wherever it is right now, until <paramref name="angle"/> is in the middle.</summary>
    private void TurnTo(double angle, double fill)
    {
        void Ease(CompositionObject on, string property, double to)
        {
            var move = _turn.Compositor.CreateScalarKeyFrameAnimation();
            move.Duration = TurnTime;
            move.InsertKeyFrame(1, (float)to, _ease);
            on.StartAnimation(property, move);
        }
        if (_angle != angle) Ease(_turn, nameof(Visual.RotationAngleInDegrees), -angle);
        if (_fill != fill) Ease(_state, "Fill", fill);
        (_angle, _fill) = (angle, fill);
        ShowHover();
    }

    // ------------------------------------------------------------------ slices

    /// <summary>Degrees on the wheel from the open page to the one <paramref name="offset"/> flips away.</summary>
    private double AngleOf(int offset)
    {
        var step = Math.Sign(offset);
        double angle = 0;
        var folder = _slices.FirstOrDefault(s => s.Offset == 0)?.FolderId;
        for (var i = step; step != 0 && i != offset + step; i += step)
        {
            var next = _slices.FirstOrDefault(s => s.Offset == i)?.FolderId ?? folder;
            angle += step * (SliceAngle + (next != folder ? FolderGap : 0));
            folder = next;
        }
        return angle;
    }

    private static double OuterOf(bool open) => open ? Outer + 14 : Outer;

    /// <summary>Puts the pages on the wheel around <see cref="_openAngle"/>, keeping those that are already there.</summary>
    private void Build(IReadOnlyList<PageFlip.Slice> slices)
    {
        _slices = slices;
        var here = slices.FirstOrDefault(s => s.Offset == 0)?.FolderId;
        var (oldViews, oldGaps) = (new Dictionary<int, SliceView>(_views), new Dictionary<(int, string, string?), Canvas>(_gaps));
        _views.Clear();
        _gaps.Clear();

        void Gap(double angle, string title, string? above = null)
        {
            angle += _openAngle;
            var key = ((int)Math.Round(angle), title, above);
            if (!oldGaps.Remove(key, out var gap)) _rotor.Children.Add(gap = BuildGap(angle, title, above));
            _gaps[key] = gap;
        }

        PageFlip.Slice? before = null;
        foreach (var s in slices)
        {
            var (index, angle, open) = (_openIndex + s.Offset, _openAngle + AngleOf(s.Offset), s.Offset == 0);
            if (oldViews.TryGetValue(index, out var view) && view.Open == open && Math.Abs(view.Angle - angle) < 0.01 && view.Slice with { Offset = s.Offset } == s)
            {
                oldViews.Remove(index);
                view = view with { Slice = s };
            }
            else
            {
                view = BuildSlice(s, index, angle);
                _rotor.Children.Add(view.Element);
            }
            view.Element.Opacity = s.FolderId == here ? 1 : 0.8;
            _views[index] = view;

            var gapAngle = AngleOf(s.Offset) - (SliceAngle + FolderGap) / 2;
            if (s.First) Gap(gapAngle, s.Folder, s.Notebook);
            else if (before is not null && before.FolderId != s.FolderId) Gap(gapAngle, s.Folder);
            if (s.Last) Gap(AngleOf(s.Offset) + (SliceAngle + FolderGap) / 2, $"End of {s.Notebook}");
            before = s;
        }
        foreach (var old in oldViews.Values) _rotor.Children.Remove(old.Element);
        foreach (var old in oldGaps.Values) _rotor.Children.Remove(old);
    }

    /// <summary>The name in a gap: the folder that starts below it, under the notebook's name at the notebook's start.</summary>
    private static Canvas BuildGap(double angle, string title, string? above)
    {
        var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        if (above is not null)
            label.Children.Add(new TextBlock { Text = above, Foreground = Palette.TextSecondary, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis });
        label.Children.Add(new TextBlock
        {
            Text = title, Foreground = Palette.TextPrimary, FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        return new Canvas { RenderTransform = new RotateTransform { Angle = angle }, Children = { LabelBox(label) } };
    }

    private static Grid LabelBox(StackPanel label)
    {
        var box = new Grid { Width = Outer - Inner - 34, Height = 64, Children = { label } };
        SetLeft(box, Inner + 20);
        SetTop(box, -32);
        return box;
    }

    private SliceView BuildSlice(PageFlip.Slice s, int index, double angle)
    {
        var open = s.Offset == 0;
        Brush text = open ? new SolidColorBrush(Palette.IsDark ? Microsoft.UI.Colors.Black : Microsoft.UI.Colors.White) : Palette.TextPrimary;
        var slice = new Canvas { RenderTransform = new RotateTransform { Angle = angle } };
        Microsoft.UI.Xaml.Shapes.Path Shape(Brush fill) => new() { Data = Ring(Inner, OuterOf(open), HalfSlice), Fill = fill };
        var back = Shape(Palette.Get("AcrylicInAppFillColorDefaultBrush"));
        back.Stroke = Palette.Get("CardStrokeColorDefaultBrush");
        back.StrokeThickness = open ? 0 : 1;
        slice.Children.Add(back);
        var fill = new Canvas();
        ElementCompositionPreview.SetElementChildVisual(fill, BuildFill(index, open));
        slice.Children.Add(fill);
        UIElement? hover = null;
        if (!open)
        {
            hover = Shape(Palette.Get("AccentSubtleFillBrush"));
            hover.Opacity = 0;
            slice.Children.Add(hover);
        }

        var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        label.Children.Add(new TextBlock
        {
            Text = s.Title, Foreground = text, FontSize = open ? 15 : 13, TextWrapping = TextWrapping.Wrap, MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
            FontWeight = open ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
        });
        if (open) label.Children.Add(new TextBlock { Text = $"{s.Number} of {s.Count}", Foreground = text, Opacity = 0.8, FontSize = 11 });
        slice.Children.Add(LabelBox(label));
        return new SliceView(s, angle, open, slice, hover);
    }

    /// <summary>
    /// A slice's accent colour, which fills it from the hub outwards as "Fill" comes up to the slice's own number and
    /// recedes as it moves on.
    /// </summary>
    private ShapeVisual BuildFill(int index, bool open)
    {
        var compositor = _turn.Compositor;
        var accent = ((SolidColorBrush)Palette.Get("AccentFillColorDefaultBrush")).Color;
        var brush = compositor.CreateLinearGradientBrush();
        (brush.StartPoint, brush.EndPoint) = (new Vector2(0, 0.5f), new Vector2(1, 0.5f));
        void Stop(double alpha, string side)
        {
            var stop = compositor.CreateColorGradientStop(0, WithAlpha(accent, alpha));
            // 0.14 is half the width of the gradient's edge.
            var offset = compositor.CreateExpressionAnimation($"Clamp(-0.14 + Clamp(1 - Abs(state.Fill - index), 0, 1) * 1.28 {side} 0.14, 0, 1)");
            offset.SetReferenceParameter("state", _state);
            offset.SetScalarParameter("index", index);
            brush.ColorStops.Add(stop);
            stop.StartAnimation("Offset", offset);
        }
        Stop(open ? 1 : 0.5, "-");
        Stop(open ? 0.7 : 0, "+");

        var shape = compositor.CreateSpriteShape(open ? _openRing ??= FillRing(true) : _ring ??= FillRing(false));
        shape.FillBrush = brush;
        // A ShapeVisual cuts off what is outside it, so it starts at the slice's top left corner.
        var corner = new Vector2((float)Inner - 20, -(float)Outer / 4);
        shape.Offset = -corner;
        var visual = compositor.CreateShapeVisual();
        visual.Offset = new Vector3(corner, 0);
        visual.Size = new Vector2((float)OuterOf(open) - corner.X, -2 * corner.Y);
        visual.Shapes.Add(shape);
        return visual;
    }

    private CompositionPathGeometry? _ring, _openRing;

    private CompositionPathGeometry FillRing(bool open)
    {
        var (inner, outer) = ((float)Inner, (float)OuterOf(open));
        var (start, sweep) = ((float)(-HalfSlice * Math.PI / 180), (float)(2 * HalfSlice * Math.PI / 180));
        using var path = new CanvasPathBuilder(CanvasDevice.GetSharedDevice());
        path.BeginFigure(inner * MathF.Cos(start), inner * MathF.Sin(start));
        path.AddArc(Vector2.Zero, outer, outer, start, sweep); // with a line from the last point to where it starts
        path.AddArc(Vector2.Zero, inner, inner, start + sweep, -sweep);
        path.EndFigure(CanvasFigureLoop.Closed);
        return _turn.Compositor.CreatePathGeometry(new CompositionPath(CanvasGeometry.CreatePath(path)));
    }

    private static Windows.UI.Color WithAlpha(Windows.UI.Color c, double alpha) => Windows.UI.Color.FromArgb((byte)(alpha * 255), c.R, c.G, c.B);

    /// <summary>A slice of a ring around (0, 0), centred on the direction pointing right.</summary>
    private static PathGeometry Ring(double inner, double outer, double halfAngle)
    {
        Point At(double radius, double degrees)
        {
            var a = degrees * Math.PI / 180;
            return new Point(radius * Math.Cos(a), radius * Math.Sin(a));
        }
        var figure = new PathFigure { StartPoint = At(inner, -halfAngle), IsClosed = true };
        figure.Segments.Add(new LineSegment { Point = At(outer, -halfAngle) });
        figure.Segments.Add(new ArcSegment { Point = At(outer, halfAngle), Size = new Size(outer, outer), SweepDirection = SweepDirection.Clockwise });
        figure.Segments.Add(new LineSegment { Point = At(inner, halfAngle) });
        figure.Segments.Add(new ArcSegment { Point = At(inner, -halfAngle), Size = new Size(inner, inner), SweepDirection = SweepDirection.Counterclockwise });
        return new PathGeometry { Figures = { figure } };
    }
}
