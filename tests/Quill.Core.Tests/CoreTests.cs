using System.IO.Compression;
using Quill.Core;
using Quill.Core.Backup;
using Quill.Core.Commands;
using Quill.Core.Equations;
using Quill.Core.Export;
using Quill.Core.Import;
using Quill.Core.Ink;
using Quill.Core.Model;
using Quill.Core.Storage;

namespace Quill.Core.Tests;

public sealed class TempLibrary : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "quill-test-" + Guid.NewGuid().ToString("N"));
    public Library Library { get; }
    public TempLibrary() => Library = new Library(Root);
    public void Dispose()
    {
        Library.Dispose();
        try { Directory.Delete(Root, true); } catch { }
    }
}

public class StoreTests
{
    private static Page SamplePage(Library lib)
    {
        var nb = lib.Store.CreateNotebook("School");
        var sec = lib.Store.CreateSection(nb.Id, "Physics");
        var page = lib.Store.CreatePage(sec.Id, "Kinematics");
        page.Blocks.Clear();
        page.Blocks.Add(new Block { Type = BlockType.Heading1, Text = "Velocity" });
        page.Blocks.Add(new Block { Type = BlockType.Paragraph, Text = "Velocity is displacement over time." });
        page.Blocks.Add(new Block { Type = BlockType.Checklist, Text = "Do problem set", Checked = true });
        page.Blocks.Add(new Block
        {
            Type = BlockType.Ink, Height = 300, Text = "acceleration",
            Strokes = { new Stroke { Color = 0xFF0000FF, Points = { new(10, 10, 0.4f), new(50, 60, 0.8f) } } },
        });
        lib.Store.SavePage(page);
        return page;
    }

    [Fact]
    public void SaveAndLoadRoundTrips()
    {
        using var t = new TempLibrary();
        var page = SamplePage(t.Library);
        var loaded = t.Library.Store.LoadPage(page.Id)!;
        Assert.Equal("Kinematics", loaded.Title);
        Assert.Equal(4, loaded.Blocks.Count);
        Assert.Equal(BlockType.Heading1, loaded.Blocks[0].Type);
        Assert.True(loaded.Blocks[2].Checked);
        var ink = loaded.Blocks[3];
        Assert.Single(ink.Strokes);
        Assert.Equal(0xFF0000FFu, ink.Strokes[0].Color);
        Assert.Equal(50, ink.Strokes[0].Points[1].X, 2);
        Assert.Equal(0.8f, ink.Strokes[0].Points[1].Pressure, 3);
    }

    [Fact]
    public void SearchFindsTextTitleAndHandwriting()
    {
        using var t = new TempLibrary();
        var page = SamplePage(t.Library);
        Assert.Contains(t.Library.Store.Search("displace"), r => r.PageId == page.Id);
        Assert.Contains(t.Library.Store.Search("kinem"), r => r.PageId == page.Id);
        Assert.Contains(t.Library.Store.Search("acceleration"), r => r.PageId == page.Id);
        Assert.Empty(t.Library.Store.Search("zebra"));
        Assert.Empty(t.Library.Store.Search("\"*(){}"));
    }

    [Fact]
    public void DeletingNotebookRemovesEverything()
    {
        using var t = new TempLibrary();
        var page = SamplePage(t.Library);
        var nb = t.Library.Store.GetNotebooks().Single();
        t.Library.Store.DeleteNotebook(nb.Id);
        Assert.Null(t.Library.Store.LoadPage(page.Id));
        Assert.Empty(t.Library.Store.Search("velocity"));
    }

    [Fact]
    public void MarkdownExportThenImportKeepsStructure()
    {
        using var t = new TempLibrary();
        var page = SamplePage(t.Library);
        var dir = Path.Combine(t.Root, "export");
        var file = new MarkdownExporter(t.Library).ExportPage(t.Library.Store.LoadPage(page.Id)!, dir);
        var md = File.ReadAllText(file);
        Assert.StartsWith("# Kinematics", md);
        Assert.Contains("## Velocity", md);
        Assert.Contains("- [x] Do problem set", md);
        Assert.Contains("![handwriting](images/kinematics-drawing-1.svg)", md);
        Assert.True(File.Exists(Path.Combine(dir, "images", "kinematics-drawing-1.svg")));

        var imported = new MarkdownImporter(t.Library).Parse(md, "x", dir);
        Assert.Equal("Kinematics", imported.Title);
        Assert.Equal(BlockType.Heading1, imported.Blocks[0].Type);
        Assert.Equal("Velocity", imported.Blocks[0].Text);
        Assert.Equal(BlockType.Checklist, imported.Blocks[2].Type);
        Assert.True(imported.Blocks[2].Checked);
    }

    // A stand-in for the app's Win2D renderer: a tiny fixed "PNG", so tests can check where the bytes go.
    private static readonly byte[] FakePng = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3 };

    [Fact]
    public void MarkdownExportWritesDrawingsAsPngsInImagesFolder()
    {
        using var t = new TempLibrary();
        var page = SamplePage(t.Library);
        var dir = Path.Combine(t.Root, "export");
        var rendered = new List<Block>();
        var exporter = new MarkdownExporter(t.Library, new MarkdownExportOptions { RenderInkPng = b => { rendered.Add(b); return FakePng; } });
        var md = File.ReadAllText(exporter.ExportPage(t.Library.Store.LoadPage(page.Id)!, dir));

        Assert.Single(rendered);
        Assert.Contains("![drawing](images/kinematics-drawing-1.png)", md);
        Assert.DoesNotContain(".svg", md);
        Assert.Equal(FakePng, File.ReadAllBytes(Path.Combine(dir, "images", "kinematics-drawing-1.png")));
        Assert.Contains("<!-- handwriting: acceleration -->", md);
    }

    [Fact]
    public void MarkdownExportFallsBackToSvgWhenRendererFails()
    {
        using var t = new TempLibrary();
        var page = SamplePage(t.Library);
        var dir = Path.Combine(t.Root, "export");
        var md = File.ReadAllText(new MarkdownExporter(t.Library, new MarkdownExportOptions { RenderInkPng = _ => null })
            .ExportPage(t.Library.Store.LoadPage(page.Id)!, dir));
        Assert.Contains("![handwriting](images/kinematics-drawing-1.svg)", md);
    }

    [Fact]
    public void SingleFileMarkdownEmbedsDrawingsAndImages()
    {
        using var t = new TempLibrary();
        var page = SamplePage(t.Library);
        var picture = t.Library.SaveAttachment(new byte[] { 0xFF, 0xD8, 0xFF, 9, 9 }, ".jpg");
        page.Blocks.Add(new Block { Type = BlockType.Image, Text = "photo", ImagePath = picture });
        t.Library.Store.SavePage(page);
        var dir = Path.Combine(t.Root, "export");
        var exporter = new MarkdownExporter(t.Library, new MarkdownExportOptions { Images = MarkdownImageMode.Embedded, RenderInkPng = _ => FakePng });
        var md = File.ReadAllText(exporter.ExportPage(t.Library.Store.LoadPage(page.Id)!, dir));

        Assert.Contains("![drawing](data:image/png;base64," + Convert.ToBase64String(FakePng) + ")", md);
        Assert.Contains("![photo](data:image/jpeg;base64,", md);
        Assert.False(Directory.Exists(Path.Combine(dir, "images")));
        Assert.Single(Directory.GetFiles(dir));

        // Importing the single file brings the pictures back as attachments.
        var imported = new MarkdownImporter(t.Library).Parse(md, "x");
        var images = imported.Blocks.Where(b => b.Type == BlockType.Image).ToList();
        Assert.Equal(2, images.Count);
        Assert.Equal(FakePng, File.ReadAllBytes(t.Library.ResolveAttachment(images[0].ImagePath!)));
        Assert.EndsWith(".jpg", images[1].ImagePath);
    }

    [Fact]
    public void SingleFileMarkdownEmbedsSvgWithoutRenderer()
    {
        using var t = new TempLibrary();
        var page = SamplePage(t.Library);
        var md = new MarkdownExporter(t.Library, new MarkdownExportOptions { Images = MarkdownImageMode.Embedded })
            .ToMarkdown(t.Library.Store.LoadPage(page.Id)!);
        Assert.Contains("![handwriting](data:image/svg+xml;base64,", md);
    }

    [Fact]
    public void MarkdownZipHoldsFilesAndImages()
    {
        using var t = new TempLibrary();
        var page = SamplePage(t.Library);
        var dir = Path.Combine(t.Root, "export");
        var exporter = new MarkdownExporter(t.Library, new MarkdownExportOptions { RenderInkPng = _ => FakePng });
        var zip = MarkdownExporter.ExportZip(dir, "Kinematics", d => exporter.ExportPage(t.Library.Store.LoadPage(page.Id)!, d));

        Assert.Equal(Path.Combine(dir, "Kinematics.zip"), zip);
        Assert.Single(Directory.GetFileSystemEntries(dir));
        using var archive = ZipFile.OpenRead(zip);
        var names = archive.Entries.Select(e => e.FullName.Replace('\\', '/')).OrderBy(n => n).ToList();
        Assert.Equal(new[] { "images/kinematics-drawing-1.png", "Kinematics.md" }.OrderBy(n => n), names);
    }

    [Fact]
    public void DataUriDecodingRejectsNonImages()
    {
        Assert.False(MarkdownImporter.TryDecodeDataUri("data:text/plain;base64,aGk=", out _, out _));
        Assert.False(MarkdownImporter.TryDecodeDataUri("data:image/png,raw", out _, out _));
        Assert.False(MarkdownImporter.TryDecodeDataUri("data:image/png;base64,!!!", out _, out _));
        Assert.True(MarkdownImporter.TryDecodeDataUri("data:image/png;base64,iVBORw==", out var bytes, out var ext));
        Assert.Equal(".png", ext);
        Assert.Equal(4, bytes.Length);
    }

    [Fact]
    public void MarkdownImportHandlesCommonSyntax()
    {
        using var t = new TempLibrary();
        var md = """
            ---
            tags: x
            ---
            Intro line one
            line two

            1. first
            2. second
              - nested

            > quoted
            > more

            ```
            code here
            ```
            ***
            """;
        var p = new MarkdownImporter(t.Library).Parse(md, "Fallback");
        Assert.Equal("Fallback", p.Title);
        Assert.Equal(new[] { BlockType.Paragraph, BlockType.Numbered, BlockType.Numbered, BlockType.Bullet, BlockType.Quote, BlockType.Code, BlockType.Divider },
            p.Blocks.Select(b => b.Type).ToArray());
        Assert.Equal(1, p.Blocks[3].Indent);
        Assert.Equal("quoted\nmore", p.Blocks[4].Text.Replace("\r", ""));
        Assert.Equal("code here", p.Blocks[5].Text);
    }

    [Fact]
    public void PdfExportWritesAFile()
    {
        using var t = new TempLibrary();
        var page = SamplePage(t.Library);
        var full = t.Library.Store.LoadPage(page.Id)!;
        for (int i = 0; i < 60; i++) full.Blocks.Add(new Block { Type = BlockType.Paragraph, Text = "Lorem ipsum dolor sit amet, consectetur adipiscing elit. " + i });
        full.Blocks.Add(new Block { Type = BlockType.Ink, Height = 1500, Strokes = { new Stroke { Points = { new(0, 0), new(700, 1400) } } } });
        t.Library.Store.SavePage(full);
        var file = Path.Combine(t.Root, "out.pdf");
        new PdfExporter(t.Library).ExportPage(full, file);
        var bytes = File.ReadAllBytes(file);
        Assert.True(bytes.Length > 1000);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));

        var nb = t.Library.Store.GetNotebooks().Single();
        new PdfExporter(t.Library).ExportNotebook(nb, Path.Combine(t.Root, "nb.pdf"));
        Assert.True(File.Exists(Path.Combine(t.Root, "nb.pdf")));
    }

    [Fact]
    public void BackupAndRestore()
    {
        using var t = new TempLibrary();
        var page = SamplePage(t.Library);
        File.WriteAllText(Path.Combine(t.Library.AttachmentsPath, "a.png"), "img");
        var svc = new BackupService(t.Library) { BackupFolder = Path.Combine(t.Root, "backups") };
        Assert.True(svc.IsBackupDue(DateTimeOffset.Now));
        var backup = svc.CreateBackup();
        Assert.False(svc.IsBackupDue(DateTimeOffset.Now));
        Assert.True(BackupService.IsValidBackup(backup.Path));

        // Change things, then restore.
        t.Library.Store.DeletePage(page.Id);
        File.Delete(Path.Combine(t.Library.AttachmentsPath, "a.png"));
        var safety = svc.Restore(backup.Path);

        Assert.NotNull(t.Library.Store.LoadPage(page.Id));
        Assert.True(File.Exists(Path.Combine(t.Library.AttachmentsPath, "a.png")));
        Assert.True(File.Exists(safety.Path));
    }

    [Fact]
    public void BackupsGoToTheDefaultFolderGivenUntilAnotherIsPicked()
    {
        using var t = new TempLibrary();
        var own = Path.Combine(t.Root, Library.HiddenFolderName, "backups");
        var svc = new BackupService(t.Library, own);
        Assert.Equal(own, svc.BackupFolder);
        Assert.StartsWith(own, svc.CreateBackup().Path);
        svc.BackupFolder = Path.Combine(t.Root, "picked");
        Assert.Equal(Path.Combine(t.Root, "picked"), svc.BackupFolder);
    }

    [Fact]
    public void BackupPrunesOldOnes()
    {
        using var t = new TempLibrary();
        var svc = new BackupService(t.Library) { BackupFolder = Path.Combine(t.Root, "backups"), KeepCount = 2 };
        for (int i = 0; i < 4; i++) svc.CreateBackup();
        Assert.Equal(2, svc.ListBackups().Count);
    }
}

public class FileLibraryTests
{
    private static (Notebook Nb, Section Sec, Page Page) Sample(Library lib)
    {
        var nb = lib.Store.CreateNotebook("School");
        var sec = lib.Store.CreateSection(nb.Id, "Physics");
        var page = lib.Store.CreatePage(sec.Id, "Kinematics");
        page.Blocks[0].Text = "Velocity is displacement over time.";
        page.Blocks.Add(new Block { Type = BlockType.Ink, Height = 300, Text = "acceleration", Strokes = { new Stroke { Points = { new(1, 2, 0.5f), new(3, 4, 0.6f) } } } });
        lib.Store.SavePage(page);
        return (nb, sec, page);
    }

    [Fact]
    public void NotesAreFoldersAndFiles()
    {
        using var t = new TempLibrary();
        var (nb, sec, page) = Sample(t.Library);
        var file = Path.Combine(t.Root, "School", "Physics", "Kinematics.quillnote");
        Assert.True(File.Exists(file));
        Assert.Equal(file, t.Library.Store.GetPath(page.Id));
        Assert.Equal(Path.Combine(t.Root, "School"), t.Library.Store.GetPath(nb.Id));
        Assert.Equal(Path.Combine(t.Root, "School", "Physics"), t.Library.Store.GetPath(sec.Id));
        Assert.True(File.Exists(Path.Combine(t.Root, "School", NotebookStore.FolderMetaFileName)));
        Assert.Contains("\"title\": \"Kinematics\"", File.ReadAllText(file));

        var code = t.Library.Store.LoadPage(page.Id)!;
        code.Blocks.Add(new Block { Type = BlockType.Code, Text = "print(1)", Language = "python" });
        t.Library.Store.SavePage(code);
        Assert.Equal("python", t.Library.Store.LoadPage(page.Id)!.Blocks[^1].Language);
        Assert.Equal(page.Id, t.Library.Store.FindByPath(file));
    }

    [Fact]
    public void RenamingAndMovingRenamesFilesAndFolders()
    {
        using var t = new TempLibrary();
        var (nb, sec, page) = Sample(t.Library);
        var store = t.Library.Store;

        nb.Title = "Uni: Year 1";
        store.SaveNotebook(nb);
        Assert.True(Directory.Exists(Path.Combine(t.Root, "Uni- Year 1", "Physics")));
        Assert.Equal("Uni: Year 1", store.GetNotebooks().Single().Title);

        var loaded = store.LoadPage(page.Id)!;
        loaded.Title = "Motion";
        store.SavePage(loaded);
        Assert.True(File.Exists(Path.Combine(t.Root, "Uni- Year 1", "Physics", "Motion.quillnote")));
        Assert.False(File.Exists(Path.Combine(t.Root, "Uni- Year 1", "Physics", "Kinematics.quillnote")));

        var other = store.CreateSection(nb.Id, "Chemistry");
        var header = store.GetPages(sec.Id).Single();
        header.SectionId = other.Id;
        store.SavePageHeader(header);
        Assert.True(File.Exists(Path.Combine(t.Root, "Uni- Year 1", "Chemistry", "Motion.quillnote")));
        Assert.Empty(store.GetPages(sec.Id));
        Assert.Equal(2, store.LoadPage(page.Id)!.Blocks.Count);

        // Two untitled pages and two with the same title get distinct files.
        store.CreatePage(other.Id); store.CreatePage(other.Id);
        store.CreatePage(other.Id, "Motion");
        Assert.True(File.Exists(Path.Combine(t.Root, "Uni- Year 1", "Chemistry", "Untitled page (2).quillnote")));
        Assert.True(File.Exists(Path.Combine(t.Root, "Uni- Year 1", "Chemistry", "Motion (2).quillnote")));
        Assert.Equal(new[] { "Motion", "", "", "Motion" }, store.GetPages(other.Id).Select(p => p.Title).ToArray());
        Assert.True(store.Rescan() == false);
    }

    [Fact]
    public void ChangesMadeInExplorerArePickedUp()
    {
        using var t = new TempLibrary();
        var (nb, sec, page) = Sample(t.Library);
        var store = t.Library.Store;
        var physics = Path.Combine(t.Root, "School", "Physics");

        // Rename a page file and a folder.
        File.Move(Path.Combine(physics, "Kinematics.quillnote"), Path.Combine(physics, "Dynamics.quillnote"));
        Directory.Move(Path.Combine(t.Root, "School"), Path.Combine(t.Root, "College"));
        Assert.True(store.Rescan());
        Assert.Equal("College", store.GetNotebooks().Single().Title);
        Assert.Equal(nb.Id, store.GetNotebooks().Single().Id);
        Assert.Equal("Dynamics", store.GetPages(sec.Id).Single().Title);
        Assert.Contains(store.Search("displacement"), r => r.PageId == page.Id && r.NotebookTitle == "College");

        // Copy a page file and add a folder by hand.
        physics = Path.Combine(t.Root, "College", "Physics");
        File.Copy(Path.Combine(physics, "Dynamics.quillnote"), Path.Combine(physics, "Dynamics - Copy.quillnote"));
        Directory.CreateDirectory(Path.Combine(t.Root, "College", "Maths"));
        File.WriteAllText(Path.Combine(physics, "broken.quillnote"), "not json");
        Assert.True(store.Rescan());
        var pages = store.GetPages(sec.Id);
        Assert.Equal(2, pages.Count);
        Assert.Equal(2, pages.Select(p => p.Id).Distinct().Count());
        Assert.Contains(store.GetSections(nb.Id), s => s.Title == "Maths");
        Assert.Single(store.UnreadableFiles);

        // Delete in Explorer.
        File.Delete(Path.Combine(physics, "Dynamics - Copy.quillnote"));
        Assert.True(store.Rescan());
        Assert.Single(store.GetPages(sec.Id));
        Assert.Single(store.Search("displacement"));
    }

    [Fact]
    public void OldQuillFilesBecomeQuillnote()
    {
        using var t = new TempLibrary();
        var (_, sec, page) = Sample(t.Library);
        var store = t.Library.Store;
        var physics = Path.Combine(t.Root, "School", "Physics");

        // A page saved before 1.0, and one whose new name is already taken.
        File.Move(Path.Combine(physics, "Kinematics.quillnote"), Path.Combine(physics, "Kinematics.quill"));
        File.WriteAllText(Path.Combine(physics, "notes.quillx"), "not a page");
        store.Rescan();

        Assert.True(File.Exists(Path.Combine(physics, "Kinematics.quillnote")));
        Assert.False(File.Exists(Path.Combine(physics, "Kinematics.quill")));
        Assert.True(File.Exists(Path.Combine(physics, "notes.quillx")));
        Assert.Equal(page.Id, store.GetPages(sec.Id).Single().Id);
        Assert.Contains(store.Search("displacement"), r => r.PageId == page.Id);

        File.Copy(Path.Combine(physics, "Kinematics.quillnote"), Path.Combine(physics, "Kinematics.quill"));
        store.Rescan();
        Assert.True(File.Exists(Path.Combine(physics, "Kinematics (2).quillnote")));
        Assert.Equal(2, store.GetPages(sec.Id).Count);
    }

    [Fact]
    public void IndexIsRebuiltFromFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), "quill-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            string pageId;
            using (var lib = new Library(root)) pageId = Sample(lib).Page.Id;
            foreach (var f in Directory.GetFiles(Path.Combine(root, ".quill", "cache"))) File.Delete(f);
            using (var lib = new Library(root))
            {
                Assert.Contains(lib.Store.Search("acceleration"), r => r.PageId == pageId);
                Assert.Equal(2, lib.Store.LoadPage(pageId)!.Blocks.Count);
            }
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public void Version1LibraryIsMigrated()
    {
        var baseDir = Path.Combine(Path.GetTempPath(), "quill-test-" + Guid.NewGuid().ToString("N"));
        var legacy = Path.Combine(baseDir, "legacy");
        try
        {
            CreateLegacyLibrary(legacy);
            using var lib = new Library(Path.Combine(baseDir, "notes"), Path.Combine(baseDir, "data"), legacy);
            Assert.NotNull(lib.Migration);
            Assert.Equal(1, lib.Migration!.Pages);
            Assert.True(File.Exists(Path.Combine(legacy, LegacyMigration.RenamedDatabaseName)));
            Assert.False(File.Exists(Path.Combine(legacy, "quill.db")));
            var page = lib.Store.LoadPage("p1")!;
            Assert.Equal("Old page", page.Title);
            Assert.Equal(2, page.Blocks.Count);
            Assert.Single(page.Blocks[1].Strokes);
            Assert.Equal("img.png", page.Blocks[1].ImagePath);
            Assert.True(File.Exists(lib.ResolveAttachment("img.png")));
            Assert.Equal("p1", lib.Store.GetSetting("lastPage"));
            Assert.True(File.Exists(Path.Combine(baseDir, "notes", "Old notebook", "Old section", "Old page.quillnote")));
            Assert.Contains(lib.Store.Search("hello"), r => r.PageId == "p1");
        }
        finally { try { Directory.Delete(baseDir, true); } catch { } }
    }

    [Fact]
    public void OldBackupsCanBeRestored()
    {
        var baseDir = Path.Combine(Path.GetTempPath(), "quill-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var legacy = Path.Combine(baseDir, "legacy");
            CreateLegacyLibrary(legacy);
            var zip = Path.Combine(baseDir, "Quill-backup-old.zip");
            using (var z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
            {
                z.CreateEntryFromFile(Path.Combine(legacy, "quill.db"), "quill.db");
                z.CreateEntryFromFile(Path.Combine(legacy, "attachments", "img.png"), "attachments/img.png");
            }
            using var t = new TempLibrary();
            Sample(t.Library);
            var svc = new BackupService(t.Library) { BackupFolder = Path.Combine(baseDir, "backups") };
            Assert.True(BackupService.IsValidBackup(zip));
            svc.Restore(zip);
            Assert.Equal("Old notebook", t.Library.Store.GetNotebooks().Single().Title);
            Assert.NotNull(t.Library.Store.LoadPage("p1"));
            Assert.True(File.Exists(t.Library.ResolveAttachment("img.png")));
        }
        finally { try { Directory.Delete(baseDir, true); } catch { } }
    }

    private static void CreateLegacyLibrary(string dir)
    {
        Directory.CreateDirectory(Path.Combine(dir, "attachments"));
        File.WriteAllText(Path.Combine(dir, "attachments", "img.png"), "img");
        using var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Path.Combine(dir, "quill.db")};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE notebooks(id TEXT PRIMARY KEY, title TEXT NOT NULL, color INTEGER NOT NULL, sort INTEGER NOT NULL, created TEXT NOT NULL, updated TEXT NOT NULL);
            CREATE TABLE sections(id TEXT PRIMARY KEY, notebook_id TEXT NOT NULL, title TEXT NOT NULL, sort INTEGER NOT NULL, created TEXT NOT NULL, updated TEXT NOT NULL);
            CREATE TABLE pages(id TEXT PRIMARY KEY, section_id TEXT NOT NULL, title TEXT NOT NULL, sort INTEGER NOT NULL, created TEXT NOT NULL, updated TEXT NOT NULL, annotations TEXT NOT NULL DEFAULT '[]');
            CREATE TABLE blocks(id TEXT PRIMARY KEY, page_id TEXT NOT NULL, type INTEGER NOT NULL, sort INTEGER NOT NULL, text TEXT NOT NULL, checked INTEGER NOT NULL,
                indent INTEGER NOT NULL, height REAL NOT NULL, strokes TEXT NOT NULL, image_path TEXT, image_w REAL NOT NULL DEFAULT 0, image_h REAL NOT NULL DEFAULT 0);
            CREATE TABLE settings(key TEXT PRIMARY KEY, value TEXT NOT NULL);
            INSERT INTO notebooks VALUES('n1','Old notebook',4282085336,0,'2026-01-01T00:00:00.0000000+00:00','2026-01-01T00:00:00.0000000+00:00');
            INSERT INTO sections VALUES('s1','n1','Old section',0,'2026-01-01T00:00:00.0000000+00:00','2026-01-01T00:00:00.0000000+00:00');
            INSERT INTO pages VALUES('p1','s1','Old page',0,'2026-01-01T00:00:00.0000000+00:00','2026-01-02T00:00:00.0000000+00:00','[]');
            INSERT INTO blocks VALUES('b1','p1',0,0,'hello world',0,0,240,'[]',NULL,0,0);
            INSERT INTO blocks VALUES('b2','p1',20,1,'',0,0,300,'[{"c":4278190080,"w":2.5,"t":0,"u":false,"p":[1,2,0.5,3,4,0.5]}]','img.png',100,50);
            INSERT INTO settings VALUES('lastPage','p1');
            PRAGMA user_version = 1;
            """;
        cmd.ExecuteNonQuery();
    }
}

public class InkTests
{
    [Fact]
    public void HitTestAndLasso()
    {
        var s = new Stroke { Width = 2, Points = { new(0, 0), new(100, 0) } };
        Assert.True(InkGeometry.HitTest(s, 50, 3, 3));
        Assert.False(InkGeometry.HitTest(s, 50, 20, 3));
        var lasso = new List<StrokePoint> { new(-10, -10), new(110, -10), new(110, 10), new(-10, 10) };
        Assert.True(InkGeometry.IsInLasso(s, lasso));
        InkGeometry.Translate(s, 0, 100);
        Assert.False(InkGeometry.IsInLasso(s, lasso));
    }

    [Fact]
    public void SerializerRoundTrips()
    {
        var strokes = new List<Stroke>
        {
            new() { Color = 0x80FF0000, Width = 12, Tool = StrokeTool.Highlighter, Uniform = true, Points = { new(1.234f, 5.678f, 0.5f) } },
        };
        var back = StrokeSerializer.Deserialize(StrokeSerializer.Serialize(strokes));
        Assert.Equal(StrokeTool.Highlighter, back[0].Tool);
        Assert.True(back[0].Uniform);
        Assert.Equal(1.23f, back[0].Points[0].X, 2);
        Assert.Equal(0x80FF0000u, back[0].Color);
    }

    [Fact]
    public void ShapesProduceClosedOutlines()
    {
        var rect = InkGeometry.Shape(ShapeKind.Rectangle, 0, 0, 10, 20);
        Assert.Equal(rect[0], rect[^1]);
        var ell = InkGeometry.Shape(ShapeKind.Ellipse, 0, 0, 10, 10);
        Assert.True(ell.Count > 30);
    }
}

public class SlashCommandTests
{
    [Fact]
    public void EmptyQueryListsEverything() => Assert.Equal(SlashCommands.All.Count, SlashCommands.Filter("").Count);

    [Theory]
    [InlineData("h1", "Heading 1")]
    [InlineData("head", "Heading 1")]
    [InlineData("latex", "Math equation")]
    [InlineData("math", "Math equation")]
    [InlineData("code", "Code")]
    [InlineData("todo", "Checklist")]
    [InlineData("cal", "Date")]
    [InlineData("draw", "Drawing area")]
    [InlineData("div", "Divider")]
    public void FilterRanksTheObviousMatchFirst(string query, string expected) =>
        Assert.Equal(expected, SlashCommands.Filter(query)[0].Title);

    [Fact]
    public void FilterReturnsNothingForGibberish() => Assert.Empty(SlashCommands.Filter("zzqx"));

    [Theory]
    [InlineData("/", 1, 0)]
    [InlineData("/hea", 4, 0)]
    [InlineData("see /code", 9, 4)]
    [InlineData("and/or", 6, -1)]        // a slash inside a word is not a command
    [InlineData("/ x", 3, -1)]           // "/ " closes the menu
    [InlineData("/heading 1", 10, 0)]    // spaces inside the query are fine
    [InlineData("/a\nb", 4, -1)]
    [InlineData("hello", 5, -1)]
    public void FindTrigger(string text, int caret, int expected) =>
        Assert.Equal(expected, SlashCommands.FindTrigger(text, caret));
}

public class MathTests
{
    [Fact]
    public void RendersLatexToPng()
    {
        var img = MathRenderer.Render(@"x = \frac{-b \pm \sqrt{b^2 - 4ac}}{2a}", 20, 0xFF000000, 2);
        Assert.NotNull(img);
        Assert.Null(img!.Error);
        Assert.True(img.Width > 60 && img.Height > 20, $"{img.Width}x{img.Height}");
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, img.Png.Take(4).ToArray());
    }

    [Fact]
    public void ReportsSyntaxErrorsButStillRenders()
    {
        var img = MathRenderer.Render(@"\frac{1}{", 20);
        Assert.NotNull(img);
        Assert.False(string.IsNullOrEmpty(img!.Error));
        Assert.True(img.Png.Length > 0);
    }

    [Fact]
    public void EmptyInputRendersNothing() => Assert.Null(MathRenderer.Render("  "));

    [Fact]
    public void MathRoundTripsThroughMarkdown()
    {
        using var t = new TempLibrary();
        var page = new Page { Title = "Eq" };
        page.Blocks.Add(new Block { Type = BlockType.Math, Text = @"E = mc^2" });
        page.Blocks.Add(new Block { Type = BlockType.Math, Text = "a\n+ b" });
        var md = new MarkdownExporter(t.Library).ToMarkdown(page);
        Assert.Contains("$$\nE = mc^2\n$$", md.Replace("\r", ""));

        var back = new MarkdownImporter(t.Library).Parse(md, "x");
        var maths = back.Blocks.Where(b => b.Type == BlockType.Math).ToList();
        Assert.Equal(2, maths.Count);
        Assert.Equal("E = mc^2", maths[0].Text);
        Assert.Equal("a\n+ b", maths[1].Text.Replace("\r", ""));

        var inline = new MarkdownImporter(t.Library).Parse("$$ \\alpha + \\beta $$", "x");
        Assert.Equal(BlockType.Math, inline.Blocks[0].Type);
        Assert.Equal(@"\alpha + \beta", inline.Blocks[0].Text);
    }

    [Fact]
    public void PdfExportIncludesMath()
    {
        using var t = new TempLibrary();
        var nb = t.Library.Store.CreateNotebook("N");
        var sec = t.Library.Store.CreateSection(nb.Id, "S");
        var page = t.Library.Store.CreatePage(sec.Id, "Math");
        page.Blocks.Clear();
        page.Blocks.Add(new Block { PageId = page.Id, Type = BlockType.Math, Text = @"\int_0^1 x^2\,dx = \frac{1}{3}" });
        t.Library.Store.SavePage(page);
        var file = Path.Combine(t.Root, "math.pdf");
        new PdfExporter(t.Library).ExportPage(t.Library.Store.LoadPage(page.Id)!, file);
        var bytes = File.ReadAllBytes(file);
        Assert.True(bytes.Length > 1000);
        // The equation is embedded as an image XObject.
        Assert.Contains("/Image", System.Text.Encoding.Latin1.GetString(bytes));
    }
}

public class PageRangeTests
{
    [Theory]
    [InlineData("1-3, 5", 10, new[] { 0, 1, 2, 4 })]
    [InlineData("8-", 10, new[] { 7, 8, 9 })]
    [InlineData("-2", 10, new[] { 0, 1 })]
    [InlineData("3 1 2 2", 10, new[] { 0, 1, 2 })]
    [InlineData("5-3", 10, new[] { 2, 3, 4 })]
    [InlineData("9-20", 10, new[] { 8, 9 })]
    [InlineData("", 10, new int[0])]
    public void Parses(string text, int count, int[] expected) => Assert.Equal(expected, PageRanges.Parse(text, count));

    [Fact]
    public void RejectsJunk() => Assert.Null(PageRanges.Parse("1-x", 10));

    [Fact]
    public void FormatsCompactly() => Assert.Equal("1-3, 5, 7-8", PageRanges.Format(new[] { 0, 1, 2, 4, 6, 7 }));
}

public class CodeLanguageTests
{
    [Theory]
    [InlineData("py", "python")]
    [InlineData("C#", "csharp")]
    [InlineData("cs", "csharp")]
    [InlineData("python {.numberLines}", "python")]
    [InlineData("ps1", "powershell")]
    [InlineData("", "")]
    [InlineData("text", "")]
    [InlineData("Elixir", "elixir")]
    public void Normalizes(string info, string expected) => Assert.Equal(expected, CodeLanguages.Normalize(info));

    [Fact]
    public void LanguageRoundTripsThroughMarkdown()
    {
        using var t = new TempLibrary();
        var page = new Page { Title = "Code" };
        page.Blocks.Add(new Block { Type = BlockType.Code, Text = "print('hi')", Language = "python" });
        page.Blocks.Add(new Block { Type = BlockType.Code, Text = "plain" });
        var md = new MarkdownExporter(t.Library).ToMarkdown(page).Replace("\r", "");
        Assert.Contains("```python\nprint('hi')\n```", md);
        Assert.Contains("```\nplain\n```", md);

        var back = new MarkdownImporter(t.Library).Parse(md, "x").Blocks.Where(b => b.Type == BlockType.Code).ToList();
        Assert.Equal("python", back[0].Language);
        Assert.Null(back[1].Language);
        Assert.Equal("print('hi')", back[0].Text);
    }
}
