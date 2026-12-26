using System.Diagnostics;
using System.Drawing;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Quill.Core;
using Quill.Core.Ink;
using Quill.Core.Model;
using Quill.Core.Text;

namespace Quill.StressTests;

/// <summary>
/// The scripted scenarios: what people do in Quill, each one checked against what Quill saved. Names (for --only):
/// create-page, fast-enter, pen-writing, write-over-text, zoom, drag-blocks, eraser-and-lasso, undo-redo, slash-menu, delete-blank-line,
/// undo-after-typing, select-all-undo, title, title-place, navigate, text-size, export-pdf, page-dividers, page-view, page-view-pen, page-view-stress, pdf-pages, export-markdown, big-page, scroll-over, restart, tour, plus "chaos" for the random actions.
/// </summary>
public sealed class Scenarios(StressRun run)
{
    private static readonly TimeSpan SaveWait = TimeSpan.FromSeconds(15);
    private string? _page;          // the page this round works on
    private string _marker = "";    // a word typed on it, to find again after a restart
    private bool _writeOverText;

    public void RunRound()
    {
        var r = run.Round;
        _page = null;
        run.Step("create-page", CreatePage);
        run.Step("fast-enter", FastEnter);
        run.Step("pen-writing", PenWriting);
        run.Step("write-over-text", WriteOverText);
        run.Step("zoom", Zoom);
        run.Step("drag-blocks", DragBlocks);
        run.Step("eraser-and-lasso", EraserAndLasso);
        run.Step("undo-redo", UndoRedo);
        run.Step("slash-menu", SlashMenu);
        run.Step("delete-blank-line", DeleteBlankLine);
        run.Step("undo-after-typing", UndoAfterTyping);
        run.Step("select-all-undo", SelectAllUndo);
        run.Step("title", Title);
        run.Step("title-place", TitlePlace);
        run.Step("navigate", Navigate);
        run.Step("text-size", TextSize);
        run.Step("export-pdf", ExportPdf);
        run.Step("page-dividers", PageDividers);
        run.Step("page-view", PageView);
        run.Step("page-view-pen", PageViewPen);
        run.Step("page-view-stress", PageViewStress);
        run.Step("pdf-pages", PdfPages);
        run.Step("export-markdown", ExportMarkdown);
        run.Step("big-page", BigPage);
        run.Step("scroll-over", new ScrollOver(run).Run);
        run.Step("restart", Restart);
        run.Step("tour", Tour);
    }

    /// <summary>The round's page, made now if an earlier step that would have made it was skipped or failed.</summary>
    private string WorkPage()
    {
        if (_page is not null && LibraryProbe.FindPage(run.Options.Data!, _page) is not null)
        {
            Ui.OpenPage(run, _page);
            return _page;
        }
        _page = $"Stress {run.Round}-{run.Rng.Next(1000, 9999)}";
        _marker = $"marker{run.Rng.Next(100000, 999999)}";
        Ui.NewPage(run, _page);
        QuillSession.TypeText($"First line {_marker}");
        return _page;
    }

    // ------------------------------------------------------------------ typing

    private void CreatePage()
    {
        _page = $"Stress {run.Round}-{run.Rng.Next(1000, 9999)}";
        _marker = $"marker{run.Rng.Next(100000, 999999)}";
        Ui.CheckNewMenu(run);
        Ui.NewPage(run, _page);
        run.Log("typing the page");
        QuillSession.TypeLines(new[]
        {
            $"First line {_marker}",
            "# Heading for the stress test",
            "A paragraph with some words, numbers 12345 and symbols !@#$%^&*() plus accents: café, naïve, Zürich.",
            "- first bullet",
            "second bullet",
            "",
            "[] a checklist item",
            "",
            "> a quote to finish the list",
            "",
            "## Code",
        });
        QuillSession.NewLine();
        var beforeCode = run.Session.Focused();
        QuillSession.TypeText("```");
        Thread.Sleep(200);
        QuillSession.WaitForTextFocus(beforeCode, 1000); // the block becomes a code block
        // Inside the code block, Enter is a new line of code.
        QuillSession.TypeLines(new[]
        {
            "for (int i = 0; i < 10; i++)",
            "{",
            "    Console.WriteLine(i * i);",
            "}",
        }, sameBlock: true);
        var inCode = run.Session.Focused();
        QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.RETURN); // out of the code block
        QuillSession.WaitForTextFocus(inCode);
        QuillSession.TypeText("After the code block.");

        var page = LibraryProbe.WaitForPage(run.Options.Data!, _page, p =>
            LibraryProbe.AllText(p).Contains(_marker) && LibraryProbe.AllText(p).Contains("After the code block") &&
            p.Blocks.Any(b => b.Type == BlockType.Code && (b.Text ?? "").Contains("Console.WriteLine")), SaveWait);
        if (page is null) throw new StressFailure($"The page \"{_page}\" was never saved.");
        var text = LibraryProbe.AllText(page);
        var missing = new List<string>();
        if (!text.Contains(_marker)) missing.Add("the first line");
        if (!page.Blocks.Any(b => b.Type == BlockType.Heading1)) missing.Add("the # heading");
        if (!page.Blocks.Any(b => b.Type == BlockType.Bullet)) missing.Add("the bullet list");
        if (!page.Blocks.Any(b => b.Type == BlockType.Checklist)) missing.Add("the checklist");
        if (!page.Blocks.Any(b => b.Type == BlockType.Code && (b.Text ?? "").Contains("Console.WriteLine"))) missing.Add("the code block");
        if (!text.Contains("After the code block")) missing.Add("the line after the code block");
        if (missing.Count > 0) throw new StressFailure($"Saved page is missing {string.Join(", ", missing)}. Blocks: " +
            string.Join(" | ", page.Blocks.Select(b => $"{b.Type}:{Trim(b.Text)}")));
    }

    /// <summary>
    /// A fast typist: each line's last key and Enter land close together (as with key rollover). Every line must
    /// survive. Quill takes the text for a split from the block's last sync with the text box, so text typed just
    /// before Enter can be lost.
    /// </summary>
    private void FastEnter()
    {
        var title = WorkPage();
        Ui.FocusEnd(Ui.LastTextBlock(run));
        QuillSession.NewLine();
        var lines = Enumerable.Range(1, 8).Select(i => $"fast{i}x{run.Rng.Next(1000, 9999)}").ToList();
        foreach (var line in lines)
        {
            foreach (var c in line) { Keyboard.Type(c); Thread.Sleep(QuillSession.KeyDelayMs); }
            Keyboard.Type(VirtualKeyShort.RETURN); // no pause before Enter
            QuillSession.WaitForTextFocus(null, 800);
        }
        var page = LibraryProbe.WaitForPage(run.Options.Data!, title, p => lines.All(l => LibraryProbe.AllText(p).Contains(l)), SaveWait);
        var text = page is null ? "" : LibraryProbe.AllText(page);
        var lost = lines.Where(l => !text.Contains(l)).ToList();
        if (lost.Count > 0)
            throw new StressFailure($"Typing a line and pressing Enter right after the last key lost {lost.Count} of {lines.Count} lines " +
                $"(e.g. \"{lost[0]}\"). Quill's Enter splits the block's last synced text, not what's in the text box.");
    }

    // ------------------------------------------------------------------ ink

    /// <summary>The page as saved. A page that was only just made is saved a moment later.</summary>
    private Page SavedPage(string title) =>
        LibraryProbe.WaitForPage(run.Options.Data!, title, _ => true, SaveWait)
        ?? throw new StressFailure($"\"{title}\" wasn't saved within {SaveWait.TotalSeconds:0} s.");

    private void PenWriting()
    {
        var title = WorkPage();
        var before = LibraryProbe.InkStrokes(SavedPage(title));
        var drawn = Ui.Handwrite(run, Ui.SpaceBelowText(run), 3);
        var page = LibraryProbe.WaitForPage(run.Options.Data!, title, p => LibraryProbe.InkStrokes(p) >= before + drawn / 2, SaveWait);
        var after = page is null ? 0 : LibraryProbe.InkStrokes(page);
        if (after >= before + drawn / 2) return;

        if (run.Pen.Synthetic)
        {
            // The simulated pen didn't reach Quill: carry on with mouse ink so the rest of the run still writes.
            run.SwitchToMouseInk($"{drawn} simulated pen strokes left {after - before} strokes on the page");
            Ui.OpenPage(run, title);
            drawn = Ui.Handwrite(run, Ui.SpaceBelowText(run), 3);
            page = LibraryProbe.WaitForPage(run.Options.Data!, title, p => LibraryProbe.InkStrokes(p) >= after + drawn / 2, SaveWait);
            var mouseAfter = page is null ? 0 : LibraryProbe.InkStrokes(page);
            if (mouseAfter >= after + drawn / 2) return;
            throw new StressFailure($"Neither the simulated pen nor mouse ink saved strokes ({drawn} drawn, {mouseAfter - after} saved).");
        }
        throw new StressFailure($"Drew {drawn} strokes below the text but the page saved {after - before}.");
    }

    private void WriteOverText()
    {
        var title = WorkPage();
        Ui.ScrollTo(run, 0);
        var blocks = run.Session.VisibleTextBlocks();
        if (blocks.Count == 0) throw new StressFailure("No text on screen to write over.");
        var before = LibraryProbe.Annotations(SavedPage(title));
        var drawn = 0;
        try
        {
            Ui.SetWriteOverText(run, true, ref _writeOverText);
            foreach (var block in blocks.Take(3))
            {
                var r = block.BoundingRectangle;
                // Underline it, strike part of it through, and circle a word.
                run.Pen.Stroke(Strokes.Line(new Point(r.Left + 10, r.Bottom - 2), new Point(r.Left + Math.Min(300, r.Width - 20), r.Bottom - 2)));
                run.Pen.Stroke(Strokes.Line(new Point(r.Left + 20, r.Top + r.Height / 2), new Point(r.Left + 160, r.Top + r.Height / 2 + 3)));
                run.Pen.Stroke(Strokes.Around(new Rectangle(r.Left + 30, r.Top + 4, 80, Math.Max(10, r.Height - 8))));
                drawn += 3;
            }
            drawn += Ui.Handwrite(run, new Point(blocks[0].BoundingRectangle.Left + 380, blocks[0].BoundingRectangle.Bottom - 6), 1);
        }
        finally
        {
            Ui.SetWriteOverText(run, false, ref _writeOverText);
        }
        var page = LibraryProbe.WaitForPage(run.Options.Data!, title, p => LibraryProbe.Annotations(p) >= before + drawn / 2, SaveWait);
        var after = page is null ? 0 : LibraryProbe.Annotations(page);
        if (after < before + drawn / 2)
            throw new StressFailure($"Wrote {drawn} strokes over the text but the page saved {after - before} write-over strokes.");
        // Typing into annotated text must keep the ink and the text.
        Ui.FocusEnd(run.Session.VisibleTextBlocks()[0]);
        QuillSession.TypeText(" typed after writing over");
        Thread.Sleep(300);
        QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.HOME);
        QuillSession.NewLine();
        QuillSession.TypeText("New line above the writing");
        page = LibraryProbe.WaitForPage(run.Options.Data!, title, p => LibraryProbe.AllText(p).Contains("New line above the writing"), SaveWait);
        if (page is null || LibraryProbe.Annotations(page) < after)
            throw new StressFailure($"Editing text under the writing lost strokes ({after} before, {(page is null ? 0 : LibraryProbe.Annotations(page))} after).");
    }

    private void Zoom()
    {
        var title = WorkPage();
        Ui.FocusEnd(Ui.LastTextBlock(run));
        for (var i = 0; i < 3; i++) QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.OEM_PLUS);
        Thread.Sleep(700);
        var zoomed = Ui.ZoomLabel(run);
        // Ctrl+= is what the README and the shortcuts list promise, also while typing. Note it and carry on with
        // Ctrl+numpad plus and Ctrl+wheel, so the rest of the zoom checks still run.
        var keysWhileTyping = zoomed != "100%";
        run.Log($"zoom after Ctrl+= x3 in text: {zoomed} (focus: {run.Session.Focused().Describe()})");
        if (!keysWhileTyping)
        {
            for (var i = 0; i < 3; i++) QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.ADD);
            Thread.Sleep(700);
            zoomed = Ui.ZoomLabel(run);
            run.Log($"zoom after Ctrl+numpad plus x3: {zoomed}");
        }
        if (zoomed == "100%")
        {
            var a = run.Session.PageArea;
            Native.MouseMove(new Point(a.Left + a.Width / 2, a.Top + a.Height / 3));
            using (Keyboard.Pressing(VirtualKeyShort.CONTROL)) for (var i = 0; i < 4; i++) { Mouse.Scroll(1); Thread.Sleep(80); }
            Thread.Sleep(700);
            zoomed = Ui.ZoomLabel(run);
            run.Log($"zoom after Ctrl+wheel x4: {zoomed}");
        }
        if (zoomed == "100%") throw new StressFailure("Neither Ctrl+=, Ctrl+numpad plus nor Ctrl+wheel zoomed in (or the zoom label isn't readable).");
        // Write and type while zoomed in.
        var before = LibraryProbe.InkStrokes(SavedPage(title));
        var drawn = Ui.Handwrite(run, Ui.SpaceBelowText(run), 1, scale: 1.6);
        Ui.FocusEnd(Ui.LastTextBlock(run));
        QuillSession.TypeText(" zoomed typing");
        // Ctrl+wheel in and out, then zoom far out and back.
        var area = run.Session.PageArea;
        Native.MouseMove(new Point(area.Left + area.Width / 2, area.Top + area.Height / 3));
        using (Keyboard.Pressing(VirtualKeyShort.CONTROL))
        {
            for (var i = 0; i < 6; i++) { Mouse.Scroll(1); Thread.Sleep(60); }
            for (var i = 0; i < 14; i++) { Mouse.Scroll(-1); Thread.Sleep(60); }
        }
        Thread.Sleep(500);
        for (var i = 0; i < 6; i++) QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.OEM_MINUS);
        Thread.Sleep(400);
        drawn += Ui.Handwrite(run, Ui.SpaceBelowText(run), 1, scale: 0.7);
        QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_0);
        Thread.Sleep(700);
        var reset = Ui.ZoomLabel(run);
        if (reset != "100%") throw new StressFailure($"Ctrl+0 left the zoom at {reset}.");
        var page = LibraryProbe.WaitForPage(run.Options.Data!, title, p => LibraryProbe.InkStrokes(p) >= before + drawn / 2, SaveWait);
        if (page is null || LibraryProbe.InkStrokes(page) < before + drawn / 2)
            throw new StressFailure($"Strokes written while zoomed weren't saved ({drawn} drawn, {(page is null ? 0 : LibraryProbe.InkStrokes(page)) - before} saved).");
        if (!LibraryProbe.AllText(page).Contains("zoomed typing")) throw new StressFailure("Text typed while zoomed wasn't saved.");
        if (!keysWhileTyping) throw new StressFailure("Ctrl+= with the caret in text didn't zoom (the rest of the zoom checks passed).");
    }

    private void DragBlocks()
    {
        // First on a page with plain text only, so no writing over text joins the blocks (joined blocks move as one,
        // which can rightly leave the order as it was).
        var plain = $"Drag {run.Round}-{run.Rng.Next(1000, 9999)}";
        Ui.NewPage(run, plain);
        QuillSession.TypeLines(new[] { "Drag line A", "Drag line B", "Drag line C", "Drag line D", "Drag line E" });
        var plainBefore = LibraryProbe.WaitForPage(run.Options.Data!, plain, p => p.Blocks.Count(b => b.Type != BlockType.Ink) >= 5, SaveWait);
        if (plainBefore is null) throw new StressFailure("The five lines typed for the drag test weren't saved.");
        var plainOrder = (Page p) => string.Join("|", p.Blocks.Where(b => b.Type != BlockType.Ink).Select(b => b.Id));
        Ui.ScrollTo(run, 0);
        {
            var vb = run.Session.VisibleTextBlocks();
            if (vb.Count < 4) throw new StressFailure($"Only {vb.Count} text blocks on screen on the plain page.");
            var from = vb[1].BoundingRectangle;
            var to = vb[3].BoundingRectangle;
            Mouse.MoveTo(new Point(from.Left + 20, from.Top + from.Height / 2));
            Thread.Sleep(400);
            var grip = run.Session.FindAll(cf => cf.ByControlType(ControlType.Button).And(cf.ByName("Move block or open block options")))
                .Where(g => !g.Offscreen())
                .OrderBy(g => Math.Abs(g.BoundingRectangle.Top + g.BoundingRectangle.Height / 2 - (from.Top + Math.Min(from.Height, 40) / 2)))
                .FirstOrDefault() ?? throw new StressFailure("No block grip appeared on hover (plain page).");
            var start = new Point(grip.BoundingRectangle.Left + grip.BoundingRectangle.Width / 2, grip.BoundingRectangle.Top + grip.BoundingRectangle.Height / 2);
            var end = new Point(start.X, to.Bottom - 4);
            run.Log($"plain page: drag block grip {start} -> {end}");
            Native.MouseMove(start);
            Thread.Sleep(100);
            Mouse.Down(MouseButton.Left);
            for (var i = 1; i <= 25; i++)
            {
                Native.MouseMove(new Point(start.X, start.Y + (end.Y - start.Y) * i / 25));
                Thread.Sleep(20);
            }
            Thread.Sleep(150);
            Mouse.Up(MouseButton.Left);
            Thread.Sleep(500);
            var after = LibraryProbe.WaitForPage(run.Options.Data!, plain, p => plainOrder(p) != plainOrder(plainBefore), SaveWait);
            if (after is null || plainOrder(after) == plainOrder(plainBefore))
                throw new StressFailure("Dragging a block's grip with the mouse on a plain-text page didn't change the block order.");
            run.Log("plain page: block order changed");
        }

        var title = WorkPage();
        Ui.ScrollTo(run, 0);
        var order = (Page p) => string.Join("|", p.Blocks.Where(b => b.Type != BlockType.Ink).Select(b => b.Id));
        var before = order(SavedPage(title));
        var blocks = run.Session.VisibleTextBlocks();
        if (blocks.Count < 4) throw new StressFailure($"Only {blocks.Count} text blocks on screen; need 4 to drag one.");
        var moves = 0;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            blocks = run.Session.VisibleTextBlocks();
            var from = blocks[1 + attempt].BoundingRectangle;
            var to = blocks[Math.Min(blocks.Count - 1, 3 + attempt)].BoundingRectangle;
            // Hover so the grip shows, then find the grip beside this block.
            Mouse.MoveTo(new Point(from.Left + 20, from.Top + from.Height / 2));
            Thread.Sleep(400);
            var grip = run.Session.FindAll(cf => cf.ByControlType(ControlType.Button).And(cf.ByName("Move block or open block options")))
                .Where(g => !g.Offscreen())
                .OrderBy(g => Math.Abs(g.BoundingRectangle.Top + g.BoundingRectangle.Height / 2 - (from.Top + Math.Min(from.Height, 40) / 2)))
                .FirstOrDefault();
            if (grip is null) throw new StressFailure("No block grip appeared on hover.");
            var start = new Point(grip.BoundingRectangle.Left + grip.BoundingRectangle.Width / 2, grip.BoundingRectangle.Top + grip.BoundingRectangle.Height / 2);
            var end = new Point(start.X, to.Bottom - 4);
            run.Log($"drag block grip {start} -> {end}");
            Native.MouseMove(start);
            Thread.Sleep(100);
            Mouse.Down(MouseButton.Left);
            for (var i = 1; i <= 25; i++)
            {
                Native.MouseMove(new Point(start.X, start.Y + (end.Y - start.Y) * i / 25));
                Thread.Sleep(20);
            }
            Thread.Sleep(150);
            Mouse.Up(MouseButton.Left);
            Thread.Sleep(500);
            moves++;
        }
        var mouseMoved = LibraryProbe.WaitForPage(run.Options.Data!, title, p => order(p) != before, TimeSpan.FromSeconds(4)) is { } pm && order(pm) != before;
        if (!mouseMoved && run.Pen.Synthetic)
        {
            // The pen reaches grips through the editor's own routing: try dragging with it too.
            blocks = run.Session.VisibleTextBlocks();
            var from = blocks[1].BoundingRectangle;
            var to = blocks[Math.Min(blocks.Count - 1, 3)].BoundingRectangle;
            run.Pen.Hover(new Point(from.Left + 20, from.Top + Math.Min(from.Height, 30) / 2));
            var grip = run.Session.FindAll(cf => cf.ByControlType(ControlType.Button).And(cf.ByName("Move block or open block options")))
                .Where(g => !g.Offscreen())
                .OrderBy(g => Math.Abs(g.BoundingRectangle.Top - from.Top))
                .FirstOrDefault();
            if (grip is not null)
            {
                var r = grip.BoundingRectangle;
                var start = new Point(r.Left + r.Width / 2, r.Top + r.Height / 2);
                run.Log($"pen drag block grip {start} -> {to.Bottom - 4}");
                run.Pen.Stroke(Strokes.Line(start, new Point(start.X, to.Bottom - 4)));
                var penMoved = LibraryProbe.WaitForPage(run.Options.Data!, title, p => order(p) != before, TimeSpan.FromSeconds(6)) is { } pp && order(pp) != before;
                if (penMoved)
                    throw new StressFailure("Dragging a block's grip with the mouse didn't move it; the same drag with the (simulated) pen did.");
            }
        }
        // A grip that drags the writing over text with its blocks, if this page has one.
        var areaGrip = run.Session.FindAll(cf => cf.ByControlType(ControlType.Button)).FirstOrDefault(g => g.SafeName().StartsWith("Drag to move this writing"));
        if (areaGrip is not null && !areaGrip.Offscreen())
        {
            var r = areaGrip.BoundingRectangle;
            var start = new Point(r.Left + r.Width / 2, r.Top + r.Height / 2);
            run.Log($"drag writing area {start}");
            Native.MouseMove(start);
            Mouse.Down(MouseButton.Left);
            for (var i = 1; i <= 20; i++) { Native.MouseMove(new Point(start.X, start.Y + i * 6)); Thread.Sleep(20); }
            Mouse.Up(MouseButton.Left);
            Thread.Sleep(400);
        }
        var page = LibraryProbe.WaitForPage(run.Options.Data!, title, p => order(p) != before, SaveWait);
        if (page is null || order(page) == before)
        {
            // Blocks joined by writing over text move as one group, and a group can't be dropped inside itself, so
            // on a page whose writing over text joins every block on screen the order rightly stays the same.
            // The plain page above is the real check.
            var now = page ?? LibraryProbe.FindPage(run.Options.Data!, title);
            if (now is not null && now.Annotations.Count > 0)
                run.Report.Note($"Round {run.Round}: dragging on the page with writing over text left the order as it was (joined blocks move as one).");
            else
                throw new StressFailure($"Dragged a block by its grip {moves} time(s) but the block order didn't change.");
            page = now;
        }
        if (page is null) return;
        if (!LibraryProbe.AllText(page).Contains(_marker)) throw new StressFailure("Dragging blocks lost text.");
    }

    private void EraserAndLasso()
    {
        var title = WorkPage();
        var origin = Ui.SpaceBelowText(run);
        var drawn = Ui.Handwrite(run, origin, 2);
        var page = LibraryProbe.WaitForPage(run.Options.Data!, title, _ => true, SaveWait)!;
        var c0 = LibraryProbe.InkStrokes(page);
        Thread.Sleep(1200);
        c0 = LibraryProbe.InkStrokes(SavedPage(title));

        // Erase across the first word.
        var y = origin.Y - 15;
        var erase = Strokes.Line(new Point(origin.X - 10, y), new Point(origin.X + 120, y));
        var c1 = c0;
        if (run.Pen.Synthetic)
        {
            run.Pen.Stroke(erase, PenEnd.Eraser);
            page = LibraryProbe.WaitForPage(run.Options.Data!, title, p => LibraryProbe.InkStrokes(p) != c0, TimeSpan.FromSeconds(5))!;
            c1 = LibraryProbe.InkStrokes(page);
            if (c1 == c0) run.Report.Note("The simulated pen's eraser end didn't erase (the eraser tool is tried instead). Worth checking with a real pen.");
        }
        if (c1 == c0)
        {
            Ui.PickTool(run, "Eraser");
            run.Pen.Stroke(erase);
            Ui.PickTool(run, "Pen");
            page = LibraryProbe.WaitForPage(run.Options.Data!, title, p => LibraryProbe.InkStrokes(p) != c0, SaveWait)!;
            c1 = LibraryProbe.InkStrokes(page);
        }
        if (c1 == c0) throw new StressFailure($"Erasing across {drawn} fresh strokes changed nothing ({c0} strokes).");

        // Lasso the second word and delete it.
        var loop = Strokes.Around(new Rectangle(origin.X + 140, origin.Y - 45, 220, 50));
        // The Select tool (the barrel button draws straight lines unless Settings changes it).
        Ui.PickTool(run, "Lasso");
        run.Pen.Stroke(loop);
        Thread.Sleep(400);
        var focusAfterLasso = run.Session.Focused().Describe();
        run.Log($"after lasso: focus {focusAfterLasso}");
        QuillSession.Press(VirtualKeyShort.DELETE);
        Thread.Sleep(300);
        Ui.PickTool(run, "Pen");
        page = LibraryProbe.WaitForPage(run.Options.Data!, title, p => LibraryProbe.InkStrokes(p) < c1, SaveWait)!;
        var c2 = LibraryProbe.InkStrokes(page);
        if (c2 >= c1) throw new StressFailure($"Lasso + Delete didn't remove strokes ({c1} before, {c2} after; keyboard focus was on {focusAfterLasso}).");
        // And undo brings them back.
        QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_Z);
        page = LibraryProbe.WaitForPage(run.Options.Data!, title, p => LibraryProbe.InkStrokes(p) > c2, SaveWait)!;
        if (LibraryProbe.InkStrokes(page) <= c2) throw new StressFailure("Ctrl+Z after deleting a lasso selection didn't bring the strokes back.");
    }

    // ------------------------------------------------------------------ editing

    private void UndoRedo()
    {
        var title = WorkPage();
        Ui.FocusEnd(Ui.LastTextBlock(run));
        QuillSession.NewLine();
        QuillSession.TypeText("undo me please");
        Thread.Sleep(300);
        for (var i = 0; i < 25; i++) { QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_Z); Thread.Sleep(20); }
        for (var i = 0; i < 25; i++) { QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_Y); Thread.Sleep(20); }
        // Mash both at full speed.
        for (var i = 0; i < 60; i++) QuillSession.Chord(VirtualKeyShort.CONTROL, run.Rng.Next(2) == 0 ? VirtualKeyShort.KEY_Z : VirtualKeyShort.KEY_Y);
        for (var i = 0; i < 40; i++) QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_Y);
        Thread.Sleep(800);
        if (LibraryProbe.FindPage(run.Options.Data!, title) is null) throw new StressFailure("The page disappeared after undo and redo.");
    }

    private void SlashMenu()
    {
        WorkPage();
        // Each safe slash command once (images and PDFs would open a file picker).
        foreach (var command in new[] { "heading", "bullet", "check", "quote", "code", "divider", "date" })
        {
            Ui.FocusEnd(Ui.LastTextBlock(run));
            QuillSession.NewLine();
            QuillSession.TypeText("/" + command);
            Thread.Sleep(450);
            QuillSession.Press(VirtualKeyShort.RETURN);
            Thread.Sleep(400);
            Ui.DismissStrays(run);
            QuillSession.TypeText($"after /{command}");
            run.Session.EnsureAlive("/" + command);
        }
        Ui.FocusEnd(Ui.LastTextBlock(run));
        QuillSession.NewLine();
        QuillSession.TypeText("/");
        Thread.Sleep(300);
        QuillSession.Press(VirtualKeyShort.DOWN, 3);
        QuillSession.Press(VirtualKeyShort.ESCAPE);
        QuillSession.TypeText("$$");
        Thread.Sleep(300);
        QuillSession.TypeText(@"E = mc^2 + \frac{a}{b} + \sqrt{x}");
        Thread.Sleep(600);
        QuillSession.Press(VirtualKeyShort.ESCAPE);
    }

    /// <summary>Delete on a blank line right below something that isn't text, with and without text further down.</summary>
    private void DeleteBlankLine()
    {
        var title = $"Delete {run.Round}-{run.Rng.Next(1000, 9999)}";
        Ui.NewPage(run, title);
        QuillSession.TypeText("Above");
        QuillSession.NewLine();
        QuillSession.TypeText("---"); // a divider, with the caret on a new blank line below it
        Thread.Sleep(500);
        QuillSession.Press(VirtualKeyShort.DELETE);
        Thread.Sleep(500);
        run.Session.EnsureAlive("Delete on a blank line below a divider, at the end of the page");
        QuillSession.TypeText(" typed next");

        QuillSession.NewLine();
        QuillSession.TypeText("---");
        Thread.Sleep(500);
        QuillSession.NewLine();
        QuillSession.TypeText("Below");
        Thread.Sleep(300);
        QuillSession.Press(VirtualKeyShort.UP);
        QuillSession.Press(VirtualKeyShort.DELETE);
        Thread.Sleep(500);
        run.Session.EnsureAlive("Delete on a blank line below a divider, with text below");
        QuillSession.TypeText("Straight ");
        var page = LibraryProbe.WaitForPage(run.Options.Data!, title, p => LibraryProbe.AllText(p).Contains("Straight Below"), SaveWait);
        var text = page is null ? "" : LibraryProbe.AllText(page);
        if (!text.Contains("Above typed next") || !text.Contains("Straight Below"))
            throw new StressFailure($"After deleting blank lines the caret wasn't in the nearest text. The page reads: \"{text.Replace("\n", " | ")}\".");
    }

    /// <summary>
    /// Ink that makes a drawing area grow upwards, then lines typed above it, then undo: only the ink may change.
    /// </summary>
    private void UndoAfterTyping()
    {
        var title = $"Undo {run.Round}-{run.Rng.Next(1000, 9999)}";
        Ui.NewPage(run, title);
        QuillSession.TypeText("Top line");
        QuillSession.NewLine();
        QuillSession.TypeText("Second line");
        Thread.Sleep(500);
        var text = Ui.LastTextBlock(run).BoundingRectangle;
        var y = text.Bottom + 90;
        run.Pen.Stroke(Strokes.Line(new Point(text.Left + 40, y), new Point(text.Left + 160, y + 10))); // a new drawing area
        Thread.Sleep(700);
        run.Pen.Stroke(Strokes.Line(new Point(text.Left + 260, y), new Point(text.Left + 270, text.Bottom - 6))); // up past its top edge
        Thread.Sleep(700);
        var drawn = LibraryProbe.WaitForPage(run.Options.Data!, title, p => LibraryProbe.InkStrokes(p) == 2, SaveWait);
        if (drawn is null || LibraryProbe.InkStrokes(drawn) != 2) throw new StressFailure("The two strokes weren't saved.");

        Ui.FocusEnd(run.Session.VisibleTextBlocks()[0]);
        foreach (var line in new[] { "Kept one", "Kept two" }) { QuillSession.NewLine(); QuillSession.TypeText(line); }
        Thread.Sleep(500);
        Ui.Invoke(run.Session.WaitFor(cf => cf.ByAutomationId("ToolbarUndo"), TimeSpan.FromSeconds(10), "the toolbar's Undo button"));

        const string expected = "Top line|Kept one|Kept two|Second line";
        static string Lines(Page p) => string.Join("|", p.Blocks.Where(b => b.Type != BlockType.Ink && b.Text.Length > 0).Select(b => b.Text));
        bool Right(Page p) => LibraryProbe.InkStrokes(p) == 1 && p.Blocks.Count(b => b.Type == BlockType.Ink) == 1 && Lines(p) == expected;
        var page = LibraryProbe.WaitForPage(run.Options.Data!, title, Right, SaveWait);
        if (page is null || !Right(page))
            throw new StressFailure($"Undoing a stroke changed other blocks. Expected 1 drawing with 1 stroke and \"{expected}\"; the page has " +
                (page is null ? "gone." : $"{page.Blocks.Count(b => b.Type == BlockType.Ink)} drawing(s) with {LibraryProbe.InkStrokes(page)} stroke(s) and \"{Lines(page)}\"."));
    }

    /// <summary>
    /// Everything on a page selected, then deleted, cut or typed over: Ctrl+Z brings back every line as it was, with its
    /// formatting and list number, around the drawings (which stay).
    /// </summary>
    private void SelectAllUndo()
    {
        var title = $"Select all {run.Round}-{run.Rng.Next(1000, 9999)}";
        if (!run.Close()) throw new StressFailure("Quill didn't close within 30 s of being asked to (it was killed).");
        using (var library = new Library(run.Options.Data!, Path.Combine(run.Options.Data!, Library.HiddenFolderName, "cache"), legacyPath: run.Options.Data!))
        {
            var section = library.Store.GetNotebooks().SelectMany(n => library.Store.GetSections(n.Id))
                .First(f => library.Store.GetPages(f.Id).Any(p => p.DisplayTitle == Ui.WelcomeTitle));
            var made = new Page { SectionId = section.Id, Title = title };
            var bold = new TextStyle { Bold = true, Color = 0xFFD93025 };
            for (var i = 0; i < 5; i++)
            {
                var ink = new Block { Type = BlockType.Ink, Height = 90 };
                var stroke = new Stroke();
                for (var k = 0; k < 30; k++) stroke.Points.Add(new StrokePoint(60 + k * 8, 45 + 20 * MathF.Sin(k / 4f), 0.5f));
                ink.Strokes.Add(stroke);
                made.Blocks.AddRange(new[]
                {
                    new Block { Type = BlockType.Heading2, Text = $"Part {i + 1}" },
                    new Block { Text = "Some bold words and a big one", Spans = { new TextSpan(5, 10, bold), new TextSpan(26, 3, new TextStyle { Size = 20, Italic = true }) } },
                    new Block { Type = BlockType.Numbered, Text = "first step" },
                    new Block { Type = BlockType.Numbered, Text = "a smaller step", Indent = 1 },
                    new Block { Type = BlockType.Numbered, Text = "second step" },
                    ink,
                    new Block { Type = BlockType.Checklist, Text = "done already", Checked = true },
                    new Block { Type = BlockType.Quote, Text = "In the middle", Align = TextAlign.Center },
                    new Block { Type = BlockType.Code, Text = "for (;;)\n{\n}" },
                });
            }
            library.Store.SavePage(made);
        }
        run.Launch();
        Ui.OpenPage(run, title);
        run.CreatedPages.Add(title);
        Thread.Sleep(1500);

        static string Saved(Page p) => string.Join("\n", p.Blocks.Select(b =>
            $"{b.Type} {b.Indent} {b.Checked} {b.Align} {b.LineSpacing} {b.JoinNext} [{b.Text}] {string.Join(" ", b.Spans)} {b.Strokes.Count} stroke(s)"));
        // What's on screen: each text box's text and height, and the list numbers beside them, in the page's order.
        string Shown() => string.Join("\n", run.Session.FindAll(cf => cf.ByAutomationId("PageScroll"))[0]
            .FindAllDescendants(cf => cf.ByAutomationId("TextBlock").Or(cf.ByControlType(ControlType.Text)))
            .Select(e => e.SafeId() == "TextBlock" ? $"[{Ui.GetText(e)}] {e.BoundingRectangle.Height} px" : e.SafeName())
            .Where(t => t.StartsWith('[') || (t.EndsWith('.') && t.Length < 4)));

        var before = Saved(SavedPage(title));
        var shownBefore = Shown();
        SetWindowsTheme(light: false);
        Thread.Sleep(1500);
        SetWindowsTheme(light: true);
        Thread.Sleep(4000); // past the save
        if (Saved(SavedPage(title)) is var recoloured && recoloured != before)
            throw new StressFailure($"Switching Windows between light and dark changed the page. Before:\n{before}\nAfter:\n{recoloured}");
        foreach (var (what, act, presses) in new (string, Action, int)[]
        {
            ("deleting", () => QuillSession.Press(VirtualKeyShort.BACK), 1),
            ("cutting", () => QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_X), 1),
            ("typing over", () => QuillSession.Press(VirtualKeyShort.KEY_H), 1),
            ("deleting again", () => QuillSession.Press(VirtualKeyShort.DELETE), 1),
        })
        {
            Ui.ScrollTo(run, 0);
            Ui.FocusEnd(run.Session.VisibleTextBlocks()[0]);
            QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
            Thread.Sleep(300);
            act();
            var gone = LibraryProbe.WaitForPage(run.Options.Data!, title, p => p.Blocks.Count == 6, SaveWait);
            if (gone?.Blocks.Count != 6 || LibraryProbe.InkStrokes(gone) != 5)
                throw new StressFailure($"After {what} everything, the page should have one line and its 5 drawings; it has {gone?.Blocks.Count} blocks.");
            if (what == "deleting") SetWindowsTheme(light: false); // recolours the first line, which is one more step in its undo
            for (var i = 0; i < presses; i++) { QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_Z); Thread.Sleep(300); }
            var back = LibraryProbe.WaitForPage(run.Options.Data!, title, p => Saved(p) == before, SaveWait);
            if (back is null || Saved(back) != before)
                throw new StressFailure($"Ctrl+Z after {what} everything didn't bring the page back. Before:\n{before}\nAfter:\n{(back is null ? "gone" : Saved(back))}");
            Ui.ScrollTo(run, 0);
            Thread.Sleep(500);
            var shown = Shown();
            if (shown != shownBefore) throw new StressFailure($"Ctrl+Z after {what} everything brought the page back looking different. Before:\n{shownBefore}\nAfter:\n{shown}");
        }
        SetWindowsTheme(light: true);
        run.Screenshot("select-all-undo");
    }

    /// <summary>Switches Windows' app theme, which Quill follows, as Settings > Personalization > Colors does.</summary>
    private static void SetWindowsTheme(bool light)
    {
        Microsoft.Win32.Registry.SetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", light ? 1 : 0);
        Native.SettingChanged("ImmersiveColorSet");
        Thread.Sleep(1000);
    }

    /// <summary>Titles keep their full width when switching pages, and the title bar follows the open page.</summary>
    private void Title()
    {
        var tag = run.Rng.Next(100, 999);
        var small = $"T{tag}";
        var wide = $"Joe- Story Options Part {tag}";
        Ui.NewPage(run, wide);
        for (var i = 0; i < 60; i++) QuillSession.NewLine();
        QuillSession.TypeText("the end");
        Ui.NewPage(run, small);
        var oneLine = TitleBox().Height;
        run.Screenshot("title-short");
        for (var i = 0; i < 3; i++)
        {
            Ui.OpenPage(run, wide);
            Thread.Sleep(300);
            var box = TitleBox();
            run.Log($"title boxes: one line {oneLine} high, \"{wide}\" {box.Width} x {box.Height}");
            if (i == 0) run.Screenshot("title-long");
            if (box.Height > oneLine * 1.4) throw new StressFailure($"\"{wide}\" wraps: its title is {box.Width} x {box.Height}, one line is {oneLine} high.");
            if (!InTitleBar(wide)) throw new StressFailure($"The title bar doesn't show \"{wide}\".");
            var app = run.Session.WaitFor(cf => cf.ByAutomationId("PART_TitleText"), TimeSpan.FromSeconds(5), "\"Quill\" in the title bar").BoundingRectangle;
            var name = run.Session.WaitFor(cf => cf.ByAutomationId("PART_SubtitleText"), TimeSpan.FromSeconds(5), "the page name in the title bar").BoundingRectangle;
            if (name.Left - app.Right < 20) throw new StressFailure($"The page name is only {name.Left - app.Right} px from \"Quill\".");
            Ui.ScrollTo(run, 0);
            var first = Position();
            Ui.ScrollTo(run, 100);
            var last = Position();
            run.Log($"page number: {first}, then {last}");
            var count = first.Split(' ')[^1];
            if (!first.StartsWith("Page 1 out of ") || count == "1" || last != $"Page {count} out of {count}")
                throw new StressFailure($"Expected the first and last page at the bottom, got \"{first}\" and \"{last}\".");
            if (i == 0) Pill();
            Ui.OpenPage(run, small);
            Thread.Sleep(300);
            if (Position() != "Page 1 out of 1") throw new StressFailure($"A one-line page shows \"{Position()}\".");
        }

        // The pill in the dark theme, zoomed in and then idle (for the screenshots).
        Relaunch("dark");
        Ui.OpenPage(run, wide);
        Thread.Sleep(1000);
        QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.ADD);
        Thread.Sleep(700);
        run.Screenshot("pill-zoomed-dark");
        Thread.Sleep(3500);
        run.Screenshot("pill-idle-dark");
        QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_0);
        Relaunch("light");

        // The pill at the bottom: the zoom level shows while scrolling and goes when idle; the page number stays put.
        void Pill()
        {
            Ui.ScrollTo(run, 50);
            if (!Ui.ZoomShown(run)) throw new StressFailure("The zoom level doesn't show while scrolling.");
            var moving = Pages();
            run.Screenshot("pill-scrolling");
            Thread.Sleep(3500);
            if (Ui.ZoomShown(run)) throw new StressFailure("The zoom level still shows after 3.5 idle seconds.");
            var idle = Pages();
            run.Screenshot("pill-idle");
            var window = run.Session.Window.BoundingRectangle;
            run.Log($"page number while scrolling {moving}, idle {idle}, window {window}");
            if (Math.Abs(idle.Left - moving.Left) > 1 || Math.Abs(idle.Top - moving.Top) > 1) throw new StressFailure($"The page number moved when idle: {moving}, then {idle}.");
            if (idle.Top < window.Top + window.Height * 0.7) throw new StressFailure($"The page number isn't at the bottom: {idle} in {window}.");
        }

        System.Drawing.Rectangle Pages() => run.Session.WaitFor(cf => cf.ByAutomationId("PagePosition"), TimeSpan.FromSeconds(5), "the page number at the bottom").BoundingRectangle;
        System.Drawing.Rectangle TitleBox() => run.Session.WaitFor(cf => cf.ByAutomationId("PageTitle"), TimeSpan.FromSeconds(5), "the page title").BoundingRectangle;
        string Position() => run.Session.WaitFor(cf => cf.ByAutomationId("PagePosition"), TimeSpan.FromSeconds(5), "the page number at the bottom").Name;
        bool InTitleBar(string text) => run.Session.FindAll(cf => cf.ByControlType(ControlType.Text).And(cf.ByName(text)))
            .Any(e => e.BoundingRectangle.Top < run.Session.Window.BoundingRectangle.Top + 56);
    }

    /// <summary>
    /// The title and date off the page, at the top left: for one page from its … menu, and as the default in Settings.
    /// The first line moves up, ink over text stays as saved, renaming still works, and the title keeps clear of the
    /// formatting bar in a narrow window.
    /// </summary>
    private void TitlePlace()
    {
        var data = run.Options.Data!;
        var tag = $"{run.Round}-{run.Rng.Next(1000, 9999)}";
        var wait = TimeSpan.FromSeconds(5);
        const string toCorner = "Move title to the corner (This document only)", toPage = "Move title to the page (This document only)";
        System.Drawing.Rectangle TitleBox() => run.Session.WaitFor(cf => cf.ByAutomationId("PageTitle"), wait, "the page title").BoundingRectangle;
        System.Drawing.Rectangle Style() => run.Session.WaitFor(cf => cf.ByAutomationId("ParagraphStyle"), wait, "the paragraph style list").BoundingRectangle;
        int FirstLine() => run.Session.AllTextBlocks()[0].BoundingRectangle.Top;
        bool InCorner() => TitleBox().Top < run.Session.WaitFor(cf => cf.ByAutomationId("PageScroll"), wait, "the page").BoundingRectangle.Top;
        string Subtitle() => run.Session.Find(cf => cf.ByAutomationId("PART_SubtitleText"))?.SafeName() ?? "";
        string Ink(Page p) => string.Join(";", p.Annotations.SelectMany(a => a.Points).Select(q => $"{q.X:0},{q.Y:0}"));
        void Expect(bool corner, string when)
        {
            if (InCorner() != corner) throw new StressFailure($"{when}, the title is at {TitleBox()}, which isn't {(corner ? "the top left corner" : "on the page")}.");
            if (!corner) return;
            // Beside the formatting bar's buttons or above them, and the date too, but never touching.
            var style = Style();
            foreach (var (what, at) in new[] { ("title", TitleBox()), ("date", run.Session.WaitFor(cf => cf.ByAutomationId("CornerDate"), wait, "the date in the corner").BoundingRectangle) })
                if (at.Right > style.Left && at.Bottom > style.Top) throw new StressFailure($"{when}, the {what} {at} runs into the formatting bar's buttons {style}.");
        }
        void Default(bool corner)
        {
            var settings = run.Session.WaitFor(cf => cf.ByAutomationId("SettingsButton"), wait, "the Settings button");
            Ui.Invoke(settings);
            Thread.Sleep(800);
            var toggle = run.Session.WaitFor(cf => cf.ByName("Show title and date on page").And(cf.ByControlType(ControlType.Button)), wait, "the title's setting");
            if ((toggle.Patterns.Toggle.Pattern.ToggleState.Value == ToggleState.On) == corner) toggle.Patterns.Toggle.Pattern.Toggle();
            Thread.Sleep(400);
            run.Screenshot($"title-setting-{(corner ? "corner" : "page")}-r{run.Round}");
            Ui.Invoke(settings);
            Thread.Sleep(600);
        }

        var title = $"Corner {tag}";
        Ui.NewPage(run, title);
        QuillSession.TypeLines(new[] { "First line to write over", "Second line", "End of the corner page" });
        var drawn = 0;
        try
        {
            Ui.SetWriteOverText(run, true, ref _writeOverText);
            var block = run.Session.VisibleTextBlocks()[0].BoundingRectangle;
            drawn = Ui.Handwrite(run, new Point(block.Left + 200, block.Bottom - 6), 1);
        }
        finally { Ui.SetWriteOverText(run, false, ref _writeOverText); }
        if (LibraryProbe.WaitForPage(data, title, p => LibraryProbe.Annotations(p) >= Math.Max(1, drawn / 2) && LibraryProbe.AllText(p).Contains("End of the corner page"), SaveWait) is null)
            throw new StressFailure("The page for the title's place was never saved with its ink.");
        Thread.Sleep(2500); // the layout the ink goes with is saved a moment later
        var ink = Ink(SavedPage(title));
        var before = FirstLine();
        Expect(false, "To begin with");
        run.Screenshot($"title-on-page-r{run.Round}");

        Ui.Invoke(SidebarMenuItem(title, toCorner));
        Thread.Sleep(800);
        run.Screenshot($"title-in-corner-r{run.Round}");
        Expect(true, "Moved to the corner");
        run.Log($"title {TitleBox()}, formatting bar from {Style()}, first line {before} then {FirstLine()}, title bar \"{Subtitle()}\"");
        if (FirstLine() > before - 40) throw new StressFailure($"The first line didn't move up: {before}, then {FirstLine()}.");
        if (Subtitle() == title) throw new StressFailure("The title bar still shows the page's name above the title in the corner.");
        if (LibraryProbe.WaitForPage(data, title, p => p.HeaderInCorner == true, SaveWait) is null) throw new StressFailure("The page's own choice wasn't saved.");

        // On sheets of paper too: the first sheet starts at the top, not behind the hidden title.
        Ui.Invoke(SidebarMenuItem(title, "Switch to paged"));
        Thread.Sleep(1500);
        run.Screenshot($"title-in-corner-paged-r{run.Round}");
        Expect(true, "In page view");
        var pageTop = run.Session.WaitFor(cf => cf.ByAutomationId("PageScroll"), wait, "the page").BoundingRectangle.Top;
        if (FirstLine() - pageTop is < 40 or > 220) throw new StressFailure($"In page view the first line is {FirstLine() - pageTop} px below the formatting bar.");
        Ui.Invoke(SidebarMenuItem(title, "Switch to pageless"));
        Thread.Sleep(1000);

        // Renaming, up in the corner.
        var renamed = $"Corner page renamed and cut short {tag}";
        Ui.Invoke(run.Session.WaitFor(cf => cf.ByName("Rename page"), wait, "the pencil beside the title"));
        Thread.Sleep(300);
        QuillSession.TypeText(renamed);
        Thread.Sleep(300);
        run.Screenshot($"title-in-corner-renaming-r{run.Round}");
        QuillSession.Press(VirtualKeyShort.RETURN);
        if (!QuillSession.WaitForTextFocus(null, 3000)) throw new StressFailure("Enter in the corner's title didn't move the caret to the page.");
        var saved = LibraryProbe.WaitForPage(data, renamed, p => p.HeaderInCorner == true, SaveWait) ?? throw new StressFailure("The name typed in the corner wasn't saved.");
        run.CreatedPages.Remove(title);
        run.CreatedPages.Add(renamed);
        if (Ink(saved) != ink) throw new StressFailure("Moving the title moved the ink over the text.");
        run.Screenshot($"title-in-corner-long-r{run.Round}");

        // Narrower, like half a screen: the formatting bar makes room.
        var window = run.Session.Window;
        var frame = window.Patterns.Window.Pattern; // starts maximized, which can't be resized
        frame.SetWindowVisualState(WindowVisualState.Normal);
        Thread.Sleep(600);
        var size = window.BoundingRectangle.Size;
        foreach (var width in new[] { 1800, 1650, 1500, 1400, 1300, 1200, 1050, 900, 700 })
        {
            window.Patterns.Transform.Pattern.Resize(width, size.Height);
            Thread.Sleep(800);
            run.Screenshot($"title-in-corner-{width}-r{run.Round}");
            run.Log($"window {width} wide: title {TitleBox()}, formatting bar from {Style()}");
            Expect(true, $"In a window {width} wide");
        }
        window.Patterns.Transform.Pattern.Resize(size.Width, size.Height);
        frame.SetWindowVisualState(WindowVisualState.Maximized);
        Thread.Sleep(600);

        // As the default: new pages follow it.
        Default(true);
        try
        {
            var fresh = $"Corner default {tag}";
            Ui.NewPage(run, fresh);
            QuillSession.TypeText("On a page without a title");
            Thread.Sleep(500);
            Expect(true, "With the setting on, a new page");
            run.Screenshot($"title-default-corner-r{run.Round}");
            Ui.Invoke(SidebarMenuItem(fresh, toPage));
            Thread.Sleep(600);
            Expect(false, "Moved back for this page only");
            Ui.OpenPage(run, renamed);
            Expect(true, "With the setting on, the other page");
        }
        finally { Default(false); }
        Expect(true, "With the setting off again, the page with its own choice");
        Ui.Invoke(SidebarMenuItem(renamed, toPage));
        Thread.Sleep(800);
        Expect(false, "Moved back to the page");
        saved = LibraryProbe.WaitForPage(data, renamed, p => p.HeaderInCorner == false, SaveWait) ?? throw new StressFailure("Moving the title back to the page wasn't saved.");
        if (Ink(saved) != ink) throw new StressFailure("Moving the title back moved the ink over the text.");
        if (Math.Abs(FirstLine() - before) > 1) throw new StressFailure($"The first line didn't go back to where it was: {before}, then {FirstLine()}.");
    }

    /// <summary>
    /// Text shows at the same size whether it was just loaded or typed in: pairs of the same imported block, one of
    /// each pair edited, have to stay equally tall, also after opening the page again.
    /// </summary>
    private void TextSize()
    {
        var name = $"Sizes {run.Round}-{run.Rng.Next(1000, 9999)}";
        Directory.CreateDirectory(run.ExportDir);
        var file = Path.Combine(run.ExportDir, name + ".md");
        var words = string.Join(" ", Enumerable.Repeat("The library keeps its oldest maps in a quiet room.", 8));
        string[] pairs = { words, "## " + words, "- " + words, "> " + words, "```\none\ntwo\nthree\nfour\n```" };
        File.WriteAllText(file, string.Join("\n\n", pairs.SelectMany(p => new[] { p, p })) + "\n");
        Ui.Invoke(run.Session.WaitFor(cf => cf.ByAutomationId("NewMenuButton"), TimeSpan.FromSeconds(10), "the arrow beside New page"));
        Ui.Invoke(run.Session.WaitForAnywhere(cf => cf.ByControlType(ControlType.MenuItem).And(cf.ByName("Import Markdown…")), TimeSpan.FromSeconds(5), "\"Import Markdown…\""));
        Ui.OpenFile(run, file);
        if (LibraryProbe.WaitForPage(run.Options.Data!, name, p => p.Blocks.Count >= 10, SaveWait) is null) throw new StressFailure("The Markdown file wasn't imported.");
        run.CreatedPages.Add(name);
        Thread.Sleep(1500);

        // In the page's order (an off-screen block has no rectangle to sort by).
        List<AutomationElement> Blocks() => run.Session.FindAll(cf => cf.ByAutomationId("TextBlock")).ToList();
        List<int> Heights(string when)
        {
            var result = new List<int>();
            foreach (var b in Blocks())
            {
                if (b.Patterns.ScrollItem.TryGetPattern(out var s)) { s.ScrollIntoView(); Thread.Sleep(150); }
                result.Add(b.BoundingRectangle.Height);
            }
            run.Log($"block heights {when}: {string.Join(", ", result)}");
            Console.WriteLine($"  block heights {when}: {string.Join(", ", result)}");
            return result;
        }
        void Check(List<int> h, string when)
        {
            for (var i = 0; i + 1 < 10; i += 2)
                if (Math.Abs(h[i] - h[i + 1]) > 3) throw new StressFailure($"The same text shows at two sizes {when}: \"{Trim(pairs[i / 2])}\" is {h[i]} px tall in one block and {h[i + 1]} px in the other.");
        }
        var loaded = Heights("as imported");
        if (loaded.Count < 10) throw new StressFailure($"Expected 10 text blocks, found {loaded.Count}.");
        for (var i = 1; i < 10; i += 2)
        {
            Ui.FocusEnd(Blocks()[i]);
            QuillSession.TypeText("x");
            QuillSession.Press(VirtualKeyShort.BACK);
        }
        Thread.Sleep(500);
        run.Screenshot("text-size-edited");
        Check(Heights("after editing every other one"), "after editing one of them");
        Ui.OpenPage(run, Ui.WelcomeTitle);
        Ui.OpenPage(run, name);
        Thread.Sleep(1000);
        Check(Heights("after opening the page again"), "after opening the page again");
    }

    private void Navigate()
    {
        var titles = run.CreatedPages.Distinct().Where(t => Ui.SidebarEntry(run.Session, t) is not null).ToList();
        if (Ui.SidebarEntry(run.Session, Ui.WelcomeTitle) is not null) titles.Add(Ui.WelcomeTitle);
        if (titles.Count == 0) throw new StressFailure("No pages in the sidebar.");
        for (var i = 0; i < 8; i++)
        {
            Ui.OpenPage(run, titles[run.Rng.Next(titles.Count)]);
            Ui.Wheel(run, -5);
            Ui.Wheel(run, 3);
        }
        // Settings, the notebook explorer and back.
        var settings = run.Session.WaitFor(cf => cf.ByAutomationId("SettingsButton"), TimeSpan.FromSeconds(5), "the Settings button");
        Ui.Invoke(settings);
        Thread.Sleep(800);
        Ui.Invoke(settings);
        Thread.Sleep(500);
        // Hide the floating sidebar with the button at the top left, then bring it back.
        run.Screenshot($"sidebar-r{run.Round}");
        void ToggleSidebar() => Ui.Invoke(run.Session.WaitFor(cf => cf.ByAutomationId("PART_PaneToggleButton"), TimeSpan.FromSeconds(5), "the sidebar button"));
        ToggleSidebar();
        Thread.Sleep(500);
        if (Showing("NewButton")) throw new StressFailure("The sidebar is still showing after hiding it.");
        run.Screenshot($"sidebar-hidden-r{run.Round}");
        // With the sidebar hidden, the wheel at the far left edge flips to another page of the folder.
        if (titles.Count > 1)
        {
            string Title() => run.Session.Find(cf => cf.ByAutomationId("PageTitle")) is { } t ? Ui.GetText(t) : "";
            var window = run.Session.Window.BoundingRectangle;
            var before = Title();
            Mouse.Position = new Point(Math.Max(window.Left, 0) + 45, window.Top + window.Height / 2);
            Ui.Nudge();
            Thread.Sleep(600); // the wheel shows itself first
            run.Screenshot($"wheel-hover-r{run.Round}");
            foreach (var notch in new[] { -1, -1, 1, 1 }) // the next page, or the previous one from the last page
            {
                if (Title() != before) break;
                Mouse.Scroll(notch);
                Thread.Sleep(300);
            }
            if (Title() == before) throw new StressFailure("Scrolling at the left edge didn't change the page.");
            Thread.Sleep(300);
            run.Screenshot($"flip-r{run.Round}");
            // The page wheel also takes clicks on the page above or below the open one, and dragging.
            var middle = run.Session.PageArea.Top + run.Session.PageArea.Height / 2;
            void OnWheel(string what, params Action[] tries)
            {
                var from = Title();
                var moves = new List<string>();
                foreach (var attempt in tries)
                {
                    Mouse.Position = new Point(Math.Max(window.Left, 0) + 45, middle);
                    Ui.Nudge();
                    Thread.Sleep(600);
                    var start = Mouse.Position;
                    attempt();
                    moves.Add($"{start.X},{start.Y} to {Mouse.Position.X},{Mouse.Position.Y}");
                    Thread.Sleep(700);
                    run.Screenshot($"wheel-{what}-r{run.Round}");
                    if (Title() != from) return;
                }
                throw new StressFailure($"The page wheel didn't change the page on a {what} from \"{from}\" (mouse {string.Join(", then ", moves)}).");
            }
            void ClickAt(int dy)
            {
                Mouse.Position = new Point(Math.Max(window.Left, 0) + 110, middle + dy);
                Ui.Nudge();
                Thread.Sleep(200);
                Mouse.Click(Mouse.Position);
            }
            OnWheel("click", () => ClickAt(110), () => ClickAt(-110));
            OnWheel("drag", () => Ui.DragBy(-200), () => Ui.DragBy(200));
            OnWheel("quick drag", () => Ui.Flick(-250), () => Ui.Flick(250));
            PenBarOnTheLeft("wheel");
        }
        ToggleSidebar();
        Thread.Sleep(500);
        if (!Showing("NewButton")) throw new StressFailure("The sidebar didn't come back.");
        // The other choice for the left edge: the hidden sidebar slides out while the mouse is there, and scrolling flips pages.
        if (titles.Count > 1)
        {
            void PickEdge(string option)
            {
                Ui.Invoke(settings);
                Thread.Sleep(800);
                run.Session.WaitFor(cf => cf.ByControlType(ControlType.ComboBox).And(cf.ByName("Flip through pages at the left edge")), TimeSpan.FromSeconds(5), "the left edge setting")
                    .AsComboBox().Select(option);
                Thread.Sleep(500);
                run.Screenshot($"edge-setting-r{run.Round}");
                Ui.Invoke(settings);
                Thread.Sleep(500);
            }
            string Title() => run.Session.Find(cf => cf.ByAutomationId("PageTitle")) is { } t ? Ui.GetText(t) : "";
            PickEdge("Sidebar panel");
            ToggleSidebar();
            Thread.Sleep(300);
            var area = run.Session.PageArea;
            Mouse.Position = new Point(Math.Max(area.Left, 0) + 45, area.Top + area.Height / 2);
            Ui.Nudge();
            Thread.Sleep(900);
            Ui.Nudge();
            if (!Showing("NewButton")) throw new StressFailure("The sidebar didn't slide out at the left edge.");
            run.Screenshot($"edge-panel-r{run.Round}");
            var before = Title();
            foreach (var notch in new[] { -1, -1, 1, 1 })
            {
                if (Title() != before) break;
                Mouse.Scroll(notch);
                Thread.Sleep(300);
            }
            if (Title() == before) throw new StressFailure("Scrolling over the slid-out sidebar didn't change the page.");
            Mouse.Position = new Point(area.Left + area.Width / 2, area.Top + area.Height / 2);
            Ui.Nudge();
            Thread.Sleep(1800);
            if (Showing("NewButton")) throw new StressFailure("The slid-out sidebar didn't go away.");
            PenBarOnTheLeft("panel");
            ToggleSidebar();
            Thread.Sleep(500);
            PickEdge("Page wheel");
        }
        // A click on an empty part of the sidebar (left of New) expands it over the whole window; its close button and Escape bring it back.
        var edge = run.Session.WaitFor(cf => cf.ByAutomationId("NewButton"), TimeSpan.FromSeconds(5), "the New button").BoundingRectangle;
        Mouse.Position = new Point(edge.Left - 5, edge.Top + edge.Height / 2);
        Thread.Sleep(500);
        run.Screenshot($"sidebar-hover-r{run.Round}");
        Mouse.Click(Mouse.Position);
        Thread.Sleep(1200);
        if (Showing("NewButton")) throw new StressFailure("The sidebar is showing over the expanded explorer.");
        run.Screenshot($"explorer-r{run.Round}");
        Ui.Invoke(run.Session.WaitFor(cf => cf.ByAutomationId("ExplorerClose"), TimeSpan.FromSeconds(5), "the explorer's close button"));
        Thread.Sleep(500);
        if (!Showing("NewButton")) throw new StressFailure("The sidebar didn't come back after closing the explorer.");
        Ui.Invoke(run.Session.WaitFor(cf => cf.ByAutomationId("ExpandButton"), TimeSpan.FromSeconds(5), "the expand button"));
        Thread.Sleep(1000);
        if (Showing("NewButton")) throw new StressFailure("The expand button didn't open the explorer.");
        QuillSession.Press(VirtualKeyShort.ESCAPE);
        Thread.Sleep(700);
        if (!Showing("NewButton")) throw new StressFailure("Escape didn't close the explorer.");
        Ui.Invoke(run.Session.WaitFor(cf => cf.ByAutomationId("HomeButton"), TimeSpan.FromSeconds(5), "the Home button"));
        Thread.Sleep(600);
        if (Showing("PageTitle")) throw new StressFailure("The Home button didn't open Home.");
        run.Screenshot($"sidebar-home-r{run.Round}");
        if (_page is not null) Ui.OpenPage(run, _page);
    }

    /// <summary>With the pen bar docked on the left, its buttons still take clicks while the page wheel or sidebar panel is out.</summary>
    private void PenBarOnTheLeft(string picker)
    {
        System.Drawing.Rectangle Add() => run.Session.WaitFor(cf => cf.ByAutomationId("ToolbarAdd"), TimeSpan.FromSeconds(5), "the pen bar").BoundingRectangle;
        var area = run.Session.PageArea;
        var middle = area.Top + area.Height / 2;
        var add = Add();
        Ui.Drag(new Point(add.Left - 14, add.Top + add.Height / 2), new Point(Math.Max(area.Left, 0) + 60, middle));
        Thread.Sleep(1800);
        add = Add();
        if (add.Left > area.Left + 200) throw new StressFailure("The pen bar didn't dock on the left.");
        Mouse.Position = new Point(area.Left + 400, middle); // away from the edge first, then to it
        Ui.Nudge();
        Mouse.Position = new Point(Math.Max(run.Session.Window.BoundingRectangle.Left, 0) + 6, middle);
        Ui.Nudge();
        Thread.Sleep(900);
        run.Screenshot($"edge-penbar-{picker}-r{run.Round}");
        add = Add();
        if (picker == "panel")
        {
            if (!Showing("NewButton")) throw new StressFailure("The sidebar didn't slide out beside the pen bar.");
            var panel = run.Session.WaitFor(cf => cf.ByAutomationId("SettingsButton"), TimeSpan.FromSeconds(5), "the Settings button").BoundingRectangle;
            if (add.Left < panel.Right) throw new StressFailure("The pen bar didn't move to the right of the sidebar.");
        }
        Mouse.Position = new Point(add.Left + add.Width / 2, add.Top + add.Height / 2);
        Ui.Nudge();
        Mouse.Click(Mouse.Position);
        run.Session.WaitForAnywhere(cf => cf.ByControlType(ControlType.Button).And(cf.ByName("Import PDF into this page…")), TimeSpan.FromSeconds(3), $"the pen bar's + menu, with the {picker} out");
        QuillSession.Press(VirtualKeyShort.ESCAPE);
        Thread.Sleep(400);
        Mouse.Position = new Point(area.Left + area.Width / 2, middle);
        Ui.Nudge();
        Thread.Sleep(2500);
        add = Add();
        Ui.Drag(new Point(add.Left + add.Width / 2, add.Top - 11), new Point(area.Left + area.Width / 2, area.Top + 40)); // back to the top
        Thread.Sleep(800);
    }

    private bool Showing(string automationId) =>
        run.Session.Find(cf => cf.ByAutomationId(automationId)) is { } e && !e.Offscreen();

    // ------------------------------------------------------------------ export

    /// <summary>Right-clicks a sidebar entry and finds <paramref name="item"/> in its menu.</summary>
    private AutomationElement SidebarMenuItem(string entryTitle, string item)
    {
        var entry = Ui.SidebarEntry(run.Session, entryTitle) ?? throw new StressFailure($"\"{entryTitle}\" isn't in the sidebar.");
        AutomationElement? Open()
        {
            entry.RightClick();
            run.Session.WaitForAnywhere(cf => cf.ByControlType(ControlType.MenuItem), TimeSpan.FromSeconds(5), $"the menu of \"{entryTitle}\"");
            Thread.Sleep(200);
            return run.Session.FindAll(cf => cf.ByControlType(ControlType.MenuItem)).FirstOrDefault(m => m.SafeName().StartsWith(item))
                   ?? run.Session.FindAnywhere(cf => cf.ByControlType(ControlType.MenuItem).And(cf.ByName(item + "…")));
        }
        if (Open() is { } found) return found;
        // The sidebar was just redrawn (a save after typing), which closes the menu: once more.
        run.Log($"no \"{item}\" in the menu of \"{entryTitle}\", opening it again");
        QuillSession.Press(VirtualKeyShort.ESCAPE);
        Thread.Sleep(1500);
        entry = Ui.SidebarEntry(run.Session, entryTitle) ?? throw new StressFailure($"\"{entryTitle}\" isn't in the sidebar.");
        return Open() ?? throw new StressFailure($"No \"{item}\" in the menu of \"{entryTitle}\".");
    }

    private void ExportPdf()
    {
        var title = WorkPage();
        Thread.Sleep(1000);
        Directory.CreateDirectory(run.ExportDir);
        var file = Path.Combine(run.ExportDir, $"page-r{run.Round}-{run.Rng.Next(100000)}.pdf");
        Ui.Invoke(SidebarMenuItem(title, "Export page as PDF"));
        Ui.SaveAs(run, file);
        WaitForFile(file, "%PDF");
        // The whole notebook too: more pages, more ink.
        if (Ui.SidebarEntry(run.Session, "My Notebook") is not null)
        {
            var nbFile = Path.Combine(run.ExportDir, $"notebook-r{run.Round}-{run.Rng.Next(100000)}.pdf");
            Ui.Invoke(SidebarMenuItem("My Notebook", "Export notebook as PDF"));
            Ui.SaveAs(run, nbFile);
            WaitForFile(nbFile, "%PDF");
        }
    }

    /// <summary>
    /// The pen toolbar's "Show page dividers": off at first, and once on, the page count at the bottom counts the pages a PDF export has.
    /// </summary>
    private void PageDividers()
    {
        var title = $"Dividers {run.Round}-{run.Rng.Next(1000, 9999)}";
        Ui.NewPage(run, title);
        QuillSession.TypeLines(Enumerable.Range(1, 12).Select(i => $"Paragraph {i} {Words(run.Rng, 45)}").Append("End of the dividers page").ToList());
        // Keys typed while the window was busy may have picked another tool, for this step or the ones after it.
        Ui.PickTool(run, "Pen");
        // A drawing area, for a divider that isn't between lines of text.
        Ui.Handwrite(run, Ui.SpaceBelowText(run), 2);
        if (LibraryProbe.WaitForPage(run.Options.Data!, title, p => LibraryProbe.AllText(p).Contains("End of the dividers page"), TimeSpan.FromSeconds(30)) is null)
            throw new StressFailure("The page for the dividers was never saved.");
        ToggleState Dividers(bool flip)
        {
            Ui.Invoke(run.Session.WaitFor(cf => cf.ByAutomationId("ToolbarMore"), TimeSpan.FromSeconds(5), "the toolbar's … button"));
            var toggle = run.Session.WaitForAnywhere(cf => cf.ByName("Show page dividers").And(cf.ByControlType(ControlType.Button)), TimeSpan.FromSeconds(5), "\"Show page dividers\"");
            var was = toggle.Patterns.Toggle.Pattern.ToggleState.Value;
            if (flip) { toggle.Patterns.Toggle.Pattern.Toggle(); Thread.Sleep(300); run.Screenshot("dividers-menu"); }
            QuillSession.Press(VirtualKeyShort.ESCAPE);
            Thread.Sleep(1200);
            return was;
        }
        string Position() => run.Session.WaitFor(cf => cf.ByAutomationId("PagePosition"), TimeSpan.FromSeconds(5), "the page number at the bottom").Name;

        if (run.Round == 1 && Dividers(flip: false) != ToggleState.Off) throw new StressFailure("Page dividers aren't off by default.");
        if (Dividers(flip: true) != ToggleState.Off) throw new StressFailure("Page dividers were already on.");
        foreach (var percent in new[] { 0, 20, 40, 60, 80, 100 })
        {
            Ui.ScrollTo(run, percent);
            run.Screenshot($"dividers-{percent}");
        }
        var last = Position();
        Directory.CreateDirectory(run.ExportDir);
        var file = Path.Combine(run.ExportDir, $"dividers-r{run.Round}-{run.Rng.Next(100000)}.pdf");
        Ui.Invoke(SidebarMenuItem(title, "Export page as PDF"));
        Ui.SaveAs(run, file);
        WaitForFile(file, "%PDF");
        var pages = LibraryCheck.ReadPdf(file).Count;
        run.Log($"page number at the end: {last}; the PDF has {pages} pages");
        if (pages < 2 || last != $"Page {pages} out of {pages}") throw new StressFailure($"The PDF has {pages} pages, but the page number says \"{last}\" with page dividers on.");
        Ui.ScrollTo(run, 0);
        var labels = run.Session.FindAll(cf => cf.ByControlType(ControlType.Text)).Select(e => e.SafeName())
            .Where(n => System.Text.RegularExpressions.Regex.IsMatch(n, @"^Page \d+$")).ToList();
        if (!labels.SequenceEqual(Enumerable.Range(2, pages - 1).Select(n => $"Page {n}"))) throw new StressFailure($"The PDF has {pages} pages, but the dividers are labelled: {string.Join(", ", labels)}.");
        if (Dividers(flip: true) != ToggleState.On) throw new StressFailure("Page dividers didn't stay on.");
        run.Screenshot("dividers-off");
    }

    /// <summary>
    /// Page view: the note's sidebar menu ("Switch to paged (This document only)") puts it on separate sheets of paper,
    /// numbered at the bottom, with the choice saved in its file and "Show page dividers" greyed out. A pen stroke drawn
    /// across the gap between two sheets stops at the end of its sheet. Then Settings → Page layout makes page view the
    /// default for a new note, and Pageless again.
    /// </summary>
    private void PageView()
    {
        var title = $"Paper {run.Round}-{run.Rng.Next(1000, 9999)}";
        Ui.NewPage(run, title);
        QuillSession.TypeLines(Enumerable.Range(1, 12).Select(i => $"Paragraph {i} {Words(run.Rng, 45)}").Append("End of the paper page").ToList());
        if (LibraryProbe.WaitForPage(run.Options.Data!, title, p => LibraryProbe.AllText(p).Contains("End of the paper page"), TimeSpan.FromSeconds(30)) is null)
            throw new StressFailure("The page for page view was never saved.");
        void DividerSwitch(bool paged)
        {
            Ui.Invoke(run.Session.WaitFor(cf => cf.ByAutomationId("ToolbarMore"), TimeSpan.FromSeconds(5), "the toolbar's … button"));
            if (run.Session.FindAnywhere(cf => cf.ByControlType(ControlType.ComboBox).And(cf.ByName("Layout"))) is not null)
                throw new StressFailure("The pen bar's … panel still has the Layout choice (it moved to the sidebar).");
            var toggle = run.Session.WaitForAnywhere(cf => cf.ByName("Show page dividers").And(cf.ByControlType(ControlType.Button)), TimeSpan.FromSeconds(5), "\"Show page dividers\"");
            var enabled = toggle.IsEnabled;
            QuillSession.Press(VirtualKeyShort.ESCAPE);
            Thread.Sleep(300);
            if (paged && enabled) throw new StressFailure("In page view, \"Show page dividers\" should be greyed out.");
            if (!paged && !enabled) throw new StressFailure("\"Show page dividers\" stayed greyed out after going back to pageless.");
        }
        bool? Saved() => LibraryProbe.FindPage(run.Options.Data!, title)?.Paged;
        void WaitSaved(bool paged)
        {
            if (LibraryProbe.WaitForPage(run.Options.Data!, title, p => p.Paged == paged, TimeSpan.FromSeconds(15)) is null)
                throw new StressFailure($"The note's layout wasn't saved as {(paged ? "page" : "pageless")} (the file says {Saved()?.ToString() ?? "nothing"}).");
        }

        var dividersBefore = PageLabels().Count;
        PickLayout(title, "Page", $"page-view-menu-r{run.Round}");
        WaitSaved(true);
        DividerSwitch(paged: true);
        Ui.ScrollTo(run, 0);
        Thread.Sleep(600);
        run.Screenshot($"page-view-top-r{run.Round}");
        var labels = PageLabels();
        if (labels.Count < 2) throw new StressFailure($"Page view shows {labels.Count} sheet(s) for a note longer than a page.");
        if (!labels.SequenceEqual(Enumerable.Range(1, labels.Count).Select(n => $"Page {n}"))) throw new StressFailure($"Page view numbers its sheets: {string.Join(", ", labels)}.");
        foreach (var percent in new[] { 50, 100 })
        {
            Ui.ScrollTo(run, percent);
            run.Screenshot($"page-view-{percent}-r{run.Round}");
        }
        var position = run.Session.WaitFor(cf => cf.ByAutomationId("PagePosition"), TimeSpan.FromSeconds(5), "the page number at the bottom").Name;
        if (position != $"Page {labels.Count} out of {labels.Count}")
            throw new StressFailure($"Page view shows {labels.Count} sheets, but the page number at the end says \"{position}\".");

        CrossSheetStroke(title);

        // Back to pageless: the sheets go, and the dividers stay as they were.
        PickLayout(title, "Pageless", $"pageless-menu-r{run.Round}");
        WaitSaved(false);
        DividerSwitch(paged: false);
        Ui.ScrollTo(run, 0);
        run.Screenshot($"pageless-r{run.Round}");
        if (PageLabels().Count != dividersBefore) throw new StressFailure($"Pageless shows {PageLabels().Count} page labels (it had {dividersBefore} before page view).");

        // The default in Settings: a new note opens in page view, and the note set to pageless above stays pageless.
        var settings = run.Session.WaitFor(cf => cf.ByAutomationId("SettingsButton"), TimeSpan.FromSeconds(5), "the Settings button");
        void Default(string option)
        {
            Ui.Invoke(settings);
            Thread.Sleep(800);
            run.Session.WaitFor(cf => cf.ByControlType(ControlType.ComboBox).And(cf.ByName("Page layout")), TimeSpan.FromSeconds(5), "the Page layout setting")
                .AsComboBox().Select(option);
            Thread.Sleep(500);
            run.Screenshot($"page-layout-setting-{option.ToLowerInvariant()}-r{run.Round}");
            Ui.Invoke(settings);
            Thread.Sleep(500);
        }
        Default("Page");
        try
        {
            var fresh = $"Paper default {run.Round}-{run.Rng.Next(1000, 9999)}";
            Ui.NewPage(run, fresh);
            QuillSession.TypeLines(Enumerable.Range(1, 12).Select(i => $"Line {i} {Words(run.Rng, 45)}").ToList());
            Thread.Sleep(1500);
            Ui.ScrollTo(run, 0);
            run.Screenshot($"page-view-default-r{run.Round}");
            if (PageLabels().Count == 0) throw new StressFailure("A new note didn't open in page view with Settings → Page layout set to Page.");
            if (LibraryProbe.FindPage(run.Options.Data!, fresh) is { Paged: not null } p)
                throw new StressFailure($"A note that follows the default saved its own layout ({p.Paged}).");
            Ui.OpenPage(run, title);
            Thread.Sleep(1500);
            if (PageLabels().Count != dividersBefore) throw new StressFailure("The note set to pageless switched to page view with the default.");
        }
        finally { Default("Pageless"); }
    }

    /// <summary>
    /// Page view: a pen stroke from near the bottom of the first sheet down onto the second stops at the first sheet's
    /// edge, so no ink runs across two sheets.
    /// </summary>
    private void CrossSheetStroke(string title)
    {
        Ui.ScrollTo(run, 0);
        Ui.PickTool(run, "Pen");
        var area = run.Session.PageArea;
        // The first sheet's number sits in its bottom margin: scroll until it's in the middle of the view.
        for (var i = 0; i < 40; i++)
        {
            var number = SheetNumber(1);
            if (number is { } r0 && r0.Top > area.Top + 260 && r0.Bottom < area.Bottom - 260) break;
            Ui.Wheel(run, -1);
        }
        var r = SheetNumber(1) ?? throw new StressFailure("The first sheet's page number isn't on screen.");
        var x = area.Left + area.Width / 2;
        var before = LibraryProbe.FindPage(run.Options.Data!, title) is { } p0 ? LibraryProbe.InkStrokes(p0) + LibraryProbe.Annotations(p0) : 0;
        var from = new Point(x, r.Top - 150);
        var to = new Point(x, r.Bottom + 220);
        run.Pen.Stroke(Strokes.Line(from, to), PenEnd.Tip);
        Thread.Sleep(800);
        run.Screenshot($"page-view-cross-sheet-stroke-r{run.Round}");
        var page = LibraryProbe.WaitForPage(run.Options.Data!, title, p => LibraryProbe.InkStrokes(p) + LibraryProbe.Annotations(p) > before, TimeSpan.FromSeconds(15));
        if (page is null) { run.Log("cross-sheet stroke: the pen stroke didn't reach Quill; skipped"); return; }
        var tallest = page.Blocks.Where(b => b.Type == BlockType.Ink).SelectMany(b => b.Strokes).Concat(page.Annotations)
            .Select(s => s.Points.Max(q => q.Y) - s.Points.Min(q => q.Y)).DefaultIfEmpty(0).Max();
        var drawn = to.Y - from.Y;
        run.Log($"cross-sheet stroke: drew {drawn} px down across the gap; the tallest stroke saved is {tallest:0} tall");
        if (tallest > drawn * 0.8) throw new StressFailure($"A stroke drawn across two sheets wasn't cut at the first sheet's edge ({tallest:0} of {drawn} px).");
    }

    private static List<(int Block, Stroke Stroke)> InkIn(Page p) => p.Blocks.SelectMany((b, i) => b.Strokes.Select(s => (i, s))).ToList();
    private static double Tall(Stroke s) => s.Points.Max(p => p.Y) - s.Points.Min(p => p.Y);

    /// <summary>
    /// The pen in page view: strokes from one sheet towards the next, down and up, stay on theirs, and one between two
    /// sheets writes nothing. Then on a drawing that runs over the end of a page: it's split, a stroke on its second
    /// part is saved in the same drawing where it was drawn, and pageless and back leaves the ink alone.
    /// </summary>
    private void PageViewPen()
    {
        var data = run.Options.Data!;
        Page Saved(string note) => LibraryProbe.FindPage(data, note) ?? throw new StressFailure($"\"{note}\" isn't in the notes folder.");
        // The end of the first sheet's writing and the start of the second's on screen, brought to the middle of the
        // window. The page number is in the bottom margin (56, with 20 between the sheets), at 100% zoom.
        (int End, int Start) Gap()
        {
            var area = run.Session.PageArea;
            for (var i = 0; i < 40; i++)
            {
                var label = run.Session.FindAll(cf => cf.ByControlType(ControlType.Text)).FirstOrDefault(e => e.SafeName() == "Page 1")
                    ?? throw new StressFailure("Page view shows no first sheet.");
                var r = label.BoundingRectangle;
                var off = r.Top - (area.Top + area.Height / 2);
                if (r.Height > 0 && Math.Abs(off) < 90) return (r.Bottom + 20 - 56, r.Bottom + 20 + 20 + 56);
                Ui.Wheel(run, off > 0 ? -1 : 1);
                Thread.Sleep(250);
            }
            throw new StressFailure("Couldn't scroll to the end of the first sheet.");
        }
        // Draws one stroke and returns it as saved, with the index of its block; null if nothing was written.
        (int Block, Stroke Stroke)? Draw(string note, Point from, Point to, string what)
        {
            static string Key(Stroke s) => $"{s.Points[0].X:0.0}:{s.Points[^1].X:0.0}:{s.Points.Count}:{Tall(s):0.0}";
            var old = InkIn(Saved(note)).Select(x => Key(x.Stroke)).ToHashSet();
            var count = InkIn(Saved(note)).Count;
            run.Pen.Stroke(Strokes.Line(from, to));
            var page = LibraryProbe.WaitForPage(data, note, p => InkIn(p).Count > count, TimeSpan.FromSeconds(6));
            Thread.Sleep(1200); // the pages are worked out again
            run.Screenshot($"page-view-pen-{what}-r{run.Round}");
            run.Session.EnsureAlive($"Drawing in page view ({what})");
            if (page is null || InkIn(page).Count == count) return null; // on a timeout it gives the page as it is
            if (InkIn(page).Count != count + 1) throw new StressFailure($"One stroke ({what}) was saved as {InkIn(page).Count - count}.");
            var got = InkIn(page).First(x => !old.Contains(Key(x.Stroke)));
            run.Log($"page view pen, {what}: block {got.Block}, {Tall(got.Stroke):0} tall, from {got.Stroke.Points[0].Y:0}");
            return got;
        }
        (int Block, Stroke Stroke) Must(string note, Point from, Point to, string what) =>
            Draw(note, from, to, what) ?? throw new StressFailure($"The stroke \"{what}\" wasn't saved.");

        // 1. Text: about a page and a half.
        var title = $"Paper pen {run.Round}-{run.Rng.Next(1000, 9999)}";
        Ui.NewPage(run, title);
        QuillSession.TypeLines(Enumerable.Range(1, 20).Select(i => $"Paragraph {i} {Words(run.Rng, 34)}").Append("End of the pen page").ToList());
        if (LibraryProbe.WaitForPage(data, title, p => LibraryProbe.AllText(p).Contains("End of the pen page"), TimeSpan.FromSeconds(30)) is null)
            throw new StressFailure("The page for the pen in page view was never saved.");
        PickLayout(title, "Page");
        Ui.PickTool(run, "Pen");
        Thread.Sleep(1500);
        // Typed text only: a drawing's text is what Quill reads in the handwriting.
        string Typed() => string.Join("\n", Saved(title).Blocks.Where(b => b.Type != BlockType.Ink).Select(b => b.Text));
        var text = Typed();
        var left = run.Session.VisibleTextBlocks().First().BoundingRectangle.Left;

        var (end, start) = Gap();
        if (Draw(title, new Point(left + 60, end + 66), new Point(left + 260, end + 66), "between") is not null)
            throw new StressFailure("A stroke between two sheets of paper was saved.");
        // The first line of text on sheet 2, which ink on sheet 1 mustn't push away.
        string TopOfSheet2(int y) => run.Session.VisibleTextBlocks().Where(b => Math.Abs(b.BoundingRectangle.Top - y) < 25).Select(Ui.GetText).FirstOrDefault() ?? "(no text)";
        (end, start) = Gap();
        var topText = TopOfSheet2(start);
        var down = Must(title, new Point(left + 80, end - 25), new Point(left + 80, start + 120), "down");
        if (Tall(down.Stroke) > 40) throw new StressFailure($"A stroke on sheet 1 went on past its end ({Tall(down.Stroke):0} long, with 25 left).");
        (end, start) = Gap();
        if (TopOfSheet2(start) != topText) throw new StressFailure($"After writing at the end of sheet 1, sheet 2 starts with \"{TopOfSheet2(start)}\" instead of \"{topText}\".");
        var up = Must(title, new Point(left + 300, start + 60), new Point(left + 300, end - 60), "up");
        if (Tall(up.Stroke) > 75) throw new StressFailure($"A stroke on sheet 2 went up onto sheet 1 ({Tall(up.Stroke):0} long, with 60 above it).");
        if (down.Block >= up.Block) throw new StressFailure($"Ink on sheet 1 is in block {down.Block}, ink on sheet 2 in block {up.Block}.");
        if (Typed() != text) throw new StressFailure("Writing in page view changed the text.");

        // 2. A drawing taller than the sheet: made bigger with its own + until it goes on over the page.
        var tall = $"Paper drawing {run.Round}-{run.Rng.Next(1000, 9999)}";
        Ui.NewPage(run, tall);
        QuillSession.TypeLines(new[] { "A tall drawing" });
        if (LibraryProbe.WaitForPage(data, tall, p => LibraryProbe.AllText(p).Contains("A tall drawing"), TimeSpan.FromSeconds(30)) is null)
            throw new StressFailure("The page for the tall drawing was never saved.");
        PickLayout(tall, "Page");
        Ui.PickTool(run, "Pen");
        Thread.Sleep(1000);
        var space = Ui.SpaceBelowText(run);
        Must(tall, space, new Point(space.X + 200, space.Y + 30), "first");
        for (var i = 0; i < 5; i++)
        {
            Ui.Invoke(run.Session.WaitFor(cf => cf.ByName("Make the drawing area bigger"), TimeSpan.FromSeconds(5), "the drawing's + button"));
            Thread.Sleep(300);
        }
        Thread.Sleep(1500);
        var sheets = PageLabels();
        if (sheets.Count != 2) throw new StressFailure($"A drawing a page and a half tall shows on {sheets.Count} sheet(s), not split over 2.");

        (end, start) = Gap();
        var last = Must(tall, new Point(left + 120, end - 60), new Point(left + 120, start + 90), "split-down");
        if (Tall(last.Stroke) > 75) throw new StressFailure($"A stroke on a split drawing went on to the next sheet ({Tall(last.Stroke):0} long, with 60 left).");
        (end, start) = Gap();
        var next = Must(tall, new Point(left + 200, start + 50), new Point(left + 360, start + 50), "split-second-sheet");
        if (next.Block != last.Block) throw new StressFailure("Writing on a drawing's second sheet opened another drawing.");
        // In the drawing itself the sheets follow each other: 60 above the cut and 50 below it are 110 apart.
        var apart = next.Stroke.Points[0].Y - last.Stroke.Points[0].Y;
        if (Math.Abs(apart - 110) > 25) throw new StressFailure($"Ink on a drawing's second sheet was saved {apart:0} below the first sheet's, not 110.");

        // 3. Pageless and back leaves it all alone.
        string InkOf() => string.Join("|", InkIn(Saved(tall)).Select(x => $"{x.Block}:{x.Stroke.Points.Count}:{x.Stroke.Points[0].X:0.0}:{x.Stroke.Points[0].Y:0.0}"));
        var ink = InkOf();
        PickLayout(tall, "Pageless");
        LibraryProbe.WaitForPage(data, tall, p => p.Paged == false, TimeSpan.FromSeconds(10));
        Thread.Sleep(1200);
        run.Screenshot($"page-view-pen-pageless-r{run.Round}");
        PickLayout(tall, "Page");
        LibraryProbe.WaitForPage(data, tall, p => p.Paged == true, TimeSpan.FromSeconds(10));
        Thread.Sleep(1200);
        if (InkOf() != ink) throw new StressFailure("Switching to pageless and back moved the ink.");
    }

    /// <summary>Where sheet <paramref name="n"/>'s page number is on screen (page view), or null when it isn't shown.</summary>
    private Rectangle? SheetNumber(int n) =>
        run.Session.FindAll(cf => cf.ByControlType(ControlType.Text)).FirstOrDefault(e => e.SafeName() == $"Page {n}" && !e.Offscreen())?.BoundingRectangle;

    /// <summary>"Page N" labels Quill shows, top to bottom: the sheets' numbers in page view, the dividers' in pageless.</summary>
    private List<string> PageLabels() => run.Session.FindAll(cf => cf.ByControlType(ControlType.Text)).Select(e => e.SafeName())
        .Where(n => System.Text.RegularExpressions.Regex.IsMatch(n, @"^Page \d+$")).ToList();

    /// <summary>
    /// Puts note <paramref name="title"/> in page view ("Page") or pageless from its sidebar menu, if it isn't already.
    /// </summary>
    private void PickLayout(string title, string option, string? shot = null, int pause = 400)
    {
        var item = SidebarMenuItem(title, "Switch to ");
        var name = item.SafeName();
        if (!name.EndsWith("(This document only)")) throw new StressFailure($"The sidebar's layout item reads \"{name}\".");
        if (shot is not null) run.Screenshot(shot);
        if (name.StartsWith(option == "Page" ? "Switch to paged" : "Switch to pageless")) Ui.Invoke(item);
        else QuillSession.Press(VirtualKeyShort.ESCAPE);
        Thread.Sleep(pause);
    }

    /// <summary>A small picture to insert: a colour gradient, as a PNG.</summary>
    private static void MakePng(string path, int w, int h)
    {
        static byte[] Chunk(string type, byte[] data)
        {
            var t = System.Text.Encoding.ASCII.GetBytes(type);
            var all = t.Concat(data).ToArray();
            uint crc = 0xFFFFFFFF;
            foreach (var b in all) { crc ^= b; for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1; }
            crc ^= 0xFFFFFFFF;
            static byte[] Be(uint v) => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
            return Be((uint)data.Length).Concat(all).Concat(Be(crc)).ToArray();
        }
        var raw = new MemoryStream();
        for (var y = 0; y < h; y++)
        {
            raw.WriteByte(0);
            for (var x = 0; x < w; x++) { raw.WriteByte((byte)(40 + x * 200 / w)); raw.WriteByte((byte)(90 + y * 120 / h)); raw.WriteByte(210); }
        }
        var z = new MemoryStream();
        using (var zs = new System.IO.Compression.ZLibStream(z, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true)) raw.WriteTo(zs);
        var ihdr = new byte[] { (byte)(w >> 24), (byte)(w >> 16), (byte)(w >> 8), (byte)w, (byte)(h >> 24), (byte)(h >> 16), (byte)(h >> 8), (byte)h, 8, 2, 0, 0, 0 };
        File.WriteAllBytes(path, new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }
            .Concat(Chunk("IHDR", ihdr)).Concat(Chunk("IDAT", z.ToArray())).Concat(Chunk("IEND", Array.Empty<byte>())).ToArray());
    }

    /// <summary>
    /// Page view under load: a long note in page view with fast typing, drawings, two pictures and an imported PDF,
    /// scrolling and zooming, then switching between Page and Pageless quickly, also while typing and writing.
    /// Afterwards nothing may be lost, the file must say page view, and the sheets must be close to a PDF export's pages.
    /// </summary>
    private void PageViewStress()
    {
        var data = run.Options.Data!;
        var title = $"Paper stress {run.Round}-{run.Rng.Next(1000, 9999)}";
        Directory.CreateDirectory(run.ExportDir);
        Ui.NewPage(run, title);
        PickLayout(title, "Page");
        Thread.Sleep(800);

        // Fast typing, straight onto the paper.
        var lines = new List<string>();
        string[] prefixes = { "", "", "", "# ", "## ", "- ", "1. ", "[] ", "> " };
        for (var i = 0; i < 50; i++)
        {
            var prefix = prefixes[run.Rng.Next(prefixes.Length)];
            lines.Add($"{prefix}Line {i} {Words(run.Rng, run.Rng.Next(3, 22))}");
            if (prefix.Length > 0) lines.Add("");
        }
        lines.Add("Middle of the paper stress page");
        Ui.FocusEnd(Ui.LastTextBlock(run)); // the … panel had the keyboard
        QuillSession.TypeLines(lines, delayMs: 2);
        run.Session.EnsureAlive("Fast typing in page view");
        // Keys sent this fast queue up: let Quill take them all before a click on the pen bar moves the keyboard away
        // (the rest of the last line went to the toolbar once).
        if (LibraryProbe.WaitForPage(data, title, p => LibraryProbe.AllText(p).Contains("Middle of the paper stress page"), TimeSpan.FromSeconds(30)) is null)
            run.Log("page view stress: the last typed line wasn't saved within 30 s");

        // Drawings at random places.
        Ui.PickTool(run, "Pen");
        var area = run.Session.PageArea;
        var drawn = 0;
        for (var i = 0; i < 3; i++)
        {
            Ui.ScrollTo(run, run.Rng.Next(0, 100));
            drawn += Ui.Handwrite(run, new Point(area.Left + 140 + run.Rng.Next(200), area.Top + 150 + run.Rng.Next(Math.Max(1, area.Height - 350))), 2);
        }
        drawn += Ui.Handwrite(run, Ui.SpaceBelowText(run), 2);

        // Two pictures and a two-page PDF, from the pen bar's + menu.
        var png = Path.Combine(run.ExportDir, $"picture-{run.Rng.Next(100000)}.png");
        MakePng(png, 480, 300);
        var pdf = Path.Combine(run.ExportDir, $"paper-{run.Rng.Next(100000)}.pdf");
        LibraryCheck.MakePdf(pdf, "Paper", 2);
        void AddMenu(string item)
        {
            Ui.Invoke(run.Session.WaitFor(cf => cf.ByAutomationId("ToolbarAdd"), TimeSpan.FromSeconds(10), "the toolbar's + button"));
            Ui.Invoke(run.Session.WaitForAnywhere(cf => cf.ByControlType(ControlType.Button).And(cf.ByName(item)), TimeSpan.FromSeconds(5), $"\"{item}\""));
        }
        for (var i = 0; i < 2; i++)
        {
            AddMenu("Image…");
            Ui.OpenFile(run, png);
            Thread.Sleep(800);
        }
        AddMenu("Import PDF into this page…");
        Ui.OpenFile(run, pdf);
        Ui.Invoke(run.Session.WaitForAnywhere(cf => cf.ByControlType(ControlType.Button).And(cf.ByName("Import all pages")), TimeSpan.FromSeconds(15), "the \"Import all pages\" button"));
        Thread.Sleep(1500);
        Ui.FocusEnd(Ui.LastTextBlock(run));
        QuillSession.TypeLines(new[] { "", "End of the paper stress page" }, delayMs: 2);
        run.Screenshot($"page-view-stress-full-r{run.Round}");

        // Scrolling and zooming on paper.
        for (var i = 0; i < 12; i++) { Ui.ScrollTo(run, run.Rng.Next(0, 100)); Ui.Wheel(run, run.Rng.Next(-8, 8)); }
        for (var i = 0; i < 3; i++) QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.OEM_MINUS);
        Thread.Sleep(700);
        run.Screenshot($"page-view-stress-zoomed-out-r{run.Round}");
        for (var i = 0; i < 6; i++) QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.OEM_PLUS);
        Thread.Sleep(700);
        Native.MouseMove(new Point(area.Left + area.Width / 2, area.Top + area.Height / 3));
        using (Keyboard.Pressing(VirtualKeyShort.CONTROL)) for (var i = 0; i < 6; i++) { Mouse.Scroll(i % 2 == 0 ? 1 : -1); Thread.Sleep(60); }
        drawn += Ui.Handwrite(run, Ui.SpaceBelowText(run), 1, scale: 1.4);
        run.Screenshot($"page-view-stress-zoomed-in-r{run.Round}");
        QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_0);
        Thread.Sleep(700);
        run.Session.EnsureAlive("Scrolling and zooming in page view");

        // Switching quickly: back and forth with hardly a pause, then with typing and writing in between.
        for (var i = 0; i < 6; i++) PickLayout(title, i % 2 == 0 ? "Pageless" : "Page", pause: 60);
        for (var i = 0; i < 4; i++)
        {
            PickLayout(title, i % 2 == 0 ? "Pageless" : "Page", pause: 60);
            Ui.FocusEnd(Ui.LastTextBlock(run));
            QuillSession.TypeText($" switch{i}", delayMs: 1);
            Ui.Wheel(run, run.Rng.Next(-6, 6));
        }
        PickLayout(title, "Page");
        run.Session.EnsureAlive("Switching between Page and Pageless quickly");
        Thread.Sleep(2500); // the page breaks are worked out in the background

        // Nothing lost, and the file says page view.
        var page = LibraryProbe.WaitForPage(data, title, p => LibraryProbe.AllText(p).Contains("End of the paper stress page") && p.Paged == true
            && LibraryProbe.AllText(p).Contains("switch3"), TimeSpan.FromSeconds(30))
            ?? throw new StressFailure($"The page view stress note wasn't saved with all its text and page view (saved: {LibraryProbe.FindPage(data, title)?.Paged?.ToString() ?? "no layout"}).");
        var missing = lines.Where(l => l.Length > 0).Select(l => l.TrimStart('#', '-', '1', '.', '[', ']', '>', ' ')).Where(l => !LibraryProbe.AllText(page).Contains(l)).ToList();
        if (missing.Count > 0)
        {
            foreach (var line in missing)
            {
                // What the page has instead: the blocks that hold any of the line's longer words next to its number.
                var number = string.Join(' ', line.Split(' ').Take(2));
                var at = page.Blocks.FindIndex(b => b.Text.Contains(number) || b.Text.Contains(line[^Math.Min(12, line.Length)..]));
                run.Log($"missing \"{line}\"; saved there: {(at < 0 ? "nothing like it" : string.Join(" | ", page.Blocks.Skip(Math.Max(0, at - 1)).Take(4).Select(b => $"{b.Type}: {b.Text}")))}");
            }
            throw new StressFailure($"{missing.Count} typed line(s) are missing, e.g. \"{missing[0]}\".");
        }
        var pictures = page.Blocks.Count(b => b.Type == BlockType.Image);
        var pdfPages = page.Blocks.Count(b => b.Type == BlockType.Ink && b.ImagePath is not null);
        var strokes = LibraryProbe.InkStrokes(page) + LibraryProbe.Annotations(page);
        run.Log($"page view stress: {page.Blocks.Count} blocks, {pictures} pictures, {pdfPages} PDF pages, {strokes} strokes ({drawn} drawn)");
        if (pictures != 2) throw new StressFailure($"Inserted 2 pictures in page view, the file has {pictures}.");
        if (pdfPages != 2) throw new StressFailure($"Imported a 2-page PDF in page view, the file has {pdfPages} PDF pages.");
        // Like the other pen steps: a synthetic pen stroke now and then doesn't reach Quill (or lands beside the paper).
        if (strokes < drawn / 2) throw new StressFailure($"Drew {drawn} strokes in page view, the file has {strokes}.");

        // The page breaks and the page number match a PDF export of the note.
        Ui.ScrollTo(run, 100);
        Thread.Sleep(600);
        var last = run.Session.WaitFor(cf => cf.ByAutomationId("PagePosition"), TimeSpan.FromSeconds(5), "the page number at the bottom").Name;
        run.Screenshot($"page-view-stress-end-r{run.Round}");
        var file = Path.Combine(run.ExportDir, $"paper-stress-r{run.Round}-{run.Rng.Next(100000)}.pdf");
        Ui.Invoke(SidebarMenuItem(title, "Export page as PDF"));
        Ui.SaveAs(run, file);
        WaitForFile(file, "%PDF");
        var exported = LibraryCheck.ReadPdf(file).Count;
        var labels = PageLabels();
        run.Log($"page view stress: the PDF has {exported} pages; labels {string.Join(", ", labels)}; page number at the end: {last}");
        // The sheets must be numbered in order, the page number must agree, and the PDF has the same pages.
        if (labels.Count < 2 || !labels.SequenceEqual(Enumerable.Range(1, labels.Count).Select(n => $"Page {n}")))
            throw new StressFailure($"Page view numbers its sheets: {string.Join(", ", labels)}.");
        if (last != $"Page {labels.Count} out of {labels.Count}") throw new StressFailure($"Page view has {labels.Count} sheets, but the page number says \"{last}\".");
        if (labels.Count != exported) throw new StressFailure($"Page view has {labels.Count} sheets, but the PDF has {exported} pages.");
    }

    /// <summary>
    /// Imports one PDF as a new note and another into the same note, writes on a page, and exports from a page's
    /// More menu: that page alone, then all the pages that came in with it (and none of the other PDF's).
    /// </summary>
    private void PdfPages()
    {
        var data = run.Options.Data!;
        Directory.CreateDirectory(run.ExportDir);
        var first = $"Alpha {run.Round}-{run.Rng.Next(1000, 9999)}";
        string File1(string name) => Path.Combine(run.ExportDir, name + ".pdf");
        LibraryCheck.MakePdf(File1(first), "Alpha", 2);
        LibraryCheck.MakePdf(File1("Beta " + first), "Beta", 3);
        void Press(string button) =>
            Ui.Invoke(run.Session.WaitForAnywhere(cf => cf.ByControlType(ControlType.Button).And(cf.ByName(button)), TimeSpan.FromSeconds(15), $"the \"{button}\" button"));
        List<Block> Pdf(Page p) => p.Blocks.Where(b => b.ImagePath is not null && b.Type == BlockType.Ink).ToList();
        Page Wait(Func<Page, bool> check, string failure)
        {
            var p = LibraryProbe.WaitForPage(data, first, check, TimeSpan.FromSeconds(30));
            return p is not null && check(p) ? p : throw new StressFailure(failure);
        }
        void More(int index, string item, int total)
        {
            Ui.ScrollTo(run, index * 25);
            // In the page's order already. Not by position: a button that's scrolled off has an empty rectangle.
            var buttons = run.Session.FindAll(cf => cf.ByAutomationId("InkMore"));
            if (buttons.Length != total) throw new StressFailure($"Expected a More button on each of the {total} PDF pages, found {buttons.Length}.");
            Ui.Invoke(buttons[index]);
            run.Session.WaitForAnywhere(cf => cf.ByControlType(ControlType.MenuItem), TimeSpan.FromSeconds(5), "the More menu of a PDF page");
            Thread.Sleep(300);
            run.Screenshot($"pdf-menu-{index}");
            if (run.Session.FindAnywhere(cf => cf.ByControlType(ControlType.MenuItem).And(cf.ByName("Export drawing as PNG…"))) is not null)
                throw new StressFailure("A PDF page's menu still offers to export the drawing.");
            Ui.Invoke(run.Session.WaitForAnywhere(cf => cf.ByControlType(ControlType.MenuItem).And(cf.ByName(item)), TimeSpan.FromSeconds(5), $"\"{item}\""));
        }
        void Check(string file, int pages, int? blank = 0)
        {
            WaitForFile(file, "%PDF");
            var got = LibraryCheck.ReadPdf(file);
            var text = string.Join(", ", got.Select(g => $"{g.Originals} original + {g.Pictures} picture(s)"));
            run.Log($"{Path.GetFileName(file)}: {text}");
            if (got.Sum(g => g.Originals) != pages || got.Any(g => g.Pictures > 0) || (blank is { } b && got.Count != pages + b))
                throw new StressFailure($"{Path.GetFileName(file)} should have {pages} original PDF page(s) and no pictures of them, but has: {text}.");
        }

        Ui.Invoke(run.Session.WaitFor(cf => cf.ByAutomationId("NewMenuButton"), TimeSpan.FromSeconds(10), "the arrow beside New page"));
        Ui.Invoke(run.Session.WaitForAnywhere(cf => cf.ByControlType(ControlType.MenuItem).And(cf.ByName("Import PDF…")), TimeSpan.FromSeconds(5), "\"Import PDF…\""));
        Ui.OpenFile(run, File1(first));
        Press("Import all pages");
        Wait(p => Pdf(p).Count == 2 && Pdf(p).All(b => b.PdfPath is not null), "Importing a PDF didn't make a note with its 2 pages.");
        run.CreatedPages.Add(first);
        Thread.Sleep(800);

        Ui.Invoke(run.Session.WaitFor(cf => cf.ByAutomationId("ToolbarAdd"), TimeSpan.FromSeconds(10), "the toolbar's + button"));
        Ui.Invoke(run.Session.WaitForAnywhere(cf => cf.ByControlType(ControlType.Button).And(cf.ByName("Import PDF into this page…")), TimeSpan.FromSeconds(5), "\"Import PDF into this page…\""));
        Ui.OpenFile(run, File1("Beta " + first));
        Press("Import all pages");
        var page = Wait(p => Pdf(p).Count == 5, "Importing a second PDF into the note didn't add its 3 pages.");
        if (Pdf(page).Select(b => b.PdfPath).Distinct().Count() != 2) throw new StressFailure("The pages of the two PDFs aren't told apart.");
        var beta = Pdf(page).FindIndex(b => b.PdfName!.StartsWith("Beta"));
        Thread.Sleep(1000);

        // Write on the first Beta page: above its buttons, to the left.
        Ui.ScrollTo(run, beta * 25);
        var button = run.Session.FindAll(cf => cf.ByAutomationId("InkMore"))[beta].BoundingRectangle;
        var at = new Point(button.Left - 300, button.Top - 60);
        run.Pen.Stroke(Strokes.Line(at, new Point(at.X + 150, at.Y + 20)));
        Wait(p => Pdf(p)[beta].Strokes.Count == 1, "Writing on an imported PDF page didn't land on it.");
        run.Screenshot("pdf-pages");

        // Resize a Beta page by its corner, then apply that to all of Beta's pages.
        List<Block> Betas(Page p) => Pdf(p).Where(b => b.PdfName!.StartsWith("Beta")).ToList();
        string Widths() => string.Join(", ", Pdf(LibraryProbe.FindPage(data, first)!).Select(b => $"{b.DisplayWidth:0.#}"));
        void Resize(string which, string shot, bool pen = false)
        {
            Ui.Invoke(run.Session.FindAll(cf => cf.ByAutomationId("PageResize"))[beta]);
            var r = run.Session.WaitForAnywhere(cf => cf.ByAutomationId("PageSizeHandle"), TimeSpan.FromSeconds(5), "the corner button").BoundingRectangle;
            var from = new Point(r.Left + r.Width / 2, r.Top + r.Height / 2);
            run.Log($"drag the corner button from {from}");
            if (pen) run.Pen.Stroke(Strokes.Line(from, new Point(from.X - 100, from.Y)));
            else
            {
                Native.MouseMove(from);
                Thread.Sleep(100);
                Mouse.Down(MouseButton.Left);
                for (var i = 1; i <= 25; i++) { Native.MouseMove(new Point(from.X - 100 * i / 25, from.Y)); Thread.Sleep(20); }
                Mouse.Up(MouseButton.Left);
            }
            Thread.Sleep(400);
            run.Screenshot(shot + "-dragged");
            var apply = run.Session.WaitForAnywhere(cf => cf.ByControlType(ControlType.Button).And(cf.ByName(which)), TimeSpan.FromSeconds(5), $"\"{which}\"");
            if (pen)
            {
                var a = apply.BoundingRectangle;
                run.Pen.Stroke([new Point(a.Left + a.Width / 2, a.Top + a.Height / 2), new Point(a.Left + a.Width / 2 + 1, a.Top + a.Height / 2)]);
                Thread.Sleep(200);
            }
            else Ui.Invoke(apply);
            Thread.Sleep(400);
            if (run.Session.FindAnywhere(cf => cf.ByAutomationId("PageSizeHandle")) is not null) throw new StressFailure($"\"{which}\" didn't end the resizing.");
        }
        var inkX = Betas(LibraryProbe.FindPage(data, first)!)[0].Strokes[0].Points[0].X;
        Resize("Apply to all pages", "pdf-resize-all");
        page = LibraryProbe.WaitForPage(data, first, p => Betas(p).All(b => b.DisplayWidth is > 500 and < 700), SaveWait)!;
        if (Betas(page).Select(b => Math.Round(b.DisplayWidth)).Distinct().Count() != 1 || Betas(page)[0].DisplayWidth is <= 500 or >= 700 || Pdf(page).Any(b => b.PdfName!.StartsWith("Alpha") && b.DisplayWidth != 0))
            throw new StressFailure($"Resizing all pages of one PDF should change only its 3 pages. Widths: {Widths()}.");
        var now = Betas(page)[0];
        if (Math.Abs(now.Strokes[0].Points[0].X - (400 + (inkX - 400) * now.DisplayWidth / 800)) > 1) throw new StressFailure("The writing didn't stay in place on the resized page.");
        run.Screenshot("pdf-resize-all-done");
        QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_Z);
        Wait(p => Pdf(p).All(b => b.DisplayWidth == 0), "Ctrl+Z didn't undo the resizing in one step.");
        Resize("Apply to this page only", "pdf-resize-one", run.Pen.Synthetic);
        Wait(p => Betas(p)[0].DisplayWidth is > 500 and < 700 && Pdf(p).Count(b => b.DisplayWidth != 0) == 1 && Betas(p)[0].Strokes.Count == 1, $"\"Apply to this page only\" didn't resize just that page. Widths: {Widths()}.");

        // The + adds a blank page below, which belongs with the same PDF.
        Ui.Invoke(run.Session.FindAll(cf => cf.ByControlType(ControlType.Button).And(cf.ByName("Add page below")))[beta]);
        Wait(p => Pdf(p).Count == 6 && Pdf(p)[beta + 1].PdfBlank && Pdf(p)[beta + 1].PdfPath == Pdf(p)[beta].PdfPath, "The + didn't add a blank page below.");
        Thread.Sleep(600);
        run.Screenshot("pdf-added-page");

        var one = File1($"one-{first}");
        More(beta, "Export this page as PDF…", 6);
        Ui.SaveAs(run, one);
        Check(one, 1);

        var all = File1($"all-{first}");
        More(beta, "Export PDF pages…", 6);
        Press("Select all");
        Thread.Sleep(500);
        run.Screenshot("pdf-picker");
        Press("Export all pages");
        Ui.SaveAs(run, all);
        Check(all, 3, blank: 1);

        var note = File1($"note-{first}");
        Ui.Invoke(SidebarMenuItem(first, "Export page as PDF"));
        Ui.SaveAs(run, note);
        Check(note, 5, blank: null);

        // The buttons on PDF pages in the other colours too (for the screenshot).
        run.Close();
        LibraryCheck.SetSettings(data, new Dictionary<string, string> { ["app.theme"] = "dark" });
        run.Launch();
        _writeOverText = false;
        Ui.OpenPage(run, first);
        Thread.Sleep(1500);
        run.Screenshot("pdf-pages-dark");
        run.Close();
        LibraryCheck.SetSettings(data, new Dictionary<string, string> { ["app.theme"] = "light" });
        run.Launch();
    }

    private void ExportMarkdown()
    {
        var title = WorkPage();
        Thread.Sleep(1000);
        var dir = Path.Combine(run.ExportDir, $"markdown-r{run.Round}-{run.Rng.Next(100000)}");
        Directory.CreateDirectory(dir);
        Ui.Invoke(SidebarMenuItem(title, "Export page as Markdown"));
        var export = run.Session.WaitForAnywhere(cf => cf.ByControlType(ControlType.Button).And(cf.ByName("Export")), TimeSpan.FromSeconds(10), "the Export button of the Markdown options");
        run.Screenshot("markdown-options");
        Ui.Invoke(export);
        Ui.PickFolder(run, dir);
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < TimeSpan.FromSeconds(30))
        {
            var md = Directory.EnumerateFiles(dir, "*.md", SearchOption.AllDirectories).FirstOrDefault()
                     ?? Directory.EnumerateFiles(dir, "*.zip", SearchOption.AllDirectories).FirstOrDefault();
            if (md is not null)
            {
                if (md.EndsWith(".md") && !File.ReadAllText(md).Contains(_marker.Length > 0 ? _marker : "Stress"))
                    throw new StressFailure($"The exported Markdown ({Path.GetFileName(md)}) doesn't contain the page's text.");
                MarkdownOptionsInDark(title);
                return;
            }
            run.Session.EnsureAlive("Markdown export");
            Thread.Sleep(500);
        }
        throw new StressFailure("Markdown export didn't write a file within 30 s.");
    }

    private void Relaunch(string theme)
    {
        run.Close();
        LibraryCheck.SetSettings(run.Options.Data!, new Dictionary<string, string> { ["app.theme"] = theme });
        run.Launch();
        _writeOverText = false;
    }

    /// <summary>The Markdown options in the dark theme, for the screenshot.</summary>
    private void MarkdownOptionsInDark(string title)
    {
        Relaunch("dark");
        Ui.OpenPage(run, title);
        Thread.Sleep(1500);
        Ui.Invoke(SidebarMenuItem(title, "Export page as Markdown"));
        var cancel = run.Session.WaitForAnywhere(cf => cf.ByControlType(ControlType.Button).And(cf.ByName("Cancel")), TimeSpan.FromSeconds(10), "the Cancel button of the Markdown options");
        run.Screenshot("markdown-options-dark");
        Ui.Invoke(cancel);
        Relaunch("light");
        Ui.OpenPage(run, title);
    }

    private void WaitForFile(string file, string header)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < TimeSpan.FromSeconds(45))
        {
            run.Session.EnsureAlive("export");
            if (File.Exists(file) && new FileInfo(file).Length > 500)
            {
                Thread.Sleep(500);
                try
                {
                    var start = new byte[header.Length];
                    using (var f = File.OpenRead(file)) f.ReadExactly(start);
                    if (System.Text.Encoding.ASCII.GetString(start) != header) throw new StressFailure($"{Path.GetFileName(file)} isn't a valid file.");
                    return;
                }
                catch (IOException) { /* still being written */ }
            }
            Thread.Sleep(500);
        }
        throw new StressFailure($"Export didn't write {Path.GetFileName(file)} within 45 s.");
    }

    // ------------------------------------------------------------------ volume

    private void BigPage()
    {
        var title = $"Big page {run.Round}-{run.Rng.Next(1000, 9999)}";
        Ui.NewPage(run, title);
        var lines = new List<string>();
        string[] prefixes = { "", "", "", "# ", "## ", "- ", "1. ", "[] ", "> " };
        for (var i = 0; i < 70; i++)
        {
            var prefix = prefixes[run.Rng.Next(prefixes.Length)];
            lines.Add($"{prefix}Line {i} {Words(run.Rng, run.Rng.Next(3, 18))}");
            if (prefix.Length > 0) lines.Add(""); // end the list or heading run
        }
        lines.Add("End of the big page");
        QuillSession.TypeLines(lines, delayMs: 6);
        var area = run.Session.PageArea;
        var drawn = 0;
        for (var i = 0; i < 4; i++)
        {
            Ui.ScrollTo(run, run.Rng.Next(0, 100));
            drawn += Ui.Handwrite(run, new Point(area.Left + 120 + run.Rng.Next(200), area.Top + 150 + run.Rng.Next(Math.Max(1, area.Height - 350))), 2);
        }
        for (var i = 0; i < 10; i++) { Ui.ScrollTo(run, run.Rng.Next(0, 100)); Ui.Wheel(run, run.Rng.Next(-8, 8)); }
        var page = LibraryProbe.WaitForPage(run.Options.Data!, title, p => LibraryProbe.AllText(p).Contains("End of the big page"), TimeSpan.FromSeconds(30));
        if (page is null) throw new StressFailure("The big page was never saved with its last line.");
        if (page.Blocks.Count < 60) throw new StressFailure($"Typed 70+ lines but the page saved {page.Blocks.Count} blocks.");
    }

    // ------------------------------------------------------------------ persistence

    private void Restart()
    {
        var title = WorkPage();
        Thread.Sleep(1500);
        var expected = LibraryProbe.Pages(run.Options.Data!).ToDictionary(p => p.Page.Id, p => p.Page);
        var strokesBefore = expected.Values.Sum(p => LibraryProbe.InkStrokes(p) + LibraryProbe.Annotations(p));
        if (!run.Close()) throw new StressFailure("Quill didn't close within 30 s of being asked to (it was killed).");
        var after = LibraryProbe.Pages(run.Options.Data!).ToDictionary(p => p.Page.Id, p => p.Page);
        var lost = expected.Keys.Where(id => !after.ContainsKey(id)).Select(id => expected[id].DisplayTitle).ToList();
        if (lost.Count > 0) throw new StressFailure($"Pages missing after closing Quill: {string.Join(", ", lost)}");
        var strokesAfter = after.Values.Sum(p => LibraryProbe.InkStrokes(p) + LibraryProbe.Annotations(p));
        if (strokesAfter < strokesBefore) throw new StressFailure($"Closing Quill lost strokes ({strokesBefore} before, {strokesAfter} after).");
        run.Report.Note($"Round {run.Round} check: " + LibraryCheck.Run(run.Options.Data!, Path.Combine(run.ExportDir, $"core-r{run.Round}")));
        run.ApplyInkSettings(writeOverText: false);
        _writeOverText = false;
        run.Launch();
        Ui.OpenPage(run, title);
        var shown = string.Join("\n", run.Session.AllTextBlocks().Select(Ui.GetText));
        if (_marker.Length > 0 && !shown.Contains(_marker))
            throw new StressFailure($"After restarting, \"{title}\" doesn't show the text typed before (\"{_marker}\").");
    }

    // ------------------------------------------------------------------ the tour

    /// <summary>
    /// The tour from Settings: every step, moving in light and dark and still in a small window, with a picture of each.
    /// Keys pressed on it mustn't reach the page behind.
    /// </summary>
    private void Tour()
    {
        AutomationElement? Part(string id) => run.Session.Find(cf => cf.ByAutomationId(id));
        AutomationElement Wait(string id) => run.Session.WaitFor(cf => cf.ByAutomationId(id), TimeSpan.FromSeconds(10), $"#{id}");
        void Start()
        {
            Ui.OpenPage(run, Ui.WelcomeTitle);
            Ui.Invoke(Wait("SettingsButton"));
            Thread.Sleep(600);
            Ui.Invoke(run.Session.WaitFor(cf => cf.ByName("Show").And(cf.ByControlType(ControlType.Button)), TimeSpan.FromSeconds(10), "Show tour in Settings"));
            Wait("TourNext");
        }
        void Closed(string how)
        {
            Thread.Sleep(600);
            if (Part("TourNext") is not null) throw new StressFailure($"The tour is still open after {how}.");
            if (!Showing("NewButton")) throw new StressFailure($"The sidebar didn't come back after {how}.");
        }
        void All(string name, params int[] moments)
        {
            Start();
            var window = run.Session.Window.BoundingRectangle;
            for (var step = 1; step <= 8; step++)
            {
                var passed = 0;
                foreach (var ms in moments)
                {
                    Thread.Sleep(ms - passed);
                    passed = ms;
                    run.Screenshot($"tour-{name}-{step}-{ms}");
                }
                var card = Wait("TourNext").BoundingRectangle;
                if (!window.Contains(card)) throw new StressFailure($"Step {step}'s Next button is outside the window: {card} in {window}.");
                Ui.Invoke(Wait("TourNext"));
            }
            Closed("its last step");
        }

        var before = LibraryProbe.FindPage(run.Options.Data!, Ui.WelcomeTitle) ?? throw new StressFailure("No welcome page.");
        foreach (var theme in new[] { "light", "dark" })
        {
            Native.SetWindowsAnimations(true);
            Relaunch(theme);
            if (theme == "light") All(theme, 700, 2100, 3500, 4700, 6100, 7500);
            else All(theme, 5000);
        }
        Native.SetWindowsAnimations(false); // the tour shows still pictures then

        Native.ShowWindow(run.Session.Hwnd, Native.SW_RESTORE);
        Native.SetWindowPos(run.Session.Hwnd, IntPtr.Zero, 40, 20, 860, 700, 0x0004 /* SWP_NOZORDER */);
        Thread.Sleep(600);
        All("small", 1500);
        run.Session.Maximize();

        // Shortcuts and letters stay out of the page, the arrow keys go through the steps, and Esc ends it.
        Start();
        QuillSession.Press(VirtualKeyShort.RIGHT);
        QuillSession.TypeText("wqe");
        QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_V);
        QuillSession.Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_Z);
        Thread.Sleep(400);
        if (run.Session.Find(cf => cf.ByName("Writing on top of text")) is not null) throw new StressFailure("W on the tour switched writing over text on.");
        if (Part("TourBack") is null) throw new StressFailure("The right arrow key didn't go to the tour's second step.");
        QuillSession.Press(VirtualKeyShort.ESCAPE);
        Closed("Esc");
        Thread.Sleep(1500);
        var after = LibraryProbe.FindPage(run.Options.Data!, Ui.WelcomeTitle);
        if (after is null || LibraryProbe.AllText(after) != LibraryProbe.AllText(before) || after.Blocks.Count != before.Blocks.Count)
            throw new StressFailure("The tour changed the page behind it.");
    }

    // ------------------------------------------------------------------ helpers

    private static readonly string[] Vocabulary =
    {
        "quill", "notebook", "pen", "ink", "physics", "entropy", "Carnot", "engine", "lecture", "summary", "todo",
        "café", "naïve", "日本語", "Ελληνικά", "emoji 🙂", "x² + y² = r²", "→", "€100", "a-very-long-word-without-any-spaces-at-all",
    };

    public static string Words(Random rng, int n) => string.Join(" ", Enumerable.Range(0, n).Select(_ => Vocabulary[rng.Next(Vocabulary.Length)]));

    private static string Trim(string? s) => s is null ? "" : s.Length > 30 ? s[..30] + "…" : s;
}
