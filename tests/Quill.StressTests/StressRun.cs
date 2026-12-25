using System.Diagnostics;
using Quill.Core.Diagnostics;

namespace Quill.StressTests;

/// <summary>
/// The run: keeps one Quill running, runs each step, and after every step looks for what went wrong (Quill closed,
/// stopped answering, or wrote a crash log). When Quill closes it saves the evidence and starts it again.
/// </summary>
public sealed class StressRun : IDisposable
{
    public Options Options { get; }
    public Report Report { get; } = new();
    public Random Rng { get; }
    public Pen Pen { get; private set; }
    public string LogsDir => Path.Combine(Options.Data!, CrashLog.FolderName);
    public string ShotsDir => Path.Combine(Options.Out, "screenshots");
    public string ExportDir => Path.Combine(Options.Out, "exports");

    private QuillSession? _session;
    private readonly HashSet<string> _seenCrashLogs = new(StringComparer.OrdinalIgnoreCase);
    private readonly StreamWriter _actions;
    private int _shotCounter;

    /// <summary>Titles of pages this run created (and what it typed), for the checks and for opening them again.</summary>
    public List<string> CreatedPages { get; } = new();

    public int Round { get; set; } = 1;

    public StressRun(Options options)
    {
        Options = options;
        Rng = new Random(options.Seed);
        Directory.CreateDirectory(options.Out);
        _actions = new StreamWriter(Path.Combine(options.Out, "actions.log")) { AutoFlush = true };
        Pen = Pen.Create(options.MouseInk);
    }

    public string PenMode => Pen.Synthetic ? "simulated pen (synthetic pointer injection)" : $"mouse ({Pen.FallbackReason})";

    public QuillSession Session => _session is { HasExited: false } s ? s
        : throw new StressFailure($"Quill isn't running. {_session?.ExitDescription}".TrimEnd());

    /// <summary>A line in actions.log: what the run did, in order, to reproduce a crash.</summary>
    public void Log(string action)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff} {action}";
        _actions.WriteLine(line);
        _recent.Enqueue(line);
        while (_recent.Count > 15) _recent.Dequeue();
    }

    private readonly Queue<string> _recent = new();

    // ------------------------------------------------------------------ lifecycle

    public void PrepareData()
    {
        if (!Options.KeepData && Directory.Exists(Options.Data)) Directory.Delete(Options.Data!, true);
        Directory.CreateDirectory(Options.Data!);
        ApplyInkSettings(writeOverText: false);
    }

    /// <summary>Quill must be closed. Mouse ink on when there's no simulated pen; write-over-text as given.</summary>
    public void ApplyInkSettings(bool writeOverText) =>
        LibraryCheck.SetSettings(Options.Data!, new Dictionary<string, string>
        {
            ["ink.mouseInk"] = Pen.Synthetic ? "0" : "1",
            ["ink.writeOverText"] = writeOverText ? "1" : "0",
        });

    public void Launch()
    {
        _session?.Dispose();
        _session = null;
        Log("launch Quill");
        Report.Launches++;
        _session = QuillSession.Launch(Options.App, Options.Data!, TimeSpan.FromSeconds(90));
        Thread.Sleep(1500);
        NoteNewCrashLogs(); // the baseline: anything from earlier launches is already reported
    }

    /// <summary>Closes Quill like a person would (it saves on the way out). False if it had to be killed.</summary>
    public bool Close()
    {
        if (_session is null) return true;
        Log("close Quill");
        var ok = _session.CloseGracefully(TimeSpan.FromSeconds(30));
        if (!ok) _session.Kill();
        WaitForExit();
        _session.Dispose();
        _session = null;
        return ok;
    }

    private void WaitForExit()
    {
        foreach (var p in Process.GetProcessesByName("Quill"))
        {
            try { if (!p.WaitForExit(15_000)) p.Kill(); } catch { /* gone */ }
        }
    }

    /// <summary>The simulated pen didn't reach Quill: draw with the mouse from now on.</summary>
    public void SwitchToMouseInk(string reason)
    {
        Report.Note("Switched ink to the mouse: " + reason);
        Pen.UseMouse(reason);
        Close();
        ApplyInkSettings(writeOverText: false);
        Launch();
    }

    // ------------------------------------------------------------------ steps

    /// <summary>Runs one step and records how it went. Returns false when Quill closed or hung (it's relaunched).</summary>
    /// <param name="always">Run it whatever --only says (the caller has checked).</param>
    public bool Step(string name, Action body, bool always = false)
    {
        if (!always && Options.Only is { } only && !only.Contains(name) && name is not ("startup" or "final-check")) return true;
        var sw = Stopwatch.StartNew();
        var shots = new List<string>();
        Outcome outcome = Outcome.Passed;
        string? message = null;
        Log($"--- step {name} (round {Round})");
        try
        {
            if (_session is null || _session.HasExited) Launch();
            Session.Focus();
            body();
            _session?.EnsureAlive(name);
        }
        catch (Exception ex)
        {
            message = ex is StressFailure ? ex.Message : $"{ex.GetType().Name}: {ex.Message}";
            outcome = _session is null || _session.HasExited ? Outcome.Crashed
                : message.Contains("stopped responding") || IsUiTimeout(ex) ? Outcome.Hung : Outcome.Failed;
            if (_session is { HasExited: true } gone && !message.Contains("exit code")) message += $" {gone.ExitDescription}.";
            Log($"!!! {name}: {message}");
            if (outcome is Outcome.Hung) SaveHangEvidence(name);
            if (ex is not StressFailure) Log(ex.ToString());
            // The run's log shows what led up to it (the artifact has the full actions.log and screenshots).
            Console.WriteLine($"  focus: {(_session is { HasExited: false } ? _session.Focused().Describe() : "(Quill closed)")}");
            foreach (var l in _recent) Console.WriteLine("  | " + l);
            shots.Add(Screenshot($"{name}-r{Round}-failed"));
            if (_treesPrinted++ < 2 && _session is { HasExited: false }) PrintWindowOutline();
        }

        var crashLogs = NoteNewCrashLogs();
        if (crashLogs.Count > 0 && outcome is Outcome.Passed or Outcome.Failed)
        {
            outcome = crashLogs.Any(IsFatal) ? Outcome.Crashed : Outcome.Error;
            message = (message is null ? "" : message + " / ") + "Quill wrote a crash log: " + FirstError(crashLogs[0]);
            if (shots.Count == 0) shots.Add(Screenshot($"{name}-r{Round}-error"));
        }
        Report.Add(new StepResult(name, Round, outcome, sw.Elapsed, message, shots, crashLogs));

        if (outcome is Outcome.Crashed or Outcome.Hung)
        {
            SaveCrashEvidence(name);
            if (_session is not null) { _session.Kill(); WaitForExit(); _session.Dispose(); _session = null; }
            return false;
        }
        return true;
    }

    private int _treesPrinted;

    /// <summary>
    /// The top of Quill's window as UI Automation sees it, in the run's log: what was showing when a step failed,
    /// readable without downloading the screenshots. Text blocks are left out.
    /// </summary>
    private void PrintWindowOutline()
    {
        var lines = 0;
        void Walk(FlaUI.Core.AutomationElements.AutomationElement e, int depth)
        {
            if (depth > 7 || lines > 160) return;
            string id = "", name = "", type = "";
            try { id = e.Properties.AutomationId.ValueOrDefault ?? ""; name = e.Properties.Name.ValueOrDefault ?? ""; type = e.Properties.ControlType.ValueOrDefault.ToString(); }
            catch { return; }
            if (id == "TextBlock") return;
            Console.WriteLine($"  ~ {new string(' ', depth * 2)}{type}{(id.Length > 0 ? " #" + id : "")}{(name.Length > 0 ? " \"" + (name.Length > 60 ? name[..60] + "…" : name) + "\"" : "")}");
            lines++;
            FlaUI.Core.AutomationElements.AutomationElement[] children;
            try { children = e.FindAllChildren(); } catch { return; }
            foreach (var c in children) Walk(c, depth + 1);
        }
        try
        {
            Console.WriteLine("  window outline:");
            Walk(Session.Window, 0);
            // Pop-ups and dialogs can be their own top-level windows.
            foreach (var w in Session.TopLevelWindows().Skip(1).Take(3)) Walk(w, 1);
        }
        catch (Exception ex) { Console.WriteLine($"  (couldn't read the window: {ex.Message})"); }
    }

    public string Screenshot(string label)
    {
        var path = Path.Combine(ShotsDir, $"{++_shotCounter:000}-{Sanitize(label)}.png");
        if (_session is not null) _session.Screenshot(path);
        else
        {
            try { Directory.CreateDirectory(ShotsDir); FlaUI.Core.Capturing.Capture.Screen().ToFile(path); } catch { /* no desktop */ }
        }
        return path;
    }

    private static string Sanitize(string s) => string.Concat(s.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '-'));

    /// <summary>Crash logs that appeared since the last look.</summary>
    public List<string> NoteNewCrashLogs()
    {
        var fresh = new List<string>();
        if (!Directory.Exists(LogsDir)) return fresh;
        foreach (var f in Directory.GetFiles(LogsDir, CrashLog.CrashPrefix + "*" + CrashLog.CrashExtension).Order())
            if (_seenCrashLogs.Add(f)) fresh.Add(f);
        return fresh;
    }

    /// <summary>True when a crash log appeared that hasn't been reported yet (without marking it reported).</summary>
    public bool HasNewCrashLogs() =>
        Directory.Exists(LogsDir) && Directory.GetFiles(LogsDir, CrashLog.CrashPrefix + "*" + CrashLog.CrashExtension).Any(f => !_seenCrashLogs.Contains(f));

    private static bool IsFatal(string crashLog)
    {
        try { return File.ReadLines(crashLog).Take(8).Any(l => l.StartsWith("Result:") && l.Contains("Quill closed")); }
        catch { return false; }
    }

    private static string FirstError(string crashLog)
    {
        try { return File.ReadLines(crashLog).FirstOrDefault(l => l.StartsWith("Error:"))?["Error:".Length..].Trim() ?? Path.GetFileName(crashLog); }
        catch { return Path.GetFileName(crashLog); }
    }

    /// <summary>Copies the app log as it was at the crash (the logs folder is uploaded at the end too).</summary>
    /// <summary>UI Automation gave up waiting for Quill's window: its UI thread is stuck, even if it still answers messages.</summary>
    internal static bool IsUiTimeout(Exception ex) => ex is System.Runtime.InteropServices.COMException { HResult: unchecked((int)0x80131505) };

    /// <summary>What a frozen Quill is doing: whether it's busy or waiting, its .NET stacks, and a dump for the native ones.</summary>
    internal void SaveHangEvidence(string step)
    {
        if (_session is not { HasExited: false } session) return;
        try
        {
            using var quill = Process.GetProcessById(session.ProcessId);
            var before = quill.TotalProcessorTime;
            Thread.Sleep(3000);
            quill.Refresh();
            Console.WriteLine($"  hang: Quill used {(quill.TotalProcessorTime - before).TotalSeconds:0.0} s of CPU in 3 s; answers window messages: {Native.Responds(session.Hwnd, 3000)}");
            var dumps = Path.Combine(Options.Out, "dumps");
            Directory.CreateDirectory(dumps);
            Native.WriteDump(quill, Path.Combine(dumps, $"hang-{Sanitize(step)}-r{Round}-{DateTime.Now:HHmmss}.dmp"));
            if (Environment.GetEnvironmentVariable("DOTNET_STACK") is not { Length: > 0 } tool || !File.Exists(tool)) return;
            using var stacks = Process.Start(new ProcessStartInfo(tool, $"report -p {quill.Id}") { RedirectStandardOutput = true, UseShellExecute = false })!;
            var output = stacks.StandardOutput.ReadToEndAsync();
            if (!stacks.WaitForExit(30_000)) { stacks.Kill(true); Console.WriteLine("  hang: no .NET stacks within 30 s"); return; }
            foreach (var line in output.Result.Split('\n').Take(400)) Console.WriteLine("  NET " + line.TrimEnd());
        }
        catch (Exception ex) { Console.WriteLine($"  hang: couldn't read what Quill was doing: {ex.Message}"); }
    }

    private void SaveCrashEvidence(string step)
    {
        try
        {
            var log = Path.Combine(LogsDir, CrashLog.LogFileName);
            if (File.Exists(log))
            {
                var dir = Path.Combine(Options.Out, "crash-evidence");
                Directory.CreateDirectory(dir);
                File.Copy(log, Path.Combine(dir, $"quill-log-at-{Sanitize(step)}-r{Round}-{DateTime.Now:HHmmss}.log"), true);
            }
        }
        catch { /* best effort */ }
    }

    public void Dispose()
    {
        try { Close(); } catch { /* best effort */ }
        Pen.Dispose();
        _actions.Dispose();
    }
}
