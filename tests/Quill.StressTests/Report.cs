using System.Text;
using System.Text.Json;

namespace Quill.StressTests;

public enum Outcome
{
    Passed,
    /// <summary>Quill kept running but something was wrong: a check failed, or the test couldn't do a step.</summary>
    Failed,
    /// <summary>Quill logged an unhandled error (a crash log with "Quill kept running").</summary>
    Error,
    /// <summary>Quill closed.</summary>
    Crashed,
    /// <summary>Quill stopped responding.</summary>
    Hung,
}

public sealed record StepResult(string Name, int Round, Outcome Outcome, TimeSpan Duration, string? Message,
    IReadOnlyList<string> Screenshots, IReadOnlyList<string> CrashLogs);

/// <summary>Collects what happened and writes results.md (also the GitHub job summary) and results.json.</summary>
public sealed class Report
{
    private readonly List<StepResult> _steps = new();
    private readonly List<string> _notes = new();
    private readonly object _gate = new();

    public IReadOnlyList<StepResult> Steps { get { lock (_gate) return _steps.ToList(); } }
    public int ChaosActions { get; set; }
    public TimeSpan ChaosTime { get; set; }
    public int Launches { get; set; }

    public void Add(StepResult r)
    {
        lock (_gate) _steps.Add(r);
        var icon = r.Outcome == Outcome.Passed ? "PASS" : r.Outcome.ToString().ToUpperInvariant();
        Console.WriteLine($"[{icon}] {r.Name} (round {r.Round}, {r.Duration.TotalSeconds:0.0} s){(r.Message is null ? "" : ": " + r.Message)}");
    }

    public void Note(string note)
    {
        lock (_gate) _notes.Add(note);
        Console.WriteLine("note: " + note);
    }

    public bool AnyProblems => Steps.Any(s => s.Outcome != Outcome.Passed);

    public void Write(string dir, Options options, string penMode)
    {
        Directory.CreateDirectory(dir);
        var steps = Steps;
        var md = new StringBuilder();
        var crashes = steps.Count(s => s.Outcome == Outcome.Crashed);
        var hangs = steps.Count(s => s.Outcome == Outcome.Hung);
        var errors = steps.Count(s => s.Outcome == Outcome.Error);
        var failed = steps.Count(s => s.Outcome == Outcome.Failed);
        var passed = steps.Count(s => s.Outcome == Outcome.Passed);

        md.AppendLine("## Quill stress test");
        md.AppendLine();
        md.AppendLine(crashes + hangs + errors + failed == 0
            ? $"**No crashes, hangs or failures.** {passed} steps passed."
            : $"**{crashes} crash(es), {hangs} hang(s), {errors} logged error(s), {failed} failed check(s)**; {passed} steps passed.");
        md.AppendLine();
        md.AppendLine($"- Seed: `{options.Seed}` (re-run with the same seed to repeat the random parts)");
        md.AppendLine($"- Rounds of scenarios: {options.Rounds}; random actions: {ChaosActions} in {ChaosTime.TotalMinutes:0.0} min");
        md.AppendLine($"- Pen input: {penMode}");
        md.AppendLine($"- Quill launches: {Launches}");
        foreach (var n in _notes) md.AppendLine($"- {n}");
        md.AppendLine();
        md.AppendLine("| Step | Round | Result | Time | Details |");
        md.AppendLine("| --- | --- | --- | --- | --- |");
        foreach (var s in steps)
        {
            var result = s.Outcome switch
            {
                Outcome.Passed => "✅ passed",
                Outcome.Failed => "❌ failed",
                Outcome.Error => "⚠️ error logged",
                Outcome.Crashed => "💥 crashed",
                _ => "🧊 hung",
            };
            var details = (s.Message ?? "").Replace("|", "\\|").ReplaceLineEndings(" ");
            if (details.Length > 300) details = details[..300] + "…";
            if (s.CrashLogs.Count > 0) details += $" (crash log: {string.Join(", ", s.CrashLogs.Select(Path.GetFileName))})";
            md.AppendLine($"| {s.Name} | {s.Round} | {result} | {s.Duration.TotalSeconds:0.0} s | {details} |");
        }
        md.AppendLine();
        md.AppendLine("Screenshots of each failure, Quill's crash logs and app log, and any crash dumps are in the run's **stress-results** artifact.");
        File.WriteAllText(Path.Combine(dir, "results.md"), md.ToString());

        var json = JsonSerializer.Serialize(new
        {
            options.Seed,
            options.Rounds,
            options.Minutes,
            penMode,
            Launches,
            ChaosActions,
            notes = _notes,
            steps = steps.Select(s => new
            {
                s.Name, s.Round, outcome = s.Outcome.ToString(), seconds = Math.Round(s.Duration.TotalSeconds, 1), s.Message,
                screenshots = s.Screenshots.Select(Path.GetFileName), crashLogs = s.CrashLogs.Select(Path.GetFileName),
            }),
        }, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Path.Combine(dir, "results.json"), json);
    }
}
