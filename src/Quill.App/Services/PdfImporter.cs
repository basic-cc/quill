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
    private const uint RenderWidth = 1600; // px; 2x the 800 DIP page column for crisp output

    public static async Task<Page> ImportAsync(string path, string sectionId, IProgress<(int Done, int Total)>? progress = null)
    {
        var file = await StorageFile.GetFileFromPathAsync(path);
        var pdf = await PdfDocument.LoadFromFileAsync(file);
        var page = new Page
        {
            SectionId = sectionId,
            Title = Path.GetFileNameWithoutExtension(path),
            SortOrder = App.Library.Store.GetPages(sectionId).Select(p => p.SortOrder).DefaultIfEmpty(-1).Max() + 1,
        };

        for (uint i = 0; i < pdf.PageCount; i++)
        {
            using var pdfPage = pdf.GetPage(i);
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
            var displayHeight = Core.Export.PageLayout.ContentWidth * h / Math.Max(1, w);
            page.Blocks.Add(new Block
            {
                PageId = page.Id,
                Type = BlockType.Ink,
                ImagePath = rel,
                ImageWidth = RenderWidth,
                ImageHeight = RenderWidth * h / Math.Max(1, w),
                Height = displayHeight,
            });
            progress?.Report(((int)i + 1, (int)pdf.PageCount));
        }
        if (page.Blocks.Count == 0) page.Blocks.Add(new Block { PageId = page.Id, Type = BlockType.Paragraph });
        App.Library.Store.SavePage(page);
        return page;
    }
}
