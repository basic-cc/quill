using System.Diagnostics;
using System.Drawing;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace Quill.StressTests;

/// <summary>
/// Random actions, fast, for a set time: typing, Markdown shortcuts, pen, eraser, lasso, zoom, scrolling, undo,
/// dragging, switching pages, new pages, window resizing. The seed makes a run repeatable, and actions.log lists every
/// action in order. Each minute is reported as its own "chaos" step, so one crash doesn't hide the rest.
/// </summary>
public sealed class Chaos(StressRun run)
{
    private bool _writeOverText;
    private int _pages;

    private (int Weight, string Name, Action Act)[] Actions => new (int, string, Action)[]
    {
        (14, "type", TypeWords),
        (6, "markdown line", MarkdownLine),
        (5, "keys", RandomKeys),
        (12, "pen", PenScribble),
        (4, "pen on text", PenOnText),
        (3, "eraser", Eraser),
        (3, "lasso", Lasso),
        (3, "tool", SwitchTool),
        (3, "write over text", WriteOverText),
        (5, "zoom", Zoom),
        (7, "scroll", Scroll),
        (5, "undo/redo", UndoRedo),
        (3, "drag block", DragBlock),
        (4, "switch page", SwitchPage),
        (2, "new page", NewPage),
        (2, "slash", Slash),
        (2, "copy/paste", CopyPaste),
        (1, "resize window", ResizeWindow),
        (1, "settings", Settings),
    };

    public void Run(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero || run.Options.Only is { } only && !only.Contains("chaos")) return;
        var total = Stopwatch.StartNew();
        var segment = 0;
        while (total.Elapsed < duration)
        {
            segment++;
            var until = TimeSpan.FromMinutes(Math.Min(1, (duration - total.Elapsed).TotalMinutes));
            run.Step("chaos", () => Segment(until, segment));
        }
        run.Report.ChaosTime = total.Elapsed;
    }

    private void Segment(TimeSpan length, int segment)
    {
        var s = run.Session;
        if (run.CreatedPages.Count == 0 || Ui.SidebarEntry(s, run.CreatedPages[^1]) is null) NewPage();
        else if (s.Find(cf => cf.ByAutomationId("PageScroll")) is null) Ui.OpenPage(run, run.CreatedPages[^1]);
        var sw = Stopwatch.StartNew();
        var actions = Actions;
        var totalWeight = actions.Sum(a => a.Weight);
        var hiccups = 0;
        while (sw.Elapsed < length)
        {
            var pick = run.Rng.Next(totalWeight);
            var action = actions.First(a => (pick -= a.Weight) < 0);
            run.Log($"chaos {segment}: {action.Name}");
            try
            {
                s.Focus();
                action.Act();
                run.Report.ChaosActions++;
            }
            catch (Exception ex)
            {
                if (s.HasExited || ex.Message.Contains("stopped responding") || StressRun.IsUiTimeout(ex)) throw;
                // The test couldn't do this action (something it looked for wasn't on screen). Not Quill's fault by itself.
                hiccups++;
                run.Log($"  (skipped: {ex.Message})");
                Ui.DismissStrays(run);
            }
            s.EnsureAlive($"random action \"{action.Name}\"");
            if (run.HasNewCrashLogs()) break; // end the segment so the crash log is reported against it
        }
        run.Log($"chaos {segment}: done, {hiccups} skipped actions");
        Ui.DismissStrays(run);
        if (segment % 3 == 0) run.Screenshot($"chaos-{segment}");
    }

    // ------------------------------------------------------------------ actions

    private void FocusSomeBlock()
    {
        var blocks = run.Session.VisibleTextBlocks();
        if (blocks.Count == 0) { Ui.ScrollTo(run, 0); blocks = run.Session.VisibleTextBlocks(); }
        if (blocks.Count == 0) throw new StressFailure("no text on screen");
        Ui.FocusEnd(blocks[run.Rng.Next(blocks.Count)]);
    }

    private void TypeWords()
    {
        FocusSomeBlock();
        if (run.Rng.Next(3) == 0) QuillSession.NewLine();
        QuillSession.TypeText(" " + Scenarios.Words(run.Rng, run.Rng.Next(2, 25)), delayMs: 1);
    }

    private void MarkdownLine()
    {
        FocusSomeBlock();
        QuillSession.NewLine();
        string[] starts = { "# ", "## ", "### ", "- ", "* ", "1. ", "[] ", "> ", "```", "---", "$$" };
        var start = starts[run.Rng.Next(starts.Length)];
        QuillSession.TypeText(start);
        Thread.Sleep(200);
        if (start == "$$") QuillSession.TypeText(@"\int_0^1 x^2 dx = \frac{1}{3}");
        else if (start != "---") QuillSession.TypeText(Scenarios.Words(run.Rng, run.Rng.Next(1, 8)));
        if (start is "```" or "$$") QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.RETURN);
    }

    private void RandomKeys()
    {
        FocusSomeBlock();
        VirtualKeyShort[] keys =
        {
            VirtualKeyShort.BACK, VirtualKeyShort.BACK, VirtualKeyShort.DELETE, VirtualKeyShort.RETURN, VirtualKeyShort.TAB,
            VirtualKeyShort.LEFT, VirtualKeyShort.RIGHT, VirtualKeyShort.UP, VirtualKeyShort.DOWN, VirtualKeyShort.HOME, VirtualKeyShort.END,
        };
        for (var i = run.Rng.Next(3, 30); i > 0; i--) { Keyboard.Type(keys[run.Rng.Next(keys.Length)]); Thread.Sleep(10); }
        // A formatting chord now and then.
        VirtualKeyShort[] chords = { VirtualKeyShort.KEY_B, VirtualKeyShort.KEY_I, VirtualKeyShort.KEY_U, VirtualKeyShort.KEY_A };
        if (run.Rng.Next(2) == 0) QuillSession.Chord(VirtualKeyShort.CONTROL, chords[run.Rng.Next(chords.Length)]);
        if (run.Rng.Next(4) == 0) QuillSession.Chord(VirtualKeyShort.SHIFT, VirtualKeyShort.TAB);
    }

    private Point RandomPagePoint()
    {
        var area = run.Session.PageArea;
        return new Point(area.Left + 80 + run.Rng.Next(Math.Max(1, Math.Min(900, area.Width - 160))),
            area.Top + 80 + run.Rng.Next(Math.Max(1, area.Height - 200)));
    }

    private void PenScribble()
    {
        var at = run.Rng.Next(2) == 0 ? Ui.SpaceBelowText(run) : RandomPagePoint();
        Ui.Handwrite(run, at, run.Rng.Next(1, 4), scale: 0.6 + run.Rng.NextDouble());
    }

    private void PenOnText()
    {
        var blocks = run.Session.VisibleTextBlocks();
        if (blocks.Count == 0) return;
        var r = blocks[run.Rng.Next(blocks.Count)].BoundingRectangle;
        Ui.Handwrite(run, new Point(r.Left + 20 + run.Rng.Next(Math.Max(1, r.Width / 2)), r.Top + r.Height / 2), 1);
    }

    private void Eraser()
    {
        var a = RandomPagePoint();
        var b = new Point(a.X + run.Rng.Next(-200, 200), a.Y + run.Rng.Next(-80, 80));
        var line = Ui.Clamp(Strokes.Line(a, b), run.Session.PageArea);
        if (run.Pen.Synthetic) run.Pen.Stroke(line, PenEnd.Eraser);
        else { Ui.PickTool(run, "Eraser"); run.Pen.Stroke(line); Ui.PickTool(run, "Pen"); }
    }

    private void Lasso()
    {
        var p = RandomPagePoint();
        var loop = Ui.Clamp(Strokes.Around(new Rectangle(p.X, p.Y, run.Rng.Next(40, 300), run.Rng.Next(30, 200))), run.Session.PageArea);
        // The Select tool, or the barrel button (a straight line by default, which is worth exercising too).
        if (run.Pen.Synthetic && run.Rng.Next(3) == 0) run.Pen.Stroke(loop, PenEnd.Barrel);
        else { Ui.PickTool(run, "Lasso"); run.Pen.Stroke(loop); }
        Thread.Sleep(200);
        switch (run.Rng.Next(5))
        {
            case 0: QuillSession.Press(VirtualKeyShort.DELETE); break;
            case 1: QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_C); QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_V); break;
            case 2: QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_X); break;
            case 3:
                // Drag the selection somewhere else.
                var from = new Point(p.X + 20, p.Y + 15);
                run.Pen.Stroke(Ui.Clamp(Strokes.Line(from, new Point(from.X + run.Rng.Next(-150, 150), from.Y + run.Rng.Next(-100, 100))), run.Session.PageArea));
                break;
            default: QuillSession.Press(VirtualKeyShort.ESCAPE); break;
        }
        Ui.PickTool(run, "Pen");
    }

    private void SwitchTool()
    {
        string[] tools = { "Highlighter", "Line", "Shape" };
        Ui.PickTool(run, tools[run.Rng.Next(tools.Length)]);
        var a = RandomPagePoint();
        run.Pen.Stroke(Ui.Clamp(Strokes.Line(a, new Point(a.X + run.Rng.Next(30, 250), a.Y + run.Rng.Next(-60, 120))), run.Session.PageArea));
        Ui.PickTool(run, "Pen");
    }

    private void WriteOverText()
    {
        Ui.SetWriteOverText(run, !_writeOverText, ref _writeOverText);
        PenOnText();
        if (run.Rng.Next(2) == 0) Ui.SetWriteOverText(run, false, ref _writeOverText);
    }

    private void Zoom()
    {
        FocusSomeBlock();
        switch (run.Rng.Next(4))
        {
            case 0: QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.OEM_PLUS); break;
            case 1: QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.OEM_MINUS); break;
            case 2: QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_0); break;
            default:
                var area = run.Session.PageArea;
                Native.MouseMove(new Point(area.Left + run.Rng.Next(area.Width), area.Top + run.Rng.Next(area.Height)));
                using (Keyboard.Pressing(VirtualKeyShort.CONTROL))
                    for (var i = run.Rng.Next(1, 8); i > 0; i--) { Mouse.Scroll(run.Rng.Next(2) == 0 ? 1 : -1); Thread.Sleep(30); }
                break;
        }
    }

    private void Scroll()
    {
        if (run.Rng.Next(3) == 0) Ui.ScrollTo(run, run.Rng.Next(0, 101));
        else Ui.Wheel(run, run.Rng.Next(-15, 15));
    }

    private void UndoRedo()
    {
        for (var i = run.Rng.Next(1, 15); i > 0; i--)
            QuillSession.Chord(VirtualKeyShort.CONTROL, run.Rng.Next(3) == 0 ? VirtualKeyShort.KEY_Y : VirtualKeyShort.KEY_Z);
    }

    private void DragBlock()
    {
        var blocks = run.Session.VisibleTextBlocks();
        if (blocks.Count < 2) return;
        var from = blocks[run.Rng.Next(blocks.Count)].BoundingRectangle;
        Mouse.MoveTo(new Point(from.Left + 20, from.Top + Math.Min(from.Height, 30) / 2));
        Thread.Sleep(250);
        var grip = run.Session.FindAll(cf => cf.ByControlType(ControlType.Button))
            .Where(g => g.SafeName().StartsWith("Move block") || g.SafeName().StartsWith("Drag to move this writing"))
            .Where(g => !g.Offscreen())
            .OrderBy(g => Math.Abs(g.BoundingRectangle.Top - from.Top))
            .FirstOrDefault();
        if (grip is null) return;
        var r = grip.BoundingRectangle;
        var start = new Point(r.Left + r.Width / 2, r.Top + r.Height / 2);
        var dy = run.Rng.Next(-300, 300);
        Native.MouseMove(start);
        Mouse.Down(MouseButton.Left);
        for (var i = 1; i <= 15; i++) { Native.MouseMove(new Point(start.X, start.Y + dy * i / 15)); Thread.Sleep(15); }
        Mouse.Up(MouseButton.Left);
        Thread.Sleep(200);
        // A plain click on a grip opens the block's menu; close it.
        Ui.DismissStrays(run);
    }

    private void SwitchPage()
    {
        var titles = run.CreatedPages.Distinct().ToList();
        if (titles.Count == 0) return;
        Ui.OpenPage(run, titles[run.Rng.Next(titles.Count)]);
    }

    private void NewPage()
    {
        _pages++;
        var title = $"Chaos {run.Round}-{_pages}-{run.Rng.Next(1000, 9999)}";
        Ui.NewPage(run, title);
        QuillSession.TypeText(Scenarios.Words(run.Rng, 8));
    }

    private void Slash()
    {
        FocusSomeBlock();
        QuillSession.NewLine();
        string[] commands = { "heading", "bullet", "number", "check", "quote", "code", "divider", "date", "math", "" };
        QuillSession.TypeText("/" + commands[run.Rng.Next(commands.Length)]);
        Thread.Sleep(300);
        QuillSession.Press(VirtualKeyShort.DOWN, run.Rng.Next(0, 4));
        QuillSession.Press(run.Rng.Next(4) == 0 ? VirtualKeyShort.ESCAPE : VirtualKeyShort.RETURN);
        Thread.Sleep(300);
        Ui.DismissStrays(run);
    }

    private void CopyPaste()
    {
        FocusSomeBlock();
        using (Keyboard.Pressing(VirtualKeyShort.SHIFT)) QuillSession.Press(VirtualKeyShort.LEFT, run.Rng.Next(1, 40));
        QuillSession.Chord(VirtualKeyShort.CONTROL, run.Rng.Next(2) == 0 ? VirtualKeyShort.KEY_C : VirtualKeyShort.KEY_X);
        FocusSomeBlock();
        for (var i = run.Rng.Next(1, 4); i > 0; i--) QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_V);
    }

    private void ResizeWindow()
    {
        var hwnd = run.Session.Hwnd;
        Native.ShowWindow(hwnd, Native.SW_RESTORE);
        Thread.Sleep(300);
        int sw = Native.GetSystemMetrics(Native.SM_CXSCREEN), sh = Native.GetSystemMetrics(Native.SM_CYSCREEN);
        var w = run.Rng.Next(Math.Min(640, sw), sw);
        var h = run.Rng.Next(Math.Min(480, sh), sh);
        Native.SetWindowPos(hwnd, IntPtr.Zero, run.Rng.Next(0, Math.Max(1, sw - w)), run.Rng.Next(0, Math.Max(1, sh - h)), w, h, 0x0004 /* SWP_NOZORDER */);
        Thread.Sleep(800);
        run.Session.Maximize();
    }

    private void Settings()
    {
        var b = run.Session.Find(cf => cf.ByAutomationId("SettingsButton"));
        if (b is null) return;
        Ui.Invoke(b);
        Thread.Sleep(800);
        Ui.Invoke(b);
        Thread.Sleep(400);
    }
}
