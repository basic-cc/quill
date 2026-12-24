using Microsoft.UI.Xaml.Media;

namespace Quill.App.Services;

/// <summary>TEMP diagnosis: logs when XAML stops producing frames while the UI thread still runs.</summary>
internal static class FrameWatch
{
    public static string Doing = "";
    private static DispatcherQueueTimer? _timer;
    private static bool _waiting, _stalled;
    private static readonly System.Diagnostics.Stopwatch Since = new();
    private static int _regions;

    public static void Region() => _regions++;

    public static void Start(Func<string> state)
    {
        _timer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += (_, _) =>
        {
            if (_waiting)
            {
                if (Since.ElapsedMilliseconds > 3000 && !_stalled)
                {
                    _stalled = true;
                    App.Log($"FRAMES STALLED for {Since.ElapsedMilliseconds} ms; overlay draws {_regions}; {state()}");
                }
                return;
            }
            _waiting = true;
            Since.Restart();
            CompositionTarget.Rendering += OnFrame;
        };
        _timer.Start();
    }

    private static void OnFrame(object? sender, object e)
    {
        CompositionTarget.Rendering -= OnFrame;
        _waiting = false;
        if (_stalled) { _stalled = false; App.Log($"FRAMES BACK after {Since.ElapsedMilliseconds} ms"); }
        else if (Since.ElapsedMilliseconds > 700) App.Log($"FRAME slow {Since.ElapsedMilliseconds} ms");
    }
}
