using System.Drawing;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using Quill.Core.Model;
using static Quill.StressTests.Native;

namespace Quill.StressTests;

/// <summary>
/// Scrolling with the mouse wheel, a touchpad (many small movements) and a finger must move the page wherever the pointer
/// is: over text, writing over text, drawing areas and their edges, and right after the pen was used there.
/// With --mouse-ink the same places are tried with "Draw with mouse and touch" on, where a finger draws instead.
/// </summary>
public sealed class ScrollOver(StressRun run)
{
    private readonly List<string> _stuck = new();

    public void Run()
    {
        SetWindowsAnimations(true); // as on most PCs: wheel scrolling is animated then
        try { Try(); }
        finally { SetWindowsAnimations(false); }
    }

    private void Try()
    {
        var title = $"Scroll {run.Round}-{run.Rng.Next(1000, 9999)}";
        Ui.NewPage(run, title);
        QuillSession.TypeLines(Enumerable.Range(1, 45).Select(i => $"Line {i} with enough words on it to write over").ToList(), delayMs: 4);
        Ui.Handwrite(run, Ui.SpaceBelowText(run), 3);
        var over = false;
        Ui.ScrollTo(run, 50);
        var lines = run.Session.VisibleTextBlocks();
        var marked = lines[lines.Count / 2];
        var name = Ui.GetText(marked);
        try
        {
            Ui.SetWriteOverText(run, true, ref over);
            foreach (var line in lines.Skip(lines.Count / 2).Take(3)) run.Pen.Stroke(Strokes.Around(Rectangle.Inflate(line.BoundingRectangle with { Width = 260 }, 0, -2)));
        }
        finally { Ui.SetWriteOverText(run, false, ref over); }
        LibraryProbe.WaitForPage(run.Options.Data!, title, p => LibraryProbe.Annotations(p) >= 3 && p.Blocks.Any(b => b.Type == BlockType.Ink), TimeSpan.FromSeconds(15));

        Rectangle Marked() => run.Session.VisibleTextBlocks().First(b => Ui.GetText(b) == name).BoundingRectangle;
        Rectangle More() => run.Session.WaitFor(cf => cf.ByAutomationId("InkMore"), TimeSpan.FromSeconds(10), "the drawing area's More button").BoundingRectangle;
        Place("plain text", 50, () => { var r = run.Session.VisibleTextBlocks()[2].BoundingRectangle; return new Point(r.Left + 100, r.Top + r.Height / 2); });
        Place("writing over text", 50, () => { var r = Marked(); return new Point(r.Left + 330, // beside the ink: a finger on it selects it
            r.Top + r.Height / 2); });
        Place("edge of the writing over text", 50, () => { var r = Marked(); return new Point(r.Left + 100, r.Top + 1); });
        Place("blank part of a drawing area", 100, () => { var r = More(); return new Point(r.Left - 250, r.Top - 20); });
        Place("ink in a drawing area", 100, () => { var r = More(); return new Point(r.Left - 520, r.Top - 60); });
        Place("a drawing area's buttons", 100, () => { var r = More(); return new Point(r.Left + r.Width / 2, r.Top + r.Height / 2); });
        if (_stuck.Count > 0) throw new StressFailure($"The page didn't scroll: {string.Join("; ", _stuck)}");
    }

    private void Place(string place, double percent, Func<Point> at)
    {
        void One(string how, Point p, Action scroll)
        {
            var before = Position();
            scroll();
            Thread.Sleep(700);
            var moved = Position() - before;
            run.Log($"scroll over {place}, {how}: {before:0.0}% moved {moved:0.0} at {p}");
            Console.WriteLine($"  {place}, {how}: moved {moved:0.0}%");
            if (Math.Abs(moved) < 1) _stuck.Add($"{place}, {how}");
        }
        Point Go()
        {
            Ui.ScrollTo(run, percent);
            Thread.Sleep(300);
            var p = at();
            MouseMove(p);
            Ui.Nudge();
            Thread.Sleep(400);
            return p;
        }
        var q = Go();
        if (place != "plain text") run.Screenshot($"scroll-over-{place.Replace(' ', '-').Replace("'", "")}");
        One("mouse wheel", q, () => { for (var i = 0; i < 4; i++) { Wheel(120); Thread.Sleep(80); } });
        q = Go();
        One("touchpad", q, () => { for (var i = 0; i < 60; i++) { Wheel(8); Thread.Sleep(10); } });
        if (!run.Pen.Synthetic) return;
        q = Go();
        run.Pen.Hover(q);
        One("mouse wheel right after the pen", q, () => { for (var i = 0; i < 4; i++) { Wheel(120); Thread.Sleep(80); } });
        q = Go();
        run.Pen.Hover(q);
        One("touchpad right after the pen", q, () => { for (var i = 0; i < 60; i++) { Wheel(8); Thread.Sleep(10); } });
        if (place.Contains("edge") || place.StartsWith("ink") || place.EndsWith("buttons")) return; // a finger drags these
        q = Go();
        One("finger", q, () => Swipe(q, 200));
    }

    private double Position()
    {
        var scroll = run.Session.WaitFor(cf => cf.ByAutomationId("PageScroll"), TimeSpan.FromSeconds(10), "the page");
        return scroll.Patterns.Scroll.Pattern.VerticalScrollPercent.Value;
    }

    /// <summary>A finger that comes down at <paramref name="from"/> and moves down <paramref name="dy"/> pixels.</summary>
    private void Swipe(Point from, int dy)
    {
        var device = CreateSyntheticPointerDevice(PT_TOUCH, 1, POINTER_FEEDBACK_DEFAULT);
        if (device == IntPtr.Zero) { run.Log("no simulated touch on this PC"); return; }
        void Send(int y, PointerFlags flags)
        {
            // The pen fields after the pointer's own are flags for touch too; zero means none.
            var info = new POINTER_TYPE_INFO
            {
                type = PT_TOUCH,
                penInfo = new POINTER_PEN_INFO { pointerInfo = new POINTER_INFO { pointerType = PT_TOUCH, pointerFlags = flags, ptPixelLocation = new POINT(from.X, y) } },
            };
            if (!InjectSyntheticPointerInput(device, new[] { info }, 1)) run.Log($"touch refused (error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()})");
        }
        const PointerFlags touching = PointerFlags.InRange | PointerFlags.InContact;
        Send(from.Y, touching | PointerFlags.Down);
        for (var d = 0; d < dy; d += 8) { Thread.Sleep(12); Send(from.Y + d, touching | PointerFlags.Update); }
        Thread.Sleep(12);
        Send(from.Y + dy, PointerFlags.Up);
        DestroySyntheticPointerDevice(device);
    }
}
