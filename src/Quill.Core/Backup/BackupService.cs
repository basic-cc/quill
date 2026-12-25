using System.Globalization;
using System.IO.Compression;
using System.Text.Json;

namespace Quill.Core.Backup;

public sealed record BackupInfo(string Path, DateTimeOffset CreatedAt, long SizeBytes)
{
    /// <summary>Files that couldn't be read (open in another app), so the backup is without them.</summary>
    public IReadOnlyList<string> Skipped { get; init; } = Array.Empty<string>();

    public string Name => System.IO.Path.GetFileName(Path);
}

/// <summary>
/// Zip snapshots of the whole notes folder (notebooks, pages and attachments). Settings and the search index aren't
/// included: the index is rebuilt from the files. Restoring first takes a safety snapshot of the current state, then
/// swaps the files in. Backups made by older versions (one quill.db file) can still be restored.
/// </summary>
public sealed class BackupService
{
    public const string FilePrefix = "Quill-backup-";
    private const string ManifestName = "quill-backup.json";

    private readonly Library _library;
    private readonly string _defaultFolder;

    /// <param name="defaultFolder">Where backups go until another folder is picked. Defaults to <see cref="DefaultBackupFolder"/>.</param>
    public BackupService(Library library, string? defaultFolder = null)
    {
        _library = library;
        _defaultFolder = defaultFolder ?? DefaultBackupFolder;
    }

    public static string DefaultBackupFolder =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Quill Backups");

    public string BackupFolder
    {
        get => _library.Store.GetSetting("backup.folder") is { Length: > 0 } f ? f : _defaultFolder;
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

    /// <summary>
    /// Creates a backup zip in <see cref="BackupFolder"/> (or <paramref name="folder"/>) and prunes old ones, unless some
    /// files couldn't be read: an older backup may be the only one that has them.
    /// </summary>
    public BackupInfo CreateBackup(string? folder = null, bool prune = true)
    {
        folder ??= BackupFolder;
        Directory.CreateDirectory(folder);
        var now = DateTimeOffset.Now;
        var zipPath = System.IO.Path.Combine(folder, $"{FilePrefix}{now:yyyy-MM-dd_HHmmss}.zip");
        for (int i = 2; File.Exists(zipPath); i++)
            zipPath = System.IO.Path.Combine(folder, $"{FilePrefix}{now:yyyy-MM-dd_HHmmss}-{i}.zip");

        var root = _library.RootPath;
        var tmpZip = zipPath + ".partial";
        var skipped = new List<string>();
        using (var zip = new ZipArchive(new FileStream(tmpZip, FileMode.Create, FileAccess.Write), ZipArchiveMode.Create))
        {
            var done = new HashSet<string>(StringComparer.Ordinal);
            // Twice: a page renamed while the first pass runs can be missed under both its names.
            for (var pass = 0; pass < 2; pass++)
                foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    if (!ShouldBackUp(f) || !done.Add(f)) continue;
                    var rel = System.IO.Path.GetRelativePath(root, f).Replace('\\', '/');
                    var level = f.EndsWith(Storage.PageFile.Extension, StringComparison.OrdinalIgnoreCase) || f.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                        ? CompressionLevel.Optimal : CompressionLevel.Fastest;
                    if (!TryAdd(zip, f, rel, level) && File.Exists(f)) skipped.Add(f);
                }
            var manifest = zip.CreateEntry(ManifestName);
            using var w = new StreamWriter(manifest.Open());
            w.Write(JsonSerializer.Serialize(new { app = "Quill", schema = Storage.NotebookStore.SchemaVersion, created = now.ToString("O", CultureInfo.InvariantCulture) }));
        }
        File.Move(tmpZip, zipPath);

        LastBackup = now;
        if (prune && skipped.Count == 0) Prune(folder);
        return new BackupInfo(zipPath, now, new FileInfo(zipPath).Length) { Skipped = skipped };
    }

    /// <summary>Adds a file, trying for about a second if another app (a sync app uploading it) has it locked.</summary>
    private static bool TryAdd(ZipArchive zip, string file, string name, CompressionLevel level)
    {
        for (var attempt = 1; ; attempt++)
        {
            byte[] data;
            // Read first, so a file that fails halfway never leaves a cut-off entry in the zip.
            try { data = File.ReadAllBytes(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= 6 || !File.Exists(file)) return false;
                Thread.Sleep(50 * attempt);
                continue;
            }
            var entry = zip.CreateEntry(name, level);
            var time = new DateTimeOffset(File.GetLastWriteTime(file));
            if (time.Year is >= 1980 and <= 2107) entry.LastWriteTime = time; // what a zip can hold
            using var stream = entry.Open();
            stream.Write(data);
            return true;
        }
    }

    /// <summary>
    /// Everything in the notes folder except temp files, backups and the settings/index cache (if they live there).
    /// Backups are told by their names, not by <see cref="BackupFolder"/>: that can be a folder with notes in it too, such
    /// as Documents when the notes are in Documents\Quill.
    /// </summary>
    private bool ShouldBackUp(string file)
    {
        if (IsUnder(file, _library.DataPath)) return false;
        var name = System.IO.Path.GetFileName(file);
        if (name.StartsWith(FilePrefix, StringComparison.OrdinalIgnoreCase)
            && (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".partial", StringComparison.OrdinalIgnoreCase))) return false;
        if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".old", StringComparison.OrdinalIgnoreCase)) return false;
        if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) || name.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    private static bool IsUnder(string path, string folder) =>
        System.IO.Path.GetFullPath(path).StartsWith(System.IO.Path.GetFullPath(folder).TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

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

    /// <summary>True if the file looks like a Quill backup (current format, or an older single-database one).</summary>
    public static bool IsValidBackup(string zipPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            return zip.GetEntry(ManifestName) is not null || zip.GetEntry(Storage.LegacyMigration.LegacyDatabaseName) is not null;
        }
        catch (InvalidDataException) { return false; }
        catch (IOException) { return false; }
    }

    /// <summary>
    /// Replaces the library with the backup's contents. A safety backup of the current state is written first
    /// (returned), so a restore can itself be undone. Deleted notebooks go through <see cref="Storage.NotebookStore.Delete"/>
    /// (the Recycle Bin in the app).
    /// </summary>
    public BackupInfo Restore(string zipPath)
    {
        if (!IsValidBackup(zipPath)) throw new InvalidDataException("That file is not a Quill backup.");

        var staging = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"quill-restore-{Guid.NewGuid():N}");
        BackupInfo safety;
        try
        {
            Extract(zipPath, staging);
            safety = CreateBackup(System.IO.Path.Combine(BackupFolder, "Before restore"), prune: false);
            if (safety.Skipped.Count > 0)
                throw new IOException($"\"{System.IO.Path.GetFileName(safety.Skipped[0])}\" is open in another app, so your current notes couldn't be backed up first. Nothing was changed.");
        }
        catch
        {
            DeleteStaging(staging);
            throw;
        }
        try
        {
            var root = _library.RootPath;
            // Clear out the current notebooks and attachments (other files in the folder are left alone).
            foreach (var dir in Directory.EnumerateDirectories(root))
            {
                var name = System.IO.Path.GetFileName(dir);
                if (name.StartsWith('.') || name.StartsWith('$')) continue;
                if (IsUnder(BackupFolder, dir) || string.Equals(System.IO.Path.GetFullPath(BackupFolder), dir, StringComparison.OrdinalIgnoreCase)) continue;
                _library.Store.Delete(dir, true);
            }
            if (Directory.Exists(_library.AttachmentsPath)) Directory.Delete(_library.AttachmentsPath, recursive: true);

            var legacyDb = System.IO.Path.Combine(staging, Storage.LegacyMigration.LegacyDatabaseName);
            if (File.Exists(legacyDb))
            {
                // A backup made before notes became folders: convert it.
                _library.Refresh();
                Storage.LegacyMigration.Run(legacyDb, _library, System.IO.Path.Combine(staging, Library.AttachmentsFolderName), keepOldDatabase: false);
            }
            else
            {
                foreach (var f in Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories))
                {
                    var rel = System.IO.Path.GetRelativePath(staging, f);
                    if (rel == ManifestName) continue;
                    var dest = System.IO.Path.Combine(root, rel);
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(dest)!);
                    if (System.IO.Path.GetFileName(dest) == Storage.NotebookStore.FolderMetaFileName)
                        Storage.NotebookStore.WriteHidden(dest, File.ReadAllBytes(f));
                    else
                        File.Copy(f, dest, overwrite: true);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"{ex.Message} Your notes from before are safe in {safety.Path}.", ex);
        }
        finally
        {
            _library.Refresh();
            DeleteStaging(staging);
        }
        return safety;
    }

    /// <summary>
    /// Unpacks a backup and checks every file against the checksum stored with it (.NET doesn't), so a damaged backup is
    /// refused before any current note is touched.
    /// </summary>
    private static void Extract(string zipPath, string staging)
    {
        const string damaged = "This backup is damaged, so it wasn't restored. Nothing was changed.";
        try
        {
            ZipFile.ExtractToDirectory(zipPath, staging);
            using var zip = ZipFile.OpenRead(zipPath);
            foreach (var entry in zip.Entries)
            {
                if (entry.Name.Length == 0) continue; // a folder
                if (Crc32(File.ReadAllBytes(System.IO.Path.Combine(staging, entry.FullName))) != entry.Crc32)
                    throw new InvalidDataException($"{damaged} (\"{entry.FullName}\" can't be read.)");
            }
        }
        catch (InvalidDataException ex) when (!ex.Message.StartsWith(damaged, StringComparison.Ordinal)) { throw new InvalidDataException(damaged, ex); }
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data) crc = CrcTable[(byte)(crc ^ b)] ^ (crc >> 8);
        return ~crc;
    }

    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(i =>
    {
        var c = (uint)i;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    private static void DeleteStaging(string staging)
    {
        try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
