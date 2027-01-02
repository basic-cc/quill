using PdfSharp.Pdf.IO;
using Quill.Core.Export;
using Quill.Core.Model;

namespace Quill.Core.Tests;

/// <summary>Page view's separate sheets: positions on screen and in the note, and where its pages break.</summary>
public class PageGapsTests
{
    private const double Between = PageGaps.Between;

    [Fact]
    public void PositionsMapToTheScreenAndBack()
    {
        var gaps = new PageGaps([new(900, 100), new(1900, 50, CanFill: false)], 2000);
        Assert.Equal(3, gaps.Count);
        foreach (var y in new[] { -30.0, 0, 450, 899, 900.5, 1500, 1899, 1901, 1999 })
        {
            var (page, flow, zone) = gaps.Locate(gaps.ToScreen(y));
            Assert.Equal(y, flow, 6);
            Assert.Equal(gaps.PageAt(y), page);
            Assert.Equal(PageZone.Content, zone);
        }
        // Right at a break: the next page starts there, and what ends there is still on the page before.
        Assert.Equal(900 + 100 + Between, gaps.ToScreen(900));
        Assert.Equal(900, gaps.ToScreen(900, bottomEdge: true));
    }

    [Fact]
    public void NothingLandsBetweenTwoPages()
    {
        var gaps = new PageGaps([new(900, 100), new(1900, 50, CanFill: false)], 2000);
        Assert.Equal((0, 900, PageZone.Blank), gaps.Locate(950));
        Assert.Equal((0, 900, PageZone.Between), gaps.Locate(1000 + 5));
        Assert.Equal((1, 900, PageZone.Between), gaps.Locate(1000 + Between - 5));
        // Inside a drawing area the paper left over can't take new ink: the area goes on over the page.
        Assert.Equal(PageZone.Between, gaps.Locate(gaps.ToScreen(1900, true) + 20).Zone);
        Assert.Equal(1000, gaps.WritableEnd(0));
        Assert.Equal(1900, gaps.WritableEnd(1));
        Assert.Equal(1900 + PageLayout.LetterHeight, gaps.WritableEnd(2), 6);
    }

    [Fact]
    public void ATitleOffThePaperLeavesMoreEmptyPaperNotAShorterSheet()
    {
        var gaps = new PageGaps([], 300, start: 80);
        Assert.Equal((80, 300), gaps.Page(0));
        Assert.Equal(PageLayout.LetterHeight, 300 - 80 + gaps.Blank(0), 6);
        Assert.False(gaps.SameAs(new PageGaps([], 300)));
        Assert.Equal((0, 200, PageZone.Content), gaps.Locate(200));
    }

    private static Page Paged(params Block[] blocks) => new() { Title = "Sheets", Paged = true, Blocks = blocks.ToList() };

    private static Block Text(string text, BlockType type = BlockType.Paragraph) => new() { Type = type, Text = text };

    private static int ExportedPages(TempLibrary t, Page page)
    {
        var file = Path.Combine(t.Root, "out.pdf");
        new PdfExporter(t.Library).ExportPage(page, file);
        using var doc = PdfReader.Open(file, PdfDocumentOpenMode.Import);
        return doc.PageCount;
    }

    private static Stroke Line(float top, float bottom) => new() { Width = 2, Points = { new(100, top, 0.5f), new(300, bottom, 0.5f) } };

    [Fact]
    public void ParagraphsAreNotSplitOverTwoPages()
    {
        using var t = new TempLibrary();
        var types = new[] { BlockType.Paragraph, BlockType.Heading1, BlockType.Bullet, BlockType.Numbered, BlockType.Checklist, BlockType.Quote, BlockType.Code, BlockType.Divider };
        var page = Paged(Enumerable.Range(0, 200).Select(i => Text($"Block {i} " + string.Concat(Enumerable.Repeat("some words ", i % 60)), types[i % types.Length])).ToArray());
        var breaks = new PdfExporter(t.Library).PageBreaks(page);
        Assert.True(breaks.Count > 3);
        Assert.All(breaks, b => Assert.Equal(0, b.Char));
        Assert.Equal(ExportedPages(t, page), breaks.Count + 1);
    }

    [Fact]
    public void ADrawingIsCutBetweenLinesOfWriting()
    {
        using var t = new TempLibrary();
        // Lines of writing 30 high, 50 apart, down two and a half pages.
        var ink = new Block { Type = BlockType.Ink, Height = PageLayout.LetterHeight * 2.5 };
        for (var y = 20f; y < ink.Height - 40; y += 50) ink.Strokes.Add(Line(y, y + 30));
        var page = Paged(ink);
        var breaks = new PdfExporter(t.Library).PageBreaks(page);
        Assert.Equal(2, breaks.Count);
        foreach (var b in breaks) Assert.DoesNotContain(ink.Strokes, s => s.Points[0].Y < b.InkY && s.Points[1].Y > b.InkY);
        Assert.Equal(ExportedPages(t, page), breaks.Count + 1);
    }

    [Fact]
    public void WritingJustPastThePagesEndStaysOnThePage()
    {
        using var t = new TempLibrary();
        // Find how much of a drawing fits on page 1, then end the writing just below that.
        var tall = new Block { Type = BlockType.Ink, Height = 2000 };
        var fits = new PdfExporter(t.Library).PageBreaks(Paged(tall))[0].InkY;
        var ink = new Block { Type = BlockType.Ink, Height = fits + 300, Strokes = { Line((float)fits - 100, (float)fits + 25) } };
        var b = Assert.Single(new PdfExporter(t.Library).PageBreaks(Paged(ink)));
        Assert.InRange(b.InkY, fits + 25, fits + 48);
        // A whole drawing that's barely too tall isn't cut, and what follows it starts page 2.
        var page = Paged(new Block { Type = BlockType.Ink, Height = fits + 30 }, Text("After it"));
        Assert.Equal([new PdfBreak(1, 0, 0)], new PdfExporter(t.Library).PageBreaks(page));
        Assert.Equal(2, ExportedPages(t, page));
    }

    [Theory]
    [InlineData(20, 44)] // up to three lines of text more in the PDF than on screen, and the pen at the sheet's end
    [InlineData(17, 41)]
    [InlineData(30, 58)]
    [InlineData(-20, 58)]
    public void WritingAtTheEndOfASheetStaysThereWhenThePdfsTextIsLonger(double top, double bottom)
    {
        using var t = new TempLibrary();
        var exporter = new PdfExporter(t.Library);
        var above = Enumerable.Range(0, 20).Select(i => Text("Line " + i)).ToArray();
        // How much of a drawing below the text fits on page 1, then one that ends below that, as the editor makes it.
        var fits = exporter.PageBreaks(Paged([.. above, new Block { Type = BlockType.Ink, Height = 2000 }]))[0].InkY;
        Assert.True(fits > 60);
        var ink = new Block { Type = BlockType.Ink, Height = fits + bottom + 8, Strokes = { Line((float)(fits + top), (float)(fits + bottom)) } };
        var page = Paged([.. above, ink, Text("Starts page 2")]);
        Assert.Equal([new PdfBreak(above.Length + 1, 0, 0)], exporter.PageBreaks(page));
        Assert.Equal(2, ExportedPages(t, page));
    }

    [Fact]
    public void ADrawingWithNoClearSpaceIsCutAtThePagesEnd()
    {
        using var t = new TempLibrary();
        var ink = new Block { Type = BlockType.Ink, Height = PageLayout.LetterHeight * 1.5, Strokes = { Line(10, (float)PageLayout.LetterHeight * 1.4f) } };
        var breaks = new PdfExporter(t.Library).PageBreaks(Paged(ink));
        Assert.Single(breaks);
        Assert.InRange(breaks[0].InkY, PageLayout.LetterHeight * 0.8, PageLayout.LetterHeight);
    }

    [Fact]
    public void ADrawingStaysWhereItIsAndGoesOnOverThePage()
    {
        using var t = new TempLibrary();
        // Pageless would move the second drawing to page 2 whole; that would pull writing away from under the pen.
        var page = Paged(new Block { Type = BlockType.Ink, Height = 700 }, new Block { Type = BlockType.Ink, Height = 700 });
        var b = Assert.Single(new PdfExporter(t.Library).PageBreaks(page));
        Assert.Equal(1, b.Block);
        Assert.InRange(b.InkY, 100, 400);
        Assert.Equal(2, ExportedPages(t, page));
    }

    [Fact]
    public void NotesWithoutAChoiceFollowTheSetting()
    {
        using var t = new TempLibrary();
        var page = Paged(Enumerable.Range(0, 60).Select(i => Text($"Line {i}")).ToArray());
        page.Paged = null;
        var pageless = new PdfExporter(t.Library).PageBreaks(page);
        t.Library.Store.SetSetting(PageLayout.PagedSetting, "page");
        var paged = new PdfExporter(t.Library).PageBreaks(page);
        Assert.NotEqual(pageless, paged);
        page.Paged = true;
        Assert.Equal(paged, new PdfExporter(t.Library).PageBreaks(page));
    }

    [Fact]
    public void WritingRightAtTheEndOfAPageStaysOnIt()
    {
        using var t = new TempLibrary();
        var exporter = new PdfExporter(t.Library);
        var tested = 0;
        // Push a drawing with one short line of writing at its top down a little at a time, past the end of page 1.
        for (var n = 30; n < 90; n++)
        {
            var blocks = Enumerable.Range(0, n).Select(i => Text("Line " + i)).ToList();
            var ink = new Block { Type = BlockType.Ink, Height = 300, Strokes = { Line(4, 14) } };
            blocks.Add(ink);
            blocks.Add(Text("After the drawing"));
            var page = Paged(blocks.ToArray());
            var breaks = exporter.PageBreaks(page);
            if (breaks.Count == 0) continue;
            // Never a break at the very top of the drawing: its line of writing stays at the end of page 1, as on screen.
            Assert.DoesNotContain(breaks, b => b.Block == n && b.InkY == 0);
            if (breaks[0].Block == n + 1) tested++;
            Assert.Equal(ExportedPages(t, page), breaks.Count + 1);
        }
        Assert.True(tested > 0, "The drawing never ended up last on page 1, so the test doesn't test anything.");
    }
}
