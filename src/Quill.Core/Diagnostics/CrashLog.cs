using System.Runtime.InteropServices;
using System.Text;

namespace Quill.Core.Diagnostics;

/// <summary>
/// Local crash reports and the app log, kept in one folder (default <c>%LOCALAPPDATA%\Quill\logs</c>).
/// <list type="bullet">
/// <item>Each unhandled error becomes its own <c>crash-yyyyMMdd-HHmmss-fff.log</c>: what failed, where (UI thread,
/// background task, app), the app version, Windows version and processor, the full stack trace and the last lines of the
/// app log. The newest <see cref="MaxCrashFiles"/> are kept.</item>
/// <item><c>quill.log</c> is the running app log. At <see cref="MaxLogBytes"/> it moves to <c>quill.old.log</c>, so the
/// two together stay small.</item>
/// </list>
/// Nothing here holds note text: only error types, messages and stack traces, with the Windows user folder shortened to
/// <c>%USERPROFILE%</c>. Nothing is ever sent anywhere; people copy a report themselves for a bug report.
/// All methods are safe to call from any thread and never throw.
/// </summary>
public static class CrashLog
{
    public const string FolderName = "logs";
    public const string LogFileName = "quill.log";
    public const string OldLogFileName = "quill.old.log";
    public const string CrashPrefix = "crash-";
    public const string CrashExtension = ".log";
    public const int MaxCrashFiles = 20;
    public const long MaxLogBytes = 512 * 1024;
    public const int LogTailLines = 40;

    private static readonly object Gate = new();
    private static string _folder = DefaultFolder;

    /// <summary>The folder the logs go to. Created on first write.</summary>
    public static string Folder
    {
        get { lock (Gate) return _folder; }
        set { lock (Gate) _folder = Path.GetFullPath(value); }
    }

    /// <summary>Shown at the top of each crash report, e.g. "Version 1.0.0".</summary>
    public static string? AppVersion { get; set; }

    /// <summary><c>%LOCALAPPDATA%\Quill\logs</c>.</summary>
    public static string DefaultFolder => Path.Combine(Library.DefaultDataPath, FolderName);

    public static string LogPath => Path.Combine(Folder, LogFileName);

    // ------------------------------------------------------------------ app log

    /// <summary>Adds a line to <c>quill.log</c>, rotating it when it gets big.</summary>
    public static void Log(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(_folder);
                var path = Path.Combine(_folder, LogFileName);
                var info = new FileInfo(path);
                if (info.Exists && info.Length > MaxLogBytes)
                    File.Move(path, Path.Combine(_folder, OldLogFileName), overwrite: true);
                File.AppendAllText(path, $"{DateTime.Now:O} {Scrub(message)}{Environment.NewLine}");
            }
        }
        catch { /* logging must never throw */ }
    }

    // ------------------------------------------------------------------ crash reports

    /// <summary>
    /// Writes a crash report and returns its path (null if it couldn't be written).
    /// </summary>
    /// <param name="source">Where it was caught, e.g. "UI thread", "Background task", "App".</param>
    /// <param name="fatal">True when Quill is about to close because of it.</param>
    public static string? WriteCrash(Exception? exception, string source, bool fatal, DateTime? now = null)
    {
        try
        {
            var time = now ?? DateTime.Now;
            var report = BuildReport(exception, source, fatal, time);
            lock (Gate)
            {
                Directory.CreateDirectory(_folder);
                var name = $"{CrashPrefix}{time:yyyyMMdd-HHmmss-fff}";
                var path = Path.Combine(_folder, name + CrashExtension);
                for (var i = 2; File.Exists(path); i++) path = Path.Combine(_folder, $"{name}-{i}{CrashExtension}");
                File.WriteAllText(path, report);
                Prune();
                // A line in the app log too, so the two read as one story.
                Log($"{(fatal ? "Fatal" : "Unhandled")} error ({source}): {Summary(exception)} -> {Path.GetFileName(path)}");
                return path;
            }
        }
        catch { return null; }
    }

    /// <summary>The text of a crash report (also used by <see cref="WriteCrash"/>).</summary>
    public static string BuildReport(Exception? exception, string source, bool fatal, DateTime time)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Quill crash report");
        sb.AppendLine("==================");
        sb.AppendLine($"Time:       {time:yyyy-MM-dd HH:mm:ss.fff zzz}");
        sb.AppendLine($"Where:      {source}");
        sb.AppendLine($"Result:     {(fatal ? "Quill closed" : "Quill kept running")}");
        sb.AppendLine($"Error:      {Scrub(Summary(exception))}");
        sb.AppendLine($"Quill:      {AppVersion ?? "Developer build"}");
        sb.AppendLine($"Windows:    {SafeString(() => RuntimeInformation.OSDescription)} ({SafeString(() => RuntimeInformation.OSArchitecture.ToString())})");
        sb.AppendLine($"Process:    {SafeString(() => RuntimeInformation.ProcessArchitecture.ToString())}, {SafeString(() => RuntimeInformation.FrameworkDescription)}");
        sb.AppendLine();
        sb.AppendLine("Details");
        sb.AppendLine("-------");
        sb.AppendLine(Scrub(exception?.ToString() ?? "(no exception object)"));
        var tail = ReadLogTail(LogTailLines);
        if (tail.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"Last {tail.Count} lines of {LogFileName}");
            sb.AppendLine(new string('-', 18 + LogFileName.Length + tail.Count.ToString().Length));
            foreach (var line in tail) sb.AppendLine(line);
        }
        return sb.ToString();
    }

    /// <summary>"InvalidOperationException: message", or the innermost useful error for wrapper exceptions.</summary>
    public static string Summary(Exception? exception)
    {
        if (exception is null) return "Unknown error";
        var e = exception;
        while ((e is AggregateException || e is System.Reflection.TargetInvocationException) && e.InnerException is not null)
            e = e.InnerException;
        var message = e.Message.ReplaceLineEndings(" ").Trim();
        if (message.Length > 300) message = message[..300] + "…";
        return message.Length > 0 ? $"{e.GetType().Name}: {message}" : e.GetType().Name;
    }

    /// <summary>A saved crash report.</summary>
    public sealed record Entry(string Path, DateTime Time, string Where, string Error, bool Fatal)
    {
        public string FileName => System.IO.Path.GetFileName(Path);
    }

    /// <summary>Saved crash reports, newest first.</summary>
    public static IReadOnlyList<Entry> List()
    {
        try
        {
            string folder;
            lock (Gate) folder = _folder;
            if (!Directory.Exists(folder)) return Array.Empty<Entry>();
            return new DirectoryInfo(folder).GetFiles(CrashPrefix + "*" + CrashExtension)
                .OrderByDescending(f => f.Name, StringComparer.Ordinal)
                .Select(ReadEntry)
                .ToList();
        }
        catch { return Array.Empty<Entry>(); }
    }

    /// <summary>Saved crash reports newer than <paramref name="since"/> where Quill closed.</summary>
    public static int CountFatalSince(DateTime since) => List().Count(e => e.Fatal && e.Time > since);

    /// <summary>Deletes every crash report and the app logs. Returns how many files went.</summary>
    public static int Clear()
    {
        var removed = 0;
        lock (Gate)
        {
            try
            {
                if (!Directory.Exists(_folder)) return 0;
                foreach (var f in Directory.GetFiles(_folder, CrashPrefix + "*" + CrashExtension)
                             .Append(Path.Combine(_folder, LogFileName)).Append(Path.Combine(_folder, OldLogFileName)))
                {
                    try { if (File.Exists(f)) { File.Delete(f); removed++; } }
                    catch { /* in use; leave it */ }
                }
            }
            catch { /* folder unreadable */ }
        }
        return removed;
    }

    /// <summary>Reads a log or report for showing; never throws.</summary>
    public static string Read(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (Exception ex) { return $"Couldn't read {Path.GetFileName(path)}: {ex.Message}"; }
    }

    /// <summary>Shortens the Windows user folder (which holds the user's name) to %USERPROFILE%.</summary>
    public static string Scrub(string text)
    {
        try
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (home.Length > 3)
                text = text.Replace(home, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        }
        catch { /* keep as is */ }
        return text;
    }

    // ------------------------------------------------------------------ helpers

    private static void Prune()
    {
        var files = new DirectoryInfo(_folder).GetFiles(CrashPrefix + "*" + CrashExtension)
            .OrderByDescending(f => f.Name, StringComparer.Ordinal).Skip(MaxCrashFiles);
        foreach (var f in files)
        {
            try { f.Delete(); } catch { /* try again next time */ }
        }
    }

    private static Entry ReadEntry(FileInfo file)
    {
        string where = "", error = "";
        var fatal = false;
        var time = file.LastWriteTime;
        try
        {
            using var reader = new StreamReader(new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            for (var i = 0; i < 12 && reader.ReadLine() is { } line; i++)
            {
                if (line.StartsWith("Where:", StringComparison.Ordinal)) where = line[6..].Trim();
                else if (line.StartsWith("Error:", StringComparison.Ordinal)) error = line[6..].Trim();
                else if (line.StartsWith("Result:", StringComparison.Ordinal)) fatal = line.Contains("closed", StringComparison.Ordinal);
            }
        }
        catch { /* show what we have */ }
        // The name carries the time to the millisecond, independent of later copies or edits.
        var stamp = Path.GetFileNameWithoutExtension(file.Name)[CrashPrefix.Length..];
        if (stamp.Length >= 19 && DateTime.TryParseExact(stamp[..19], "yyyyMMdd-HHmmss-fff",
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeLocal, out var parsed))
            time = parsed;
        return new Entry(file.FullName, time, where, error, fatal);
    }

    private static List<string> ReadLogTail(int lines)
    {
        try
        {
            string path;
            lock (Gate) path = Path.Combine(_folder, LogFileName);
            if (!File.Exists(path)) return new List<string>();
            var queue = new Queue<string>(lines);
            using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            while (reader.ReadLine() is { } line)
            {
                if (queue.Count == lines) queue.Dequeue();
                queue.Enqueue(line);
            }
            return queue.ToList();
        }
        catch { return new List<string>(); }
    }

    private static string SafeString(Func<string> get)
    {
        try { return get(); } catch { return "unknown"; }
    }
}
