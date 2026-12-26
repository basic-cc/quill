using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Quill.App.Services;

/// <summary>
/// Lets Quill draw, and finish what earlier keys started, while keys keep coming. WinUI does both on a timer, and Windows
/// only runs timers when no key is waiting. With keys coming faster than Quill handles them, the window stood still and
/// WinUI's list of waiting events grew to thousands. WinUI searches that whole list for every key, so each key took
/// longer than the last. So a key that arrives after timers have waited too long lets them go first for a moment.
/// </summary>
internal static class KeepDrawing
{
    private const int LongestWaitMs = 50, LongestTurnMs = 25;
    private const int WH_GETMESSAGE = 3, PM_REMOVE = 1;
    private const uint WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104, WM_TIMER = 0x113;

    // Windows keeps only a pointer to it, so it must not be collected.
    private static readonly HookProc Hook = OnMessage;
    private static readonly Stopwatch SinceTimer = Stopwatch.StartNew();
    private static bool _running;

    /// <summary>Call once, on the UI thread.</summary>
    public static void Start()
    {
        if (SetWindowsHookEx(WH_GETMESSAGE, Hook, 0, GetCurrentThreadId()) == 0)
            App.Log("Drawing while keys wait is off: error " + Marshal.GetLastPInvokeError());
    }

    /// <summary>Sees every message as the message loop takes it from the queue, before anything handles it.</summary>
    private static nint OnMessage(int code, nint removed, nint message)
    {
        if (code >= 0 && removed == PM_REMOVE && !_running)
        {
            var id = (uint)Marshal.ReadInt32(message, nint.Size); // MSG.message, after MSG.hwnd
            if (id == WM_TIMER) SinceTimer.Restart();
            else if (id is WM_KEYDOWN or WM_SYSKEYDOWN && (_behind || SinceTimer.ElapsedMilliseconds > LongestWaitMs)) RunTimers();
        }
        return CallNextHookEx(0, code, removed, message);
    }

    // TEMPORARY counts
    private static int _turns, _timers, _posts, _full, _waits;
    private static readonly Stopwatch Since = Stopwatch.StartNew();
    private static double _ms;

    private static void RunTimers()
    {
        _running = true;
        var behind = false;
        try
        {
            var turn = Stopwatch.StartNew();
            nint worker = 0; // the window WinUI's timers belong to, which also posts itself messages to carry on
            while (true)
            {
                if (turn.ElapsedMilliseconds >= LongestTurnMs) { behind = true; _full++; break; }
                if (PeekMessage(out var next, 0, WM_TIMER, WM_TIMER, PM_REMOVE)) { worker = next.Hwnd; _timers++; }
                else if (worker != 0 && PeekMessage(out next, worker, 0, 0, PM_REMOVE)) _posts++;
                else if (worker != 0 && MsgWaitForMultipleObjects(0, 0, false, 5, QS_TIMER | QS_POSTMESSAGE) == 0) { _waits++; continue; }
                else break;
                DispatchMessage(next);
            }
            _turns++; _ms += turn.Elapsed.TotalMilliseconds;
            if (Since.ElapsedMilliseconds > 2000)
            {
                App.Log($"KEEP {Editor.TextBlockView.Live} views alive, heap {GC.GetTotalMemory(false) >> 20} MB, gc {GC.CollectionCount(0)}/{GC.CollectionCount(2)} paused {GC.GetTotalPauseDuration().TotalMilliseconds:0} ms, {_turns} turns {_ms:0} ms, {_timers} timers, {_posts} posted, {_waits} waits, {_full} full");
                (_turns, _timers, _posts, _full, _waits, _ms) = (0, 0, 0, 0, 0, 0);
                Since.Restart();
            }
        }
        finally
        {
            _running = false;
            _behind = behind;
            SinceTimer.Restart();
        }
    }

    private static bool _behind;
    private const uint QS_POSTMESSAGE = 8, QS_TIMER = 0x10;

    [DllImport("user32.dll")]
    private static extern uint MsgWaitForMultipleObjects(uint count, nint handles, [MarshalAs(UnmanagedType.Bool)] bool all, uint ms, uint wake);

    private delegate nint HookProc(int code, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public nint Hwnd;
        public uint Message;
        public nint WParam, LParam;
        public uint Time;
        public int X, Y;
    }

    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    private static extern nint SetWindowsHookEx(int hook, HookProc proc, nint module, uint thread);

    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);

    [DllImport("user32.dll", EntryPoint = "PeekMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PeekMessage(out Msg message, nint hwnd, uint first, uint last, uint remove);

    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
    private static extern nint DispatchMessage(in Msg message);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
