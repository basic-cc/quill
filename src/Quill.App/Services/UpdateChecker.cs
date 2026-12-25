using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using Quill.Core.Updates;

namespace Quill.App.Services;

/// <summary>
/// Checks GitHub for a newer Quill. Two kinds of install know their version:
/// releases (the installer or zip from a GitHub Release, with a release.txt next to Quill.exe) look for a newer
/// GitHub Release; builds installed by the updater script (with a version.txt) look for a newer build of main.
/// Anything else is a developer build and never checks. The Microsoft Store build never checks either: the Store
/// updates it, and Store policy doesn't allow offering updates from elsewhere.
/// </summary>
public static class UpdateChecker
{
    public const string Repo = "basic-cc/quill";

    /// <summary>
    /// A newer build or release. NotesUrl says what's new in it: the release's page (also where to download it), or
    /// for a build of main, which has no release yet, the changelog as of that build.
    /// </summary>
    public sealed record LatestBuild(string Title, string NotesUrl);

    /// <summary>The release version ("1.0.0") of an install from a GitHub Release, else null.</summary>
    public static string? ReleaseVersion
    {
        get
        {
            var file = Path.Combine(AppContext.BaseDirectory, "release.txt");
            try { return File.Exists(file) && File.ReadAllText(file).Trim() is { Length: > 0 } v ? v : null; }
            catch (IOException) { return null; }
        }
    }

    /// <summary>The version to show and to put in feedback: "1.0.0", a short build hash, or null for a developer build.</summary>
    public static string? DisplayVersion =>
        AppPackage.Version ?? ReleaseVersion ?? (InstalledVersion is { Length: > 0 } v ? v[..Math.Min(7, v.Length)] : null);

    /// <summary>"Version 1.0.0", "Build abc1234" or null for a developer build.</summary>
    public static string? VersionLabel =>
        AppPackage.Version is { } store ? $"Version {store}"
        : ReleaseVersion is { } r ? $"Version {r}"
        : InstalledVersion is { Length: > 0 } v ? $"Build {v[..Math.Min(7, v.Length)]}"
        : null;

    /// <summary>True when there is something to check for: a release or an updater-installed build.</summary>
    public static bool CanCheck => !AppPackage.IsPackaged && (ReleaseVersion is not null || (InstalledVersion is { Length: > 0 } && File.Exists(UpdaterScript)));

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
        if (!CanCheck) return null;
        if (ReleaseVersion is { } release) return await CheckReleaseAsync(release);
        var installed = InstalledVersion;
        if (string.IsNullOrEmpty(installed) || !File.Exists(UpdaterScript)) return null;
        try
        {
            // Push builds only: a pull request from a fork can also come from a branch named main.
            var psi = new ProcessStartInfo("gh",
                $"run list --repo {Repo} --workflow build.yml --branch main --event push --status success --limit 1 --json headSha")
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
            return sha.Length > 0 && !sha.Equals(installed, StringComparison.OrdinalIgnoreCase)
                ? new LatestBuild("A newer build of Quill", $"https://github.com/{Repo}/blob/{sha}/CHANGELOG.md")
                : null;
        }
        catch (Exception ex)
        {
            App.Log("Update check skipped: " + ex.Message);
            return null;
        }
    }

    /// <summary>Asks GitHub for the latest release. No sign-in needed once the repository is public.</summary>
    private static async Task<LatestBuild?> CheckReleaseAsync(string installed)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Quill/" + installed);
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            using var response = await http.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest");
            if (!response.IsSuccessStatusCode) return null; // 404 while the repo is private or before the first release
            var latest = Releases.Parse(await response.Content.ReadAsStringAsync());
            return latest is not null && Releases.IsNewer(latest.Version, installed)
                ? new LatestBuild($"Quill {latest.Version}", latest.Url)
                : null;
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
