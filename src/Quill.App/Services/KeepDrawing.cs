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
    private const uint NextTimerMs = 5;
    private const int WH_GETMESSAGE = 3, PM_REMOVE = 1;
    private const uint WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104, WM_TIMER = 0x113;
    private const uint QS_POSTMESSAGE = 8, QS_TIMER = 0x10;

    // Windows keeps only a pointer to it, so it must not be collected.
    private static readonly HookProc Hook = OnMessage;
    private static readonly Stopwatch SinceTimer = Stopwatch.StartNew();
    private static bool _running, _behind;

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

    private static void RunTimers()
    {
        _running = true;
        _behind = false;
        try
        {
            var turn = Stopwatch.StartNew();
            nint worker = 0; // the window the timers belong to, which posts itself messages to carry on
            while (!_behind)
            {
                if (PeekMessage(out var next, 0, WM_TIMER, WM_TIMER, PM_REMOVE)) worker = next.Hwnd;
                else if (worker == 0) break; // nothing was waiting
                else if (!PeekMessage(out next, worker, 0, 0, PM_REMOVE))
                {
                    // Its next timer is often due in a moment.
                    if (MsgWaitForMultipleObjects(0, 0, false, NextTimerMs, QS_TIMER | QS_POSTMESSAGE) != 0) break;
                    _behind = turn.ElapsedMilliseconds >= LongestTurnMs;
                    continue;
                }
                DispatchMessage(next);
                _behind = turn.ElapsedMilliseconds >= LongestTurnMs;
            }
        }
        finally
        {
            _running = false;
            SinceTimer.Restart();
        }
    }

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

    [DllImport("user32.dll")]
    private static extern uint MsgWaitForMultipleObjects(uint count, nint handles, [MarshalAs(UnmanagedType.Bool)] bool all, uint ms, uint wake);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
