using System.Diagnostics;
using System.Drawing;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Capturing;
using FlaUI.Core.Conditions;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;

namespace Quill.StressTests;

/// <summary>Thrown when Quill closed, stopped answering, or the UI isn't in the expected state.</summary>
public sealed class StressFailure(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// One running Quill.exe: starts it against a test notes folder (QUILL_DATA), finds things in its window, and
/// notices when it closed or hung.
/// </summary>
public sealed class QuillSession : IDisposable
{
    private readonly UIA3Automation _automation = new();
    private readonly Application _app;
    private readonly Microsoft.Win32.SafeHandles.SafeProcessHandle _process;
    private Window _window = null!;

    public string DataDir { get; }
    public int ProcessId => _app.ProcessId;
    public Window Window => _window;

    /// <summary>Quill's top-level windows: the main window, then any pop-ups and dialogs.</summary>
    public Window[] TopLevelWindows() => _app.GetAllTopLevelWindows(_automation);
    public ConditionFactory Cf => _automation.ConditionFactory;
    /// <summary>The main window's handle, read once: asking a frozen window for it would time out.</summary>
    public IntPtr Hwnd => _hwnd != IntPtr.Zero ? _hwnd : _hwnd = _window.Properties.NativeWindowHandle.ValueOrDefault;
    private IntPtr _hwnd;

    private QuillSession(Application app, string dataDir)
    {
        _app = app;
        _process = Process.GetProcessById(app.ProcessId).SafeHandle; // held, so the exit code can be read afterwards
        DataDir = dataDir;
    }

    public static QuillSession Launch(string exe, string dataDir, TimeSpan timeout)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
        };
        psi.Environment["QUILL_DATA"] = dataDir;
        psi.Environment["QUILL_UI_TEST"] = "1";
        var session = new QuillSession(Application.Launch(psi), dataDir);
        try
        {
            var sw = Stopwatch.StartNew();
            Window? window = null;
            while (window is null && sw.Elapsed < timeout)
            {
                if (session.HasExited) throw new StressFailure($"Quill closed during startup ({session.ExitDescription}).");
                try { window = session._app.GetMainWindow(session._automation, TimeSpan.FromSeconds(2)); }
                catch { Thread.Sleep(250); /* not up yet */ }
            }
            session._window = window ?? throw new StressFailure($"Quill's window didn't appear within {timeout.TotalSeconds:0} s.");
            session.Maximize();
            // The sidebar's New button means the window is built.
            try { session.WaitFor(cf => cf.ByAutomationId("NewButton"), TimeSpan.FromSeconds(15), "the New button"); }
            catch (StressFailure) when (!session.HasExited)
            {
                // Mashed keys can hide the sidebar, and Quill remembers that.
                Ui.Invoke(session.WaitFor(cf => cf.ByAutomationId("PART_PaneToggleButton"), TimeSpan.FromSeconds(5), "the sidebar button"));
                session.WaitFor(cf => cf.ByAutomationId("NewButton"), TimeSpan.FromSeconds(15), "the New button");
            }
            Current = session;
            return session;
        }
        catch
        {
            session.Kill();
            session.Dispose();
            throw;
        }
    }

    /// <summary>The running session, for the typing helpers (which wait for Quill to move the caret to a new block).</summary>
    public static QuillSession? Current { get; private set; }

    public AutomationElement? Focused()
    {
        try { return _automation.FocusedElement(); } catch { return null; }
    }

    /// <summary>
    /// Waits until the keyboard focus is in one of the page's text blocks, and not in <paramref name="previous"/>.
    /// Quill makes a new text box for a new block or a block whose type changed, and keys typed before it has the
    /// focus are lost, as they would be for a person typing that fast. Returns false on timeout.
    /// </summary>
    public static bool WaitForTextFocus(AutomationElement? previous, int timeoutMs = 1500)
    {
        var s = Current;
        if (s is null) { Thread.Sleep(250); return true; }
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            var f = s.Focused();
            if (f is not null && f.SafeId() == "TextBlock" && (previous is null || !Same(f, previous))) { Thread.Sleep(60); return true; }
            Thread.Sleep(40);
        }
        return false;
    }

    private static bool Same(AutomationElement a, AutomationElement b)
    {
        try { return a.Equals(b); } catch { return false; }
    }

    /// <summary>Enter, then wait for the caret to land in the new block.</summary>
    public static void NewLine()
    {
        // A beat after the last key, like a person: see the fast-enter scenario for what happens without it.
        Thread.Sleep(150);
        var before = Current?.Focused();
        Press(VirtualKeyShort.RETURN);
        if (!WaitForTextFocus(before, 1200)) Thread.Sleep(100);
    }

    public bool HasExited => _app.HasExited;

    public string ExitDescription => HasExited ? $"Quill closed (exit code {ExitCode()})" : "Quill is running";

    private string ExitCode() => Native.GetExitCodeProcess(_process, out var code) ? $"0x{code:X8}" : "unknown";

    public void Maximize()
    {
        Native.ShowWindow(Hwnd, Native.SW_MAXIMIZE);
        Thread.Sleep(500);
    }

    /// <summary>Brings Quill to the front and throws if it closed or stopped answering.</summary>
    public void EnsureAlive(string during)
    {
        if (HasExited) throw new StressFailure($"{ExitDescription} during {during}.");
        if (!Native.Responds(Hwnd, 10_000))
        {
            // Give a busy UI thread one more chance (a big export, a long page) before calling it a hang.
            Thread.Sleep(10_000);
            if (HasExited) throw new StressFailure($"{ExitDescription} during {during}.");
            if (!Native.Responds(Hwnd, 10_000)) throw new StressFailure($"Quill stopped responding (hung for 30 s+) during {during}.");
        }
    }

    public void Focus()
    {
        if (Native.GetForegroundWindow() == Hwnd) return;
        try { _window.SetForeground(); }
        catch { Native.SetForegroundWindow(Hwnd); }
        Thread.Sleep(150);
    }

    // ------------------------------------------------------------------ finding things

    public AutomationElement? Find(Func<ConditionFactory, ConditionBase> condition) =>
        _window.FindFirstDescendant(condition(Cf));

    public AutomationElement[] FindAll(Func<ConditionFactory, ConditionBase> condition) =>
        _window.FindAllDescendants(condition(Cf));

    public AutomationElement WaitFor(Func<ConditionFactory, ConditionBase> condition, TimeSpan timeout, string what)
    {
        var found = Retry.WhileNull(() => Find(condition), timeout, TimeSpan.FromMilliseconds(250)).Result;
        if (found is null)
        {
            if (HasExited) throw new StressFailure($"{ExitDescription} while waiting for {what}.");
            throw new StressFailure($"Couldn't find {what} in Quill's window within {timeout.TotalSeconds:0} s.");
        }
        return found;
    }

    /// <summary>Menus, flyouts and dialogs live in popups, sometimes in windows of their own: look in all of Quill's windows.</summary>
    public AutomationElement? FindAnywhere(Func<ConditionFactory, ConditionBase> condition)
    {
        var inWindow = _window.FindFirstDescendant(condition(Cf));
        if (inWindow is not null) return inWindow;
        foreach (var w in _automation.GetDesktop().FindAllChildren(Cf.ByProcessId(ProcessId)))
        {
            var found = w.FindFirstDescendant(condition(Cf));
            if (found is not null) return found;
        }
        return null;
    }

    public AutomationElement WaitForAnywhere(Func<ConditionFactory, ConditionBase> condition, TimeSpan timeout, string what) =>
        Retry.WhileNull(() => FindAnywhere(condition), timeout, TimeSpan.FromMilliseconds(250)).Result
        ?? throw new StressFailure(HasExited ? $"{ExitDescription} while waiting for {what}." : $"Couldn't find {what} within {timeout.TotalSeconds:0} s.");

    /// <summary>A top level window of the desktop whose title starts with one of <paramref name="titles"/> (file dialogs).</summary>
    public Window? FindDialog(params string[] titles)
    {
        // Common file dialogs are owned by Quill's window; look under it first, then on the desktop.
        foreach (var w in _window.ModalWindows)
            if (titles.Any(t => w.SafeName().StartsWith(t, StringComparison.OrdinalIgnoreCase))) return w;
        foreach (var child in _automation.GetDesktop().FindAllChildren(Cf.ByControlType(ControlType.Window)))
            if (titles.Any(t => child.SafeName().StartsWith(t, StringComparison.OrdinalIgnoreCase))) return child.AsWindow();
        var nested = _window.FindFirstDescendant(Cf.ByControlType(ControlType.Window).And(Cf.ByClassName("#32770")));
        return nested?.AsWindow();
    }

    /// <summary>
    /// Where the page is on screen. UI Automation can report it as big as everything on it: reaching far above the window
    /// after zooming in, where a pen stroke lands on the title bar and drags the window, or far below it on a long page,
    /// where the mouse ends up on the taskbar. So it's cut off below the bars at the top and at the window's other edges.
    /// </summary>
    public Rectangle PageArea
    {
        get
        {
            const int bars = 112; // the title bar and the formatting bar
            // One look can miss it while the page's controls are changing (seen right after a PDF was added to a long page).
            var scroll = Retry.WhileNull(() => Find(cf => cf.ByAutomationId("PageScroll")), TimeSpan.FromSeconds(3), TimeSpan.FromMilliseconds(250)).Result;
            var area = scroll?.BoundingRectangle ?? throw new StressFailure("The page editor isn't showing.");
            var window = _window.BoundingRectangle;
            return Rectangle.FromLTRB(area.Left, Math.Max(area.Top, window.Top + bars), Math.Min(area.Right, window.Right), Math.Min(area.Bottom, window.Bottom));
        }
    }

    /// <summary>The page's text blocks that are on screen, top to bottom.</summary>
    public List<AutomationElement> VisibleTextBlocks()
    {
        var area = PageArea;
        return FindAll(cf => cf.ByAutomationId("TextBlock"))
            .Where(e => { var r = e.BoundingRectangle; return r.Height > 4 && r.Bottom > area.Top + 10 && r.Top < area.Bottom - 10; })
            .OrderBy(e => e.BoundingRectangle.Top)
            .ToList();
    }

    public List<AutomationElement> AllTextBlocks() =>
        FindAll(cf => cf.ByAutomationId("TextBlock")).OrderBy(e => e.BoundingRectangle.Top).ToList();

    // ------------------------------------------------------------------ input helpers

    public static void Press(VirtualKeyShort key, int times = 1)
    {
        for (var i = 0; i < times; i++) { Keyboard.Type(key); Thread.Sleep(25); }
    }

    public static void Chord(VirtualKeyShort modifier, VirtualKeyShort key)
    {
        Keyboard.TypeSimultaneously(modifier, key);
        Thread.Sleep(60);
    }

    public static void Chord(VirtualKeyShort m1, VirtualKeyShort m2, VirtualKeyShort key)
    {
        Keyboard.TypeSimultaneously(m1, m2, key);
        Thread.Sleep(60);
    }

    /// <summary>Types one line like a fast typist (Quill reacts to some characters, so it can't all arrive at once).</summary>
    public static void TypeText(string text, int delayMs = KeyDelayMs)
    {
        // A Markdown shortcut at the start of a line ("# ", "- ", ...) changes the block: let that happen before typing on.
        var prefix = MarkdownPrefixes.FirstOrDefault(p => text.StartsWith(p, StringComparison.Ordinal));
        if (prefix is not null && text.Length > prefix.Length)
        {
            Keyboard.Type(prefix);
            Thread.Sleep(200);
            WaitForTextFocus(null);
            Thread.Sleep(100);
            text = text[prefix.Length..];
        }
        foreach (var chunk in Chunks(text, 1)) { Keyboard.Type(chunk); Thread.Sleep(delayMs); }
    }

    /// <summary>Time between keys: a quick typist (about 120 words a minute).</summary>
    public const int KeyDelayMs = 15;

    private static readonly string[] MarkdownPrefixes = { "### ", "## ", "# ", "- [ ] ", "[ ] ", "[] ", "- ", "* ", "1. ", "> " };

    /// <summary>Types lines, pressing Enter after each one except the last. <paramref name="sameBlock"/>: Enter stays in the block (code).</summary>
    public static void TypeLines(IReadOnlyList<string> lines, int delayMs = KeyDelayMs, bool sameBlock = false)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            TypeText(lines[i], delayMs);
            if (i == lines.Count - 1) break;
            if (sameBlock) { Thread.Sleep(150); Press(VirtualKeyShort.RETURN); Thread.Sleep(80); }
            else NewLine();
        }
    }

    private static IEnumerable<string> Chunks(string s, int size)
    {
        // Keep surrogate pairs (emoji) together.
        var i = 0;
        while (i < s.Length)
        {
            var len = Math.Min(size, s.Length - i);
            if (i + len < s.Length && char.IsHighSurrogate(s[i + len - 1])) len++;
            yield return s.Substring(i, len);
            i += len;
        }
    }

    public void Screenshot(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            Capture.Screen().ToFile(path);
        }
        catch (Exception ex) { Console.WriteLine($"  (screenshot failed: {ex.Message})"); }
    }

    /// <summary>Asks Quill to close like the X button would, then waits for it to save and exit.</summary>
    public bool CloseGracefully(TimeSpan timeout)
    {
        if (HasExited) return true;
        Native.PostMessage(Hwnd, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            if (HasExited) return true;
            Thread.Sleep(250);
        }
        return false;
    }

    public void Kill()
    {
        try { if (!HasExited) _app.Kill(); } catch { /* already gone */ }
    }

    public void Dispose()
    {
        _automation.Dispose();
        _app.Dispose();
    }
}

/// <summary>Element properties that don't throw when an element doesn't support them (or just went away).</summary>
public static class ElementExtensions
{
    public static string SafeName(this AutomationElement e)
    {
        try { return e.Properties.Name.ValueOrDefault ?? ""; } catch { return ""; }
    }

    public static string SafeId(this AutomationElement e)
    {
        try { return e.Properties.AutomationId.ValueOrDefault ?? ""; } catch { return ""; }
    }

    public static bool Offscreen(this AutomationElement e)
    {
        try { return e.Properties.IsOffscreen.ValueOrDefault; } catch { return false; }
    }

    public static string Describe(this AutomationElement? e)
    {
        if (e is null) return "(nothing)";
        string type;
        try { type = e.Properties.ControlType.ValueOrDefault.ToString(); } catch { type = "?"; }
        return $"{type} #{e.SafeId()} \"{e.SafeName()}\"";
    }
}
