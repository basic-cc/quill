using System.Runtime.InteropServices;

namespace Quill.StressTests;

/// <summary>The few Win32 calls the tests need beyond FlaUI: synthetic pen input, hang checks and window focus.</summary>
internal static partial class Native
{
    // ------------------------------------------------------------------ synthetic pointer (pen) input, Windows 10 1809+

    public const int PT_TOUCH = 2;
    public const int PT_PEN = 3;
    public const int POINTER_FEEDBACK_DEFAULT = 1;

    [Flags]
    public enum PointerFlags : uint
    {
        None = 0,
        New = 0x1,
        InRange = 0x2,
        InContact = 0x4,
        FirstButton = 0x10,
        SecondButton = 0x20,
        Primary = 0x2000,
        Confidence = 0x4000,
        Down = 0x10000,
        Update = 0x20000,
        Up = 0x40000,
    }

    [Flags]
    public enum PenFlags : uint
    {
        None = 0,
        Barrel = 0x1,
        Inverted = 0x2,
        Eraser = 0x4,
    }

    [Flags]
    public enum PenMask : uint
    {
        None = 0,
        Pressure = 0x1,
        Rotation = 0x2,
        TiltX = 0x4,
        TiltY = 0x8,
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X, Y;
        public POINT(int x, int y) { X = x; Y = y; }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINTER_INFO
    {
        public int pointerType;
        public uint pointerId;
        public uint frameId;
        public PointerFlags pointerFlags;
        public IntPtr sourceDevice;
        public IntPtr hwndTarget;
        public POINT ptPixelLocation;
        public POINT ptHimetricLocation;
        public POINT ptPixelLocationRaw;
        public POINT ptHimetricLocationRaw;
        public uint dwTime;
        public uint historyCount;
        public int InputData;
        public uint dwKeyStates;
        public ulong PerformanceCount;
        public int ButtonChangeType;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINTER_PEN_INFO
    {
        public POINTER_INFO pointerInfo;
        public PenFlags penFlags;
        public PenMask penMask;
        public uint pressure;
        public uint rotation;
        public int tiltX;
        public int tiltY;
    }

    /// <summary>
    /// POINTER_TYPE_INFO: the pointer type, then a union of POINTER_TOUCH_INFO (144 bytes, the larger member) and
    /// POINTER_PEN_INFO, 8-byte aligned. 152 bytes on x64.
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 152)]
    public struct POINTER_TYPE_INFO
    {
        [FieldOffset(0)] public int type;
        [FieldOffset(8)] public POINTER_PEN_INFO penInfo;
    }

    /// <summary>Ends this process at once, without anything shutting down first.</summary>
    public static void EndProcess(uint exitCode) => TerminateProcess(GetCurrentProcess(), exitCode);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll")]
    private static extern bool TerminateProcess(IntPtr process, uint exitCode);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr CreateSyntheticPointerDevice(int pointerType, uint maxCount, int mode);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool InjectSyntheticPointerInput(IntPtr device, [In] POINTER_TYPE_INFO[] pointerInfo, uint count);

    [DllImport("user32.dll")]
    public static extern void DestroySyntheticPointerDevice(IntPtr device);

    // ------------------------------------------------------------------ windows

    [DllImport("user32.dll")]
    public static extern bool IsHungAppWindow(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);

    public const uint WM_NULL = 0x0000;
    public const uint WM_CLOSE = 0x0010;
    public const uint SMTO_ABORTIFHUNG = 0x0002;

    [DllImport("user32.dll")]
    public static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hwnd, int cmd);

    /// <summary>Settings > Accessibility > Visual effects > Animation effects. Off on GitHub's machines.</summary>
    public static void SetWindowsAnimations(bool on) => SystemParametersInfo(0x1043 /* SPI_SETCLIENTAREAANIMATION */, 0, on ? 1 : 0, 2 /* SPIF_SENDCHANGE */);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint param, IntPtr value, uint flags);

    public const int SW_MAXIMIZE = 3;
    public const int SW_RESTORE = 9;

    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    public static extern int GetSystemMetrics(int index);

    public const int SM_CXSCREEN = 0, SM_CYSCREEN = 1;

    // ------------------------------------------------------------------ mouse moves through SendInput

    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT
    {
        public int dx, dy;
        public uint mouseData, dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    public struct INPUT
    {
        [FieldOffset(0)] public uint type; // 0 = mouse, 1 = keyboard
        [FieldOffset(8)] public MOUSEINPUT mi;
        [FieldOffset(8)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT
    {
        public ushort wVk, wScan;
        public uint dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    /// <summary>One key going down or up, with no pause (FlaUI's Keyboard waits after each key).</summary>
    public static void Key(ushort vk, bool up)
    {
        var input = new INPUT { type = 1, ki = new KEYBDINPUT { wVk = vk, dwFlags = up ? 2u : 0u } };
        SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
    }

    /// <summary>Turns the wheel at the pointer (120 is one notch up).</summary>
    public static void Wheel(int delta)
    {
        var input = new INPUT { type = 0, mi = new MOUSEINPUT { mouseData = unchecked((uint)delta), dwFlags = 0x0800 } };
        SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint SendInput(uint count, INPUT[] inputs, int size);

    /// <summary>
    /// Moves the mouse with a real input event (SetCursorPos, which FlaUI's Mouse.Position uses, doesn't always reach
    /// an app as a pointer move while a button is held).
    /// </summary>
    public static void MouseMove(System.Drawing.Point p)
    {
        const uint MOVE = 0x0001, ABSOLUTE = 0x8000, VIRTUALDESK = 0x4000;
        int vx = GetSystemMetrics(76), vy = GetSystemMetrics(77), vw = GetSystemMetrics(78), vh = GetSystemMetrics(79);
        var input = new INPUT
        {
            type = 0,
            mi = new MOUSEINPUT
            {
                dx = (int)Math.Round((p.X - vx) * 65535.0 / Math.Max(1, vw - 1)),
                dy = (int)Math.Round((p.Y - vy) * 65535.0 / Math.Max(1, vh - 1)),
                dwFlags = MOVE | ABSOLUTE | VIRTUALDESK,
            },
        };
        SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetExitCodeProcess(Microsoft.Win32.SafeHandles.SafeProcessHandle process, out uint code);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeoutW(IntPtr hwnd, uint message, IntPtr w, string l, uint flags, uint timeout, out IntPtr result);

    /// <summary>Tells every window that a Windows setting changed (WM_SETTINGCHANGE).</summary>
    public static void SettingChanged(string what) => SendMessageTimeoutW(0xFFFF, 0x1A, IntPtr.Zero, what, 2, 3000, out _);

    [DllImport("dbghelp.dll", SetLastError = true)]
    private static extern bool MiniDumpWriteDump(IntPtr process, int pid, IntPtr file, uint type, IntPtr exception, IntPtr user, IntPtr callback);

    /// <summary>Writes a small dump (every thread's stack) of a running process.</summary>
    public static void WriteDump(System.Diagnostics.Process process, string path)
    {
        const uint UnloadedModules = 0x20, ThreadInfo = 0x1000;
        using var file = File.Create(path);
        if (!MiniDumpWriteDump(process.Handle, process.Id, file.SafeFileHandle.DangerousGetHandle(), UnloadedModules | ThreadInfo, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero))
            throw new System.ComponentModel.Win32Exception();
    }

    /// <summary>True when the window answers a no-op message within <paramref name="timeoutMs"/>.</summary>
    public static bool Responds(IntPtr hwnd, uint timeoutMs = 5000) =>
        SendMessageTimeout(hwnd, WM_NULL, IntPtr.Zero, IntPtr.Zero, SMTO_ABORTIFHUNG, timeoutMs, out _) != IntPtr.Zero;
}
