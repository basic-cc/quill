using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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
    /// <summary>Window height the wheel needs at full size; it shrinks to fit below that.</summary>
    private const double FullHeight = 800;

    private readonly Canvas _rotor = new();
    private readonly RotateTransform _turn = new();
    private readonly ScaleTransform _scale = new();
    private readonly DispatcherQueueTimer _hide;
    private IReadOnlyList<PageFlip.Slice> _slices = Array.Empty<PageFlip.Slice>();
    private readonly Dictionary<int, LinearGradientBrush> _fills = new();
    private double _angle, _target;
    /// <summary>How far the slices are filled towards the next page (see <see cref="Turn"/>), and where that is heading.</summary>
    private double _fill, _fillTarget;
    private bool _turning, _over, _dragging;
    private (double Y, PageFlip.Slice? Slice)? _press;
    private TimeSpan _lastFrame;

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
        var dial = new Canvas { RenderTransform = _scale };
        Children.Add(dial);

        const double back = Outer + 26;
        var disc = new Ellipse
        {
            Width = back * 2, Height = back * 2, Opacity = 0.7,
            Fill = Palette.Get("LayerSolidBrush"), Stroke = Palette.Get("CardStrokeColorDefaultBrush"), StrokeThickness = 1,
        };
        SetLeft(disc, HubX - back);
        SetTop(disc, -back);
        dial.Children.Add(disc);
        SetLeft(_rotor, HubX);
        _rotor.RenderTransform = _turn;
        dial.Children.Add(_rotor);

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
                _target = _fillTarget = 0;
                _hide.Interval = TimeSpan.FromMilliseconds(200);
                _hide.Start();
            }
            else Dismiss();
        };
        Unloaded += (_, _) => StopTurning();

        ManipulationMode = ManipulationModes.None;
        PointerEntered += (_, _) => _over = true;
        PointerExited += (_, _) => _over = false;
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
        _press = (at.Position.Y, SliceAt(e.OriginalSource as DependencyObject));
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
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

    private PageFlip.Slice? SliceAt(DependencyObject? d)
    {
        for (; d is not null && d != this; d = VisualTreeHelper.GetParent(d))
            if (d is FrameworkElement { Tag: PageFlip.Slice slice }) return slice;
        return null;
    }

    /// <summary>Turns back to rest on the open page, after a scroll or drag that stopped part-way.</summary>
    public void Settle()
    {
        if (Visibility != Visibility.Visible) return;
        _target = _fillTarget = 0;
        Appear();
    }

    /// <summary>Hides it at once.</summary>
    public void Dismiss()
    {
        _hide.Stop();
        StopTurning();
        _angle = _target = _turn.Angle = _fill = _fillTarget = 0;
        Opacity = 0;
        IsHitTestVisible = _over = false;
        Visibility = Visibility.Collapsed;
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
        _target = -Math.Abs(progress) * (more ? AngleOf(step) * 0.6 : step * 6);
        _fillTarget = more ? progress : 0;
        Appear();
    }

    /// <summary>The page <paramref name="step"/> flips away (negative for back) was opened: turns it into the middle.</summary>
    public void Flip(IReadOnlyList<PageFlip.Slice> slices, int step)
    {
        var from = AngleOf(step);
        Build(slices);
        _angle += from; // the same picture as before, now measured from the new page
        _fill = Math.Abs(step) == 1 ? _fill - step : 0;
        _target = _fillTarget = 0;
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
        _turn.Angle = _angle;
        ShowFill();
        if (_turning) return;
        _turning = true;
        _lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnFrame;
    }

    private void StopTurning()
    {
        if (!_turning) return;
        _turning = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, object e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        var seconds = _lastFrame == TimeSpan.Zero ? 1 / 60.0 : Math.Clamp((now - _lastFrame).TotalSeconds, 0, 0.1);
        _lastFrame = now;
        var ease = 1 - Math.Exp(-seconds * 13);
        _angle += (_target - _angle) * ease;
        _fill += (_fillTarget - _fill) * ease;
        if (Math.Abs(_target - _angle) < 0.05 && Math.Abs(_fillTarget - _fill) < 0.005)
        {
            _angle = _target;
            _fill = _fillTarget;
            StopTurning();
        }
        _turn.Angle = _angle;
        ShowFill();
    }

    /// <summary>
    /// Fills the page being scrolled to with the accent colour, from the hub outwards, while the open page's recedes by
    /// as much.
    /// </summary>
    private void ShowFill()
    {
        const double soft = 0.14; // half the width of the gradient's edge
        var accent = ((SolidColorBrush)Palette.Get("AccentFillColorDefaultBrush")).Color;
        foreach (var (offset, brush) in _fills)
        {
            var open = offset == 0;
            var amount = open ? 1 - Math.Abs(_fill) : Math.Sign(offset) == Math.Sign(_fill) && Math.Abs(offset) == 1 ? Math.Abs(_fill) : 0;
            var edge = -soft + Math.Clamp(amount, 0, 1) * (1 + 2 * soft);
            brush.GradientStops[0].Color = WithAlpha(accent, open ? 1 : 0.5);
            brush.GradientStops[0].Offset = Math.Clamp(edge - soft, 0, 1);
            brush.GradientStops[1].Color = WithAlpha(accent, open ? 0.7 : 0);
            brush.GradientStops[1].Offset = Math.Clamp(edge + soft, 0, 1);
        }
    }

    private static Windows.UI.Color WithAlpha(Windows.UI.Color c, double alpha) => Windows.UI.Color.FromArgb((byte)(alpha * 255), c.R, c.G, c.B);

    // ------------------------------------------------------------------ slices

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

    private void Build(IReadOnlyList<PageFlip.Slice> slices)
    {
        _slices = slices;
        _rotor.Children.Clear();
        ProtectedCursor = null;
        _fills.Clear();
        var here = slices.FirstOrDefault(s => s.Offset == 0)?.FolderId;
        PageFlip.Slice? before = null;
        foreach (var s in slices)
        {
            _rotor.Children.Add(BuildSlice(s, s.FolderId == here));
            var gap = AngleOf(s.Offset) - (SliceAngle + FolderGap) / 2;
            if (s.First) _rotor.Children.Add(BuildGap(gap, s.Folder, s.Notebook));
            else if (before is not null && before.FolderId != s.FolderId) _rotor.Children.Add(BuildGap(gap, s.Folder));
            if (s.Last) _rotor.Children.Add(BuildGap(AngleOf(s.Offset) + (SliceAngle + FolderGap) / 2, $"End of {s.Notebook}"));
            before = s;
        }
    }

    /// <summary>The name in a gap: the folder that starts below it, under the notebook's name at the notebook's start.</summary>
    private static Canvas BuildGap(double angle, string title, string? above = null)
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

    private Canvas BuildSlice(PageFlip.Slice s, bool sameFolder)
    {
        var open = s.Offset == 0;
        Brush text = open ? new SolidColorBrush(Palette.IsDark ? Microsoft.UI.Colors.Black : Microsoft.UI.Colors.White) : Palette.TextPrimary;
        var slice = new Canvas { RenderTransform = new RotateTransform { Angle = AngleOf(s.Offset) }, Opacity = sameFolder ? 1 : 0.8, Tag = s };
        Microsoft.UI.Xaml.Shapes.Path Shape(Brush fill) => new() { Data = Ring(Inner, open ? Outer + 14 : Outer, SliceAngle / 2 - 0.7), Fill = fill };
        var back = Shape(Palette.Get("AcrylicInAppFillColorDefaultBrush"));
        back.Stroke = Palette.Get("CardStrokeColorDefaultBrush");
        back.StrokeThickness = open ? 0 : 1;
        slice.Children.Add(back);
        // From the hub to the rim; ShowFill sets the colours and moves the edge between them.
        var fill = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5), GradientStops = { new GradientStop(), new GradientStop() } };
        _fills[s.Offset] = fill;
        slice.Children.Add(Shape(fill));
        if (!open)
        {
            var hover = Shape(Palette.Get("AccentSubtleFillBrush"));
            hover.Opacity = 0;
            slice.Children.Add(hover);
            slice.PointerEntered += (_, _) => { hover.Opacity = 1; ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.Hand); };
            slice.PointerExited += (_, _) => { hover.Opacity = 0; ProtectedCursor = null; };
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
        return slice;
    }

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
