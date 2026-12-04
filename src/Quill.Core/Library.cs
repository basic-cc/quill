using Quill.Core.Storage;

namespace Quill.Core;

/// <summary>
/// The on-disk library: one SQLite database plus an attachments folder (images, imported PDF pages).
/// Default location: %LOCALAPPDATA%\Quill.
/// </summary>
public sealed class Library : IDisposable
{
    public const string DatabaseFileName = "quill.db";
    public const string AttachmentsFolderName = "attachments";

    public string RootPath { get; }
    public string DatabasePath => Path.Combine(RootPath, DatabaseFileName);
    public string AttachmentsPath => Path.Combine(RootPath, AttachmentsFolderName);
    public NotebookStore Store { get; private set; }

    public Library(string rootPath)
    {
        RootPath = rootPath;
        Directory.CreateDirectory(RootPath);
        Directory.CreateDirectory(AttachmentsPath);
        Store = new NotebookStore(DatabasePath);
    }

    public static string DefaultRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Quill");

    public string ResolveAttachment(string relativePath) => Path.Combine(AttachmentsPath, relativePath);

    /// <summary>Copies a file into the attachments folder and returns its relative path.</summary>
    public string ImportAttachment(string sourceFile)
    {
        var ext = Path.GetExtension(sourceFile).ToLowerInvariant();
        var name = Guid.NewGuid().ToString("N") + ext;
        File.Copy(sourceFile, Path.Combine(AttachmentsPath, name));
        return name;
    }

    /// <summary>Saves bytes into the attachments folder and returns the relative path.</summary>
    public string SaveAttachment(byte[] data, string extension)
    {
        var name = Guid.NewGuid().ToString("N") + (extension.StartsWith('.') ? extension : "." + extension);
        File.WriteAllBytes(Path.Combine(AttachmentsPath, name), data);
        return name;
    }

    /// <summary>Closes the database (needed before a restore replaces files).</summary>
    public void Close() => Store.Dispose();

    /// <summary>Reopens the database after <see cref="Close"/>.</summary>
    public void Reopen()
    {
        Directory.CreateDirectory(AttachmentsPath);
        Store = new NotebookStore(DatabasePath);
    }

    public void Dispose() => Store.Dispose();
}
