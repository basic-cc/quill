using Quill.Core.Model;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Quill.App.Services;

/// <summary>
/// Imports a PDF for annotation: each PDF page is rendered (with Windows' built-in PDF renderer) to an image and
/// becomes a drawing area with that image as its background, so you can write on top of it.
/// </summary>
public static class PdfImporter
{
    private const uint RenderWidth = 2400; // px; 3x the 800 DIP page column so pages stay sharp when zoomed in

    /// <summary>
    /// Imports <paramref name="pages"/> (0-based; all pages when null) of the PDF at <paramref name="path"/> as a new
    /// page in <paramref name="sectionId"/> and saves it.
    /// </summary>
    public static async Task<Page> ImportAsync(string path, string sectionId, IReadOnlyList<uint>? pages = null, IProgress<(int Done, int Total)>? progress = null)
    {
        var page = new Page
        {
            SectionId = sectionId,
            Title = Path.GetFileNameWithoutExtension(path),
            SortOrder = App.Library.Store.GetPages(sectionId).Select(p => p.SortOrder).DefaultIfEmpty(-1).Max() + 1,
        };
        foreach (var b in await RenderPagesAsync(path, pages, progress))
        {
            b.PageId = page.Id;
            page.Blocks.Add(b);
        }
        if (page.Blocks.Count == 0) page.Blocks.Add(new Block { PageId = page.Id, Type = BlockType.Paragraph });
        App.Library.Store.SavePage(page);
        return page;
    }

    /// <summary>
    /// Renders PDF pages into drawing-area blocks (page image as background), e.g. to add them to an existing note.
    /// <paramref name="pages"/> are 0-based indexes; null means every page.
    /// </summary>
    public static async Task<List<Block>> RenderPagesAsync(string path, IReadOnlyList<uint>? pages = null, IProgress<(int Done, int Total)>? progress = null)
    {
        var file = await StorageFile.GetFileFromPathAsync(path);
        var pdf = await PdfDocument.LoadFromFileAsync(file);
        var indexes = (pages ?? Enumerable.Range(0, (int)pdf.PageCount).Select(i => (uint)i).ToList())
            .Where(i => i < pdf.PageCount).ToList();
        var blocks = new List<Block>();
        for (int n = 0; n < indexes.Count; n++)
        {
            using var pdfPage = pdf.GetPage(indexes[n]);
            using var stream = new InMemoryRandomAccessStream();
            await pdfPage.RenderToStreamAsync(stream, new PdfPageRenderOptions
            {
                DestinationWidth = RenderWidth,
                BackgroundColor = Windows.UI.Color.FromArgb(255, 255, 255, 255),
            });
            var bytes = new byte[stream.Size];
            stream.Seek(0);
            using (var reader = new DataReader(stream))
            {
                await reader.LoadAsync((uint)stream.Size);
                reader.ReadBytes(bytes);
            }
            var rel = App.Library.SaveAttachment(bytes, ".png");
            var w = pdfPage.Size.Width;
            var h = pdfPage.Size.Height;
            blocks.Add(new Block
            {
                Type = BlockType.Ink,
                ImagePath = rel,
                ImageWidth = RenderWidth,
                ImageHeight = RenderWidth * h / Math.Max(1, w),
                Height = Core.Export.PageLayout.ContentWidth * h / Math.Max(1, w),
            });
            progress?.Report((n + 1, indexes.Count));
        }
        // Keep the PDF too: exports take the pages from it, so their text stays text. One copy per import.
        if (blocks.Count > 0)
        {
            var kept = await Task.Run(() => App.Library.ImportAttachment(path));
            for (int n = 0; n < blocks.Count; n++)
            {
                blocks[n].PdfPath = kept;
                blocks[n].PdfPage = (int)indexes[n];
                blocks[n].PdfName = Path.GetFileNameWithoutExtension(path);
            }
        }
        return blocks;
    }
}
