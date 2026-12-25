using System.Text;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using Quill.StressTests;

// Quill stress tests: see README.md. Exit code 0 when nothing went wrong, 1 when anything did, 2 for bad arguments.
if (args is [RecognitionStress.Argument]) return await RecognitionStress.ReadAsync();
Options options;
try { options = Options.Parse(args); }
catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 2; }
if (!File.Exists(options.App)) { Console.Error.WriteLine($"Quill.exe not found at {options.App}"); return 2; }

// Quick pointer moves between actions; strokes set the position directly.
Mouse.MovePixelsPerMillisecond = 8;

Console.WriteLine($"Quill stress test: seed {options.Seed}, {options.Rounds} round(s), {options.Minutes} min of random actions");
Console.WriteLine($"App: {options.App}\nNotes folder: {options.Data}\nResults: {options.Out}");

if (options.Only is { Count: 1 } single && (single.Contains("perf") || single.Contains("perf-wheel"))) return Perf.Run(options);

using var run = new StressRun(options);
Console.WriteLine($"Pen input: {run.PenMode}");
run.PrepareData();

run.Step("startup", () =>
{
    // The step has already started Quill; starting it here too left a second copy running for the whole test.
    DumpTree(run.Session.Window, Path.Combine(options.Out, "ui-tree.txt"));
    run.Screenshot("startup");
});

RecognitionStress.Run(run);
var scenarios = new Scenarios(run);
var dataSafety = new DataSafety(run);
var bursts = new Bursts(run);
for (var round = 1; round <= options.Rounds; round++)
{
    run.Round = round;
    scenarios.RunRound();
    dataSafety.RunRound();
    bursts.RunRound();
}

run.Round = options.Rounds + 1;
new Chaos(run).Run(TimeSpan.FromMinutes(options.Minutes));

run.Step("final-check", () =>
{
    run.Screenshot("final");
    if (!run.Close()) throw new StressFailure("Quill didn't close within 30 s of being asked to (it was killed).");
    run.Report.Note("Final check: " + LibraryCheck.Run(options.Data!, Path.Combine(run.ExportDir, "core-final")));
});

// Everything Quill logged goes in the results.
var logsOut = Path.Combine(options.Out, "quill-logs");
if (Directory.Exists(run.LogsDir))
{
    Directory.CreateDirectory(logsOut);
    foreach (var f in Directory.GetFiles(run.LogsDir)) File.Copy(f, Path.Combine(logsOut, Path.GetFileName(f)), true);
}

run.Report.Write(options.Out, options, run.PenMode);
Console.WriteLine();
Console.WriteLine(File.ReadAllText(Path.Combine(options.Out, "results.md")));
return run.Report.AnyProblems ? 1 : 0;

// The window's UI Automation tree (names, ids, types), for writing and fixing these tests.
static void DumpTree(AutomationElement root, string path)
{
    var sb = new StringBuilder();
    void Walk(AutomationElement e, int depth)
    {
        if (depth > 40 || sb.Length > 2_000_000) return;
        string id = "", name = "", type = "";
        try { id = e.Properties.AutomationId.ValueOrDefault ?? ""; name = e.Properties.Name.ValueOrDefault ?? ""; type = e.Properties.ControlType.ValueOrDefault.ToString(); }
        catch { /* gone */ }
        sb.Append(' ', depth * 2).Append(type);
        if (id.Length > 0) sb.Append(" #").Append(id);
        if (name.Length > 0) sb.Append(" \"").Append(name.Length > 80 ? name[..80] + "…" : name).Append('"');
        try { sb.Append(' ').Append(e.BoundingRectangle); } catch { }
        sb.AppendLine();
        AutomationElement[] children;
        try { children = e.FindAllChildren(); } catch { return; }
        foreach (var c in children) Walk(c, depth + 1);
    }
    try
    {
        Walk(root, 0);
        File.WriteAllText(path, sb.ToString());
    }
    catch (Exception ex) { Console.WriteLine("ui tree dump failed: " + ex.Message); }
}
