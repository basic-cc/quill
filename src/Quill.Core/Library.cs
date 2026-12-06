using Quill.Core.Storage;

namespace Quill.Core;

/// <summary>
/// The on-disk library.
/// <list type="bullet">
/// <item><see cref="RootPath"/> (default <c>Documents\Quill</c>): your notes as folders and <c>.quillnote</c> files, visible in
/// File Explorer. Images and imported PDF pages live in its hidden <c>.quill\attachments</c> folder.</item>
/// <item><see cref="DataPath"/> (default <c>%LOCALAPPDATA%\Quill</c>): settings, the search index and the log. Nothing
/// there is needed to read your notes.</item>
/// </list>
/// </summary>
public sealed class Library : IDisposable
{
    public const string IndexFileName = "index.db";
    public const string HiddenFolderName = ".quill";
    public const string AttachmentsFolderName = "attachments";

    public string RootPath { get; }
    public string DataPath { get; }
    public string AttachmentsPath => Path.Combine(RootPath, HiddenFolderName, AttachmentsFolderName);
    public string IndexPath => Path.Combine(DataPath, IndexFileName);
    public NotebookStore Store { get; private set; }

    /// <summary>Set when this launch converted an older (single database) library to folders and files.</summary>
    public LegacyMigration.Result? Migration { get; }

    /// <param name="rootPath">The notes folder.</param>
    /// <param name="dataPath">Settings and search index. Defaults to a hidden folder inside <paramref name="rootPath"/>.</param>
    /// <param name="legacyPath">Folder that may hold a version 1 library (quill.db + attachments) to convert.</param>
    public Library(string rootPath, string? dataPath = null, string? legacyPath = null)
    {
        RootPath = Path.GetFullPath(rootPath);
        DataPath = Path.GetFullPath(dataPath ?? Path.Combine(RootPath, HiddenFolderName, "cache"));
        Directory.CreateDirectory(RootPath);
        Directory.CreateDirectory(DataPath);
        EnsureHiddenFolder();
        Store = new NotebookStore(RootPath, IndexPath);
        if (LegacyMigration.Find(legacyPath ?? DataPath) is { } legacyDb)
            Migration = LegacyMigration.Run(legacyDb, this);
    }

    public static string DefaultRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Quill");

    public static string DefaultDataPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Quill");

    private void EnsureHiddenFolder()
    {
        var hidden = Path.Combine(RootPath, HiddenFolderName);
        Directory.CreateDirectory(Path.Combine(hidden, AttachmentsFolderName));
        if (OperatingSystem.IsWindows())
        {
            try
            {
                var info = new DirectoryInfo(hidden);
                info.Attributes |= FileAttributes.Hidden;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public string ResolveAttachment(string relativePath) => ResolveAttachment(AttachmentsPath, relativePath);

    /// <summary>
    /// Full path of an attachment, kept inside <paramref name="attachmentsPath"/>. Page files can come from anyone, so an
    /// absolute, network (<c>\\server\share</c>) or <c>..</c> path resolves to a file that doesn't exist instead.
    /// </summary>
    public static string ResolveAttachment(string attachmentsPath, string relativePath)
    {
        var root = Path.GetFullPath(attachmentsPath);
        var missing = Path.Combine(root, "missing");
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath)) return missing;
        try
        {
            var full = Path.GetFullPath(Path.Combine(root, relativePath));
            return full.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                ? full : missing;
        }
        catch (ArgumentException) { return missing; }
        catch (NotSupportedException) { return missing; }
    }

    /// <summary>Copies a file into the attachments folder and returns its relative path.</summary>
    public string ImportAttachment(string sourceFile)
    {
        Directory.CreateDirectory(AttachmentsPath);
        var ext = Path.GetExtension(sourceFile).ToLowerInvariant();
        var name = Guid.NewGuid().ToString("N") + ext;
        File.Copy(sourceFile, Path.Combine(AttachmentsPath, name));
        return name;
    }

    /// <summary>Saves bytes into the attachments folder and returns the relative path.</summary>
    public string SaveAttachment(byte[] data, string extension)
    {
        Directory.CreateDirectory(AttachmentsPath);
        var name = Guid.NewGuid().ToString("N") + (extension.StartsWith('.') ? extension : "." + extension);
        File.WriteAllBytes(Path.Combine(AttachmentsPath, name), data);
        return name;
    }

    /// <summary>Re-reads the notes folder after files were replaced (e.g. by a restore).</summary>
    public bool Refresh()
    {
        EnsureHiddenFolder();
        return Store.Rescan();
    }

    public void Dispose() => Store.Dispose();
}
