using System.Diagnostics;
using System.Text.Json;

namespace Quill.App.Services;

/// <summary>
/// Checks GitHub for a newer successful build with the GitHub CLI. Only for builds installed by the updater (they
/// carry a version.txt next to Quill.exe).
/// </summary>
public static class UpdateChecker
{
    public const string Repo = "basic-cc/quill";

    public sealed record LatestBuild(string Sha, string Title);

    public static string? InstalledVersion
    {
        get
        {
            var file = Path.Combine(AppContext.BaseDirectory, "version.txt");
            try { return File.Exists(file) ? File.ReadAllText(file).Trim() : null; }
            catch (IOException) { return null; }
        }
    }

    public static string UpdaterScript => Path.Combine(AppContext.BaseDirectory, "update-quill.ps1");

    /// <summary>Returns the newer build, or null if up to date / can't tell (no gh, offline, not signed in).</summary>
    public static async Task<LatestBuild?> CheckAsync()
    {
        var installed = InstalledVersion;
        if (string.IsNullOrEmpty(installed) || !File.Exists(UpdaterScript)) return null;
        try
        {
            // Push builds only: a pull request from a fork can also come from a branch named main.
            var psi = new ProcessStartInfo("gh",
                $"run list --repo {Repo} --workflow build.yml --branch main --event push --status success --limit 1 --json headSha,displayTitle")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var p = Process.Start(psi);
            if (p is null) return null;
            var outputTask = p.StandardOutput.ReadToEndAsync();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await p.WaitForExitAsync(cts.Token);
            if (p.ExitCode != 0) return null;
            using var doc = JsonDocument.Parse(await outputTask);
            var run = doc.RootElement.EnumerateArray().FirstOrDefault();
            if (run.ValueKind != JsonValueKind.Object) return null;
            var sha = run.GetProperty("headSha").GetString() ?? "";
            var title = run.GetProperty("displayTitle").GetString() ?? "";
            return sha.Length > 0 && !sha.Equals(installed, StringComparison.OrdinalIgnoreCase) ? new LatestBuild(sha, title) : null;
        }
        catch (Exception ex)
        {
            App.Log("Update check skipped: " + ex.Message);
            return null;
        }
    }

    /// <summary>Starts the updater from a temp copy (so it can replace this folder). The caller then closes Quill.</summary>
    public static void StartUpdate()
    {
        var temp = Path.Combine(Path.GetTempPath(), "update-quill.ps1");
        File.Copy(UpdaterScript, temp, overwrite: true);
        Process.Start(new ProcessStartInfo("powershell.exe",
            $"-NoProfile -ExecutionPolicy Bypass -File \"{temp}\" -Quiet")
        {
            UseShellExecute = true,
            WorkingDirectory = Path.GetTempPath(),
        });
    }
}
