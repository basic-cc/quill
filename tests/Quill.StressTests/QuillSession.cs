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
    private Window _window = null!;

    public string DataDir { get; }
    public int ProcessId => _app.ProcessId;
    public Window Window => _window;
    public ConditionFactory Cf => _automation.ConditionFactory;
    public IntPtr Hwnd => _window.Properties.NativeWindowHandle.ValueOrDefault;

    private QuillSession(Application app, string dataDir)
    {
        _app = app;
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
            session.WaitFor(cf => cf.ByAutomationId("NewButton"), TimeSpan.FromSeconds(30), "the New button");
            return session;
        }
        catch
        {
            session.Kill();
            session.Dispose();
            throw;
        }
    }

    public bool HasExited => _app.HasExited;

    public string ExitDescription => HasExited ? $"Quill closed (exit code {SafeExitCode(_app)})" : "Quill is running";

    private static string SafeExitCode(Application app)
    {
        try { return $"0x{app.ExitCode:X8}"; }
        catch { return "unknown"; }
    }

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
            if (titles.Any(t => (w.Name ?? "").StartsWith(t, StringComparison.OrdinalIgnoreCase))) return w;
        foreach (var child in _automation.GetDesktop().FindAllChildren(Cf.ByControlType(ControlType.Window)))
            if (titles.Any(t => (child.Name ?? "").StartsWith(t, StringComparison.OrdinalIgnoreCase))) return child.AsWindow();
        var nested = _window.FindFirstDescendant(Cf.ByControlType(ControlType.Window).And(Cf.ByClassName("#32770")));
        return nested?.AsWindow();
    }

    public Rectangle PageArea =>
        Find(cf => cf.ByAutomationId("PageScroll"))?.BoundingRectangle ?? throw new StressFailure("The page editor isn't showing.");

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
    public static void TypeText(string text, int delayMs = 4)
    {
        // A Markdown shortcut at the start of a line ("# ", "- ", ...) changes the block: let that happen before typing on.
        var prefix = MarkdownPrefixes.FirstOrDefault(p => text.StartsWith(p, StringComparison.Ordinal));
        if (prefix is not null && text.Length > prefix.Length)
        {
            Keyboard.Type(prefix);
            Thread.Sleep(250);
            text = text[prefix.Length..];
        }
        foreach (var chunk in Chunks(text, 12)) { Keyboard.Type(chunk); Thread.Sleep(delayMs * chunk.Length + 10); }
    }

    private static readonly string[] MarkdownPrefixes = { "### ", "## ", "# ", "- [ ] ", "[ ] ", "[] ", "- ", "* ", "1. ", "> " };

    /// <summary>Types lines, pressing Enter after each one except the last.</summary>
    public static void TypeLines(IReadOnlyList<string> lines, int delayMs = 4)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            TypeText(lines[i], delayMs);
            if (i < lines.Count - 1) { Press(VirtualKeyShort.RETURN); Thread.Sleep(60); }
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
