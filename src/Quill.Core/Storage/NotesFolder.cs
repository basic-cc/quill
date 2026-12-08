namespace Quill.Core.Storage;

/// <summary>
/// Choosing where the notes folder lives, e.g. inside Google Drive, OneDrive or Dropbox so notes sync between PCs.
/// The choice is kept in a small text file in the local data folder (never in the notes folder itself, since that
/// is what moves, and never in the search index, which is opened only after the notes folder is known).
/// </summary>
public static class NotesFolder
{
    public const string OverrideFileName = "notes-folder.txt";

    /// <summary>The notes folder chosen in Settings, or null for the default.</summary>
    public static string? ReadOverride(string dataPath)
    {
        try
        {
            var file = Path.Combine(dataPath, OverrideFileName);
            if (!File.Exists(file)) return null;
            var path = File.ReadAllText(file).Trim();
            return path.Length > 0 && Path.IsPathFullyQualified(path) ? Path.GetFullPath(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>Remembers <paramref name="notesPath"/> as the notes folder (null or the default clears the choice).</summary>
    public static void WriteOverride(string dataPath, string? notesPath, string defaultRoot)
    {
        Directory.CreateDirectory(dataPath);
        var file = Path.Combine(dataPath, OverrideFileName);
        if (notesPath is null || SamePath(notesPath, defaultRoot))
        {
            if (File.Exists(file)) File.Delete(file);
            return;
        }
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, Path.GetFullPath(notesPath));
        File.Move(tmp, file, overwrite: true);
    }

    /// <summary>The notes folder to open: the chosen one, or <paramref name="defaultRoot"/>.</summary>
    public static string Resolve(string dataPath, string defaultRoot) => ReadOverride(dataPath) ?? defaultRoot;

    /// <summary>
    /// True if <paramref name="dir"/> already holds a Quill library (its hidden <c>.quill</c> folder, or page files a
    /// couple of levels down, as on another PC that synced its notes here).
    /// </summary>
    public static bool HasNotes(string dir)
    {
        if (!Directory.Exists(dir)) return false;
        if (Directory.Exists(Path.Combine(dir, Library.HiddenFolderName))) return true;
        try
        {
            foreach (var nb in Directory.EnumerateDirectories(dir))
                foreach (var sec in Directory.EnumerateDirectories(nb))
                    if (Directory.EnumerateFiles(sec, "*" + PageFile.Extension).Any()) return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return false;
    }

    /// <summary>
    /// Where notes go when the user picks <paramref name="picked"/>: the folder itself if it is empty or already holds
    /// Quill notes, otherwise a "Quill" folder inside it (so picking "My Drive" doesn't turn every folder in it into
    /// a notebook).
    /// </summary>
    public static string TargetFor(string picked)
    {
        var full = Path.GetFullPath(picked);
        if (!Directory.Exists(full) || HasNotes(full)) return full;
        try { if (!Directory.EnumerateFileSystemEntries(full).Any()) return full; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return Path.Combine(full, "Quill");
    }

    /// <summary>Why <paramref name="target"/> can't be the notes folder, or null if it can.</summary>
    public static string? Problem(string currentRoot, string dataPath, string target)
    {
        if (SamePath(currentRoot, target)) return "That's already your notes folder.";
        if (IsInside(target, currentRoot)) return "The new folder can't be inside your current notes folder.";
        if (IsInside(currentRoot, target) && !HasNotes(target)) return "Your current notes folder is inside that one. Pick a different folder.";
        if (SamePath(dataPath, target) || IsInside(target, dataPath)) return "That folder holds Quill's settings. Pick a different folder.";
        return null;
    }

    /// <summary>
    /// Copies every note, folder and attachment from <paramref name="from"/> to <paramref name="to"/> (which must not
    /// already hold notes) and checks each copy's size. Leaves <paramref name="from"/> as it is. Returns the number of
    /// files copied.
    /// </summary>
    public static int CopyLibrary(string from, string to)
    {
        from = Path.GetFullPath(from);
        to = Path.GetFullPath(to);
        if (HasNotes(to)) throw new IOException("That folder already has Quill notes in it.");
        var cache = Path.Combine(from, Library.HiddenFolderName, "cache");
        int copied = 0;
        foreach (var file in Directory.EnumerateFiles(from, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
        {
            if (IsInside(file, cache)) continue;
            var name = Path.GetFileName(file);
            if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".old", StringComparison.OrdinalIgnoreCase)) continue;
            var dest = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, overwrite: false);
            if (new FileInfo(dest).Length != new FileInfo(file).Length)
                throw new IOException($"\"{name}\" didn't copy completely.");
            if (OperatingSystem.IsWindows())
                try { File.SetAttributes(dest, File.GetAttributes(file)); } catch (IOException) { }
            copied++;
        }
        if (OperatingSystem.IsWindows())
        {
            var hidden = Path.Combine(to, Library.HiddenFolderName);
            if (Directory.Exists(hidden))
                try { new DirectoryInfo(hidden).Attributes |= FileAttributes.Hidden; } catch (IOException) { }
        }
        return copied;
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
            StringComparison.OrdinalIgnoreCase);

    private static bool IsInside(string path, string folder) =>
        Path.GetFullPath(path).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);
}
