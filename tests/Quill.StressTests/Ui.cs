using System.Diagnostics;
using System.Drawing;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace Quill.StressTests;

/// <summary>Things a person does in Quill, built from clicks, keys and pen strokes.</summary>
public static class Ui
{
    public const string WelcomeTitle = "Welcome to Quill";
    private static readonly TimeSpan Short = TimeSpan.FromSeconds(10);

    // ------------------------------------------------------------------ pages

    /// <summary>Makes a page with the New page button and names it.</summary>
    public static void NewPage(StressRun run, string title)
    {
        var s = run.Session;
        ShowSidebar(run);
        run.Log($"new page: {title}");
        Invoke(s.WaitFor(cf => cf.ByAutomationId("NewButton"), Short, "the New page button"));
        var titleBox = s.WaitFor(cf => cf.ByAutomationId("PageTitle"), Short, "the page title");
        Thread.Sleep(400);
        // A new page puts the caret in its title.
        if (!titleBox.Properties.HasKeyboardFocus.ValueOrDefault) titleBox.Focus();
        QuillSession.TypeText(title);
        var typed = "";
        for (var sw = Stopwatch.StartNew(); sw.ElapsedMilliseconds < 5000 && typed != title;) { Thread.Sleep(150); typed = GetText(titleBox); }
        if (typed != title) throw new StressFailure($"The new page's title reads \"{typed}\", expected \"{title}\".");
        QuillSession.Press(VirtualKeyShort.RETURN); // on to the first block
        if (!QuillSession.WaitForTextFocus(null, 3000))
            throw new StressFailure($"Enter in the title didn't move the caret to the page (focus: {s.Focused().Describe()}).");
        run.CreatedPages.Add(title);
    }

    /// <summary>Opens the menu beside New page, checks what it offers and closes it again.</summary>
    public static void CheckNewMenu(StressRun run)
    {
        var s = run.Session;
        run.Log("the menu beside New page");
        Invoke(s.WaitFor(cf => cf.ByAutomationId("NewMenuButton"), Short, "the arrow beside New page"));
        foreach (var name in new[] { "New notebook", "New folder", "Import PDF\u2026", "Import Markdown\u2026" })
            s.WaitForAnywhere(cf => cf.ByControlType(ControlType.MenuItem).And(cf.ByName(name)), Short, $"\"{name}\" in the menu beside New page");
        run.Screenshot("new-menu");
        QuillSession.Press(VirtualKeyShort.ESCAPE);
        Thread.Sleep(300);
    }

    /// <summary>Opens a page from the sidebar (the page list) by its title.</summary>
    public static void OpenPage(StressRun run, string title)
    {
        var s = run.Session;
        run.Log($"open page: {title}");
        var current = s.Find(cf => cf.ByAutomationId("PageTitle"));
        if (current is not null && GetText(current) == title && !current.Offscreen()) return;
        ShowSidebar(run);
        var entry = SidebarEntry(s, title) ?? throw new StressFailure($"\"{title}\" isn't in the sidebar.");
        entry.Click();
        Thread.Sleep(500);
        var titleBox = s.WaitFor(cf => cf.ByAutomationId("PageTitle"), Short, "the page title");
        var shown = GetText(titleBox);
        // Leaving a page whose file is locked takes a moment, and Quill can answer with the old title meanwhile.
        for (var waited = 0; shown != title && waited < 5000; waited += 250)
        {
            Thread.Sleep(250);
            shown = GetText(s.WaitFor(cf => cf.ByAutomationId("PageTitle"), Short, "the page title"));
        }
        if (shown != title) throw new StressFailure($"Opened \"{title}\" but the page shows \"{shown}\".");
    }

    /// <summary>Random keys or a stray pen stroke can close the sidebar, which has the page list and the New button.</summary>
    private static void ShowSidebar(StressRun run)
    {
        if (run.Session.Find(cf => cf.ByAutomationId("NewButton")) is { } button && !button.Offscreen()) return;
        if (run.Session.Find(cf => cf.ByAutomationId("PART_PaneToggleButton")) is not { } toggle) return;
        run.Log("the sidebar is closed: opening it");
        Invoke(toggle);
        Thread.Sleep(500);
    }

    public static AutomationElement? SidebarEntry(QuillSession s, string title) =>
        s.FindAll(cf => cf.ByControlType(ControlType.Text).And(cf.ByName(title)))
            // Below the title bar, which shows the open page's name too.
            .Where(e => !e.Offscreen() && e.BoundingRectangle.Left < s.Window.BoundingRectangle.Left + 320
                        && e.BoundingRectangle.Top > s.Window.BoundingRectangle.Top + 56)
            .OrderBy(e => e.BoundingRectangle.Top)
            .FirstOrDefault();

    /// <summary>Puts the caret at the end of a text block.</summary>
    public static void FocusEnd(AutomationElement block)
    {
        block.Focus();
        Thread.Sleep(120);
        QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.END);
    }

    public static AutomationElement LastTextBlock(StressRun run)
    {
        var blocks = run.Session.AllTextBlocks();
        if (blocks.Count == 0) throw new StressFailure("The page has no text blocks.");
        return blocks[^1];
    }

    public static string GetText(AutomationElement e)
    {
        try
        {
            if (e.Patterns.Value.TryGetPattern(out var value)) return value.Value.ValueOrDefault ?? "";
            if (e.Patterns.Text.TryGetPattern(out var text)) return text.DocumentRange.GetText(-1).TrimEnd('\r', '\n');
            return e.SafeName();
        }
        catch { return ""; }
    }

    public static void Invoke(AutomationElement e)
    {
        if (e.Patterns.Invoke.TryGetPattern(out var invoke)) invoke.Invoke();
        else if (e.Patterns.Toggle.TryGetPattern(out var toggle)) toggle.Toggle();
        else e.Click();
        Thread.Sleep(200);
    }

    // ------------------------------------------------------------------ scrolling and zoom

    public static void ScrollTo(StressRun run, double percent)
    {
        var scroll = run.Session.Find(cf => cf.ByAutomationId("PageScroll"));
        if (scroll?.Patterns.Scroll.TryGetPattern(out var p) == true && p.VerticallyScrollable.ValueOrDefault)
            p.SetScrollPercent(-1, Math.Clamp(percent, 0, 100));
        Thread.Sleep(300);
    }

    public static void Wheel(StressRun run, int notches)
    {
        var area = run.Session.PageArea;
        Mouse.Position = new Point(area.Left + area.Width / 2, area.Top + area.Height / 2);
        Mouse.Scroll(notches);
        Thread.Sleep(200);
    }

    /// <summary>Moves the mouse a little as a real one would. Setting its position alone doesn't always tell the app that it moved.</summary>
    public static void Nudge()
    {
        for (var i = 0; i < 4; i++) { mouse_event(1 /* MOUSEEVENTF_MOVE */, i % 2 == 0 ? 2 : -2, 1, 0, 0); Thread.Sleep(30); }
    }

    /// <summary>Drags with the left button from where the mouse is, up (negative) or down.</summary>
    public static void DragBy(int dy)
    {
        mouse_event(2 /* MOUSEEVENTF_LEFTDOWN */, 0, 0, 0, 0);
        for (var i = 0; i < Math.Abs(dy) / 4; i++) { mouse_event(1, 0, Math.Sign(dy) * 4, 0, 0); Thread.Sleep(12); }
        mouse_event(4 /* MOUSEEVENTF_LEFTUP */, 0, 0, 0, 0);
    }

    /// <summary>Like <see cref="DragBy"/>, but all in one movement, with no time between pressing and letting go.</summary>
    public static void Flick(int dy)
    {
        var (x, y) = (Mouse.Position.X, Mouse.Position.Y);
        mouse_event(2 /* MOUSEEVENTF_LEFTDOWN */, 0, 0, 0, 0);
        Native.MouseMove(new Point(x, y + dy));
        mouse_event(4 /* MOUSEEVENTF_LEFTUP */, 0, 0, 0, 0);
    }

    /// <summary>Drags with the left button from one point to another.</summary>
    public static void Drag(Point from, Point to)
    {
        Mouse.Position = from;
        Nudge();
        mouse_event(2 /* MOUSEEVENTF_LEFTDOWN */, 0, 0, 0, 0);
        for (var i = 0; i < 600; i++)
        {
            int dx = to.X - Mouse.Position.X, dy = to.Y - Mouse.Position.Y;
            if (Math.Abs(dx) + Math.Abs(dy) < 8) break;
            mouse_event(1 /* MOUSEEVENTF_MOVE */, Math.Clamp(dx, -5, 5), Math.Clamp(dy, -5, 5), 0, 0);
            Thread.Sleep(10);
        }
        mouse_event(4 /* MOUSEEVENTF_LEFTUP */, 0, 0, 0, 0);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, int dx, int dy, uint data, nuint extra);

    public static bool ZoomShown(StressRun run) => run.Session.Find(cf => cf.ByAutomationId("ZoomPill")) is { } pill && !pill.Offscreen();

    /// <summary>The zoom level. Quill hides it when idle, which reads as "100%" here, so ask right after zooming.</summary>
    public static string ZoomLabel(StressRun run)
    {
        var pill = run.Session.Find(cf => cf.ByAutomationId("ZoomPill"));
        return pill is null || pill.Offscreen() ? "100%" : pill.SafeName();
    }

    // ------------------------------------------------------------------ ink

    /// <summary>Somewhere to write that's below the page's text: blank space, a drawing area, or the space after the last block.</summary>
    public static Point SpaceBelowText(StressRun run)
    {
        ScrollTo(run, 100);
        var area = run.Session.PageArea;
        var blocks = run.Session.VisibleTextBlocks();
        var x = blocks.Count > 0 ? blocks[^1].BoundingRectangle.Left + 40 : area.Left + area.Width / 4;
        var y = blocks.Count > 0 ? blocks[^1].BoundingRectangle.Bottom + 70 : area.Top + area.Height / 2;
        y = Math.Min(y, area.Bottom - 170);
        return new Point(x, y);
    }

    /// <summary>Writes a few "words" of handwriting starting at <paramref name="origin"/>. Returns the number of strokes.</summary>
    public static int Handwrite(StressRun run, Point origin, int words, PenEnd end = PenEnd.Tip, double scale = 1)
    {
        var count = 0;
        var area = run.Session.PageArea;
        var x = origin.X;
        var y = origin.Y;
        for (var w = 0; w < words; w++)
        {
            foreach (var stroke in Strokes.Word(new Point(x, y), run.Rng, scale))
            {
                run.Pen.Stroke(Clamp(stroke, area), end);
                count++;
            }
            x += (int)(140 * scale);
            if (x > area.Right - 200) { x = origin.X; y += (int)(60 * scale); }
        }
        run.Log($"handwriting: {count} strokes at {origin} ({end})");
        return count;
    }

    public static List<Point> Clamp(IEnumerable<Point> pts, Rectangle area) =>
        pts.Select(p => new Point(Math.Clamp(p.X, area.Left + 30, area.Right - 30), Math.Clamp(p.Y, area.Top + 30, area.Bottom - 30))).ToList();

    public static void SetWriteOverText(StressRun run, bool on, ref bool state)
    {
        if (state == on) return;
        var button = run.Session.WaitFor(cf => cf.ByAutomationId("WriteOverTextButton"), Short, "the write-over-text button");
        Invoke(button);
        state = on;
        run.Log($"write over text: {(on ? "on" : "off")}");
    }

    /// <summary>Picks an ink tool on the toolbar ("Pen", "Eraser", "Lasso", "Highlighter", "Line", "Shape").</summary>
    public static void PickTool(StressRun run, string tool)
    {
        var button = run.Session.Find(cf => cf.ByAutomationId("Tool" + tool));
        if (button is null) throw new StressFailure($"The {tool} tool isn't on the toolbar.");
        Invoke(button);
        // Tapping the tool that's already on opens its options: close them.
        Thread.Sleep(150);
        if (run.Session.FindAnywhere(cf => cf.ByControlType(ControlType.Slider)) is not null) QuillSession.Press(VirtualKeyShort.ESCAPE);
        run.Log($"tool: {tool}");
    }

    // ------------------------------------------------------------------ dialogs

    /// <summary>Fills in a Save As dialog with <paramref name="path"/> and saves, typing like a person.</summary>
    public static void SaveAs(StressRun run, string path)
    {
        var dialog = WaitForDialog(run, "Save As", "Save") ?? throw new StressFailure("The Save As dialog didn't open.");
        run.Log($"dialog: {dialog.Describe()}");
        var name = dialog.FindFirstDescendant(cf => cf.ByAutomationId("1001"))
                   ?? dialog.FindAllDescendants(cf => cf.ByControlType(ControlType.Edit)).FirstOrDefault(e => e.SafeName().StartsWith("File name"))
                   ?? throw new StressFailure("No file name box in the Save As dialog.");
        TypeInto(name, path);
        QuillSession.Press(VirtualKeyShort.RETURN);
        run.Log($"save as: {path}");
        WaitUntilClosed(run, dialog, "Save As");
    }

    /// <summary>Picks the file at <paramref name="path"/> in an Open dialog.</summary>
    public static void OpenFile(StressRun run, string path)
    {
        var dialog = WaitForDialog(run, "Open") ?? throw new StressFailure("The Open dialog didn't open.");
        run.Log($"dialog: {dialog.Describe()}");
        var name = dialog.FindFirstDescendant(cf => cf.ByAutomationId("1148").And(cf.ByControlType(ControlType.Edit)))
                   ?? dialog.FindAllDescendants(cf => cf.ByControlType(ControlType.Edit)).FirstOrDefault(e => e.SafeName().StartsWith("File name"))
                   ?? throw new StressFailure("No file name box in the Open dialog.");
        TypeInto(name, path);
        QuillSession.Press(VirtualKeyShort.RETURN);
        run.Log($"open file: {path}");
        WaitUntilClosed(run, dialog, "Open");
    }

    /// <summary>Picks <paramref name="folder"/> in a Select Folder dialog.</summary>
    public static void PickFolder(StressRun run, string folder)
    {
        var dialog = WaitForDialog(run, "Select Folder", "Select a folder", "Choose", "Open", "Browse") ?? throw new StressFailure("The folder picker didn't open.");
        run.Log($"dialog: {dialog.Describe()}");
        var box = dialog.FindFirstDescendant(cf => cf.ByAutomationId("1152"))
                  ?? dialog.FindAllDescendants(cf => cf.ByControlType(ControlType.Edit)).FirstOrDefault(e => e.SafeName().StartsWith("Folder", StringComparison.OrdinalIgnoreCase))
                  ?? throw new StressFailure("No folder box in the folder picker. Edits: " +
                     string.Join(", ", dialog.FindAllDescendants(cf => cf.ByControlType(ControlType.Edit)).Select(e => e.Describe())));
        TypeInto(box, folder);
        // Enter goes into the folder; "Select Folder" then picks it.
        QuillSession.Press(VirtualKeyShort.RETURN);
        Thread.Sleep(1200);
        for (var attempt = 0; attempt < 3 && !Closed(run, dialog); attempt++)
        {
            var select = dialog.FindAllDescendants(cf => cf.ByControlType(ControlType.Button))
                .FirstOrDefault(b => b.SafeId() == "1" || b.SafeName().StartsWith("Select Folder"));
            if (select is null) break;
            Invoke(select);
            Thread.Sleep(1200);
        }
        run.Log($"pick folder: {folder}");
        WaitUntilClosed(run, dialog, "folder picker");
    }

    private static void TypeInto(AutomationElement box, string text)
    {
        box.Focus();
        Thread.Sleep(150);
        QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
        Keyboard.Type(text);
        Thread.Sleep(300);
    }

    private static bool Closed(StressRun run, AutomationElement dialog)
    {
        try { return dialog.Properties.ProcessId.ValueOrDefault == 0 || run.Session.FindDialog(dialog.SafeName()) is null; }
        catch { return true; }
    }

    private static void WaitUntilClosed(StressRun run, AutomationElement dialog, string what)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.Elapsed < TimeSpan.FromSeconds(10))
        {
            if (Closed(run, dialog)) return;
            Thread.Sleep(300);
        }
        var edits = string.Join(", ", dialog.FindAllDescendants(cf => cf.ByControlType(ControlType.Edit)).Select(e => e.Describe() + "=" + GetText(e)));
        throw new StressFailure($"The {what} dialog is still open after entering the path. Its boxes: {edits}");
    }

    private static FlaUI.Core.AutomationElements.Window? WaitForDialog(StressRun run, params string[] titles)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.Elapsed < TimeSpan.FromSeconds(20))
        {
            run.Session.EnsureAlive("waiting for a file dialog");
            var d = run.Session.FindDialog(titles);
            if (d is not null) { Thread.Sleep(600); return d; }
            Thread.Sleep(300);
        }
        return null;
    }

    /// <summary>Closes any dialog, menu or picker left open (random actions can open a file picker or a menu).</summary>
    public static void DismissStrays(StressRun run)
    {
        var s = run.Session;
        for (var i = 0; i < 6; i++)
        {
            var dialog = s.FindDialog("Open", "Save As", "Select Folder", "Save", "Insert");
            if (dialog is null) break;
            // A message on top of it ("File not found") has to go first.
            while (dialog.FindFirstChild(cf => cf.ByControlType(ControlType.Window)) is { } message) dialog = message.AsWindow();
            run.Log($"closing stray dialog: {dialog.SafeName()}");
            var cancel = dialog.FindFirstDescendant(cf => cf.ByAutomationId("2").And(cf.ByControlType(ControlType.Button)));
            if (cancel is not null) Invoke(cancel);
            else { dialog.Focus(); QuillSession.Press(VirtualKeyShort.ESCAPE); }
            Thread.Sleep(400);
        }
        // "Select an app to open this file" (mashed keys can press a page's Open file location button). Its window has no
        // title to find it by.
        foreach (var p in Process.GetProcessesByName("OpenWith"))
        {
            run.Log("closing Windows' app picker");
            try { p.Kill(); } catch { /* already gone */ }
        }
        // Quill's own dialogs (rename, Markdown options, restore...) have a Cancel button. Never "Close": that's
        // also the window's own close button.
        var cancelButton = s.FindAnywhere(cf => cf.ByControlType(ControlType.Button).And(cf.ByName("Cancel")));
        if (cancelButton is not null && !cancelButton.Offscreen()) { run.Log("pressing stray Cancel"); Invoke(cancelButton); }
        if (s.FindAnywhere(cf => cf.ByControlType(ControlType.Menu)) is not null) QuillSession.Press(VirtualKeyShort.ESCAPE);
    }
}

/// <summary>Fake handwriting: loops, sticks, waves and zigzags that look and move like letters.</summary>
public static class Strokes
{
    public static IEnumerable<List<Point>> Word(Point origin, Random rng, double scale = 1)
    {
        var x = (double)origin.X;
        var letters = rng.Next(3, 7);
        // Joined-up letters are one stroke; printed ones a stroke each.
        var joined = rng.Next(3) == 0;
        var current = new List<Point>();
        for (var i = 0; i < letters; i++)
        {
            var width = (14 + rng.Next(14)) * scale;
            var height = (18 + rng.Next(16)) * scale;
            var pts = rng.Next(4) switch
            {
                0 => Loop(x, origin.Y, width, height),
                1 => Stick(x, origin.Y, width, height * 1.4),
                2 => Wave(x, origin.Y, width, height),
                _ => Zig(x, origin.Y, width, height),
            };
            if (joined) current.AddRange(pts);
            else yield return pts;
            x += width + (joined ? 2 : 6 * scale);
        }
        if (joined && current.Count > 0) yield return current;
    }

    private static List<Point> Loop(double x, double y, double w, double h)
    {
        var pts = new List<Point>();
        for (var t = 0.0; t <= Math.PI * 2.1; t += 0.18)
            pts.Add(P(x + w / 2 + Math.Cos(t + Math.PI / 2) * w / 2, y - h / 2 + Math.Sin(t + Math.PI / 2) * h / 2));
        return pts;
    }

    private static List<Point> Stick(double x, double y, double w, double h)
    {
        var pts = new List<Point>();
        for (var t = 0.0; t <= 1; t += 0.06) pts.Add(P(x + w * 0.3 + t * 3, y - h + t * h));
        for (var t = 0.0; t <= 1; t += 0.15) pts.Add(P(x + w * 0.3 + 3 + t * w * 0.6, y - Math.Sin(t * Math.PI) * 4));
        return pts;
    }

    private static List<Point> Wave(double x, double y, double w, double h)
    {
        var pts = new List<Point>();
        for (var t = 0.0; t <= 1; t += 0.05) pts.Add(P(x + t * w, y - h / 2 - Math.Sin(t * Math.PI * 2) * h / 2));
        return pts;
    }

    private static List<Point> Zig(double x, double y, double w, double h)
    {
        var pts = new List<Point>();
        double[] xs = { 0, 0.25, 0.5, 0.75, 1 };
        for (var i = 0; i < xs.Length - 1; i++)
            for (var t = 0.0; t < 1; t += 0.2)
            {
                var ya = i % 2 == 0 ? y : y - h;
                var yb = i % 2 == 0 ? y - h : y;
                pts.Add(P(x + (xs[i] + (xs[i + 1] - xs[i]) * t) * w, ya + (yb - ya) * t));
            }
        return pts;
    }

    /// <summary>A line from a to b, sampled every few pixels.</summary>
    public static List<Point> Line(Point a, Point b)
    {
        var pts = new List<Point>();
        var steps = Math.Max(4, (int)(Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2)) / 4));
        for (var i = 0; i <= steps; i++) pts.Add(P(a.X + (b.X - a.X) * (double)i / steps, a.Y + (b.Y - a.Y) * (double)i / steps));
        return pts;
    }

    /// <summary>A closed loop around a rectangle (for lasso selection).</summary>
    public static List<Point> Around(Rectangle r)
    {
        var pts = new List<Point>();
        double cx = r.Left + r.Width / 2.0, cy = r.Top + r.Height / 2.0, rx = r.Width / 2.0 + 30, ry = r.Height / 2.0 + 30;
        for (var t = 0.0; t <= Math.PI * 2.05; t += 0.08) pts.Add(P(cx + Math.Cos(t) * rx, cy + Math.Sin(t) * ry));
        return pts;
    }

    private static Point P(double x, double y) => new((int)Math.Round(x), (int)Math.Round(y));
}
