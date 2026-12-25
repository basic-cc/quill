using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using FlaUI.Core.WindowsAPI;
using Quill.Core;
using Quill.Core.Model;

namespace Quill.StressTests;

/// <summary>
/// How fast Quill is, in numbers that can be compared between two builds: startup, memory, and what typing, new lines,
/// scrolling and zooming cost on a short, a long and a hand-written page. Run with --only perf, and with
/// --compare &lt;other Quill.exe&gt; to measure two builds in turns on the same machine.
///
/// A cloud machine's clock time varies a lot, so the main figure is the processor time of Quill's UI thread, the thread
/// that has to finish before the screen can change. UI Automation is kept out of it: answering it is work for that thread.
/// </summary>
public static partial class Perf
{
    private sealed record Row(string Build, string Name, double Value);

    private static readonly List<Row> Rows = new();
    private static readonly List<string> Order = new();

    public static int Run(Options options)
    {
        var builds = new List<(string Name, string Exe)> { ("this", options.App) };
        if (options.Compare is { } other) builds.Insert(0, ("other", other));
        foreach (var (name, exe) in builds) Size(name, Path.GetDirectoryName(exe)!);

        if (options.Only!.Contains("perf-wheel")) RunWheel(options, builds);
        else RunPages(options, builds);

        var table = Table(builds.Select(b => b.Name).ToList());
        Console.WriteLine(table);
        Directory.CreateDirectory(options.Out);
        File.WriteAllText(Path.Combine(options.Out, "results.md"), table);
        return failures > 0 ? 1 : 0;
    }

    private static void RunPages(Options options, List<(string Name, string Exe)> builds)
    {
        var pages = Seed(options.Data!);
        for (var round = 0; round < Math.Max(1, options.Rounds); round++)
            foreach (var (name, exe) in round % 2 == 0 ? builds : Enumerable.Reverse(builds))
                foreach (var (page, id) in pages)
                {
                    Console.WriteLine($"--- round {round + 1}, {name} build, {page} page");
                    try { Measure(options, name, exe, page, id); }
                    catch (Exception ex) { Console.WriteLine($"  failed: {ex}"); failures++; }
                }
    }

    private static int failures;

    // ------------------------------------------------------------------ the notes

    /// <summary>The measured pages' files.</summary>
    private static readonly Dictionary<string, byte[]> Files = new();

    /// <summary>A notes folder with a few hundred pages, and the three that are measured.</summary>
    private static List<(string Name, string Id)> Seed(string dir)
    {
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        var rng = new Random(7);
        string Words(int n) => string.Join(' ', Enumerable.Range(0, n).Select(_ => new string(Enumerable.Range(0, rng.Next(2, 9)).Select(_ => (char)('a' + rng.Next(26))).ToArray())));
        using var library = new Library(dir, Path.Combine(dir, Library.HiddenFolderName, "cache"), legacyPath: dir);
        var store = library.Store;
        store.SetSetting("launch.open", "last");
        store.SetSetting("backup.intervalHours", "0");
        store.WritePreviews = false;
        var notebook = store.CreateNotebook("Speed");
        for (var s = 0; s < 10; s++)
        {
            var section = store.CreateSection(notebook.Id, $"Folder {s + 1}");
            for (var p = 0; p < 30; p++)
            {
                var filler = new Page { SectionId = section.Id, Title = $"Filler {s + 1}-{p + 1}", SortOrder = p };
                for (var i = 0; i < 12; i++) filler.Blocks.Add(new Block { Text = Words(20) });
                store.SavePage(filler);
            }
        }
        var measured = store.CreateSection(notebook.Id, "Measured");
        string Make(string title, IEnumerable<Block> blocks)
        {
            var page = new Page { SectionId = measured.Id, Title = title };
            page.Blocks.AddRange(blocks);
            store.SavePage(page);
            var file = store.GetPath(page.Id)!;
            Files[file] = File.ReadAllBytes(file);
            return page.Id;
        }
        IEnumerable<Block> Text(int count)
        {
            for (var i = 0; i < count; i++)
                yield return new Block
                {
                    Type = (i % 12) switch { 0 => BlockType.Heading2, 4 or 5 or 6 => BlockType.Bullet, 9 => BlockType.Checklist, _ => BlockType.Paragraph },
                    Text = Words(i % 12 == 0 ? 4 : 18),
                };
        }
        IEnumerable<Block> Ink(int areas)
        {
            foreach (var i in Enumerable.Range(0, areas))
            {
                yield return new Block { Text = Words(12) };
                var ink = new Block { Type = BlockType.Ink, Height = 420 };
                for (var line = 0; line < 8; line++)
                    for (var x = 40; x < 680; x += 24)
                    {
                        var stroke = new Stroke();
                        for (var k = 0; k < 30; k++)
                            stroke.Points.Add(new StrokePoint(x + k * 0.6f, 40 + line * 45 + 14 * MathF.Sin(k / 3f + i), 0.3f + 0.4f * rng.NextSingle()));
                        ink.Strokes.Add(stroke);
                    }
                yield return ink;
            }
        }
        return new()
        {
            ("short", Make("Short", Text(15))),
            ("long", Make("Long", Text(400))),
            ("ink", Make("Ink", Ink(12))),
        };
    }

    // ------------------------------------------------------------------ measuring

    private static void Measure(Options options, string build, string exe, string page, string pageId)
    {
        foreach (var (file, bytes) in Files) File.WriteAllBytes(file, bytes); // as they were, without the last round's edits
        LibraryCheck.SetSettings(options.Data!, new Dictionary<string, string> { ["lastPage"] = pageId });
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
        info.Environment["QUILL_DATA"] = options.Data;
        info.Environment["QUILL_UI_TEST"] = "1";

        var clock = Stopwatch.StartNew();
        using var quill = Process.Start(info)!;
        try
        {
            IntPtr hwnd;
            while ((hwnd = FindWindow(quill)) == IntPtr.Zero)
            {
                if (quill.HasExited) throw new StressFailure($"Quill closed while starting (0x{quill.ExitCode:X8}).");
                if (clock.Elapsed.TotalSeconds > 60) throw new StressFailure("Quill's window didn't appear within a minute.");
                Thread.Sleep(5);
            }
            Add(build, $"{page}: window shows (ms)", clock.ElapsedMilliseconds);
            var thread = (int)GetWindowThreadProcessId(hwnd, out _);
            Settle(quill, clock, out var ready);
            Add(build, $"{page}: ready (ms)", ready);
            Add(build, $"{page}: startup processor time (ms)", quill.TotalProcessorTime.TotalMilliseconds);
            Native.ShowWindow(hwnd, Native.SW_MAXIMIZE);
            Native.SetForegroundWindow(hwnd);
            Thread.Sleep(4000); // past the start-up work that waits three seconds
            Settle(quill, clock, out _);
            quill.Refresh();
            Add(build, $"{page}: memory (MB)", quill.PrivateMemorySize64 / 1048576.0);

            void Step(string name, int times, int pauseMs, Action act)
            {
                Settle(quill, clock, out _);
                quill.Refresh();
                var (ui, all) = (UiTime(quill, thread), quill.TotalProcessorTime);
                for (var i = 0; i < times; i++) { act(); Thread.Sleep(pauseMs); }
                var ended = clock.ElapsedMilliseconds;
                Settle(quill, clock, out var quiet);
                quill.Refresh();
                Add(build, $"{page}: {name}, UI thread (ms each)", (UiTime(quill, thread) - ui).TotalMilliseconds / times);
                Add(build, $"{page}: {name}, all threads (ms each)", (quill.TotalProcessorTime - all).TotalMilliseconds / times);
                Add(build, $"{page}: {name}, busy afterwards (ms)", Math.Max(0, quiet - ended));
            }

            GetWindowRect(hwnd, out var r);
            var middle = new Point((r.Left + r.Right) / 2 + 100, r.Top + (r.Bottom - r.Top) * 2 / 5);
            Native.MouseMove(middle);
            Thread.Sleep(300);
            void Ctrl(Action act) { Native.Key(CtrlKey, false); act(); Native.Key(CtrlKey, true); }

            Step("scroll", 60, 30, () => Native.Wheel(-120));
            Step("scroll back", 70, 30, () => Native.Wheel(120));
            var n = 0;
            Step("zoom", 60, 30, () => { var up = n++ / 6 % 2 == 0; Ctrl(() => Native.Wheel(up ? 120 : -120)); });
            Ctrl(() => Tap(VirtualKeyShort.KEY_0));
            Thread.Sleep(1000);
            var rng = new Random(11); // the same wild turns every time
            Step("wild scroll and zoom", 600, 10, () =>
            {
                var turn = rng.Next(-4, 5) * 120;
                if (rng.Next(2) == 0) Native.Wheel(turn * 3); else Ctrl(() => Native.Wheel(turn));
            });
            Ctrl(() => Tap(VirtualKeyShort.KEY_0));
            Thread.Sleep(1000);
            if (page != "ink")
            {
                Click(middle);
                Tap(VirtualKeyShort.END);
                Step("letter", 60, 60, () => Tap(VirtualKeyShort.KEY_E));
                Step("new line", 25, 150, () => Tap(VirtualKeyShort.RETURN));
                Step("remove line", 25, 150, () => Tap(VirtualKeyShort.BACK));
                Step("key held for a new line", 90, 33, () => Native.Key((ushort)VirtualKeyShort.RETURN, false));
                Native.Key((ushort)VirtualKeyShort.RETURN, true);
                var k = 0;
                Step("select all and type", 20, 100, () => { if (k++ % 2 == 0) Ctrl(() => Tap(VirtualKeyShort.KEY_A)); else Tap(VirtualKeyShort.KEY_X); });
                Step("select all and type at full speed", 300, 5, () => { if (k++ % 2 == 0) Ctrl(() => Tap(VirtualKeyShort.KEY_A)); else Tap(VirtualKeyShort.KEY_X); });
            }
            quill.Refresh();
            Add(build, $"{page}: memory afterwards (MB)", quill.PrivateMemorySize64 / 1048576.0);
            var closing = clock.ElapsedMilliseconds;
            Native.PostMessage(hwnd, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            if (quill.WaitForExit(30_000)) Add(build, $"{page}: close (ms)", clock.ElapsedMilliseconds - closing);
        }
        finally { if (!quill.HasExited) { quill.Kill(); quill.WaitForExit(); } }
    }

    private const ushort CtrlKey = (ushort)VirtualKeyShort.CONTROL;

    private static void Tap(VirtualKeyShort key)
    {
        Native.Key((ushort)key, false);
        Native.Key((ushort)key, true);
    }

    private static void Click(Point p)
    {
        Native.MouseMove(p);
        FlaUI.Core.Input.Mouse.LeftClick();
        Thread.Sleep(300);
    }

    /// <summary>
    /// Waits (a minute at most) until Quill has been quiet for half a second: using under a tenth of one processor.
    /// <paramref name="quietSince"/> is when that began.
    /// </summary>
    private static void Settle(Process quill, Stopwatch clock, out long quietSince)
    {
        const int slice = 100, slices = 5;
        var end = clock.ElapsedMilliseconds + 60_000;
        quietSince = clock.ElapsedMilliseconds;
        var quiet = 0;
        quill.Refresh();
        var last = quill.TotalProcessorTime;
        while (quiet < slices && clock.ElapsedMilliseconds < end)
        {
            Thread.Sleep(slice);
            if (quill.HasExited) throw new StressFailure($"Quill closed (0x{quill.ExitCode:X8}).");
            quill.Refresh();
            var now = quill.TotalProcessorTime;
            if ((now - last).TotalMilliseconds <= 16) quiet++; // one tick of Windows' processor clock
            else { quiet = 0; quietSince = clock.ElapsedMilliseconds; }
            last = now;
        }
    }

    private static TimeSpan UiTime(Process quill, int thread)
    {
        foreach (ProcessThread t in quill.Threads)
            if (t.Id == thread) return t.TotalProcessorTime;
        return TimeSpan.Zero;
    }

    private static void Size(string build, string folder)
    {
        var files = new DirectoryInfo(folder).GetFiles("*", SearchOption.AllDirectories);
        Add(build, "install: size (MB)", files.Sum(f => f.Length) / 1048576.0);
        Add(build, "install: files", files.Length);
        Console.WriteLine($"  biggest: {string.Join(", ", files.OrderByDescending(f => f.Length).Take(25).Select(f => $"{f.Name} {f.Length / 1048576.0:0.0}"))}");
    }

    // ------------------------------------------------------------------ results

    private static void Add(string build, string name, double value)
    {
        if (!Order.Contains(name)) Order.Add(name);
        Rows.Add(new Row(build, name, value));
        Console.WriteLine($"  {name}: {value:0.0}");
    }

    private static string Table(List<string> builds)
    {
        var sb = new StringBuilder("## Quill speed\n\nMedian of the rounds, with the lowest and highest in brackets.\n\n| |");
        foreach (var b in builds) sb.Append($" {b} |");
        if (builds.Count > 1) sb.Append(" change |");
        sb.Append("\n| --- |").Append(string.Concat(Enumerable.Repeat(" ---: |", builds.Count + (builds.Count > 1 ? 1 : 0)))).Append('\n');
        foreach (var name in Order)
        {
            sb.Append($"| {name} |");
            var medians = new List<double>();
            foreach (var b in builds)
            {
                var v = Rows.Where(r => r.Build == b && r.Name == name).Select(r => r.Value).Order().ToList();
                if (v.Count == 0) { sb.Append(" |"); continue; }
                medians.Add(v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2);
                sb.Append($" {medians[^1]:0.0} ({v[0]:0.0}–{v[^1]:0.0}) |");
            }
            if (builds.Count > 1) sb.Append(medians.Count == 2 && medians[0] > 0 ? $" {(medians[1] / medians[0] - 1) * 100:+0;-0;0}% |" : " |");
            sb.Append('\n');
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------------ windows

    /// <summary>Quill's main window once it is showing, or zero.</summary>
    private static IntPtr FindWindow(Process quill)
    {
        var found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out var pid);
            if (pid != quill.Id || !IsWindowVisible(h)) return true;
            GetWindowRect(h, out var r);
            if (r.Right - r.Left < 400) return true;
            found = h;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    private delegate bool EnumProc(IntPtr hwnd, IntPtr param);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr param);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
}
