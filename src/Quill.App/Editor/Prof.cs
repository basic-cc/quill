using System.Diagnostics;
namespace Quill.App.Editor;

/// <summary>TEMPORARY: where the time goes while typing very fast. Never merge.</summary>
public static class Prof
{
    private static readonly Dictionary<string, (int N, double Ms, double Max)> Sums = new();
    private static readonly Stopwatch Since = Stopwatch.StartNew();
    private static TimeSpan _cpu;
    public static int Blocks;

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
        App.Log($"PROF {Since.ElapsedMilliseconds} ms, cpu {(cpu - _cpu).TotalMilliseconds:0}, {Blocks} blocks: "
            + string.Join("; ", Sums.OrderByDescending(x => x.Value.Ms).Take(22).Select(x => $"{x.Key} {x.Value.N}x {x.Value.Ms:0}ms max {x.Value.Max:0}")));
        _cpu = cpu;
        Sums.Clear();
        Since.Restart();
    }
}
