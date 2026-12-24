using System.Numerics;
using System.Runtime.CompilerServices;
using Quill.Core.Ink;
using Quill.Core.Model;
using Windows.Foundation;
using Windows.UI.Input.Inking;
using WinRT;

namespace Quill.App.Ink;

/// <summary>
/// Handwriting to text using the recogniser built into Windows (uses the installed handwriting language packs).
/// It needs a Windows object for every point of every stroke. Those are made on a background thread and released there
/// a few seconds after they've been used: left to the garbage collector, thousands of them were handed back to the UI
/// thread to be released, at any moment, which is where Quill crashed while writing with the pen.
/// </summary>
public static class Handwriting
{
    /// <summary>One reading at a time, whoever asks.</summary>
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    /// <summary>What each line of a drawing area said when it was last read (see <see cref="HandwritingLines"/>).</summary>
    private static readonly ConditionalWeakTable<Block, Dictionary<ulong, string>> Known = new();

    /// <summary>Reads a drawing area, only looking at the lines that changed since last time. Call on the UI thread.</summary>
    public static async Task<string> RecognizeAsync(Block block)
    {
        var lines = HandwritingLines.Split(block.Strokes);
        var known = Known.GetOrCreateValue(block);
        var fresh = lines.Where(l => !known.ContainsKey(l.Key)).DistinctBy(l => l.Key).ToList();
        var read = fresh.Count == 0 ? new() : await ReadAsync(fresh);
        var now = new Dictionary<ulong, string>();
        foreach (var l in lines)
            if (read.TryGetValue(l.Key, out var text) || known.TryGetValue(l.Key, out text)) now[l.Key] = text;
        Known.AddOrUpdate(block, now); // forgets lines that are gone; a line that couldn't be read is tried again next time
        return Join(lines, now);
    }

    /// <summary>Reads some strokes once.</summary>
    public static async Task<string> RecognizeAsync(IReadOnlyList<Stroke> strokes)
    {
        var lines = HandwritingLines.Split(strokes);
        return lines.Count == 0 ? "" : Join(lines, await ReadAsync(lines));
    }

    private static string Join(List<HandwritingLines.Line> lines, Dictionary<ulong, string> texts) =>
        string.Join(" ", lines.Select(l => texts.GetValueOrDefault(l.Key, "")).Where(t => t.Length > 0));

    private static Task<Dictionary<ulong, string>> ReadAsync(List<HandwritingLines.Line> lines) => Task.Run(async () =>
    {
        var texts = new Dictionary<ulong, string>();
        await OneAtATime.WaitAsync();
        try
        {
            foreach (var l in lines) texts[l.Key] = await ReadLineAsync(l.Strokes);
        }
        catch (Exception ex)
        {
            App.Log("Handwriting recognition failed: " + ex.Message);
        }
        finally { OneAtATime.Release(); }
        return texts;
    });

    private static async Task<string> ReadLineAsync(IReadOnlyList<Stroke> strokes)
    {
        var used = new List<object>();
        T Use<T>(T o) where T : class { used.Add(o); return o; }
        try
        {
            var container = Use(new InkStrokeContainer());
            var builder = Use(new InkStrokeBuilder());
            foreach (var s in strokes)
            {
                var points = s.Points.Select(p => Use(new InkPoint(new Point(p.X, p.Y), Math.Clamp(p.Pressure, 0.01f, 1f)))).ToList();
                if (points.Count == 1) points.Add(Use(new InkPoint(new Point(s.Points[0].X + 0.5, s.Points[0].Y + 0.5), 0.5f)));
                container.AddStroke(Use(builder.CreateStrokeFromInkPoints(points, Matrix3x2.Identity)));
            }
            var recognizer = Use(new InkRecognizerContainer());
            var words = new List<string>();
            foreach (var r in await recognizer.RecognizeAsync(container, InkRecognitionTarget.All).AsTask().ConfigureAwait(false))
                if (Use(r).GetTextCandidates().FirstOrDefault() is { Length: > 0 } word) words.Add(word);
            return string.Join(" ", words);
        }
        finally { _ = ReleaseLaterAsync(used); }
    }

    /// <summary>
    /// Releases a reading's Windows objects a few seconds after it, on a background thread. Not straight away: Windows
    /// reports a reading as done from a thread of its own that goes on using the recogniser for a moment, and crashed
    /// when it was already gone.
    /// </summary>
    private static async Task ReleaseLaterAsync(List<object> used)
    {
        await Task.Delay(ReleaseAfter).ConfigureAwait(false);
        // Newest first, so nothing goes before what was made from it.
        for (var i = used.Count - 1; i >= 0; i--) (used[i] as IWinRTObject)?.NativeObject.Dispose();
    }

    internal static TimeSpan ReleaseAfter { get; set; } = TimeSpan.FromSeconds(5);
}
