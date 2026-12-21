using PdfSharp.Pdf.Content;
using PdfSharp.Pdf.Content.Objects;
using PdfSharp.Pdf.IO;
using Quill.Core.Export;
using Quill.Core.Ink;
using Quill.Core.Model;
using Quill.Core.Storage;
using SkiaSharp;

namespace Quill.Core.Tests;

public class PictureSizeTests
{
    private static Stroke Line(float x1, float y1, float x2, float y2) => new() { Width = 4, Points = { new(x1, y1), new(x2, y2) } };

    /// <summary>A PDF page 800 x 1000 DIPs, with 200 DIPs of room added below it.</summary>
    private static Block PdfPage(params Stroke[] ink) => new()
    {
        Type = BlockType.Ink, ImagePath = "p.png", ImageWidth = 2400, ImageHeight = 3000, Height = 1200, Strokes = ink.ToList(),
    };

    private static byte[] RedPng(int w, int h)
    {
        using var bmp = new SKBitmap(w, h);
        bmp.Erase(SKColors.Red);
        using var data = bmp.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    [Fact]
    public void InkOnThePageScalesWithIt()
    {
        var b = PdfPage(Line(100, 200, 300, 400));
        new PictureResize(b, 800).Apply(400);
        Assert.Equal(400, b.DisplayWidth);
        Assert.Equal(500, PictureSize.PageHeight(b));
        Assert.Equal(700, b.Height); // the room below stays
        Assert.Equal(new StrokePoint(50, 100), b.Strokes[0].Points[0]);
        Assert.Equal(new StrokePoint(150, 200), b.Strokes[0].Points[1]);
        Assert.Equal(2, b.Strokes[0].Width);
    }

    [Fact]
    public void NotesBelowFollowThePageAndNotesBesideStay()
    {
        var b = PdfPage(Line(100, 1100, 200, 1110));
        new PictureResize(b, 800).Apply(400);
        Assert.Equal(new StrokePoint(100, 600), b.Strokes[0].Points[0]);
        b.Strokes.Add(Line(600, 50, 700, 60));
        new PictureResize(b, 400).Apply(200);
        Assert.Equal(new StrokePoint(100, 350), b.Strokes[0].Points[0]);
        Assert.Equal(new StrokePoint(600, 50), b.Strokes[1].Points[0]);
    }

    [Fact]
    public void TheAreaNeverGetsShorterThanItsInk()
    {
        var b = PdfPage();
        b.Height = 1000;
        new PictureResize(b, 800).Apply(400);
        b.Strokes.Add(Line(600, 480, 700, 490)); // beside the page, near its bottom
        new PictureResize(b, 400).Apply(80);
        Assert.Equal(new StrokePoint(600, 480), b.Strokes[0].Points[0]);
        Assert.True(b.Height > 490);
    }

    [Fact]
    public void DraggingBackAndForthDoesNotDrift()
    {
        var b = PdfPage(Line(100, 200, 300, 400), Line(100, 1100, 200, 1110));
        var r = new PictureResize(b, 800);
        for (var w = 800; w > 0; w -= 37) r.Apply(w);
        r.Apply(800);
        Assert.Equal(new StrokePoint(100, 200), b.Strokes[0].Points[0]);
        Assert.Equal(new StrokePoint(100, 1100), b.Strokes[1].Points[0]);
        Assert.Equal(4, b.Strokes[0].Width);
    }

    [Fact]
    public void RevertRestoresEverythingEvenIfTheBlockMoved()
    {
        var over = Line(128, 306, 228, 406);
        var b = new Block { Type = BlockType.Image, ImagePath = "p.png", ImageWidth = 600, ImageHeight = 400 };
        var r = new PictureResize(b, 600, new[] { over }, 28, 206);
        r.Apply(300, 28, 206);
        Assert.Equal(new StrokePoint(78, 256), over.Points[0]);
        r.Revert(28, 506); // text above grew by 300
        Assert.Equal(new StrokePoint(128, 606), over.Points[0]);
        Assert.Equal(4, over.Width);
        Assert.Equal(0, b.DisplayWidth);
    }

    [Theory]
    [InlineData(5, 80)]
    [InlineData(5000, 800)]
    public void WidthStaysWithinLimits(double asked, double got)
    {
        var b = PdfPage();
        new PictureResize(b, 800).Apply(asked);
        Assert.Equal(got, b.DisplayWidth);
    }

    [Fact]
    public void OnlyInkOnThePageCountsAsOnIt()
    {
        var b = PdfPage();
        Assert.True(PictureSize.IsOnPage(b, 700, 900));
        b.DisplayWidth = 400;
        Assert.False(PictureSize.IsOnPage(b, 700, 100));
        Assert.False(PictureSize.IsOnPage(b, 100, 900));
        Assert.False(PictureSize.IsOnPage(new Block { Type = BlockType.Ink }, 10, 10));
    }

    [Fact]
    public void SizeIsSavedOnlyAfterResizing()
    {
        var page = new Page { Title = "P", Blocks = { PdfPage(), PdfPage() } };
        page.Blocks[1].DisplayWidth = 412.5;
        var bytes = PageFile.Serialize(page);
        var loaded = PageFile.Deserialize(bytes);
        Assert.Equal(0, loaded.Blocks[0].DisplayWidth);
        Assert.Equal(412.5, loaded.Blocks[1].DisplayWidth);
        Assert.Equal(2, System.Text.Encoding.UTF8.GetString(bytes).Split("displayWidth").Length);
    }

    [Theory]
    [InlineData(BlockType.Ink, 0, 504)]     // full text width of a Letter page
    [InlineData(BlockType.Ink, 400, 252)]
    [InlineData(BlockType.Image, 0, 378)]   // 600 px wide
    [InlineData(BlockType.Image, 200, 126)]
    [InlineData(BlockType.Image, 772, 504)] // full width in the editor fills the export too
    public void PdfExportUsesTheSize(BlockType type, double displayWidth, double points)
    {
        using var t = new TempLibrary();
        var page = new Page
        {
            Title = "P",
            Blocks = { new Block { Type = type, ImagePath = t.Library.SaveAttachment(RedPng(600, 300), ".png"), ImageWidth = 600, ImageHeight = 300, Height = 400, DisplayWidth = displayWidth } },
        };
        var file = Path.Combine(t.Root, "p.pdf");
        new PdfExporter(t.Library).ExportPage(page, file);
        using var doc = PdfReader.Open(file, PdfDocumentOpenMode.Import);
        Assert.Equal(points, ImageWidth(ContentReader.ReadContent(doc.Pages[0])), 0);
    }

    /// <summary>Width in points of the first image drawn: the product of the x scales in force.</summary>
    private static double ImageWidth(CSequence content)
    {
        var stack = new Stack<double>();
        double scale = 1;
        foreach (var op in content.OfType<COperator>())
        {
            if (op.Name == "q") stack.Push(scale);
            else if (op.Name == "Q") scale = stack.Pop();
            else if (op.Name == "cm") scale *= op.Operands[0] switch { CReal r => r.Value, CInteger i => i.Value, _ => 1 };
            else if (op.Name == "Do") return Math.Abs(scale);
        }
        return 0;
    }

    [Fact]
    public void ThePreviewPictureUsesTheSize()
    {
        using var t = new TempLibrary();
        var rel = t.Library.SaveAttachment(RedPng(600, 300), ".png");
        int RedPixels(double width)
        {
            var page = new Page { Title = "P", Blocks = { new Block { Type = BlockType.Ink, ImagePath = rel, ImageWidth = 600, ImageHeight = 300, Height = 400, DisplayWidth = width } } };
            using var bmp = SKBitmap.Decode(PagePreview.Render(page, t.Library.ResolveAttachment));
            var n = 0;
            for (int y = 0; y < bmp.Height; y++)
                for (int x = 0; x < bmp.Width; x++)
                    if (bmp.GetPixel(x, y) is { Red: > 200, Green: < 60, Blue: < 60 }) n++;
            return n;
        }
        Assert.InRange(RedPixels(400) / (double)RedPixels(0), 0.23, 0.27);
    }
}
