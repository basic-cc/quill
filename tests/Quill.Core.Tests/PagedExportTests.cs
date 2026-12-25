using PdfSharp.Pdf.IO;
using Quill.Core.Export;
using Quill.Core.Ink;
using Quill.Core.Model;

namespace Quill.Core.Tests;

/// <summary>Page view: the PDF starts its pages where the sheets on screen do, and tall drawings are cut per sheet.</summary>
public class PagedExportTests
{
    private static readonly string Filler = string.Concat(Enumerable.Repeat("Words to fill the page with something to read. ", 9));

    private static Block Text(string text, BlockType type = BlockType.Paragraph) => new() { Type = type, Text = text };

    private static Page Note(bool? paged, int n, params Block[] tail)
    {
        var blocks = Enumerable.Range(0, n).Select(i => Text(i % 3 == 0 ? Filler : "Line " + i)).Concat(tail).ToList();
        return new Page { Title = "Paged", Paged = paged, Blocks = blocks };
    }

    [Fact]
    public void PagedNotesNeverSplitABlockThatFitsOnAPage()
    {
        using var t = new TempLibrary();
        var exporter = new PdfExporter(t.Library);
        var splitWhenPageless = 0;
        for (var n = 20; n < 60; n++)
        {
            var paged = exporter.PageBreaks(Note(true, n));
            Assert.All(paged, b => Assert.Equal(0, b.Char));
            Assert.NotEmpty(paged);
            if (exporter.PageBreaks(Note(false, n)).Any(b => b.Char > 0)) splitWhenPageless++;
        }
        Assert.True(splitWhenPageless > 0, "Pageless never split a paragraph, so the test doesn't test anything.");
    }

    [Fact]
    public void PagedBreaksMatchTheExportedPdf()
    {
        using var t = new TempLibrary();
        var exporter = new PdfExporter(t.Library);
        foreach (var n in new[] { 25, 41, 57 })
        {
            var page = Note(true, n, Text("A heading", BlockType.Heading1), Text(Filler));
            var file = Path.Combine(t.Root, $"paged-{n}.pdf");
            exporter.ExportPage(page, file);
            using var doc = PdfReader.Open(file, PdfDocumentOpenMode.Import);
            Assert.Equal(exporter.PageBreaks(page).Count + 1, doc.PageCount);
        }
    }

    [Fact]
    public void AHeadingMovesWithTheBlockBelowIt()
    {
        using var t = new TempLibrary();
        var exporter = new PdfExporter(t.Library);
        for (var n = 1; n < 40; n++)
        {
            var page = Note(true, n, Text("A heading", BlockType.Heading2), Text(Filler + Filler));
            var heading = n;
            Assert.DoesNotContain(exporter.PageBreaks(page), b => b.Block == heading + 1);
        }
    }

    [Fact]
    public void TheDefaultSettingMakesNotesPaged()
    {
        using var t = new TempLibrary();
        var exporter = new PdfExporter(t.Library);
        // A note whose pageless PDF splits a paragraph (where depends on the fonts' widths).
        var page = Enumerable.Range(20, 40).Select(n => Note(null, n)).First(p => exporter.PageBreaks(p).Any(b => b.Char > 0));
        t.Library.Store.SetSetting(PdfExporter.PagedSetting, "page");
        Assert.All(exporter.PageBreaks(page), b => Assert.Equal(0, b.Char));
    }

    [Fact]
    public void ATallDrawingIsCutIntoOneAreaPerSheet()
    {
        var room = InkSplit.SheetRoom;
        var stroke = new Stroke { Points = Enumerable.Range(0, 300).Select(i => new StrokePoint(100 + i % 7, i * 10f)).ToList() };
        var dot = new Stroke { Points = { new StrokePoint(50, (float)room + 30), new StrokePoint(52, (float)room + 32) } };
        var b = new Block { Type = BlockType.Ink, Height = 3000, Strokes = { stroke, dot } };
        Assert.True(InkSplit.NeedsSplit(b));
        var rest = InkSplit.Split(b, 400);
        var all = new[] { b }.Concat(rest).ToList();
        Assert.Equal(400, b.Height);
        Assert.All(all, x => Assert.True(x.Height <= room + 0.5 && !InkSplit.NeedsSplit(x)));
        Assert.Equal(3000, all.Sum(x => x.Height), 3);
        // Every piece's ink is inside the piece, and the long stroke is still there end to end.
        Assert.All(all, x => Assert.All(x.Strokes.SelectMany(s => s.Points), p => Assert.InRange(p.Y, -0.01f, (float)x.Height + 0.01f)));
        Assert.Equal(all.Count, all.Count(x => x.Strokes.Any(s => s.Points.Count > 1 && s.Points.Max(p => p.X) > 99)));
        // The dot is on the second piece, moved into its coordinates.
        var dotPiece = rest[0].Strokes.Single(s => s.Points[0].X == 50);
        Assert.Equal(room + 30 - 400, dotPiece.Points[0].Y, 2);
    }

    [Fact]
    public void ShortDrawingsAndPdfPagesAreNotCut()
    {
        Assert.False(InkSplit.NeedsSplit(new Block { Type = BlockType.Ink, Height = 500 }));
        Assert.False(InkSplit.NeedsSplit(new Block { Type = BlockType.Ink, Height = 3000, ImagePath = "page.png" }));
        Assert.Empty(InkSplit.Split(new Block { Type = BlockType.Ink, Height = 300 }, 400));
    }
}
