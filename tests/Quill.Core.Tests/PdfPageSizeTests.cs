using PdfSharp.Pdf.IO;
using Quill.Core.Export;
using Quill.Core.Import;
using Quill.Core.Ink;
using Quill.Core.Model;
using Quill.Core.Storage;

namespace Quill.Core.Tests;

/// <summary>Making imported PDF pages smaller or bigger, and adding blank pages to them.</summary>
public class PdfPageSizeTests
{
    private static Stroke Line(float x1, float y1, float x2, float y2) => new() { Width = 4, Points = { new(x1, y1), new(x2, y2) } };

    /// <summary>A PDF page 800 x 1000 DIPs.</summary>
    private static Block PdfPage(double height, params Stroke[] ink) => new()
    {
        Type = BlockType.Ink, ImagePath = "p.png", ImageWidth = 2400, ImageHeight = 3000, Height = height, Strokes = ink.ToList(),
    };

    [Fact]
    public void ThePageStaysCenteredAndItsInkStaysOverTheSameWords()
    {
        var b = PdfPage(1000, Line(100, 200, 300, 400));
        new PdfPageResize(b).Apply(400);
        Assert.Equal((400, 200, 500, 500), (PdfPageSize.Width(b), PdfPageSize.Left(b), PdfPageSize.Height(b), b.Height));
        Assert.Equal([new StrokePoint(250, 100), new StrokePoint(350, 200)], b.Strokes[0].Points);
        Assert.Equal(2, b.Strokes[0].Width);
        // And back up from there, in a second resize.
        new PdfPageResize(b).Apply(800);
        Assert.Equal([new StrokePoint(100, 200), new StrokePoint(300, 400)], b.Strokes[0].Points);
        Assert.Equal(1000, b.Height);
    }

    [Fact]
    public void NotesBelowAndBesideThePageKeepTheirSize()
    {
        var b = PdfPage(1200, Line(100, 1100, 200, 1110));
        new PdfPageResize(b).Apply(400);
        Assert.Equal(700, b.Height); // the room below stays
        Assert.Equal(new StrokePoint(100, 600), b.Strokes[0].Points[0]);
        b.Strokes.Add(Line(620, 100, 720, 100));
        new PdfPageResize(b).Apply(300);
        Assert.Equal([new StrokePoint(620, 75), new StrokePoint(720, 75)], b.Strokes[1].Points);
        Assert.Equal(4, b.Strokes[1].Width);
    }

    [Fact]
    public void RevertPutsEverythingBack()
    {
        var over = Line(110, 1300, 200, 1310); // write-over ink; the area starts 1000 down the column
        var b = PdfPage(1100, Line(100, 200, 300, 400), Line(10, 1050, 20, 1060));
        var before = b.Clone(newId: false);
        var resize = new PdfPageResize(b, [over], 0, 1000);
        resize.Apply(350, 0, 1000);
        resize.Apply(400, 0, 1000);
        Assert.Equal(new StrokePoint(255, 1150), over.Points[0]);
        resize.Revert(0, 1200); // blocks above have grown meanwhile
        Assert.Equal(new StrokePoint(110, 1500), over.Points[0]);
        Assert.Equal((before.Height, before.DisplayWidth), (b.Height, b.DisplayWidth));
        Assert.Equal(before.Strokes.SelectMany(s => s.Points), b.Strokes.SelectMany(s => s.Points));
        Assert.All(b.Strokes, s => Assert.Equal(4, s.Width));
    }

    [Theory]
    [InlineData(10, PdfPageSize.MinWidth)]
    [InlineData(5000, 800)]
    public void SizesAreKeptWithinReason(double asked, double got)
    {
        var b = PdfPage(1000);
        new PdfPageResize(b).Apply(asked);
        Assert.Equal(got, b.DisplayWidth);
    }

    [Fact]
    public void SizeAndBlankPagesAreSaved()
    {
        var b = PdfPage(500);
        b.DisplayWidth = 412.5;
        b.PdfBlank = true;
        var loaded = PageFile.Deserialize(PageFile.Serialize(new Page { Blocks = { b, PdfPage(1000) } })).Blocks;
        Assert.Equal((412.5, true), (loaded[0].DisplayWidth, loaded[0].PdfBlank));
        Assert.Equal((0, false), (loaded[1].DisplayWidth, loaded[1].PdfBlank));
    }

    [Fact]
    public void ResizedAndBlankPagesExportAtThePdfsOwnSize()
    {
        using var t = new TempLibrary();
        var pdf = PdfPageExportTests.MakePdf(Path.Combine(t.Root, "a.pdf"), [(400, 500)]);
        var blocks = PdfPageExportTests.Import(t.Library, pdf, (400, 500));
        new PdfPageResize(blocks[0]).Apply(300);
        var blank = PdfGroups.NewBlankPage(t.Library, blocks[0]);
        Assert.Equal((300, blocks[0].Height), (blank.DisplayWidth, blank.Height));
        blank.Strokes.Add(Line(300, 50, 400, 60));
        blocks.Add(blank);
        Assert.Equal(blocks, PdfGroups.SameImport(blocks, blocks[0]));
        blocks[0].Strokes.Add(Line(552, 100, 640, 100)); // runs 90 past the right edge, at 550
        var page = new Page { Title = "Note", Blocks = blocks };

        var file = Path.Combine(t.Root, "out.pdf");
        new PdfExporter(t.Library).ExportPdfPages(page, blocks, file, "x");
        using (var doc = PdfReader.Open(file, PdfDocumentOpenMode.Import))
        {
            Assert.Equal(2, doc.PageCount);
            Assert.Equal(400 * (300 + 90 + 4 + 8) / 300.0, doc.Pages[0].Width.Point, 0);
            Assert.Equal(400, doc.Pages[1].Width.Point, 0);
            Assert.Equal(500, doc.Pages[1].Height.Point, 0);
            Assert.Null(doc.Pages[1].Elements.GetDictionary("/Resources")?.Elements.GetDictionary("/XObject")); // no page, no picture
        }
        new PdfExporter(t.Library).ExportPage(page, file);
        using (var doc = PdfReader.Open(file, PdfDocumentOpenMode.Import)) Assert.Equal(1, doc.PageCount); // small enough to share a page
    }
}
