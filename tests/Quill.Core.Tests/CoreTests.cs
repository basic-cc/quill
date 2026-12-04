using Quill.Core;
using Quill.Core.Backup;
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
        Assert.Contains("![handwriting](assets/kinematics-ink-1.svg)", md);
        Assert.True(File.Exists(Path.Combine(dir, "assets", "kinematics-ink-1.svg")));

        var imported = new MarkdownImporter(t.Library).Parse(md, "x", dir);
        Assert.Equal("Kinematics", imported.Title);
        Assert.Equal(BlockType.Heading1, imported.Blocks[0].Type);
        Assert.Equal("Velocity", imported.Blocks[0].Text);
        Assert.Equal(BlockType.Checklist, imported.Blocks[2].Type);
        Assert.True(imported.Blocks[2].Checked);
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
    public void BackupPrunesOldOnes()
    {
        using var t = new TempLibrary();
        var svc = new BackupService(t.Library) { BackupFolder = Path.Combine(t.Root, "backups"), KeepCount = 2 };
        for (int i = 0; i < 4; i++) svc.CreateBackup();
        Assert.Equal(2, svc.ListBackups().Count);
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
