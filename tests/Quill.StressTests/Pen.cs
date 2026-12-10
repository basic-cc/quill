using System.Drawing;
using System.Runtime.InteropServices;
using FlaUI.Core.Input;
using static Quill.StressTests.Native;

namespace Quill.StressTests;

/// <summary>Which part of the pen touches the page.</summary>
public enum PenEnd
{
    /// <summary>The tip: writes with the current tool.</summary>
    Tip,
    /// <summary>The eraser end (the pen flipped over).</summary>
    Eraser,
    /// <summary>The tip with the barrel button held: lasso select in Quill.</summary>
    Barrel,
}

/// <summary>
/// Draws on the screen. Uses a simulated pen (Windows' synthetic pointer injection, the same input path as a real pen:
/// hover, pressure, eraser end, barrel button) when this PC allows it, otherwise the mouse, with Quill's
/// "Draw with mouse and touch" option on. Cloud machines have no pen, so this is how the tests write.
/// Coordinates are physical screen pixels.
/// </summary>
public sealed class Pen : IDisposable
{
    private IntPtr _device;
    private uint _pointerId;

    /// <summary>True when strokes go through the simulated pen; false when they use the mouse.</summary>
    public bool Synthetic => _device != IntPtr.Zero;

    /// <summary>Why the simulated pen isn't used (null when it is).</summary>
    public string? FallbackReason { get; private set; }

    /// <summary>Milliseconds between pen samples. A real pen reports every 4 to 8 ms.</summary>
    public int SampleDelayMs { get; set; } = 6;

    private Pen() { }

    /// <summary>Sets up the simulated pen, or the mouse when <paramref name="forceMouse"/> or the PC refuses it.</summary>
    public static Pen Create(bool forceMouse)
    {
        var pen = new Pen();
        if (forceMouse) { pen.FallbackReason = "mouse requested (--mouse-ink)"; return pen; }
        try
        {
            var device = CreateSyntheticPointerDevice(PT_PEN, 1, POINTER_FEEDBACK_DEFAULT);
            if (device == IntPtr.Zero)
            {
                pen.FallbackReason = $"CreateSyntheticPointerDevice failed (error {Marshal.GetLastWin32Error()})";
                return pen;
            }
            // A quick hover and leave in the screen's corner shows whether this session accepts injected pen input.
            var corner = new Point(5, 5);
            foreach (var id in new uint[] { 0, 1 })
            {
                pen._device = device;
                pen._pointerId = id;
                if (pen.Send(corner, PointerFlags.InRange | PointerFlags.Update, 0, PenEnd.Tip, out var error)
                    && pen.Send(corner, PointerFlags.Update, 0, PenEnd.Tip, out error))
                    return pen;
                pen.FallbackReason = $"InjectSyntheticPointerInput failed (error {error})";
            }
            pen._device = IntPtr.Zero;
            DestroySyntheticPointerDevice(device);
        }
        catch (Exception ex)
        {
            pen._device = IntPtr.Zero;
            pen.FallbackReason = "synthetic pen unavailable: " + ex.Message;
        }
        return pen;
    }

    /// <summary>Switches to the mouse for the rest of the run (when injected pen input doesn't reach Quill).</summary>
    public void UseMouse(string reason)
    {
        if (_device != IntPtr.Zero) DestroySyntheticPointerDevice(_device);
        _device = IntPtr.Zero;
        FallbackReason = reason;
    }

    /// <summary>One stroke through <paramref name="points"/>: hover in, touch down, move, lift, hover out.</summary>
    public void Stroke(IReadOnlyList<Point> points, PenEnd end = PenEnd.Tip)
    {
        if (points.Count == 0) return;
        if (!Synthetic) { MouseStroke(points); return; }

        var first = points[0];
        // Hover above the first point for a moment: Quill turns its pen input layer on when the pen comes into range.
        for (var i = 0; i < 4; i++)
        {
            Send(new Point(first.X - (4 - i) * 3, first.Y - (4 - i) * 3), PointerFlags.InRange | PointerFlags.Update, 0, end, out _);
            Thread.Sleep(15);
        }
        Send(first, PointerFlags.InRange | PointerFlags.Update, 0, end, out _);
        Thread.Sleep(30);
        Send(first, PointerFlags.InRange | PointerFlags.InContact | PointerFlags.Down, Pressure(0, points.Count), end, out _);
        Thread.Sleep(SampleDelayMs);
        for (var i = 1; i < points.Count; i++)
        {
            Send(points[i], PointerFlags.InRange | PointerFlags.InContact | PointerFlags.Update, Pressure(i, points.Count), end, out _);
            Thread.Sleep(SampleDelayMs);
        }
        var last = points[^1];
        Send(last, PointerFlags.InRange | PointerFlags.Up, 0, end, out _);
        Thread.Sleep(20);
        Send(new Point(last.X + 6, last.Y + 6), PointerFlags.InRange | PointerFlags.Update, 0, end, out _);
        Thread.Sleep(20);
        Send(new Point(last.X + 6, last.Y + 6), PointerFlags.Update, 0, end, out _); // out of range
        Thread.Sleep(40);
    }

    /// <summary>Moves the pen into hover over <paramref name="p"/> and out again (shows grips and the input layer).</summary>
    public void Hover(Point p)
    {
        if (!Synthetic) { Mouse.MoveTo(p); return; }
        Send(p, PointerFlags.InRange | PointerFlags.Update, 0, PenEnd.Tip, out _);
        Thread.Sleep(150);
        Send(p, PointerFlags.Update, 0, PenEnd.Tip, out _);
    }

    /// <summary>A natural pressure curve: light at the ends, firmer in the middle.</summary>
    private static uint Pressure(int i, int count)
    {
        var t = count <= 1 ? 0.5 : (double)i / (count - 1);
        return (uint)(300 + 500 * Math.Sin(Math.PI * t));
    }

    private bool Send(Point p, PointerFlags flags, uint pressure, PenEnd end, out int error)
    {
        var penFlags = end switch
        {
            PenEnd.Barrel => PenFlags.Barrel,
            PenEnd.Eraser => PenFlags.Inverted | ((flags & PointerFlags.InContact) != 0 ? PenFlags.Eraser : PenFlags.None),
            _ => PenFlags.None,
        };
        if ((flags & PointerFlags.InRange) != 0) flags |= PointerFlags.Primary;
        // Like a real pen: the first button is the tip touching, the second the barrel button.
        if ((flags & PointerFlags.InContact) != 0) flags |= PointerFlags.FirstButton;
        if ((flags & PointerFlags.InRange) != 0 && end == PenEnd.Barrel) flags |= PointerFlags.SecondButton;
        var info = new POINTER_TYPE_INFO
        {
            type = PT_PEN,
            penInfo = new POINTER_PEN_INFO
            {
                pointerInfo = new POINTER_INFO
                {
                    pointerType = PT_PEN,
                    pointerId = _pointerId,
                    pointerFlags = flags,
                    ptPixelLocation = new POINT(p.X, p.Y),
                },
                penFlags = penFlags,
                penMask = PenMask.Pressure,
                pressure = pressure,
            },
        };
        var ok = InjectSyntheticPointerInput(_device, new[] { info }, 1);
        error = ok ? 0 : Marshal.GetLastWin32Error();
        return ok;
    }

    private static void MouseStroke(IReadOnlyList<Point> points)
    {
        Native.MouseMove(points[0]);
        Thread.Sleep(40);
        Mouse.Down(MouseButton.Left);
        Thread.Sleep(15);
        for (var i = 1; i < points.Count; i++)
        {
            Native.MouseMove(points[i]);
            Thread.Sleep(6);
        }
        Thread.Sleep(15);
        Mouse.Up(MouseButton.Left);
        Thread.Sleep(40);
    }

    public void Dispose()
    {
        if (_device != IntPtr.Zero) DestroySyntheticPointerDevice(_device);
        _device = IntPtr.Zero;
    }
}
