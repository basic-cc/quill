using System.Text;
using Quill.Core;
using Quill.Core.Storage;

namespace Quill.StressTests;

/// <summary>
/// Whether notes survive what can go wrong around them: Quill killed while saving or renaming, two Quill windows on the
/// same notes, damaged page files, and a page file another app has locked.
/// </summary>
public sealed class DataSafety(StressRun run)
{
    private string Data => run.Options.Data!;
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);

    public void RunRound()
    {
        run.Step("kill-while-saving", KillWhileSaving);
        run.Step("two-windows", TwoWindows);
        run.Step("locked-page", LockedPage);
        run.Step("save-pauses", SavePauses);
        run.Step("damaged-pages", DamagedPages);
    }

    private string NewPage(string name)
    {
        var title = $"{name} {run.Round}-{run.Rng.Next(1000, 9999)}";
        Ui.NewPage(run, title);
        return title;
    }

    private void WaitUntilSaved(string title, string text)
    {
        var page = LibraryProbe.WaitForPage(Data, title, p => LibraryProbe.AllText(p).Contains(text), Soon);
        if (page is null || !LibraryProbe.AllText(page).Contains(text)) throw new StressFailure($"\"{text}\" wasn't saved in \"{title}\".");
    }

    private List<string> AllTexts() => LibraryProbe.Pages(Data).Select(p => LibraryProbe.AllText(p.Page)).ToList();

    private void KillWhileSaving()
    {
        var title = NewPage("Killed");
        var saved = new List<string>();
        for (var i = 1; i <= 8; i++)
        {
            var words = $"saved{i}x ";
            QuillSession.TypeText(words);
            WaitUntilSaved(title, words.Trim());
            saved.Add(words.Trim());
            QuillSession.TypeText($"more{i}x ");
            Thread.Sleep(600 + run.Rng.Next(0, 250)); // the save comes 700 ms after the last key
            run.Session.Kill();
            Thread.Sleep(500);
            run.Launch();
            var page = LibraryProbe.FindPage(Data, title) ?? throw new StressFailure($"\"{title}\" is gone after Quill was killed (time {i}).");
            var text = LibraryProbe.AllText(page);
            if (saved.Find(s => !text.Contains(s)) is { } lost) throw new StressFailure($"\"{lost}\" had been saved, but is gone after Quill was killed (time {i}).");
            Ui.OpenPage(run, title);
            Ui.FocusEnd(Ui.LastTextBlock(run));
        }
    }

    private void TwoWindows()
    {
        var title = NewPage("Shared");
        QuillSession.TypeText("start ");
        WaitUntilSaved(title, "start");
        run.Close();
        OpenItNextTime(title);
        run.Launch();
        using var second = QuillSession.Launch(run.Options.App, Data, TimeSpan.FromSeconds(90));
        try
        {
            void Type(QuillSession s, string text)
            {
                s.Focus();
                var blocks = s.AllTextBlocks();
                if (blocks.Count == 0) throw new StressFailure("A Quill window has no page open.");
                Ui.FocusEnd(blocks[^1]);
                QuillSession.TypeText(text);
            }
            Thread.Sleep(1500);
            for (var i = 1; i <= 4; i++)
            {
                Type(run.Session, $"first{i}x ");
                Type(second, $"second{i}x "); // before the first window's save, or just after it
                if (i % 2 == 0) Thread.Sleep(2500);
            }
            Thread.Sleep(3000);
            run.Session.EnsureAlive("two-windows");
            if (second.HasExited) throw new StressFailure("The second Quill closed by itself.");
            if (!second.CloseGracefully(TimeSpan.FromSeconds(30))) throw new StressFailure("The second Quill didn't close.");
        }
        finally { second.Kill(); }
        run.Session.Focus();
        var texts = AllTexts();
        var lost = Enumerable.Range(1, 4).SelectMany(i => new[] { $"first{i}x", $"second{i}x" }).Where(w => !texts.Any(t => t.Contains(w))).ToList();
        Console.WriteLine($"  two-windows: {LibraryProbe.Pages(Data).Count(p => p.Page.Title.StartsWith(title))} page(s) hold the two versions");
        if (lost.Count > 0) throw new StressFailure($"Typed in one of two windows, and in no page now: {string.Join(", ", lost)}.");
        // Leave the first window as a fresh start for the next step.
        run.Close();
        run.Launch();
    }

    /// <summary>Quill (closed now) opens this page when it starts: it may be out of sight in a long sidebar.</summary>
    private void OpenItNextTime(string title)
    {
        LibraryCheck.SetSettings(Data, new Dictionary<string, string>
        {
            ["launch.open"] = "last", ["lastPage"] = LibraryProbe.FindPage(Data, title)!.Id,
        });
    }

    private void LockedPage()
    {
        var other = NewPage("Other");
        var title = NewPage("Locked");
        QuillSession.TypeText("before ");
        WaitUntilSaved(title, "before");
        var file = LibraryProbe.Pages(Data).First(p => p.Page.Title == title).Path;
        foreach (var leave in new[] { "switch", "close" })
        {
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read)) // as a sync or antivirus app does
            {
                QuillSession.TypeText($"while{leave}x ");
                if (leave == "switch") Ui.OpenPage(run, other);
                else if (!run.Close()) throw new StressFailure("Quill didn't close with a page file locked.");
                Thread.Sleep(2500);
            }
            if (!AllTexts().Any(t => t.Contains($"while{leave}x"))) throw new StressFailure($"What was typed while the page file was locked is gone after a {leave}.");
            if (leave == "switch")
            {
                Ui.OpenPage(run, title);
                Ui.FocusEnd(Ui.LastTextBlock(run));
            }
        }
        run.Launch();
    }

    /// <summary>
    /// Typing with stops long enough for Quill to save, first normally and then with the page's file locked: its window
    /// has to go on answering while it saves, and what was typed has to be saved once the file is free.
    /// </summary>
    private void SavePauses()
    {
        var title = NewPage("Pauses");
        QuillSession.TypeText("before ");
        WaitUntilSaved(title, "before");
        var file = LibraryProbe.Pages(Data).First(p => p.Page.Title == title).Path;
        long Worst(string word)
        {
            var hwnd = run.Session.Hwnd;
            var going = true;
            var worst = 0L;
            var probe = new Thread(() =>
            {
                while (Volatile.Read(ref going))
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    Native.Responds(hwnd, 15_000);
                    worst = Math.Max(worst, sw.ElapsedMilliseconds);
                    Thread.Sleep(10);
                }
            }) { IsBackground = true };
            probe.Start();
            for (var i = 0; i < 6; i++)
            {
                QuillSession.TypeText($"{word}{i}x ");
                Thread.Sleep(1500);
            }
            Volatile.Write(ref going, false);
            probe.Join();
            return worst;
        }
        var free = Worst("free");
        long locked;
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read)) locked = Worst("locked");
        Console.WriteLine($"  save-pauses: the window took {free} ms at worst to answer while saving, {locked} ms with the page's file locked");
        QuillSession.TypeText("after ");
        WaitUntilSaved(title, "after");
        var text = LibraryProbe.AllText(LibraryProbe.FindPage(Data, title)!);
        var lost = Enumerable.Range(0, 6).SelectMany(i => new[] { $"free{i}x", $"locked{i}x" }).Where(w => !text.Contains(w)).ToList();
        if (lost.Count > 0) throw new StressFailure($"Typed while saving, and not in the page now: {string.Join(", ", lost)}.");
        if (locked > 500) throw new StressFailure($"Quill stood still for {locked} ms while its page file was locked.");
    }

    private void DamagedPages()
    {
        var fine = NewPage("Fine");
        QuillSession.TypeText("still here ");
        WaitUntilSaved(fine, "still here");
        var titles = Enumerable.Range(0, 4).Select(_ => NewPage("Damaged")).ToList();
        Thread.Sleep(1500);
        if (!run.Close()) throw new StressFailure("Quill didn't close.");

        OpenItNextTime(fine);
        var files = titles.Select(t => LibraryProbe.Pages(Data).First(p => p.Page.Title == t).Path).ToList();
        var whole = files.Select(File.ReadAllBytes).ToList();
        var damaged = new[]
        {
            Array.Empty<byte>(), new byte[whole[1].Length], whole[2][..(whole[2].Length / 2)],
            Encoding.UTF8.GetBytes(System.Text.RegularExpressions.Regex.Replace(Encoding.UTF8.GetString(whole[3]), "\"sort\": \\d+", "\"sort\": \"x\"")),
        };
        try
        {
            for (var i = 0; i < files.Count; i++) File.WriteAllBytes(files[i], damaged[i]);
            run.Launch();
            Ui.OpenPage(run, fine); // checks that it's the page showing
            run.Screenshot("damaged-pages");
            if (!run.Close()) throw new StressFailure("Quill didn't close with damaged pages in the folder.");
            for (var i = 0; i < files.Count; i++)
                if (!File.ReadAllBytes(files[i]).AsSpan().SequenceEqual(damaged[i])) throw new StressFailure($"Quill changed a damaged page file ({i}).");
        }
        finally
        {
            run.Close();
            for (var i = 0; i < files.Count; i++) File.WriteAllBytes(files[i], whole[i]); // for the final check
            run.Launch();
        }
    }
}
