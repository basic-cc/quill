using System.Globalization;
using System.IO.Compression;
using System.Text.Json;

namespace Quill.Core.Backup;

public sealed record BackupInfo(string Path, DateTimeOffset CreatedAt, long SizeBytes)
{
    public string Name => System.IO.Path.GetFileName(Path);
}

/// <summary>
/// Zip snapshots of the whole library: a consistent copy of quill.db (SQLite online backup) plus the attachments folder.
/// Restoring first takes a safety snapshot of the current state, then swaps the files in.
/// </summary>
public sealed class BackupService
{
    public const string FilePrefix = "Quill-backup-";
    private const string ManifestName = "quill-backup.json";

    private readonly Library _library;

    public BackupService(Library library) => _library = library;

    public static string DefaultBackupFolder =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Quill Backups");

    public string BackupFolder
    {
        get => _library.Store.GetSetting("backup.folder") is { Length: > 0 } f ? f : DefaultBackupFolder;
        set => _library.Store.SetSetting("backup.folder", value);
    }

    /// <summary>Hours between automatic backups. 0 disables them. Default: daily.</summary>
    public int IntervalHours
    {
        get => int.TryParse(_library.Store.GetSetting("backup.intervalHours"), out var h) ? h : 24;
        set => _library.Store.SetSetting("backup.intervalHours", value.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Automatic backups to keep (manual ones are kept too but count toward the limit). Default 14.</summary>
    public int KeepCount
    {
        get => int.TryParse(_library.Store.GetSetting("backup.keep"), out var k) ? k : 14;
        set => _library.Store.SetSetting("backup.keep", value.ToString(CultureInfo.InvariantCulture));
    }

    public DateTimeOffset? LastBackup
    {
        get => DateTimeOffset.TryParse(_library.Store.GetSetting("backup.last"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d : null;
        private set => _library.Store.SetSetting("backup.last", value?.ToString("O", CultureInfo.InvariantCulture) ?? "");
    }

    public bool IsBackupDue(DateTimeOffset now) =>
        IntervalHours > 0 && (LastBackup is null || now - LastBackup.Value >= TimeSpan.FromHours(IntervalHours));

    /// <summary>Creates a backup zip in <see cref="BackupFolder"/> (or <paramref name="folder"/>) and prunes old ones.</summary>
    public BackupInfo CreateBackup(string? folder = null, bool prune = true)
    {
        folder ??= BackupFolder;
        Directory.CreateDirectory(folder);
        var now = DateTimeOffset.Now;
        var zipPath = System.IO.Path.Combine(folder, $"{FilePrefix}{now:yyyy-MM-dd_HHmmss}.zip");
        for (int i = 2; File.Exists(zipPath); i++)
            zipPath = System.IO.Path.Combine(folder, $"{FilePrefix}{now:yyyy-MM-dd_HHmmss}-{i}.zip");

        var tempDb = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"quill-{Guid.NewGuid():N}.db");
        try
        {
            _library.Store.BackupDatabaseTo(tempDb);
            var tmpZip = zipPath + ".partial";
            using (var zip = ZipFile.Open(tmpZip, ZipArchiveMode.Create))
            {
                zip.CreateEntryFromFile(tempDb, Library.DatabaseFileName, CompressionLevel.Optimal);
                if (Directory.Exists(_library.AttachmentsPath))
                    foreach (var f in Directory.EnumerateFiles(_library.AttachmentsPath, "*", SearchOption.AllDirectories))
                    {
                        var rel = System.IO.Path.GetRelativePath(_library.AttachmentsPath, f).Replace('\\', '/');
                        zip.CreateEntryFromFile(f, $"{Library.AttachmentsFolderName}/{rel}", CompressionLevel.Fastest);
                    }
                var manifest = zip.CreateEntry(ManifestName);
                using var w = new StreamWriter(manifest.Open());
                w.Write(JsonSerializer.Serialize(new { app = "Quill", schema = Storage.NotebookStore.SchemaVersion, created = now.ToString("O", CultureInfo.InvariantCulture) }));
            }
            File.Move(tmpZip, zipPath);
        }
        finally
        {
            TryDelete(tempDb);
        }

        LastBackup = now;
        if (prune) Prune(folder);
        return new BackupInfo(zipPath, now, new FileInfo(zipPath).Length);
    }

    public List<BackupInfo> ListBackups(string? folder = null)
    {
        folder ??= BackupFolder;
        if (!Directory.Exists(folder)) return new();
        return Directory.EnumerateFiles(folder, FilePrefix + "*.zip")
            .Select(f => new FileInfo(f))
            .Select(fi => new BackupInfo(fi.FullName, new DateTimeOffset(fi.LastWriteTime), fi.Length))
            .OrderByDescending(b => b.CreatedAt)
            .ToList();
    }

    private void Prune(string folder)
    {
        var keep = Math.Max(1, KeepCount);
        foreach (var old in ListBackups(folder).Skip(keep)) TryDelete(old.Path);
    }

    /// <summary>True if the file looks like a Quill backup.</summary>
    public static bool IsValidBackup(string zipPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            return zip.GetEntry(Library.DatabaseFileName) is not null;
        }
        catch (InvalidDataException) { return false; }
        catch (IOException) { return false; }
    }

    /// <summary>
    /// Replaces the library with the backup's contents. A safety backup of the current state is written first
    /// (returned), so a restore can itself be undone.
    /// </summary>
    public BackupInfo Restore(string zipPath)
    {
        if (!IsValidBackup(zipPath)) throw new InvalidDataException("That file is not a Quill backup.");

        var safety = CreateBackup(System.IO.Path.Combine(BackupFolder, "Before restore"), prune: false);

        var staging = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"quill-restore-{Guid.NewGuid():N}");
        ZipFile.ExtractToDirectory(zipPath, staging);
        try
        {
            _library.Close();
            foreach (var suffix in new[] { "", "-wal", "-shm" }) TryDelete(_library.DatabasePath + suffix);
            File.Copy(System.IO.Path.Combine(staging, Library.DatabaseFileName), _library.DatabasePath, overwrite: true);

            if (Directory.Exists(_library.AttachmentsPath)) Directory.Delete(_library.AttachmentsPath, recursive: true);
            var stagedAttachments = System.IO.Path.Combine(staging, Library.AttachmentsFolderName);
            if (Directory.Exists(stagedAttachments)) CopyDir(stagedAttachments, _library.AttachmentsPath);
        }
        finally
        {
            _library.Reopen();
            try { Directory.Delete(staging, recursive: true); } catch (IOException) { }
        }
        return safety;
    }

    private static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var dest = System.IO.Path.Combine(to, System.IO.Path.GetRelativePath(from, f));
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dest)!);
            File.Copy(f, dest, overwrite: true);
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
