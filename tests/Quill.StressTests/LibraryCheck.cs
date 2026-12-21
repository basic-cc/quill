using Quill.Core;
using Quill.Core.Export;
using Quill.Core.Model;
using Quill.Core.Storage;

namespace Quill.StressTests;

/// <summary>Reads what Quill saved, straight from the .quillnote files (Quill may be running).</summary>
public static class LibraryProbe
{
    public static IEnumerable<(string Path, Page Page)> Pages(string dataDir)
    {
        if (!Directory.Exists(dataDir)) yield break;
        var hidden = Path.Combine(dataDir, Library.HiddenFolderName);
        foreach (var file in Directory.EnumerateFiles(dataDir, "*" + PageFile.Extension, SearchOption.AllDirectories))
        {
            if (file.StartsWith(hidden, StringComparison.OrdinalIgnoreCase)) continue;
            Page? page = null;
            for (var attempt = 0; attempt < 3 && page is null; attempt++)
            {
                try { page = PageFile.Deserialize(File.ReadAllBytes(file)); }
                catch { Thread.Sleep(150); /* being written */ }
            }
            if (page is not null) yield return (file, page);
        }
    }

    public static Page? FindPage(string dataDir, string title) =>
        Pages(dataDir).Select(p => p.Page).Where(p => p.Title == title).OrderByDescending(p => p.UpdatedAt).FirstOrDefault();

    /// <summary>Waits until the saved page with <paramref name="title"/> satisfies <paramref name="check"/>.</summary>
    public static Page? WaitForPage(string dataDir, string title, Func<Page, bool> check, TimeSpan timeout)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Page? last = null;
        while (sw.Elapsed < timeout)
        {
            last = FindPage(dataDir, title);
            if (last is not null && check(last)) return last;
            Thread.Sleep(400);
        }
        return last;
    }

    public static int InkStrokes(Page page) => page.Blocks.Where(b => b.Type == BlockType.Ink).Sum(b => b.Strokes.Count);
    public static int Annotations(Page page) => page.Annotations.Count;
    public static string AllText(Page page) => string.Join("\n", page.Blocks.Select(b => b.Text ?? ""));
}

/// <summary>After Quill has closed: every page opens, and every notebook exports to PDF and Markdown.</summary>
public static class LibraryCheck
{
    public static string Run(string dataDir, string exportDir)
    {
        using var library = new Library(dataDir, Path.Combine(dataDir, Library.HiddenFolderName, "cache"), legacyPath: dataDir);
        var store = library.Store;
        if (store.UnreadableFiles.Count > 0)
            throw new StressFailure($"{store.UnreadableFiles.Count} page file(s) couldn't be read, e.g. {store.UnreadableFiles[0]}");
        Directory.CreateDirectory(exportDir);
        var pdf = new PdfExporter(library);
        var md = new MarkdownExporter(library);
        int notebooks = 0, pages = 0, blocks = 0, strokes = 0;
        foreach (var nb in store.GetNotebooks())
        {
            notebooks++;
            foreach (var s in store.GetSections(nb.Id))
                foreach (var header in store.GetPages(s.Id))
                {
                    var page = store.LoadPage(header.Id) ?? throw new StressFailure($"Page \"{header.DisplayTitle}\" is listed but won't open.");
                    pages++;
                    blocks += page.Blocks.Count;
                    strokes += page.Annotations.Count + page.Blocks.Sum(b => b.Strokes.Count);
                }
            var file = Path.Combine(exportDir, MarkdownExporter.SafeFileName(nb.Title) + ".pdf");
            pdf.ExportNotebook(nb, file);
            if (new FileInfo(file).Length < 500) throw new StressFailure($"The PDF of \"{nb.Title}\" is nearly empty.");
            md.ExportNotebook(nb, Path.Combine(exportDir, "markdown"));
        }
        return $"{notebooks} notebook(s), {pages} page(s), {blocks} block(s), {strokes} stroke(s): all open, and export to PDF and Markdown.";
    }

    /// <summary>
    /// Adds a page with a picture (600 x 200) and two imported PDF pages with writing on them, while Quill is closed.
    /// The pages are short so all three fit on a screen.
    /// </summary>
    public static void AddPicturePage(string dataDir, string title)
    {
        using var library = new Library(dataDir, Path.Combine(dataDir, Library.HiddenFolderName, "cache"), legacyPath: dataDir);
        var section = library.Store.GetNotebooks().SelectMany(n => library.Store.GetSections(n.Id)).First();
        var page = library.Store.CreatePage(section.Id, title);
        page.Blocks.Clear();
        string Png(int w, int h, SkiaSharp.SKColor fill)
        {
            using var bmp = new SkiaSharp.SKBitmap(w, h);
            bmp.Erase(fill);
            using (var canvas = new SkiaSharp.SKCanvas(bmp))
            using (var ink = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColors.SteelBlue, StrokeWidth = 4, Style = SkiaSharp.SKPaintStyle.Stroke })
                for (var y = 20; y < h; y += 40) canvas.DrawLine(20, y, w - 20, y, ink);
            using var png = bmp.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            return library.SaveAttachment(png.ToArray(), ".png");
        }
        page.Blocks.Add(new Block { Type = BlockType.Image, ImagePath = Png(600, 200, SkiaSharp.SKColors.Beige), ImageWidth = 600, ImageHeight = 200 });
        for (var i = 0; i < 2; i++)
            page.Blocks.Add(new Block
            {
                Type = BlockType.Ink, ImagePath = Png(800, 240, SkiaSharp.SKColors.White), ImageWidth = 2400, ImageHeight = 720, Height = 240,
                Strokes = { new Stroke { Color = 0xFFC00000, Width = 4, Points = { new(400, 60), new(500, 160), new(600, 60) } } },
            });
        page.Blocks.Add(new Block { Type = BlockType.Paragraph, Text = "Text after the pictures" });
        library.Store.SavePage(page);
    }

    /// <summary>Sets Quill settings in the test notes folder while Quill is closed.</summary>
    public static void SetSettings(string dataDir, IReadOnlyDictionary<string, string> settings)
    {
        Directory.CreateDirectory(dataDir);
        using var library = new Library(dataDir, Path.Combine(dataDir, Library.HiddenFolderName, "cache"), legacyPath: dataDir);
        foreach (var (k, v) in settings) library.Store.SetSetting(k, v);
    }
}
