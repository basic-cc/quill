using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using Quill.Core.Model;

namespace Quill.Core.Export;

/// <summary>
/// Draws the PDF pages behind drawing areas into an export. The original page goes in as it was (text stays text, so
/// it can be selected and searched) when the note kept its PDF (<see cref="Block.PdfPath"/>); otherwise the picture
/// of the page does. Keeps the PDFs it reads open until it's disposed.
/// </summary>
internal sealed class PdfPageSource : IDisposable
{
    private sealed record Original(PdfDocument Document, XPdfForm Form);

    private readonly Library _library;
    private readonly Dictionary<string, Original?> _originals = new();

    public PdfPageSource(Library library) => _library = library;

    /// <summary>Height over width of the page behind a block, or 0 if it has none.</summary>
    public double Aspect(Block b)
    {
        if (b.ImagePath is null) return 0;
        if (b.ImageWidth > 0 && b.ImageHeight > 0) return b.ImageHeight / b.ImageWidth;
        var path = _library.ResolveAttachment(b.ImagePath);
        if (!File.Exists(path)) return 0;
        using var img = XImage.FromFile(path);
        return (double)img.PixelHeight / Math.Max(1, img.PixelWidth);
    }

    /// <summary>Width in points of the original page as people see it (cropped and turned), or null without one.</summary>
    public double? PointWidth(Block b)
    {
        try { return Visible(b) is { } v ? v.Width : null; }
        catch (Exception) { return null; }
    }

    /// <summary>Draws the page behind <paramref name="b"/> into <paramref name="box"/>.</summary>
    public void Draw(XGraphics g, Block b, XRect box)
    {
        if (b.PdfBlank) return; // the paper is white already
        if (!DrawOriginal(g, b, box)) DrawPicture(g, b, box);
    }

    /// <summary>Returns false if the picture has to be drawn (too, for pages with form fields or comments).</summary>
    private bool DrawOriginal(XGraphics g, Block b, XRect box)
    {
        var state = g.Save();
        try
        {
            if (Visible(b) is not { } v || Open(b) is not { } original) return false;
            // The picture was made by Windows. If it has another shape, the ink on it wouldn't line up with this page.
            var aspect = Aspect(b);
            if (aspect > 0 && Math.Abs(v.Height / v.Width / aspect - 1) > 0.02) return false;
            var scale = box.Width / v.Width;
            g.IntersectClip(box);
            original.Form.PageIndex = b.PdfPage;
            // PDFsharp turns a page that lies on its side but still measures it upright, from the bottom left corner. So
            // give it the upright size, placed so that the bottom of the turned sheet ends up where it should.
            var (w, h) = v.OnItsSide ? (v.MediaHeight, v.MediaWidth) : (v.MediaWidth, v.MediaHeight);
            var bottom = box.Y + (v.MediaHeight - v.Top) * scale;
            g.DrawImage(original.Form, box.X - v.Left * scale, bottom - h * scale, w * scale, h * scale);
            // Filled-in form fields, comments and highlights aren't part of the page's own content, so they'd be
            // missing: put the picture on top. The text underneath can still be selected.
            return !HasMarkup(original.Document.Pages[b.PdfPage]);
        }
        catch (Exception)
        {
            return false; // a PDF this library can't read: the picture still shows the page
        }
        finally { g.Restore(state); }
    }

    private void DrawPicture(XGraphics g, Block b, XRect box)
    {
        if (b.ImagePath is null) return;
        var path = _library.ResolveAttachment(b.ImagePath);
        if (!File.Exists(path)) return;
        using var img = XImage.FromFile(path);
        g.DrawImage(img, box);
    }

    private Original? Open(Block b)
    {
        if (b.PdfPath is null) return null;
        if (_originals.TryGetValue(b.PdfPath, out var known)) return known;
        Original? opened = null;
        try
        {
            var path = _library.ResolveAttachment(b.PdfPath);
            if (File.Exists(path)) opened = new Original(PdfReader.Open(path, PdfDocumentOpenMode.Import), XPdfForm.FromFile(path));
        }
        catch (Exception) { /* locked with a password, or damaged */ }
        return _originals[b.PdfPath] = opened;
    }

    /// <summary>The part of a page people see, in points from the top left of the whole (turned) sheet.</summary>
    private readonly record struct View(double Left, double Top, double Width, double Height, double MediaWidth, double MediaHeight, bool OnItsSide = false);

    private View? Visible(Block b)
    {
        if (Open(b) is not { } original || b.PdfPage < 0 || b.PdfPage >= original.Document.PageCount) return null;
        var page = original.Document.Pages[b.PdfPage];
        var media = Normal(page.MediaBox);
        var crop = page.Elements.ContainsKey("/CropBox") ? Normal(page.CropBox) : media;
        crop.Intersect(media);
        if (crop.IsEmpty || crop.Width < 1 || crop.Height < 1) crop = media;
        if (media.Width < 1 || media.Height < 1) return null;
        // In PDF coordinates (y up): how far the visible part is from each side of the sheet.
        double left = crop.Left - media.Left, right = media.Right - crop.Right;
        double below = crop.Top - media.Top, above = media.Bottom - crop.Bottom;
        return (((page.Rotate % 360) + 360) % 360) switch
        {
            90 => new View(below, left, crop.Height, crop.Width, media.Height, media.Width, true),
            180 => new View(right, below, crop.Width, crop.Height, media.Width, media.Height),
            270 => new View(above, right, crop.Height, crop.Width, media.Height, media.Width, true),
            _ => new View(left, above, crop.Width, crop.Height, media.Width, media.Height),
        };
    }

    private static XRect Normal(PdfRectangle r) =>
        new(new XPoint(Math.Min(r.X1, r.X2), Math.Min(r.Y1, r.Y2)), new XPoint(Math.Max(r.X1, r.X2), Math.Max(r.Y1, r.Y2)));

    /// <summary>True if the page has annotations that show something (anything but links and pop-ups).</summary>
    private static bool HasMarkup(PdfPage page)
    {
        if (page.Elements.GetArray("/Annots") is not { } annots) return false;
        for (int i = 0; i < annots.Elements.Count; i++)
            if (annots.Elements.GetDictionary(i)?.Elements.GetName("/Subtype") is not ("/Link" or "/Popup" or null)) return true;
        return false;
    }

    public void Dispose()
    {
        foreach (var o in _originals.Values)
        {
            o?.Form.Dispose();
            o?.Document.Dispose();
        }
        _originals.Clear();
    }
}
