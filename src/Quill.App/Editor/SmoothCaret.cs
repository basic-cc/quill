using System.Runtime.InteropServices;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Quill.Core.Text;
using Windows.Foundation;

namespace Quill.App.Editor;

/// <summary>
/// Quill's own text caret for a <see cref="RichEditBox"/>. The editor's built-in caret takes its height from what
/// the editor reports for the insertion point, which is sometimes nothing (an empty line, a size or style change, a
/// line not laid out yet), so it flickered between a dot and a bar. This one hides the built-in caret, always draws a
/// proper bar (<see cref="CaretMotion.Normalize"/>), and glides it between positions as you type or move around.
/// With Windows animation effects off it jumps and blinks without fading, like the system caret.
/// </summary>
internal sealed class SmoothCaret
{
    private const int BlinkMs = 530;
    private static readonly Windows.UI.ViewManagement.UISettings MotionSettings = new();

    // One timer for every caret, as only one shows at a time. A timer of its own kept a caret, and with it the whole text
    // block, in memory for good: the garbage collector can't see that nothing but the two of them hold each other.
    private static DispatcherQueueTimer? _blink;
    private static SmoothCaret? _blinking;

    private readonly RichEditBox _box;
    private readonly Func<double> _fontSize;
    private readonly Canvas _layer = new() { IsHitTestVisible = false };
    private readonly Rectangle _bar = new() { Visibility = Visibility.Collapsed };
    private readonly CaretGlide _glide = new();
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private bool _rendering;
    private bool _active;
    private bool _queued;

    /// <param name="box">The editor.</param>
    /// <param name="fontSize">The font size at the caret, used when the editor reports no usable height.</param>
    public SmoothCaret(RichEditBox box, Func<double> fontSize)
    {
        _box = box;
        _fontSize = fontSize;
        _bar.Width = CaretWidth();
        _layer.Children.Add(_bar);
        _box.GotFocus += (_, _) =>
        {
            _active = true;
            // Only while it has focus: selecting across blocks changes the selection in all of them at once.
            _box.SelectionChanged -= OnSelectionChanged;
            _box.SelectionChanged += OnSelectionChanged;
            HideSystemCaret();
            _glide.Reset();
            Update();
        };
        _box.LostFocus += (_, _) => { _active = false; _box.SelectionChanged -= OnSelectionChanged; Hide(); };
        _box.TextChanged += (_, _) => Update();
        _box.SizeChanged += (_, _) => Update();
        _box.Unloaded += (_, _) => { _active = false; Hide(); };
    }

    private void OnSelectionChanged(object sender, RoutedEventArgs e) => Update();

    /// <summary>The layer to place over the editor (same position and size, on top).</summary>
    public FrameworkElement Layer => _layer;

    /// <summary>The caret colour (follow the text colour and the theme).</summary>
    public Brush? Fill { get => _bar.Fill; set => _bar.Fill = value; }

    private static bool Animate
    {
        get
        {
            try { return MotionSettings.AnimationsEnabled; }
            catch { return true; }
        }
    }

    /// <summary>
    /// Hides the editor's own caret. Done on every focus because the editor can bring it back when its document is
    /// replaced.
    /// </summary>
    private void HideSystemCaret()
    {
        try { if (_box.Document.CaretType != CaretType.Null) _box.Document.CaretType = CaretType.Null; }
        catch (Exception ex) { App.Log("Hiding the system caret failed: " + ex.Message); }
    }

    /// <summary>Moves the caret to the insertion point. Call after anything that can move the text under it.</summary>
    public void Update()
    {
        if (!_active) return;
        Place();
        // The editor lays text out after some changes (formatting, wrapping) only once this event returns:
        // look again when it has, so the caret settles on the final spot.
        if (_queued) return;
        _queued = true;
        _box.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _queued = false;
            if (_active) Place();
        });
    }

    private void Place()
    {
        var sel = _box.Document.Selection;
        if (sel.Length != 0 || _box.Visibility != Visibility.Visible || _box.ActualWidth <= 0)
        {
            Hide();
            return;
        }
        HideSystemCaret();
        if (Measure() is not { } target) { Hide(); return; }
        var animate = Animate;
        _glide.MoveTo(target, Now, animate);
        _bar.Visibility = Visibility.Visible;
        Draw();
        RestartBlink(animate);
        if (_glide.IsMoving(Now) && !_rendering)
        {
            _rendering = true;
            CompositionTarget.Rendering += OnFrame;
        }
    }

    /// <summary>The insertion point in the editor's coordinates, or null when the editor can't say.</summary>
    private CaretBox? Measure()
    {
        try
        {
            // The selection itself knows whether a caret at a wrap point sits at the end of one line or the start of the next.
            _box.Document.Selection.GetRect(PointOptions.ClientCoordinates, out var r, out _);
            // Some builds report physical pixels; bring an obviously oversized result back to DIPs.
            var scale = _box.XamlRoot?.RasterizationScale ?? 1;
            if (scale > 1 && (r.Left > _box.ActualWidth * 1.2 || r.Top > _box.ActualHeight * 1.2))
                r = new Rect(r.X / scale, r.Y / scale, r.Width / scale, r.Height / scale);
            var box = CaretMotion.Normalize(r.X + _box.Padding.Left, r.Y + _box.Padding.Top, r.Height, _fontSize());
            // Keep the bar inside the editor (a caret right after the last character of a full line can report past the edge),
            // then move it from the editor's coordinates to the layer's (the editor can have a margin, e.g. in a quote).
            var x = Math.Clamp(box.X, 0, Math.Max(0, _box.ActualWidth - _bar.Width));
            return new CaretBox(x + _box.Margin.Left, box.Y + _box.Margin.Top, box.Height);
        }
        catch { return null; }
    }

    private double Now => _clock.Elapsed.TotalMilliseconds;

    private void OnFrame(object? sender, object e)
    {
        Draw();
        if (_glide.IsMoving(Now)) return;
        CompositionTarget.Rendering -= OnFrame;
        _rendering = false;
    }

    private void Draw()
    {
        var c = _glide.At(Now);
        // Whole device pixels keep the thin bar crisp while it slides.
        var scale = _box.XamlRoot?.RasterizationScale ?? 1;
        Canvas.SetLeft(_bar, Math.Round(c.X * scale) / scale);
        Canvas.SetTop(_bar, Math.Round(c.Y * scale) / scale);
        _bar.Height = Math.Max(1, c.Height);
    }

    /// <summary>Solid while the caret moves; blinks once it rests, softly unless animations are off.</summary>
    private void RestartBlink(bool animate)
    {
        _bar.OpacityTransition = animate ? new ScalarTransition { Duration = TimeSpan.FromMilliseconds(120) } : null;
        _bar.Opacity = 1;
        if (_blink is null)
        {
            _blink = _box.DispatcherQueue.CreateTimer();
            _blink.IsRepeating = true;
            _blink.Tick += (_, _) => { if (_blinking is { } caret) caret._bar.Opacity = caret._bar.Opacity > 0.5 ? 0 : 1; };
        }
        _blinking = this;
        _blink.Stop();
        _blink.Interval = TimeSpan.FromMilliseconds(BlinkMs);
        _blink.Start();
    }

    private void Hide()
    {
        _bar.Visibility = Visibility.Collapsed;
        if (_blinking == this)
        {
            _blinking = null;
            _blink?.Stop();
        }
        if (_rendering)
        {
            CompositionTarget.Rendering -= OnFrame;
            _rendering = false;
        }
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool SystemParametersInfo(uint action, uint param, out uint value, uint winIni);

    /// <summary>The caret thickness from Windows' accessibility settings (Text cursor thickness), at least 1.5 DIPs.</summary>
    private static double CaretWidth()
    {
        const uint SPI_GETCARETWIDTH = 0x2006;
        try
        {
            if (SystemParametersInfo(SPI_GETCARETWIDTH, 0, out var w, 0) && w > 0) return Math.Clamp((double)w, 1.5, 20);
        }
        catch { }
        return 1.5;
    }
}
