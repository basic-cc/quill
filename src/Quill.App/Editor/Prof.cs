using System.Diagnostics;
namespace Quill.App.Editor;

/// <summary>TEMPORARY: where the time goes while typing very fast. Never merge.</summary>
public static class Prof
{
    private static readonly Dictionary<string, (int N, double Ms, double Max)> Sums = new();
    private static readonly Stopwatch Since = Stopwatch.StartNew();
    private static TimeSpan _cpu;
    public static int Blocks;
    private static TimeSpan _pause;
    private static double _ui;

    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern nint GetCurrentThread();
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern bool GetThreadTimes(nint thread, out long created, out long exited, out long kernel, out long user);
    private static double UiCpu() { GetThreadTimes(GetCurrentThread(), out _, out _, out var k, out var u); return (k + u) / 10000.0; }

    public readonly struct Scope(string label, long start) : IDisposable
    {
        public void Dispose() => Add(label, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }

    public static Scope Time(string label) => new(label, Stopwatch.GetTimestamp());

    public static void Add(string label, double ms)
    {
        Sums.TryGetValue(label, out var s);
        Sums[label] = (s.N + 1, s.Ms + ms, Math.Max(s.Max, ms));
        if (Since.ElapsedMilliseconds < 2000) return;
        var cpu = Process.GetCurrentProcess().TotalProcessorTime;
        App.Log($"PROF {Since.ElapsedMilliseconds} ms, cpu {(cpu - _cpu).TotalMilliseconds:0}, {Blocks} blocks, {Sums.GetValueOrDefault("frame").N} frames, gc {GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)} paused {(GC.GetTotalPauseDuration() - _pause).TotalMilliseconds:0} ms, ui thread {UiCpu() - _ui:0} ms, heap {GC.GetTotalMemory(false) >> 20} MB: "
            + string.Join("; ", Sums.OrderByDescending(x => x.Value.Ms).Take(22).Select(x => $"{x.Key} {x.Value.N}x {x.Value.Ms:0}ms max {x.Value.Max:0}")));
        _cpu = cpu;
        _pause = GC.GetTotalPauseDuration();
        _ui = UiCpu();
        Sums.Clear();
        Since.Restart();
    }
}
