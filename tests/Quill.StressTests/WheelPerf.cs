using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using Quill.Core;
using Quill.Core.Model;

namespace Quill.StressTests;

/// <summary>
/// How smoothly the page wheel turns and what it costs, with a touchpad (many small movements) and a mouse (notches).
/// Smoothness is what reaches the screen: a strip of the wheel is read over and over, and each time it looks different
/// counts as a new picture. Run with --only perf-wheel, and with --compare to measure two builds in turns.
/// </summary>
public static partial class Perf
{
    private const int WheelPages = 40;

    private static void RunWheel(Options options, List<(string Name, string Exe)> builds)
    {
        Native.SetWindowsAnimations(true); // as on most PCs; GitHub's machines have them off
        var first = SeedWheel(options.Data!);
        for (var round = 0; round < Math.Max(1, options.Rounds); round++)
            foreach (var (name, exe) in round % 2 == 0 ? builds : Enumerable.Reverse(builds))
            {
                Console.WriteLine($"--- round {round + 1}, {name} build");
                try { MeasureWheel(options, name, exe, first); }
                catch (Exception ex) { Console.WriteLine($"  failed: {ex}"); failures++; }
            }
    }

    /// <summary>300 pages, and a folder of notes with text and handwriting to scroll through. Returns its first page.</summary>
    private static string SeedWheel(string dir)
    {
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        var rng = new Random(7);
        string Words(int n) => string.Join(' ', Enumerable.Range(0, n).Select(_ => new string(Enumerable.Range(0, rng.Next(2, 9)).Select(_ => (char)('a' + rng.Next(26))).ToArray())));
        using var library = new Library(dir, Path.Combine(dir, Library.HiddenFolderName, "cache"), legacyPath: dir);
        var store = library.Store;
        store.SetSetting("launch.open", "last");
        store.SetSetting("backup.intervalHours", "0");
        store.SetSetting("tour.seen", "1");
        store.SetSetting("ui.sidebarOpen", "0");
        store.WritePreviews = false;
        var notebook = store.CreateNotebook("Speed");
        for (var s = 0; s < 10; s++)
        {
            var section = store.CreateSection(notebook.Id, $"Folder {s + 1}");
            for (var p = 0; p < 30; p++) store.SavePage(new Page { SectionId = section.Id, Title = $"Filler {s + 1}-{p + 1}", SortOrder = p, Blocks = { new Block { Text = Words(20) } } });
        }
        var notes = store.CreateSection(notebook.Id, "Notes");
        string? first = null;
        for (var p = 0; p < WheelPages; p++)
        {
            var page = new Page { SectionId = notes.Id, Title = $"Lecture {p + 1} {Words(2)}", SortOrder = p };
            for (var i = 0; i < 30; i++)
                page.Blocks.Add(new Block { Type = i % 10 == 0 ? BlockType.Heading2 : i % 5 == 0 ? BlockType.Bullet : BlockType.Paragraph, Text = Words(i % 10 == 0 ? 4 : 18) });
            if (p % 3 == 1)
            {
                var ink = new Block { Type = BlockType.Ink, Height = 300 };
                for (var line = 0; line < 5; line++)
                    for (var x = 40; x < 680; x += 24)
                    {
                        var stroke = new Stroke();
                        for (var k = 0; k < 30; k++) stroke.Points.Add(new StrokePoint(x + k * 0.6f, 40 + line * 45 + 14 * MathF.Sin(k / 3f), 0.5f));
                        ink.Strokes.Add(stroke);
                    }
                page.Blocks.Insert(2, ink);
            }
            store.SavePage(page);
            first ??= page.Id;
        }
        return first!;
    }

    private static void MeasureWheel(Options options, string build, string exe, string pageId)
    {
        LibraryCheck.SetSettings(options.Data!, new Dictionary<string, string> { ["lastPage"] = pageId, ["ui.sidebarOpen"] = "0" });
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
            var thread = (int)GetWindowThreadProcessId(hwnd, out _);
            Native.ShowWindow(hwnd, Native.SW_MAXIMIZE);
            Native.SetForegroundWindow(hwnd);
            Thread.Sleep(4000); // past the start-up work that waits three seconds
            Settle(quill, clock, out _);
            quill.Refresh();
            Add(build, "memory before (MB)", quill.PrivateMemorySize64 / 1048576.0);

            GetWindowRect(hwnd, out var r);
            var at = new Point(Math.Max(r.Left, 0) + 20, (r.Top + r.Bottom) / 2);
            // Part of the wheel's slices, right of where the mouse is.
            var strip = new Rectangle(at.X + 50, at.Y - 130, 100, 260);

            void Turn(string name, int times, int pauseMs, int delta)
            {
                Native.MouseMove(new Point(at.X + 700, at.Y));
                Thread.Sleep(2200); // the wheel fades away
                Native.MouseMove(at);
                Thread.Sleep(700); // and shows itself again
                Settle(quill, clock, out _);
                quill.Refresh();
                var (ui, all) = (UiTime(quill, thread), quill.TotalProcessorTime);
                using var watch = new ScreenWatch(strip);
                var started = Stopwatch.StartNew();
                for (var i = 0; i < times; i++)
                {
                    Native.Wheel(delta);
                    while (started.ElapsedMilliseconds < (i + 1L) * pauseMs) Thread.Sleep(1);
                }
                var seconds = started.Elapsed.TotalSeconds;
                var (pictures, longest, stalls) = watch.Stop();
                quill.Refresh();
                Add(build, $"{name}: pictures a second", pictures / seconds);
                Add(build, $"{name}: longest freeze (ms)", longest);
                Add(build, $"{name}: freezes over 100 ms, a second", stalls / seconds);
                Add(build, $"{name}: UI thread (ms a second)", (UiTime(quill, thread) - ui).TotalMilliseconds / seconds);
                Add(build, $"{name}: all threads (ms a second)", (quill.TotalProcessorTime - all).TotalMilliseconds / seconds);
                quill.Refresh();
                Console.WriteLine($"  now on: {quill.MainWindowTitle}");
                if (!File.Exists(Path.Combine(options.Out, $"{build}-{name}.png")))
                {
                    Directory.CreateDirectory(options.Out);
                    Thread.Sleep(700); // the page opens
                    Native.Wheel(Math.Sign(delta) * 60); // half-way to the next
                    Thread.Sleep(400);
                    using var shot = new Bitmap(500, r.Bottom - r.Top);
                    using (var g = Graphics.FromImage(shot)) g.CopyFromScreen(Math.Max(r.Left, 0), Math.Max(r.Top, 0), 0, 0, shot.Size);
                    shot.Save(Path.Combine(options.Out, $"{build}-{name}.png"));
                    using var ms = new MemoryStream();
                    shot.Save(ms, System.Drawing.Imaging.ImageFormat.Jpeg);
                    Console.WriteLine($"SHOT {build}-{name.Replace(' ', '-')} {Convert.ToBase64String(ms.ToArray())}");
                }
            }

            Turn("touchpad", 600, 8, -10); // a steady two-finger scroll
            Turn("mouse", 20, 250, 120);   // a notch, and the next page, four times a second
            Turn("slow mouse", 12, 400, -120); // slow enough that each page opens
            Native.MouseMove(new Point(at.X + 700, at.Y));
            Thread.Sleep(2500);
            Settle(quill, clock, out _);
            quill.Refresh();
            var before = quill.TotalProcessorTime;
            Thread.Sleep(3000);
            quill.Refresh();
            Add(build, "afterwards: all threads (ms a second)", (quill.TotalProcessorTime - before).TotalMilliseconds / 3);
            Add(build, "memory afterwards (MB)", quill.PrivateMemorySize64 / 1048576.0);
            Native.PostMessage(hwnd, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            quill.WaitForExit(30_000);
        }
        finally { if (!quill.HasExited) { quill.Kill(); quill.WaitForExit(); } }
    }

    /// <summary>Reads part of the screen as fast as it can and notes when it changes.</summary>
    private sealed class ScreenWatch : IDisposable
    {
        private readonly List<double> _changes = new();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly Thread _thread;
        private volatile bool _stop;
        private int _reads;

        public ScreenWatch(Rectangle area)
        {
            _thread = new Thread(() =>
            {
                using var bitmap = new Bitmap(area.Width, area.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                using var g = Graphics.FromImage(bitmap);
                var bytes = new byte[area.Width * area.Height * 4];
                ulong last = 0;
                while (!_stop)
                {
                    g.CopyFromScreen(area.Location, Point.Empty, area.Size);
                    var now = _clock.Elapsed.TotalMilliseconds;
                    var data = bitmap.LockBits(new Rectangle(Point.Empty, area.Size), System.Drawing.Imaging.ImageLockMode.ReadOnly, bitmap.PixelFormat);
                    Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                    bitmap.UnlockBits(data);
                    var hash = new HashCode();
                    hash.AddBytes(bytes);
                    var h = (ulong)(uint)hash.ToHashCode();
                    if (h != last) _changes.Add(now);
                    last = h;
                    _reads++;
                    Thread.Sleep(2);
                }
            }) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
            _thread.Start();
        }

        /// <summary>How many pictures there were, the longest one stayed, and how many stayed over 100 ms.</summary>
        public (int Pictures, double Longest, int Stalls) Stop()
        {
            _stop = true;
            _thread.Join();
            Console.WriteLine($"  read the screen {_reads} times in {_clock.ElapsedMilliseconds} ms");
            // The first is how it looked before anything moved. A wheel that never moves is one long freeze.
            var times = _changes.Append(_clock.Elapsed.TotalMilliseconds).ToList();
            var gaps = times.Zip(times.Skip(1), (a, b) => b - a).ToList();
            return (Math.Max(0, _changes.Count - 1), gaps.DefaultIfEmpty(0).Max(), gaps.Count(g => g > 100));
        }

        public void Dispose() { _stop = true; _thread.Join(); }
    }
}
