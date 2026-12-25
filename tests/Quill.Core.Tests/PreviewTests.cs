using System.Text;
using Quill.Core.Export;
using Quill.Core.Model;
using Quill.Core.Storage;
using SkiaSharp;

namespace Quill.Core.Tests;

public class PreviewTests
{
    private static readonly byte[] PngMagic = { 0x89, (byte)'P', (byte)'N', (byte)'G' };

    private static Page SavePage(Library lib, bool previews = true)
    {
        lib.Store.WritePreviews = previews;
        var nb = lib.Store.CreateNotebook("School");
        var sec = lib.Store.CreateSection(nb.Id, "Physics");
        var page = lib.Store.CreatePage(sec.Id, "Kinematics");
        page.Blocks.Clear();
        page.Blocks.Add(new Block { Type = BlockType.Heading1, Text = "Velocity" });
        page.Blocks.Add(new Block { Type = BlockType.Paragraph, Text = "Velocity is \"displacement\" over time. " + new string('x', 300) });
        page.Blocks.Add(new Block { Type = BlockType.Checklist, Text = "Do problem set", Checked = true });
        page.Blocks.Add(new Block { Type = BlockType.Math, Text = @"v = \frac{dx}{dt}" });
        page.Blocks.Add(new Block { Type = BlockType.Image, ImagePath = "missing.png", ImageWidth = 300, ImageHeight = 200 });
        page.Blocks.Add(new Block
        {
            Type = BlockType.Ink, Height = 300,
            Strokes = { new Stroke { Color = 0xFF0000FF, Width = 6, Points = { new(10, 10, 0.4f), new(400, 200, 0.8f), new(780, 40, 0.6f) } } },
        });
        lib.Store.SavePage(page);
        return page;
    }

    [Fact]
    public void SavedPagesCarryAPngPreview()
    {
        using var t = new TempLibrary();
        var page = SavePage(t.Library);
        var file = t.Library.Store.GetPath(page.Id)!;
        var bytes = File.ReadAllBytes(file);
        Assert.True(PageFile.HasPreview(bytes));

        var loaded = t.Library.Store.LoadPage(page.Id)!;
        Assert.NotNull(loaded.Preview);
        Assert.Equal(PngMagic, loaded.Preview![..4]);

        using var bmp = SKBitmap.Decode(loaded.Preview);
        Assert.Equal(PagePreview.Width, bmp.Width);
        Assert.Equal(PagePreview.Height, bmp.Height);
        // Something was drawn: dark text near the top, blue ink further down.
        Assert.Contains(Pixels(bmp), c => c.Red < 80 && c.Green < 80 && c.Blue < 80);
        Assert.Contains(Pixels(bmp), c => c.Blue > 200 && c.Red < 60 && c.Green < 60);
    }

    [Fact]
    public void PreviewSitsNearTheStartWithoutEscapes()
    {
        // The Explorer handler (src/Quill.Shell) finds "preview": "<base64>" with a plain text search.
        using var t = new TempLibrary();
        var page = SavePage(t.Library);
        var text = File.ReadAllText(t.Library.Store.GetPath(page.Id)!, Encoding.UTF8);
        var key = text.IndexOf("\"preview\": \"", StringComparison.Ordinal);
        Assert.InRange(key, 0, 1024);
        Assert.True(key < text.IndexOf("\"annotations\"", StringComparison.Ordinal));
        var start = key + "\"preview\": \"".Length;
        var end = text.IndexOf('"', start);
        var b64 = text[start..end];
        Assert.DoesNotContain('\\', b64);
        Assert.Equal(PngMagic, Convert.FromBase64String(b64)[..4]);
    }

    [Fact]
    public void BackfillAddsPreviewsAndKeepsModifiedTime()
    {
        using var t = new TempLibrary();
        var page = SavePage(t.Library, previews: false);
        var file = t.Library.Store.GetPath(page.Id)!;
        Assert.False(PageFile.HasPreview(File.ReadAllBytes(file)));
        var old = new DateTime(2021, 3, 4, 5, 6, 7, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(file, old);

        t.Library.Store.WritePreviews = true;
        Assert.True(t.Library.Store.AddMissingPreviews() >= 1);
        Assert.True(PageFile.HasPreview(File.ReadAllBytes(file)));
        Assert.Equal(old, File.GetLastWriteTimeUtc(file));

        var loaded = t.Library.Store.LoadPage(page.Id)!;
        Assert.Equal(6, loaded.Blocks.Count);
        Assert.Equal("Velocity", loaded.Blocks[0].Text);
        Assert.Equal(0, t.Library.Store.AddMissingPreviews());
    }

    [Fact]
    public void PreviewSurvivesALoadAndResaveWithPreviewsOff()
    {
        using var t = new TempLibrary();
        var page = SavePage(t.Library);
        t.Library.Store.WritePreviews = false;
        var loaded = t.Library.Store.LoadPage(page.Id)!;
        t.Library.Store.SavePage(loaded);
        Assert.True(PageFile.HasPreview(File.ReadAllBytes(t.Library.Store.GetPath(page.Id)!)));
    }

    [Fact]
    public void GetPreviewReturnsTheStoredPicture()
    {
        using var t = new TempLibrary();
        var page = SavePage(t.Library);
        var stored = PageFile.Deserialize(File.ReadAllBytes(t.Library.Store.GetPath(page.Id)!)).Preview;
        Assert.Equal(stored, t.Library.Store.GetPreview(page.Id));
        Assert.Null(t.Library.Store.GetPreview("no-such-page"));
    }

    [Fact]
    public void GetPreviewDrawsAPictureForNotesWithoutOne()
    {
        using var t = new TempLibrary();
        var page = SavePage(t.Library, previews: false);
        var file = t.Library.Store.GetPath(page.Id)!;
        var before = File.ReadAllBytes(file);
        Assert.Equal(PngMagic, t.Library.Store.GetPreview(page.Id)![..4]);
        Assert.Equal(before, File.ReadAllBytes(file)); // looking never changes the note

        // A blank page gets one too.
        t.Library.Store.WritePreviews = true;
        var blank = t.Library.Store.CreatePage(page.SectionId);
        Assert.Equal(PngMagic, t.Library.Store.GetPreview(blank.Id)![..4]);
    }

    [Theory]
    [InlineData("{ \"preview\": \"AQID\", \"blocks\": [] }", new byte[] { 1, 2, 3 })]
    [InlineData("{ \"preview\":\"AQI=\" }", new byte[] { 1, 2 })]
    [InlineData("{ \"preview\": \"AQID", null)]
    [InlineData("{ \"preview\": \"not base64!\" }", null)]
    [InlineData("{ \"preview\": \"\" }", null)]
    [InlineData("{ \"id\": \"x\" }", null)]
    [InlineData("", null)]
    public void ReadPreviewFindsOnlyAWholePicture(string json, byte[]? expected) =>
        Assert.Equal(expected, PageFile.ReadPreview(new MemoryStream(Encoding.UTF8.GetBytes(json))));

    [Fact]
    public void PreviewChangedFollowsSavesAndBackgroundRefreshes()
    {
        using var t = new TempLibrary();
        var page = SavePage(t.Library);
        var changed = new List<string>();
        t.Library.Store.PreviewChanged += changed.Add;
        t.Library.Store.SavePage(page, touch: true, preview: false);
        Assert.Empty(changed);
        Assert.True(t.Library.Store.RefreshPreview(page.Id));
        t.Library.Store.SavePage(page);
        Assert.Equal(new[] { page.Id, page.Id }, changed);
    }

    [Fact]
    public void QuickSavesKeepTheOldPreviewAndABackgroundRefreshRedrawsIt()
    {
        using var t = new TempLibrary();
        var store = t.Library.Store;
        var page = SavePage(t.Library);
        var file = store.GetPath(page.Id)!;
        var first = PageFile.Deserialize(File.ReadAllBytes(file)).Preview!;
        Assert.Empty(store.StalePreviews());

        // An editor save while writing: no new picture, the old one stays in the file, and the page is marked stale.
        page.Blocks[0].Text = "Acceleration";
        store.SavePage(page, touch: true, preview: false);
        Assert.Equal(first, PageFile.Deserialize(File.ReadAllBytes(file)).Preview);
        Assert.Equal(new[] { page.Id }, store.StalePreviews());

        var old = new DateTime(2022, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(file, old);
        Assert.True(store.RefreshPreview(page.Id));
        var refreshed = PageFile.Deserialize(File.ReadAllBytes(file));
        Assert.NotEqual(first, refreshed.Preview);
        Assert.Equal("Acceleration", refreshed.Blocks[0].Text);
        Assert.Equal(old, File.GetLastWriteTimeUtc(file));
        Assert.Empty(store.StalePreviews());
        Assert.False(store.RefreshPreview(page.Id)); // nothing left to do

        // The editor's page object still holds the first picture; its next quick save must not put that back.
        page.Blocks[1].Text = "More notes";
        store.SavePage(page, touch: true, preview: false);
        Assert.Equal(refreshed.Preview, PageFile.Deserialize(File.ReadAllBytes(file)).Preview);
    }

    [Fact]
    public void RendersEmptyAndLongPages()
    {
        Assert.Equal(PngMagic, PagePreview.Render(new Page())[..4]);
        var big = new Page { Title = new string('T', 500) };
        for (int i = 0; i < 300; i++) big.Blocks.Add(new Block { Type = (BlockType)(i % 13), Text = "Line " + i, Indent = i % 9 });
        Assert.Equal(PngMagic, PagePreview.Render(big)[..4]);
    }

    private static IEnumerable<SKColor> Pixels(SKBitmap bmp)
    {
        for (int y = 0; y < bmp.Height; y += 2)
            for (int x = 0; x < bmp.Width; x += 2)
                yield return bmp.GetPixel(x, y);
    }
}
