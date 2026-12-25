using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Quill.Core.Navigation;
using Windows.Foundation;

namespace Quill.App.Controls;

/// <summary>
/// The page picker at the window's left edge: a big wheel whose hub is off screen, so only part of its right side shows.
/// The open page is the highlighted slice in the middle, its neighbours fan out above and below, and a gap marks where
/// another folder starts. It turns with the mouse wheel and fades away after a moment. Display only: it takes no input.
/// </summary>
public sealed class PageWheel : Canvas
{
    /// <summary>Pages shown on each side of the open one. The outermost are off screen until the wheel turns.</summary>
    public const int Reach = 4;

    private const double Outer = 400, Inner = 190, HubX = -150;
    private const double SliceAngle = 22, FolderGap = 8;
    /// <summary>Window height the wheel needs at full size; it shrinks to fit below that.</summary>
    private const double FullHeight = 800;

    private readonly Canvas _rotor = new();
    private readonly RotateTransform _turn = new();
    private readonly ScaleTransform _scale = new();
    private readonly DispatcherQueueTimer _hide;
    private IReadOnlyList<PageFlip.Slice> _slices = Array.Empty<PageFlip.Slice>();
    private double _angle, _target;
    private bool _turning;
    private TimeSpan _lastFrame;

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
            if (Opacity > 0)
            {
                Opacity = 0;
                _target = 0;
                _hide.Interval = TimeSpan.FromMilliseconds(200);
                _hide.Start();
            }
            else Dismiss();
        };
        Unloaded += (_, _) => StopTurning();
    }

    /// <summary>Hides it at once.</summary>
    public void Dismiss()
    {
        _hide.Stop();
        StopTurning();
        _angle = _target = _turn.Angle = 0;
        Opacity = 0;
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
        var to = _slices.Any(s => s.Offset == step) ? AngleOf(step) * 0.6 : step * 6;
        _target = -Math.Abs(progress) * to;
        Appear();
    }

    /// <summary>The page <paramref name="step"/> away (+1 or -1) was opened: turns it into the middle.</summary>
    public void Flip(IReadOnlyList<PageFlip.Slice> slices, int step)
    {
        var from = AngleOf(step);
        Build(slices);
        _angle += from; // the same picture as before, now measured from the new page
        _target = 0;
        Appear();
    }

    private void Appear()
    {
        Visibility = Visibility.Visible;
        Opacity = 1;
        _hide.Stop();
        _hide.Interval = TimeSpan.FromSeconds(1.3);
        _hide.Start();
        _turn.Angle = _angle;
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
        _angle += (_target - _angle) * (1 - Math.Exp(-seconds * 13));
        if (Math.Abs(_target - _angle) < 0.05)
        {
            _angle = _target;
            StopTurning();
        }
        _turn.Angle = _angle;
    }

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
        var here = slices.FirstOrDefault(s => s.Offset == 0)?.FolderId;
        foreach (var s in slices) _rotor.Children.Add(BuildSlice(s, s.FolderId == here));
    }

    private Canvas BuildSlice(PageFlip.Slice s, bool sameFolder)
    {
        var open = s.Offset == 0;
        Brush text = open ? new SolidColorBrush(Palette.IsDark ? Microsoft.UI.Colors.Black : Microsoft.UI.Colors.White) : Palette.TextPrimary;
        var slice = new Canvas { RenderTransform = new RotateTransform { Angle = AngleOf(s.Offset) }, Opacity = sameFolder ? 1 : 0.8 };
        slice.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = Ring(Inner, open ? Outer + 14 : Outer, SliceAngle / 2 - 0.7),
            Fill = Palette.Get(open ? "AccentFillColorDefaultBrush" : "AcrylicInAppFillColorDefaultBrush"),
            Stroke = Palette.Get("CardStrokeColorDefaultBrush"), StrokeThickness = open ? 0 : 1,
        });

        var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        label.Children.Add(new TextBlock
        {
            Text = s.Title, Foreground = text, FontSize = open ? 15 : 13, TextWrapping = TextWrapping.Wrap, MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
            FontWeight = open ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
        });
        if (open || !sameFolder)
            label.Children.Add(new TextBlock
            {
                Text = open ? $"{s.Folder}  ·  {s.Number} of {s.Count}" : s.Folder, Foreground = text, Opacity = 0.8, FontSize = 11,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        var box = new Grid { Width = Outer - Inner - 34, Height = 64, Children = { label } };
        SetLeft(box, Inner + 20);
        SetTop(box, -32);
        slice.Children.Add(box);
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
