using Quill.Core.Diagnostics;

namespace Quill.Core.Tests;

// CrashLog is static (one folder per process). xUnit runs the tests of one class one at a time, and nothing else in
// Quill.Core writes to it, so each test can point it at its own folder.
public sealed class CrashLogTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "quill-crashlog-" + Guid.NewGuid().ToString("N"));
    private readonly string _previous = CrashLog.Folder;

    public CrashLogTests() => CrashLog.Folder = _dir;

    public void Dispose()
    {
        CrashLog.Folder = _previous;
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static Exception Thrown()
    {
        try { throw new InvalidOperationException("Something broke"); }
        catch (Exception ex) { return ex; }
    }

    [Fact]
    public void Writes_a_report_and_lists_it()
    {
        CrashLog.Log("Opened a page");
        var path = CrashLog.WriteCrash(Thrown(), "UI thread", fatal: false, now: new DateTime(2026, 12, 8, 9, 30, 15, 123));

        Assert.NotNull(path);
        Assert.Equal("crash-20261208-093015-123.log", Path.GetFileName(path));
        var text = File.ReadAllText(path!);
        Assert.Contains("Where:      UI thread", text);
        Assert.Contains("InvalidOperationException: Something broke", text);
        Assert.Contains(nameof(Thrown), text); // stack trace
        Assert.Contains("Opened a page", text); // log tail

        var entry = Assert.Single(CrashLog.List());
        Assert.Equal(new DateTime(2026, 12, 8, 9, 30, 15, 123), entry.Time);
        Assert.Equal("UI thread", entry.Where);
        Assert.Equal("InvalidOperationException: Something broke", entry.Error);
        Assert.False(entry.Fatal);
        Assert.Contains("crash-20261208-093015-123.log", File.ReadAllText(CrashLog.LogPath));
    }

    [Fact]
    public void Counts_only_fatal_crashes_since_a_time()
    {
        CrashLog.WriteCrash(Thrown(), "App", fatal: true, now: new DateTime(2026, 12, 1, 8, 0, 0));
        CrashLog.WriteCrash(Thrown(), "App", fatal: true, now: new DateTime(2026, 12, 5, 8, 0, 0));
        CrashLog.WriteCrash(Thrown(), "UI thread", fatal: false, now: new DateTime(2026, 12, 6, 8, 0, 0));

        Assert.Equal(2, CrashLog.CountFatalSince(DateTime.MinValue));
        Assert.Equal(1, CrashLog.CountFatalSince(new DateTime(2026, 12, 3)));
    }

    [Fact]
    public void Keeps_only_the_newest_reports()
    {
        var start = new DateTime(2026, 1, 1);
        for (var i = 0; i < CrashLog.MaxCrashFiles + 5; i++)
            CrashLog.WriteCrash(Thrown(), "App", fatal: false, now: start.AddMinutes(i));

        var list = CrashLog.List();
        Assert.Equal(CrashLog.MaxCrashFiles, list.Count);
        Assert.Equal(start.AddMinutes(CrashLog.MaxCrashFiles + 4), list[0].Time);
        Assert.Equal(start.AddMinutes(5), list[^1].Time);
    }

    [Fact]
    public void Same_millisecond_reports_do_not_overwrite_each_other()
    {
        var t = new DateTime(2026, 3, 3, 3, 3, 3, 3);
        var a = CrashLog.WriteCrash(Thrown(), "App", fatal: false, now: t);
        var b = CrashLog.WriteCrash(Thrown(), "App", fatal: false, now: t);
        Assert.NotEqual(a, b);
        Assert.Equal(2, CrashLog.List().Count);
    }

    [Fact]
    public void Rotates_the_app_log_when_it_gets_big()
    {
        var line = new string('x', 1000);
        for (var i = 0; i < CrashLog.MaxLogBytes / 1000 + 10; i++) CrashLog.Log(line);

        Assert.True(File.Exists(Path.Combine(_dir, CrashLog.OldLogFileName)));
        Assert.True(new FileInfo(CrashLog.LogPath).Length < CrashLog.MaxLogBytes);
    }

    [Fact]
    public void Clear_deletes_reports_and_logs()
    {
        CrashLog.Log("hello");
        CrashLog.WriteCrash(Thrown(), "App", fatal: true);
        Assert.Equal(2, CrashLog.Clear());
        Assert.Empty(CrashLog.List());
        Assert.False(File.Exists(CrashLog.LogPath));
    }

    [Fact]
    public void Shortens_the_user_folder()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.Equal("at %USERPROFILE%" + Path.DirectorySeparatorChar + "x.cs", CrashLog.Scrub("at " + Path.Combine(home, "x.cs")));
    }

    [Fact]
    public void Summary_unwraps_aggregate_exceptions()
    {
        var e = new AggregateException(new FileNotFoundException("missing.png"));
        Assert.Equal("FileNotFoundException: missing.png", CrashLog.Summary(e));
        Assert.Equal("Unknown error", CrashLog.Summary(null));
    }

    [Fact]
    public void Never_throws_when_the_folder_cannot_be_used()
    {
        var file = Path.Combine(Path.GetTempPath(), "quill-crashlog-file-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(file, "not a folder");
        try
        {
            CrashLog.Folder = file;
            CrashLog.Log("x");
            Assert.Null(CrashLog.WriteCrash(Thrown(), "App", fatal: true));
            Assert.Empty(CrashLog.List());
        }
        finally { File.Delete(file); }
    }
}
