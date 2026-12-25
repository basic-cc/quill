using PdfSharp.Pdf.Content;
using PdfSharp.Pdf.Content.Objects;
using PdfSharp.Pdf.IO;
using Quill.Core.Export;
using Quill.Core.Model;
using Quill.Core.Storage;

namespace Quill.Core.Tests;

/// <summary>"Write over text" ink (Page.Annotations): kept in the file, and carried into exports.</summary>
public class OverTextInkTests
{
    private const uint Red = 0xFFFF0000;

    private static Stroke Line(float y, uint color = Red) =>
        new() { Color = color, Width = 3, Uniform = true, Points = { new(100, y), new(300, y + 4) } };

    /// <summary>A page of <paramref name="count"/> paragraphs, laid out in the editor as 30 DIP slots from y = 100.</summary>
    private static Page Paragraphs(int count, bool withLayout = true)
    {
        var page = new Page { Title = "Notes" };
        for (int i = 0; i < count; i++)
            page.Blocks.Add(new Block
            {
                Type = BlockType.Paragraph, Text = "Paragraph " + i,
                Layout = withLayout ? new EditorSlot(100 + 30 * i, 30) : null,
            });
        return page;
    }

    [Fact]
    public void AnnotationsAndLayoutSurviveSaveAndLoad()
    {
        var page = Paragraphs(3);
        page.Annotations.Add(Line(140));
        var back = PageFile.Deserialize(PageFile.Serialize(page));
        Assert.Single(back.Annotations);
        Assert.Equal(page.Annotations[0].Points, back.Annotations[0].Points);
        Assert.Equal(Red, back.Annotations[0].Color);
        Assert.Equal(new EditorSlot(130, 30), back.Blocks[1].Layout);
    }

    [Fact]
    public void LayoutIsOnlyWrittenForPagesWithInkOverText()
    {
        var page = Paragraphs(2);
        var json = System.Text.Encoding.UTF8.GetString(PageFile.Serialize(page));
        Assert.DoesNotContain("\"layout\"", json);
        Assert.Null(PageFile.Deserialize(PageFile.Serialize(page)).Blocks[0].Layout);
    }

    [Fact]
    public void FilesWithoutLayoutStillLoadTheirInk()
    {
        // A page saved before block layouts were recorded.
        const string json = """
            { "format": "quill-page", "version": 1, "id": "p1", "title": "Old", "annotations": [ { "c": 4294901760, "w": 3, "p": [10, 20, 0.5, 30, 40, 0.5] } ],
              "blocks": [ { "id": "b1", "type": "Paragraph", "text": "Hello" } ] }
            """;
        var page = PageFile.Deserialize(System.Text.Encoding.UTF8.GetBytes(json));
        Assert.Single(page.Annotations);
        Assert.Null(page.Blocks[0].Layout);
        var reloaded = PageFile.Deserialize(PageFile.Serialize(page));
        Assert.Equal(page.Annotations.Count, reloaded.Annotations.Count);
    }

    [Fact]
    public void StrokesAnchorToTheBlockUnderTheirMiddle()
    {
        var page = Paragraphs(3);
        var slots = OverTextInk.EditorSlots(page, Array.Empty<double>(), 1);

        var inside = OverTextInk.Locate(Line(143), slots); // middle 145: block 1 (130..160), half way down
        Assert.Equal(1, inside.Block);
        Assert.Equal(0.5, inside.Fraction, 3);
        Assert.Equal(0, inside.Beyond);

        var above = OverTextInk.Locate(Line(38), slots); // middle 40: over the title, 60 above block 0
        Assert.Equal((0, 0.0, -60.0), (above.Block, above.Fraction, above.Beyond));

        var below = OverTextInk.Locate(Line(218), slots); // middle 220: 30 below the last block (ends at 190)
        Assert.Equal((2, 1.0, 30.0), (below.Block, below.Fraction, below.Beyond));
    }

    [Fact]
    public void PagesWithoutLayoutAreEstimatedFromTheExport()
    {
        var page = Paragraphs(2, withLayout: false);
        var slots = OverTextInk.EditorSlots(page, new[] { 10.0, 20.0 }, 0.5);
        Assert.Equal(new EditorSlot(OverTextInk.EstimatedBlocksTop, 20), slots[0]);
        Assert.Equal(new EditorSlot(OverTextInk.EstimatedBlocksTop + 20, 40), slots[1]);
    }

    [Fact]
    public void PdfExportDrawsInkOverTextOnThePageOfItsParagraph()
    {
        using var t = new TempLibrary();
        // Enough paragraphs to run onto a second PDF page; the ink is over the last one.
        var page = Paragraphs(80);
        page.Annotations.Add(Line(100 + 30 * 79 + 10));
        var file = Path.Combine(t.Root, "ink.pdf");
        new PdfExporter(t.Library).ExportPage(page, file);

        using var doc = PdfReader.Open(file, PdfDocumentOpenMode.Import);
        Assert.True(doc.PageCount >= 2);
        var pagesWithRed = Enumerable.Range(0, doc.PageCount).Where(i => HasRedStroke(ContentReader.ReadContent(doc.Pages[i]))).ToList();
        Assert.Equal(new[] { doc.PageCount - 1 }, pagesWithRed);
    }

    [Fact]
    public void PdfExportWithoutInkOverTextHasNoExtraStrokes()
    {
        using var t = new TempLibrary();
        var file = Path.Combine(t.Root, "plain.pdf");
        new PdfExporter(t.Library).ExportPage(Paragraphs(3), file);
        using var doc = PdfReader.Open(file, PdfDocumentOpenMode.Import);
        Assert.False(HasRedStroke(ContentReader.ReadContent(doc.Pages[0])));
    }

    [Fact]
    public void PreviewDrawsInkOverText()
    {
        var page = Paragraphs(3);
        Assert.Equal(0, RedPixels(PagePreview.Render(page)));
        page.Annotations.Add(Line(143));
        Assert.True(RedPixels(PagePreview.Render(page)) > 20);
    }

    private static int RedPixels(byte[] png)
    {
        using var bmp = SkiaSharp.SKBitmap.Decode(png);
        int n = 0;
        for (int y = 0; y < bmp.Height; y++)
            for (int x = 0; x < bmp.Width; x++)
            {
                var c = bmp.GetPixel(x, y);
                if (c.Red > 200 && c.Green < 80 && c.Blue < 80) n++;
            }
        return n;
    }

    [Fact]
    public void MarkdownSavesInkOverTextAsAPictureBelowItsText()
    {
        using var t = new TempLibrary();
        var page = Paragraphs(4);
        page.Annotations.Add(Line(-20)); // above the first block: over the title
        page.Annotations.Add(Line(143)); // paragraph 1
        page.Annotations.Add(new Stroke { Color = Red, Width = 3, Points = { new(-40, 165), new(900, 215) } }); // 2 and 3, wider than the column
        var before = page.Annotations.Select(s => s.Points.ToList()).ToList();
        var drawn = new List<Block>();
        var md = new MarkdownExporter(t.Library, new MarkdownExportOptions { RenderInkPng = b => { drawn.Add(b); return new byte[] { 1 }; } });

        var file = md.ExportPage(page, Path.Combine(t.Root, "out"));
        Assert.Equal(
            "# Notes\n\n![drawing over text](images/notes-over-text-1.png)\n\nParagraph 0\n\nParagraph 1\n\n" +
            "![drawing over text](images/notes-over-text-2.png)\n\nParagraph 2\n\nParagraph 3\n\n" +
            "![drawing over text](images/notes-over-text-3.png)\n",
            File.ReadAllText(file).Replace("\r", ""));
        Assert.Equal(3, Directory.GetFiles(Path.Combine(Path.GetDirectoryName(file)!, "images")).Length);
        // Nothing is cut off at the picture's edges, and the page's own ink stays where it was.
        Assert.All(drawn.SelectMany(b => b.Strokes).SelectMany(s => s.Points), p => Assert.True(p.X >= 0 && p.Y >= 0));
        Assert.Equal(before, page.Annotations.Select(s => s.Points.ToList()));
    }

    [Fact]
    public void MarkdownPutsInkOverTextAtTheEndWhenTheLayoutIsUnknown()
    {
        using var t = new TempLibrary();
        var page = Paragraphs(2, withLayout: false);
        page.Annotations.Add(Line(110));
        page.Annotations.Add(Line(400));
        var text = new MarkdownExporter(t.Library, new MarkdownExportOptions { Images = MarkdownImageMode.Embedded }).ToMarkdown(page);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(text, "!\\[drawing over text\\]"));
        Assert.True(text.IndexOf("![", StringComparison.Ordinal) > text.IndexOf("Paragraph 1", StringComparison.Ordinal));
    }

    [Fact]
    public void MarkdownExportFindsInkOverTextInANotebook()
    {
        using var t = new TempLibrary();
        var nb = t.Library.Store.CreateNotebook("School");
        var plain = t.Library.Store.CreateSection(nb.Id, "Plain");
        t.Library.Store.CreatePage(plain.Id, "Nothing");
        var physics = t.Library.Store.CreateSection(nb.Id, "Physics");
        var md = new MarkdownExporter(t.Library);
        Assert.False(md.HasInkOverText(nb));

        var page = t.Library.Store.CreatePage(physics.Id, "Inked");
        page.Blocks.Add(new Block { Type = BlockType.Paragraph, Text = "Velocity" });
        page.Annotations.Add(Line(120));
        t.Library.Store.SavePage(page);
        Assert.True(md.HasInkOverText(nb));
        Assert.True(md.HasInkOverText(physics));
        Assert.False(md.HasInkOverText(plain));
    }

    /// <summary>True if the content sets a pure red stroke colour ("1 0 0 RG").</summary>
    private static bool HasRedStroke(CObject content)
    {
        switch (content)
        {
            case COperator op when op.OpCode.Name == "RG" && op.Operands.Count == 3:
                return Number(op.Operands[0]) > 0.99 && Number(op.Operands[1]) < 0.01 && Number(op.Operands[2]) < 0.01;
            case CSequence seq:
                return seq.Any(HasRedStroke);
            default:
                return false;
        }
    }

    private static double Number(CObject o) => o switch
    {
        CReal r => r.Value,
        CInteger i => i.Value,
        _ => double.NaN,
    };
}
