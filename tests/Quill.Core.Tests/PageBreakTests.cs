using PdfSharp.Pdf.IO;
using Quill.Core.Export;
using Quill.Core.Model;

namespace Quill.Core.Tests;

/// <summary>The page dividers in the editor: they have to fall where the exported PDF really starts a new page.</summary>
public class PageBreakTests
{
    private static Page NewPage(params Block[] blocks) => new() { Title = "Dividers", Blocks = blocks.ToList() };

    private static Block Text(string text, BlockType type = BlockType.Paragraph) => new() { Type = type, Text = text };

    private static int ExportedPages(TempLibrary t, Page page)
    {
        var file = Path.Combine(t.Root, "out.pdf");
        new PdfExporter(t.Library).ExportPage(page, file);
        using var doc = PdfReader.Open(file, PdfDocumentOpenMode.Import);
        return doc.PageCount;
    }

    [Fact]
    public void HeadingsStayWithTheTextBelowThem()
    {
        using var t = new TempLibrary();
        var filler = string.Concat(Enumerable.Repeat("Words to fill the page with something to read. ", 9));
        var headings = new[] { BlockType.Heading1, BlockType.Heading2, BlockType.Heading3, BlockType.Title, BlockType.Subtitle };
        var moved = 0;
        // Push the heading down a little at a time, so on some of the notes it lands right at the bottom of page 1.
        for (var n = 1; n < 40; n++)
            foreach (var type in headings)
            {
                var blocks = Enumerable.Range(0, n).Select(i => Text(i % 3 == 0 ? filler : "Line " + i)).ToList();
                blocks.Add(Text("A heading", type));
                blocks.Add(Text(filler));
                var page = NewPage(blocks.ToArray());
                var breaks = new PdfExporter(t.Library).PageBreaks(page);
                var heading = blocks.Count - 2;
                // Never a break straight after the heading: then it would end page 1 on its own.
                Assert.DoesNotContain(breaks, b => b.Block == heading + 1 && b.Char == 0);
                // Nor a break after only one line of the text below it.
                foreach (var b in breaks.Where(b => b.Block == heading + 1))
                    Assert.True(b.Char > 60, $"Only {b.Char} characters of the text under a {type} stayed with it.");
                if (breaks.Any(b => b.Block == heading && b.Char == 0)) moved++;
                Assert.Equal(ExportedPages(t, page), breaks.Count + 1);
            }
        Assert.True(moved > 0, "No heading ever needed moving to the next page, so the test doesn't test anything.");
    }

    [Fact]
    public void HeadingsUnderHeadingsMoveTogether()
    {
        using var t = new TempLibrary();
        var filler = string.Concat(Enumerable.Repeat("Words to fill the page with something to read. ", 9));
        for (var n = 1; n < 40; n++)
        {
            var blocks = Enumerable.Range(0, n).Select(i => Text(i % 3 == 0 ? filler : "Line " + i)).ToList();
            blocks.Add(Text("Chapter", BlockType.Heading1));
            blocks.Add(Text("Section", BlockType.Heading2));
            blocks.Add(Text(filler));
            var breaks = new PdfExporter(t.Library).PageBreaks(NewPage(blocks.ToArray()));
            Assert.DoesNotContain(breaks, b => b.Block == n + 1 && b.Char == 0); // between the two headings
            Assert.DoesNotContain(breaks, b => b.Block == n + 2 && b.Char == 0); // under the second one
        }
    }

    [Fact]
    public void ShortNoteHasNoBreaks()
    {
        using var t = new TempLibrary();
        Assert.Empty(new PdfExporter(t.Library).PageBreaks(NewPage(Text("one line"))));
        Assert.Empty(new PdfExporter(t.Library).PageBreaks(NewPage()));
    }

    [Fact]
    public void MixedNoteHasOneBreakPerExtraPdfPage()
    {
        using var t = new TempLibrary();
        var types = new[] { BlockType.Paragraph, BlockType.Heading1, BlockType.Bullet, BlockType.Numbered, BlockType.Checklist, BlockType.Quote, BlockType.Code, BlockType.Divider };
        var blocks = Enumerable.Range(0, 160).Select(i => Text($"Block {i} " + string.Concat(Enumerable.Repeat("some words ", i % 23)), types[i % types.Length])).ToArray();
        var page = NewPage(blocks);
        var breaks = new PdfExporter(t.Library).PageBreaks(page);
        Assert.True(breaks.Count > 3);
        Assert.Equal(ExportedPages(t, page), breaks.Count + 1);
        Assert.Equal(breaks.OrderBy(b => b.Block).ThenBy(b => b.Char), breaks);
    }

    [Fact]
    public void SplitTextBreaksAtTheFirstCharacterOfTheNewPage()
    {
        using var t = new TempLibrary();
        // Numbered words, a blank line and one word too long for a line, so every way of wrapping is covered.
        var text = string.Join(" ", Enumerable.Range(0, 900).Select(i => $"w{i}")) + "\n\n" + new string('x', 400) + " "
            + string.Join(" ", Enumerable.Range(900, 900).Select(i => $"w{i}"));
        foreach (var type in new[] { BlockType.Paragraph, BlockType.Bullet, BlockType.Code })
        {
            var body = type == BlockType.Code ? string.Join("\n", Enumerable.Range(0, 200).Select(i => $"w{i}")) : text;
            var breaks = new PdfExporter(t.Library).PageBreaks(NewPage(Text(body, type)));
            Assert.NotEmpty(breaks);
            foreach (var b in breaks)
            {
                Assert.Equal(0, b.Block);
                Assert.InRange(b.Char, 1, body.Length - 1);
                // A new line starts with a whole word.
                Assert.Contains(body[b.Char - 1], " \n");
                Assert.Equal('w', body[b.Char]);
            }
        }
    }

    [Fact]
    public void TallDrawingIsCutWhereThePageEnds()
    {
        using var t = new TempLibrary();
        var ink = new Block { Type = BlockType.Ink, Height = PageLayout.LetterHeight * 2.5 };
        var page = NewPage(ink);
        var breaks = new PdfExporter(t.Library).PageBreaks(page);
        Assert.Equal(ExportedPages(t, page), breaks.Count + 1);
        Assert.Equal(2, breaks.Count);
        Assert.InRange(breaks[0].InkY, 1, PageLayout.LetterHeight);
        Assert.Equal(PageLayout.LetterHeight, breaks[1].InkY - breaks[0].InkY, 1); // one full page between them
    }

    [Fact]
    public void DrawingThatFitsMovesWhole()
    {
        using var t = new TempLibrary();
        var page = NewPage(new Block { Type = BlockType.Ink, Height = 700 }, new Block { Type = BlockType.Ink, Height = 700 });
        Assert.Equal([new PdfBreak(1, 0, 0)], new PdfExporter(t.Library).PageBreaks(page));
    }

    [Fact]
    public void ImportedPdfBreaksBeforeEachPage()
    {
        using var t = new TempLibrary();
        var sizes = new[] { (612.0, 792.0), (612.0, 792.0), (595.0, 842.0) };
        var pdf = PdfPageExportTests.MakePdf(Path.Combine(t.Root, "lecture.pdf"), sizes);
        var page = NewPage(PdfPageExportTests.Import(t.Library, pdf, sizes).ToArray());
        var breaks = new PdfExporter(t.Library).PageBreaks(page);
        Assert.Equal(ExportedPages(t, page), breaks.Count + 1);
        Assert.Equal([new PdfBreak(0, 0, 0), new PdfBreak(1, 0, 0), new PdfBreak(2, 0, 0)], breaks);
    }

    [Fact]
    public void TitleBarCountsTheDividers()
    {
        var blocks = new[] { (0.0, 3000.0, false) };
        double[] breaks = [900, 1500, 2600];
        Assert.Equal((1, 4), PageLayout.PageAt(blocks, 0, 700, 0, breaks));
        Assert.Equal((3, 4), PageLayout.PageAt(blocks, 1500, 700, 0.5, breaks));
        Assert.Equal((4, 4), PageLayout.PageAt(blocks, 2700, 700, 1, breaks));
        Assert.Equal((1, 1), PageLayout.PageAt(blocks, 0, 700, 0, []));
        // Also for an imported PDF, whose export has a page more for the note's title.
        Assert.Equal((2, 3), PageLayout.PageAt([(90, 1035, true), (1125, 1035, true)], 200, 700, 0, [90, 1125]));
    }
}
