using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using FlaUI.Core.WindowsAPI;

namespace Quill.StressTests;

/// <summary>
/// Too much input at once: held keys, mashed keys, and keys, pen and wheel at the same time, with none of the pauses the
/// other scenarios take. Mashed keys come about 60 a second, held ones at Windows' fastest repeat. While each burst
/// runs, a probe times how long Quill's UI thread takes to answer, and afterwards how long Quill needs to catch up.
/// Run with --only burst (or a single burst's name).
/// </summary>
public sealed class Bursts(StressRun run)
{
    private static readonly TimeSpan Length = TimeSpan.FromSeconds(12);

    public void RunRound()
    {
        Step("burst-hold-enter", () => { NewPage(); return Keys(() => Hold(VirtualKeyShort.RETURN), Repeat); });
        Step("burst-hold-backspace", () => { NeedPage(); return Keys(() => Hold(VirtualKeyShort.BACK), Repeat); });
        Step("burst-many-enters", () => { NewPage(); return Keys(() => Tap(VirtualKeyShort.RETURN), 15); });
        Step("burst-mash-keys", () => { NewPage(); return Keys(Mash, 15); });
        Step("burst-undo-redo", () => { NeedPage(); return Keys(() => Chord(VirtualKeyShort.CONTROL, run.Rng.Next(3) == 0 ? VirtualKeyShort.KEY_Y : VirtualKeyShort.KEY_Z), Repeat); });
        Step("burst-select-type", () => { NewPage(); return Keys(SelectAllAndType); });
        Step("burst-wheel-zoom", () => { NeedPage(); return Together(null, WheelZoom, null); });
        Step("burst-pen-keys", () => { NewPage(); return Together(Mash, null, Scribble); });
        Step("burst-pen-pauses", () => { NewPage(); return Together(Mash, null, ScribbleAndPause, TimeSpan.FromSeconds(90)); });
        Step("burst-pen-only", () => { NewPage(); return Together(null, null, ScribbleAndPause, TimeSpan.FromSeconds(90)); });
        Step("burst-pen-wheel", () => { NewPage(); return Together(null, WheelZoom, Scribble); });
        Step("burst-everything", () => { NewPage(); return Together(Mash, WheelZoom, Scribble); });
        Step("burst-everything-over-text", () =>
        {
            NewPage();
            var state = false;
            Ui.SetWriteOverText(run, true, ref state);
            try { return Together(Mash, WheelZoom, Scribble); }
            finally
            {
                if (!run.Session.HasExited)
                {
                    // Tab and Enter among the keys can end on the sidebar and leave the page, and its toolbar with it.
                    try { _ = run.Session.PageArea; }
                    catch (StressFailure) { Ui.OpenPage(run, _title); }
                    Ui.SetWriteOverText(run, false, ref state);
                }
            }
        });
    }

    private bool _behind;
    private string _title = "";

    /// <summary>One burst: runs it, waits for Quill to catch up, and prints how it coped.</summary>
    private void Step(string name, Func<string> burst)
    {
        if (run.Options.Only is { } only && !only.Contains("burst") && !only.Contains(name)) return;
        run.Step(name, () =>
        {
            if (_behind) { run.Close(); run.Launch(); _behind = false; } // so one burst's backlog doesn't fail the next
            _lastKeys.Clear();
            string result;
            long? behind;
            try
            {
                result = burst();
                run.Session.EnsureAlive(name);
                behind = CatchUp();
                run.Session.EnsureAlive(name);
            }
            finally { if (run.Session.HasExited) Console.WriteLine($"  {name}: the last keys were {string.Join(" ", _lastKeys)}"); }
            Console.WriteLine($"  {name}: {result}, {(behind is { } ms ? $"caught up {ms} ms after" : "still busy a minute after")}, {Usage()}");
            _behind = behind is null or > 10_000;
            if (_behind) throw new StressFailure($"Quill was still working through the burst {(behind is { } b ? $"{b / 1000} s" : "a minute")} after it ended (its window doesn't redraw meanwhile).");
        }, always: true);
    }

    /// <summary>
    /// How long Quill goes on working after the input stopped, or null after a minute. Asking its window for an answer
    /// doesn't show this: that question jumps the queue of waiting keys, while drawing comes after all of them.
    /// </summary>
    private long? CatchUp()
    {
        using var p = Process.GetProcessById(run.Session.ProcessId);
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 60_000)
        {
            p.Refresh();
            var (cpu, at) = (p.TotalProcessorTime, sw.ElapsedMilliseconds);
            Thread.Sleep(400);
            p.Refresh();
            if ((p.TotalProcessorTime - cpu).TotalMilliseconds < 200) return at;
        }
        return null;
    }

    /// <summary>The page the last burst left, or a new one if Quill was started again since and shows Home.</summary>
    private void NeedPage()
    {
        try { _ = run.Session.PageArea; }
        catch (StressFailure) { NewPage(); }
    }

    private void NewPage()
    {
        // Typing left over from the last burst has to land before the next page is named.
        Native.Responds(run.Session.Hwnd, 20_000);
        Ui.DismissStrays(run);
        Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_0); // the last burst may have zoomed
        Thread.Sleep(600);
        _title = $"Burst {run.Round}-{run.Rng.Next(1000, 9999)}";
        Ui.NewPage(run, _title);
        QuillSession.TypeText("Some text to start with");
    }

    // ------------------------------------------------------------------ running

    /// <summary>Windows' fastest key repeat, in milliseconds.</summary>
    private const int Repeat = 33;

    private string Keys(Action keys, int pauseMs = 15) => Together(keys, null, null, keyPauseMs: pauseMs);

    /// <summary>Runs up to three kinds of input at the same time, each on its own thread, for <see cref="Length"/> unless told otherwise.</summary>
    private string Together(Action? keys, Action? wheel, Action? pen, TimeSpan? length = null, int keyPauseMs = 15)
    {
        var s = run.Session;
        var hwnd = s.Hwnd;
        // Everything the input threads need from UI Automation is read before they start: a busy Quill answers it late.
        _area = s.PageArea;
        Native.MouseMove(new Point(_area.Left + _area.Width / 2, _area.Top + _area.Height / 2));
        var until = Stopwatch.StartNew();
        var worst = 0L; var total = 0L; var samples = 0; var slow = 0;
        bool Going() => until.Elapsed < (length ?? Length) && !s.HasExited;
        Thread Start(Action act, int pauseMs)
        {
            var t = new Thread(() => { while (Going()) { act(); Thread.Sleep(pauseMs); } }) { IsBackground = true };
            t.Start();
            return t;
        }
        var threads = new List<Thread>();
        if (keys is not null) threads.Add(Start(keys, keyPauseMs));
        if (wheel is not null) threads.Add(Start(wheel, 15));
        if (pen is not null) threads.Add(Start(pen, 1));
        threads.Add(Start(() =>
        {
            var sw = Stopwatch.StartNew();
            Native.Responds(hwnd, 15_000);
            var ms = sw.ElapsedMilliseconds;
            worst = Math.Max(worst, ms); total += ms; samples++;
            if (ms > 100) slow++;
        }, 15));
        foreach (var t in threads) t.Join();
        Release();
        return $"UI thread answered in {total / Math.Max(1, samples)} ms on average, {worst} ms at worst, {slow} of {samples} over 100 ms";
    }

    private Rectangle _area;

    private string Usage()
    {
        try
        {
            using var p = Process.GetProcessById(run.Session.ProcessId);
            return $"{p.WorkingSet64 / 1048576} MB, {p.HandleCount} handles, {p.TotalProcessorTime.TotalSeconds:0} s CPU";
        }
        catch { return "no process"; }
    }

    // ------------------------------------------------------------------ kinds of input

    /// <summary>A key kept down sends itself again and again without coming up (see <see cref="Release"/>).</summary>
    private static void Hold(VirtualKeyShort key) => Native.Key((ushort)key, up: false);

    private void Mash()
    {
        var n = Random.Shared.Next(100);
        if (n < 60) Tap((VirtualKeyShort)('A' + Random.Shared.Next(26)));
        else if (n < 72) Tap(VirtualKeyShort.SPACE);
        else if (n < 82) Tap(VirtualKeyShort.RETURN);
        else if (n < 87) Tap(VirtualKeyShort.BACK);
        else if (n < 90) Tap(VirtualKeyShort.TAB);
        else if (n < 94) Tap(VirtualKeyShort.UP);
        else if (n < 96) Tap(VirtualKeyShort.OEM_2); // "/": the block menu
        else if (n < 98) { Tap(VirtualKeyShort.OEM_MINUS); Tap(VirtualKeyShort.SPACE); }
        else Chord(VirtualKeyShort.CONTROL, Random.Shared.Next(2) == 0 ? VirtualKeyShort.KEY_Z : VirtualKeyShort.KEY_B);
    }

    private int _selectTypeAt;

    /// <summary>One key at a time: a few lines, select everything, sometimes delete it, undo.</summary>
    private void SelectAllAndType()
    {
        var i = _selectTypeAt++ % 15;
        if (i < 12) Tap(i % 4 == 3 ? VirtualKeyShort.RETURN : VirtualKeyShort.KEY_X);
        else if (i == 12) Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
        else if (i == 13) { if (Random.Shared.Next(2) == 0) Tap(VirtualKeyShort.BACK); }
        else Chord(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_Z);
    }

    private void WheelZoom()
    {
        var ctrl = Random.Shared.Next(3) == 0;
        if (ctrl) Native.Key((ushort)VirtualKeyShort.CONTROL, up: false);
        Native.Wheel(Random.Shared.Next(2) == 0 ? 120 : -120);
        if (ctrl) Native.Key((ushort)VirtualKeyShort.CONTROL, up: true);
    }

    private void Scribble()
    {
        var x = _area.Left + 100 + Random.Shared.Next(Math.Max(1, _area.Width - 400));
        var y = _area.Top + 120 + Random.Shared.Next(Math.Max(1, _area.Height - 300));
        var points = new List<Point>();
        for (var i = 0; i < 40; i++) points.Add(new Point(x + i * 5, y + (int)(30 * Math.Sin(i / 3.0))));
        run.Pen.Stroke(Ui.Clamp(points, _area), Random.Shared.Next(6) == 0 ? PenEnd.Eraser : PenEnd.Tip);
    }

    /// <summary>A few strokes, then long enough for Quill to read the handwriting (2.5 s after the last stroke).</summary>
    private void ScribbleAndPause()
    {
        for (var i = 0; i < 6; i++) Scribble();
        Thread.Sleep(2700);
    }

    /// <summary>What was pressed last, with the time since the key before it (ms), for when Quill closes during a burst.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentQueue<string> _lastKeys = new();
    private static readonly Stopwatch _sinceKey = Stopwatch.StartNew();

    private static void Tap(VirtualKeyShort key)
    {
        _lastKeys.Enqueue($"{key}+{_sinceKey.ElapsedMilliseconds}");
        _sinceKey.Restart();
        if (_lastKeys.Count > 80) _lastKeys.TryDequeue(out _);
        Native.Key((ushort)key, up: false);
        Native.Key((ushort)key, up: true);
    }

    private static void Chord(VirtualKeyShort modifier, VirtualKeyShort key)
    {
        Native.Key((ushort)modifier, up: false);
        Tap(key);
        Native.Key((ushort)modifier, up: true);
    }

    /// <summary>Lets go of held keys, and of Ctrl in case a burst ended between press and release.</summary>
    private static void Release()
    {
        foreach (var key in new[] { VirtualKeyShort.RETURN, VirtualKeyShort.BACK, VirtualKeyShort.CONTROL }) Native.Key((ushort)key, up: true);
    }
}
