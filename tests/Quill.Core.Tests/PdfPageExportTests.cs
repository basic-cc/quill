using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Annotations;
using PdfSharp.Pdf.Content;
using PdfSharp.Pdf.Content.Objects;
using PdfSharp.Pdf.IO;
using Quill.Core.Export;
using Quill.Core.Import;
using Quill.Core.Model;
using Quill.Core.Storage;
using SkiaSharp;

namespace Quill.Core.Tests;

/// <summary>Exporting imported PDF pages: their text stays text, and the handwriting on them comes along.</summary>
public class PdfPageExportTests
{
    /// <summary>A PDF with one page of text per size; <paramref name="change"/> can turn, crop or mark them.</summary>
    internal static string MakePdf(string path, (double W, double H)[] sizes, Action<PdfPage, int>? change = null)
    {
        QuillFontResolver.EnsureRegistered();
        using var doc = new PdfDocument();
        var font = new XFont(QuillFontResolver.Sans, 20);
        for (int i = 0; i < sizes.Length; i++)
        {
            var p = doc.AddPage();
            p.Width = XUnit.FromPoint(sizes[i].W);
            p.Height = XUnit.FromPoint(sizes[i].H);
            using (var g = XGraphics.FromPdfPage(p))
            {
                g.DrawString($"Selectable page {i + 1}", font, XBrushes.Black, 80, 120);
                g.DrawRectangle(XBrushes.SeaGreen, sizes[i].W - 160, sizes[i].H - 140, 60, 40);
            }
            change?.Invoke(p, i);
        }
        doc.Save(path);
        return path;
    }

    /// <summary>The blocks importing <paramref name="pdf"/> makes (each page's picture is plain red here).</summary>
    internal static List<Block> Import(Library lib, string pdf, params (double W, double H)[] shown)
    {
        var kept = lib.ImportAttachment(pdf);
        return shown.Select((s, i) =>
        {
            using var bmp = new SKBitmap(240, (int)Math.Round(240 * s.H / s.W));
            bmp.Erase(SKColors.Red);
            using var png = bmp.Encode(SKEncodedImageFormat.Png, 100);
            return new Block
            {
                Type = BlockType.Ink, ImagePath = lib.SaveAttachment(png.ToArray(), ".png"), ImageWidth = 2400, ImageHeight = 2400 * s.H / s.W,
                Height = 800 * s.H / s.W, PdfPath = kept, PdfPage = i, PdfName = "Lecture",
            };
        }).ToList();
    }

    private static Stroke Line(float x1, float y1, float x2, float y2) =>
        new() { Color = 0xFF0000FF, Width = 4, Points = { new(x1, y1), new(x2, y2) } };

    /// <summary>What a page of an export draws: how many original pages (forms) and how many pictures.</summary>
    private static (int Forms, int Images) Drawn(PdfPage page)
    {
        int forms = 0, images = 0;
        if (page.Elements.GetDictionary("/Resources")?.Elements.GetDictionary("/XObject") is { } objects)
            foreach (var key in objects.Elements.Keys)
                switch (objects.Elements.GetDictionary(key)?.Elements.GetName("/Subtype"))
                {
                    case "/Form": forms++; break;
                    case "/Image": images++; break;
                }
        return (forms, images);
    }

    private static readonly (double, double) Letter = (612, 792), A4 = (595, 842);

    [Fact]
    public void ExportedPagesKeepTheirTextAndSize()
    {
        using var t = new TempLibrary();
        var blocks = Import(t.Library, MakePdf(Path.Combine(t.Root, "a.pdf"), [Letter, A4]), Letter, A4);
        blocks[0].Strokes.Add(Line(100, 100, 300, 300));
        var file = Path.Combine(t.Root, "out.pdf");
        new PdfExporter(t.Library).ExportPdfPages(new Page { Blocks = blocks }, blocks, file, "Lecture");
        using var doc = PdfReader.Open(file, PdfDocumentOpenMode.Import);
        Assert.Equal(2, doc.PageCount);
        Assert.Equal(612, doc.Pages[0].Width.Point, 0);
        Assert.Equal(792, doc.Pages[0].Height.Point, 0);
        Assert.Equal(842, doc.Pages[1].Height.Point, 0);
        Assert.Equal((1, 0), Drawn(doc.Pages[0]));
        Assert.Equal((1, 0), Drawn(doc.Pages[1]));
    }

    /// <summary>Where the original page (its whole sheet) ends up on an exported page, in points from the bottom left.</summary>
    private static XRect Placed(PdfPage page)
    {
        var form = page.Elements.GetDictionary("/Resources")!.Elements.GetDictionary("/XObject")!.Elements.Values
            .Select(v => (v as PdfSharp.Pdf.Advanced.PdfReference)?.Value as PdfDictionary).First(d => d?.Elements.GetName("/Subtype") == "/Form")!;
        var m = form.Elements.ContainsKey("/Matrix") ? form.Elements.GetMatrix("/Matrix") : XMatrix.Identity;
        var now = XMatrix.Identity;
        var saved = new Stack<XMatrix>();
        foreach (var op in ContentReader.ReadContent(page).OfType<COperator>())
        {
            if (op.Name == "q") saved.Push(now);
            else if (op.Name == "Q") now = saved.Pop();
            else if (op.Name == "cm")
            {
                var v = op.Operands.Select(o => o is CReal r ? r.Value : ((CInteger)o).Value).ToArray();
                now.Prepend(new XMatrix(v[0], v[1], v[2], v[3], v[4], v[5]));
            }
            else if (op.Name == "Do") break;
        }
        m.Append(now);
        var box = form.Elements.GetRectangle("/BBox");
        return new XRect(m.Transform(new XPoint(box.X1, box.Y1)), m.Transform(new XPoint(box.X2, box.Y2)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void TurnedAndCroppedPagesLandWhereTheyShould(int turn)
    {
        using var t = new TempLibrary();
        // Visible: 390 x 520 of a 500 x 700 sheet, with 60 cut off at the left, 50 right, 80 at the bottom, 100 at the top.
        var pdf = MakePdf(Path.Combine(t.Root, "a.pdf"), [(500, 700)], (p, _) =>
        {
            p.CropBox = new PdfRectangle(new XPoint(60, 80), new XPoint(450, 600));
            p.Elements.SetInteger("/Rotate", turn);
        });
        var side = turn % 180 != 0;
        var blocks = Import(t.Library, pdf, side ? (520, 390) : (390, 520));
        var file = Path.Combine(t.Root, "out.pdf");
        new PdfExporter(t.Library).ExportPdfPages(new Page { Blocks = blocks }, blocks, file, "x");
        using var doc = PdfReader.Open(file, PdfDocumentOpenMode.Import);
        var (left, bottom) = turn switch { 90 => (80, 50), 180 => (50, 100), 270 => (100, 60), _ => (60, 80) };
        var r = Placed(doc.Pages[0]);
        Assert.Equal(-left, r.X, 0);
        Assert.Equal(-bottom, r.Y, 0);
        Assert.Equal(side ? 700 : 500, r.Width, 0);
        Assert.Equal(side ? 500 : 700, r.Height, 0);
    }

    [Fact]
    public void WholeNoteExportKeepsPdfTextAndOnePagePerPdfPage()
    {
        using var t = new TempLibrary();
        var blocks = Import(t.Library, MakePdf(Path.Combine(t.Root, "a.pdf"), [A4, A4]), A4, A4);
        var file = Path.Combine(t.Root, "out.pdf");
        new PdfExporter(t.Library).ExportPage(new Page { Title = "Note", Blocks = blocks }, file);
        using var doc = PdfReader.Open(file, PdfDocumentOpenMode.Import);
        // The title page, then each A4 page whole (it used to be cut across two).
        Assert.Equal(new[] { (0, 0), (1, 0), (1, 0) }, Enumerable.Range(0, doc.PageCount).Select(i => Drawn(doc.Pages[i])));
    }

    [Fact]
    public void ThePageGrowsForInkBesideAndBelowIt()
    {
        using var t = new TempLibrary();
        var blocks = Import(t.Library, MakePdf(Path.Combine(t.Root, "a.pdf"), [(400, 400)]), (400, 400));
        blocks[0].Strokes.Add(Line(100, 900, 300, 996)); // the page is 800 tall
        var page = new Page { Blocks = blocks, Annotations = { Line(-96, 200, 50, 210) } };
        blocks[0].Layout = new EditorSlot(100, 1008);
        var file = Path.Combine(t.Root, "out.pdf");
        new PdfExporter(t.Library).ExportPdfPages(page, blocks, file, "x");
        using var doc = PdfReader.Open(file, PdfDocumentOpenMode.Import);
        Assert.Equal(400 + (96 + 4 + 8) / 2.0, doc.Pages[0].Width.Point, 0);
        Assert.Equal((996 + 4 + 8) / 2.0, doc.Pages[0].Height.Point, 0);
    }

    [Fact]
    public void OnlyInkOverTheExportedPagesIsIncluded()
    {
        using var t = new TempLibrary();
        var blocks = Import(t.Library, MakePdf(Path.Combine(t.Root, "a.pdf"), [(400, 400), (400, 400)]), (400, 400), (400, 400));
        blocks[0].Layout = new EditorSlot(100, 808);
        blocks[1].Layout = new EditorSlot(908, 808);
        // Runs off the left edge of the second page, which would widen the first one if it were drawn there.
        var page = new Page { Blocks = blocks, Annotations = { Line(-96, 1200, 50, 1210) } };
        double Width(Block b)
        {
            var file = Path.Combine(t.Root, b.PdfPage + ".pdf");
            new PdfExporter(t.Library).ExportPdfPages(page, [b], file, "x");
            using var doc = PdfReader.Open(file, PdfDocumentOpenMode.Import);
            return doc.Pages[0].Width.Point;
        }
        Assert.Equal(400, Width(blocks[0]), 0);
        Assert.True(Width(blocks[1]) > 440);
    }

    [Fact]
    public void FormFieldsAndCommentsKeepThePictureOnTopOfTheText()
    {
        using var t = new TempLibrary();
        var pdf = MakePdf(Path.Combine(t.Root, "a.pdf"), [Letter], (p, _) =>
            p.Annotations.Add(new PdfTextAnnotation { Contents = "note", Rectangle = new PdfRectangle(new XRect(50, 50, 20, 20)) }));
        var blocks = Import(t.Library, pdf, Letter);
        var file = Path.Combine(t.Root, "out.pdf");
        new PdfExporter(t.Library).ExportPdfPages(new Page { Blocks = blocks }, blocks, file, "x");
        using var doc = PdfReader.Open(file, PdfDocumentOpenMode.Import);
        Assert.Equal((1, 1), Drawn(doc.Pages[0]));
    }

    [Theory]
    [InlineData(null)]          // imported before the PDF was kept
    [InlineData("missing.pdf")]
    [InlineData("damaged")]
    public void WithoutTheOriginalThePictureIsUsed(string? kept)
    {
        using var t = new TempLibrary();
        var blocks = Import(t.Library, MakePdf(Path.Combine(t.Root, "a.pdf"), [Letter]), Letter);
        blocks[0].PdfPath = kept == "damaged" ? t.Library.SaveAttachment("not a pdf"u8.ToArray(), ".pdf") : kept;
        foreach (var whole in new[] { true, false })
        {
            var file = Path.Combine(t.Root, $"{whole}.pdf");
            var page = new Page { Title = "Note", Blocks = blocks };
            if (whole) new PdfExporter(t.Library).ExportPage(page, file);
            else new PdfExporter(t.Library).ExportPdfPages(page, blocks, file, "x");
            using var doc = PdfReader.Open(file, PdfDocumentOpenMode.Import);
            Assert.Equal((0, 1), Drawn(doc.Pages[doc.PageCount - 1]));
        }
    }

    [Fact]
    public void PagesAreGroupedByImport()
    {
        static Block Pdf(string? path) => new() { Type = BlockType.Ink, ImagePath = "x.png", PdfPath = path };
        var text = new Block();
        List<Block> note = [Pdf("a"), Pdf("a"), Pdf("b"), text, Pdf("a"), Pdf(null), Pdf(null), new Block { Type = BlockType.Ink }, Pdf(null)];
        Assert.Equal([note[0], note[1], note[4]], PdfGroups.SameImport(note, note[1]));
        Assert.Equal([note[2]], PdfGroups.SameImport(note, note[2]));
        Assert.Equal([note[5], note[6]], PdfGroups.SameImport(note, note[6]));
        Assert.Equal([note[8]], PdfGroups.SameImport(note, note[8]));
    }

    [Fact]
    public void WhereAPageCameFromIsSaved()
    {
        var page = new Page { Blocks = { new Block { Type = BlockType.Ink, ImagePath = "x.png", PdfPath = "a.pdf", PdfPage = 6, PdfName = "Lecture" }, new Block { Type = BlockType.Ink } } };
        var loaded = PageFile.Deserialize(PageFile.Serialize(page));
        Assert.Equal(("a.pdf", 6, "Lecture"), (loaded.Blocks[0].PdfPath, loaded.Blocks[0].PdfPage, loaded.Blocks[0].PdfName));
        Assert.Null(loaded.Blocks[1].PdfPath);
    }
}
