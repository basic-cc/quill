using Quill.Core.Ink;
using Quill.Core.Model;
using SkiaSharp;

namespace Quill.Core.Import;

/// <summary>Which PDF pages in a note came in together, and blank pages added to them.</summary>
public static class PdfGroups
{
    public static bool IsPdfPage(Block b) => b.Type == BlockType.Ink && b.ImagePath is not null;

    /// <summary>A blank page to put below <paramref name="page"/>: same size, and part of the same PDF.</summary>
    public static Block NewBlankPage(Library library, Block page)
    {
        using var paper = new SKBitmap(200, Math.Clamp((int)Math.Round(200 * page.ImageHeight / Math.Max(1, page.ImageWidth)), 1, 4000));
        paper.Erase(SKColors.White);
        using var png = paper.Encode(SKEncodedImageFormat.Png, 100);
        return new Block
        {
            Type = BlockType.Ink,
            ImagePath = library.SaveAttachment(png.ToArray(), ".png"), ImageWidth = page.ImageWidth, ImageHeight = page.ImageHeight,
            DisplayWidth = page.DisplayWidth, Height = PdfPageSize.Height(page),
            PdfPath = page.PdfPath, PdfPage = page.PdfPage, PdfName = page.PdfName, PdfBlank = true,
        };
    }

    /// <summary>
    /// The PDF pages imported together with <paramref name="block"/> (itself included), in the note's order. Each import
    /// keeps its own copy of the PDF, so the same file added twice counts as two. Pages imported before Quill kept the
    /// PDF don't say where they came from: for those it's the run of such pages with nothing else in between.
    /// </summary>
    public static List<Block> SameImport(IReadOnlyList<Block> blocks, Block block)
    {
        if (block.PdfPath is not null) return blocks.Where(b => IsPdfPage(b) && b.PdfPath == block.PdfPath).ToList();
        var at = -1;
        for (int i = 0; i < blocks.Count; i++) if (ReferenceEquals(blocks[i], block) || blocks[i].Id == block.Id) at = i;
        if (at < 0) return [block];
        bool Unknown(int i) => i >= 0 && i < blocks.Count && IsPdfPage(blocks[i]) && blocks[i].PdfPath is null;
        int first = at, last = at;
        while (Unknown(first - 1)) first--;
        while (Unknown(last + 1)) last++;
        return blocks.Skip(first).Take(last - first + 1).ToList();
    }
}
