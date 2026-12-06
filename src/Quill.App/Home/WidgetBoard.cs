using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;

namespace Quill.App.Home;

/// <summary>
/// Lays the Home widgets out in columns (one to three, by width) and lets you drag them by their header to reorder.
/// The dragged widget follows the pen, finger or mouse; the others slide out of its way.
/// <para>
/// The children are never moved in <see cref="Panel.Children"/> while dragging (that would drop pointer capture);
/// the board keeps its own order list and lays out from that.
/// </para>
/// </summary>
public sealed class WidgetBoard : Panel
{
    public const double Gap = 16;
    public const double MinColumnWidth = 360;
    public const int MaxColumns = 3;

    private readonly List<HomeWidget> _order = new();
    private readonly Dictionary<HomeWidget, Rect> _slots = new();

    private HomeWidget? _drag;
    private uint _dragPointer;
    private Point _grab;      // where in the widget it was picked up
    private Point _pointer;   // pointer position on the board
    private HomeWidget? _lastSwap;
    private bool _moved;

    /// <summary>Raised when a drag or a menu command changes the order.</summary>
    public event Action? OrderChanged;

    public IEnumerable<string> Order => _order.Select(w => w.Key);

    public void Add(HomeWidget widget)
    {
        _order.Add(widget);
        Children.Add(widget);
        widget.Transitions = new TransitionCollection { new RepositionThemeTransition() };
        var handle = widget.DragHandle;
        handle.PointerPressed += (_, e) => BeginDrag(widget, handle, e);
        handle.PointerMoved += (_, e) => ContinueDrag(widget, e);
        handle.PointerReleased += (_, e) => EndDrag(widget, e.Pointer.PointerId);
        handle.PointerCanceled += (_, e) => EndDrag(widget, e.Pointer.PointerId);
        handle.PointerCaptureLost += (_, e) => EndDrag(widget, e.Pointer.PointerId);
    }

    /// <summary>Puts the widgets in this order (keys not listed keep their relative order at the end).</summary>
    public void SetOrder(IReadOnlyList<string> keys)
    {
        var rank = new Dictionary<string, int>();
        for (int i = 0; i < keys.Count; i++) rank.TryAdd(keys[i], i);
        var sorted = _order.OrderBy(w => rank.TryGetValue(w.Key, out var i) ? i : int.MaxValue).ToList();
        _order.Clear();
        _order.AddRange(sorted);
        InvalidateMeasure();
    }

    /// <summary>Moves a widget one place earlier (-1) or later (+1); for the keyboard and the widget's menu.</summary>
    public void Shift(HomeWidget widget, int delta)
    {
        var i = _order.IndexOf(widget);
        var j = Math.Clamp(i + delta, 0, _order.Count - 1);
        if (i < 0 || i == j) return;
        _order.RemoveAt(i);
        _order.Insert(j, widget);
        InvalidateMeasure();
        OrderChanged?.Invoke();
    }

    public bool CanShift(HomeWidget widget, int delta)
    {
        var j = _order.IndexOf(widget) + delta;
        return j >= 0 && j < _order.Count;
    }

    // ------------------------------------------------------------------ layout

    private (int Columns, double Width) Columns(double available)
    {
        if (double.IsInfinity(available) || available <= 0) available = MinColumnWidth * 2 + Gap;
        var cols = (int)Math.Clamp(Math.Floor((available + Gap) / (MinColumnWidth + Gap)), 1, MaxColumns);
        cols = Math.Min(cols, Math.Max(1, _order.Count));
        return (cols, (available - Gap * (cols - 1)) / cols);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var (cols, width) = Columns(availableSize.Width);
        var heights = new double[cols];
        for (int i = 0; i < _order.Count; i++)
        {
            var w = _order[i];
            w.Measure(new Size(width, double.PositiveInfinity));
            var c = i % cols;
            heights[c] += (heights[c] > 0 ? Gap : 0) + w.DesiredSize.Height;
        }
        var total = double.IsInfinity(availableSize.Width) ? cols * width + (cols - 1) * Gap : availableSize.Width;
        return new Size(total, heights.DefaultIfEmpty(0).Max());
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (cols, width) = Columns(finalSize.Width);
        var heights = new double[cols];
        _slots.Clear();
        for (int i = 0; i < _order.Count; i++)
        {
            var w = _order[i];
            var c = i % cols;
            var y = heights[c] + (heights[c] > 0 ? Gap : 0);
            var rect = new Rect(c * (width + Gap), y, width, w.DesiredSize.Height);
            w.Arrange(rect);
            _slots[w] = rect;
            heights[c] = y + rect.Height;
        }
        if (_drag is not null) FollowPointer();
        return finalSize;
    }

    // ------------------------------------------------------------------ dragging

    private void BeginDrag(HomeWidget widget, UIElement handle, PointerRoutedEventArgs e)
    {
        if (_drag is not null) return;
        var point = e.GetCurrentPoint(widget);
        if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse && !point.Properties.IsLeftButtonPressed) return;
        if (!handle.CapturePointer(e.Pointer)) return;
        _drag = widget;
        _dragPointer = e.Pointer.PointerId;
        _grab = point.Position;
        _pointer = e.GetCurrentPoint(this).Position;
        _lastSwap = null;
        _moved = false;
        widget.Transitions = null; // the dragged widget tracks the pointer exactly; only the others animate
        Canvas.SetZIndex(widget, 10);
        widget.SetLifted(true);
        e.Handled = true;
    }

    private void ContinueDrag(HomeWidget widget, PointerRoutedEventArgs e)
    {
        if (_drag != widget || e.Pointer.PointerId != _dragPointer) return;
        _pointer = e.GetCurrentPoint(this).Position;
        FollowPointer();
        AutoScroll(e);

        // Swap into the slot of the widget under the pointer. After a swap, that widget can't be swapped back
        // until the pointer has left it (stops two widgets of different heights flickering back and forth).
        if (_lastSwap is not null && !(_slots.TryGetValue(_lastSwap, out var last) && last.Contains(_pointer))) _lastSwap = null;
        foreach (var other in _order)
        {
            if (other == widget || other == _lastSwap) continue;
            if (!_slots.TryGetValue(other, out var r) || !r.Contains(_pointer)) continue;
            var from = _order.IndexOf(widget);
            var to = _order.IndexOf(other);
            _order.RemoveAt(from);
            _order.Insert(to, widget);
            _lastSwap = other;
            _moved = true;
            InvalidateMeasure();
            break;
        }
        e.Handled = true;
    }

    private void EndDrag(HomeWidget widget, uint pointerId)
    {
        if (_drag != widget || pointerId != _dragPointer) return;
        _drag = null;
        widget.DragHandle.ReleasePointerCaptures();
        widget.SetLifted(false);
        Canvas.SetZIndex(widget, 0);

        // Glide into its slot, then let it animate with the others again.
        if (widget.RenderTransform is TranslateTransform t)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var sb = new Storyboard();
            foreach (var (prop, from) in new[] { ("X", t.X), ("Y", t.Y) })
            {
                var a = new DoubleAnimation { From = from, To = 0, Duration = TimeSpan.FromMilliseconds(180), EasingFunction = ease };
                Storyboard.SetTarget(a, t);
                Storyboard.SetTargetProperty(a, prop);
                sb.Children.Add(a);
            }
            sb.Completed += (_, _) => { t.X = 0; t.Y = 0; if (_drag != widget) widget.Transitions = new TransitionCollection { new RepositionThemeTransition() }; };
            sb.Begin();
        }
        if (_moved) OrderChanged?.Invoke();
    }

    private void FollowPointer()
    {
        if (_drag is null || !_slots.TryGetValue(_drag, out var slot)) return;
        if (_drag.RenderTransform is not TranslateTransform t) _drag.RenderTransform = t = new TranslateTransform();
        t.X = _pointer.X - _grab.X - slot.X;
        t.Y = _pointer.Y - _grab.Y - slot.Y;
    }

    /// <summary>Scrolls the page when a widget is dragged near its top or bottom edge.</summary>
    private void AutoScroll(PointerRoutedEventArgs e)
    {
        if (FindScrollViewer() is not { } sv) return;
        var y = e.GetCurrentPoint(sv).Position.Y;
        const double edge = 48, step = 18;
        if (y < edge && sv.VerticalOffset > 0) sv.ChangeView(null, Math.Max(0, sv.VerticalOffset - step), null, true);
        else if (y > sv.ViewportHeight - edge && sv.VerticalOffset < sv.ScrollableHeight) sv.ChangeView(null, sv.VerticalOffset + step, null, true);
    }

    private ScrollViewer? FindScrollViewer()
    {
        DependencyObject? d = this;
        while (d is not null and not ScrollViewer) d = VisualTreeHelper.GetParent(d);
        return d as ScrollViewer;
    }
}
