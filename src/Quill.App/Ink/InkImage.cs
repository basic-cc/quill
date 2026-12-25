using System.Numerics;
using Microsoft.Graphics.Canvas;
using Quill.Core.Export;
using Quill.Core.Ink;
using Quill.Core.Model;
using Windows.Foundation;
using Windows.Storage.Streams;

namespace Quill.App.Ink;

/// <summary>
/// Renders a drawing area to a bitmap with Win2D: the ink in its stored "paper" colours (black ink stays black even
/// in dark mode, like the PDF export), over the PDF page behind it if there is one. Used by "Export drawing as
/// PNG/JPEG" and by Markdown export.
/// </summary>
public static class InkImage
{
    /// <summary>Pixels per inch of exported images (2x the 96 DPI the page is laid out at).</summary>
    public const float Dpi = 192;

    /// <summary>
    /// Renders <paramref name="block"/>. With a PDF page behind: the whole page. Otherwise just the ink, with a small
    /// margin. <paramref name="background"/> fills the rest (transparent for PNG, white for JPEG and Markdown).
    /// </summary>
    public static async Task<CanvasRenderTarget> RenderAsync(Block block, Windows.UI.Color background)
    {
        var bgPath = block.ImagePath is null ? null : App.Library.ResolveAttachment(block.ImagePath);
        var hasBg = bgPath is not null && File.Exists(bgPath);
        double bgLeft = PdfPageSize.Left(block), bgWidth = PdfPageSize.Width(block), bgHeight = PdfPageSize.Height(block);

        RectF crop;
        if (hasBg || block.Strokes.Count == 0)
        {
            // A PDF page made smaller: leave out the empty space beside it, but not notes written there.
            double left = hasBg ? bgLeft : 0, right = hasBg ? bgLeft + bgWidth : PageLayout.ContentWidth;
            if (hasBg && block.Strokes.Count > 0)
            {
                var ink = InkGeometry.Bounds(block.Strokes);
                left = Math.Clamp(ink.X - 8, 0, left);
                right = Math.Clamp(ink.Right + 8, right, PageLayout.ContentWidth);
            }
            crop = new RectF((float)left, 0, (float)(right - left), (float)Math.Max(block.Height, bgHeight));
        }
        else
        {
            var b = InkGeometry.Bounds(block.Strokes).Inflate(16);
            crop = new RectF(Math.Max(0, b.X), Math.Max(0, b.Y), b.Width, b.Height);
        }

        var device = CanvasDevice.GetSharedDevice();
        var target = new CanvasRenderTarget(device, Math.Max(1, crop.Width), Math.Max(1, crop.Height), Dpi);
        try
        {
            using var ds = target.CreateDrawingSession();
            ds.Clear(background);
            ds.Transform = Matrix3x2.CreateTranslation(-crop.X, -crop.Y);
            if (hasBg)
            {
                using var bmp = await CanvasBitmap.LoadAsync(device, bgPath!);
                ds.DrawImage(bmp, new Rect(bgLeft, 0, bgWidth, bgHeight));
            }
            InkRenderer.DrawStrokes(ds, block.Strokes, adaptive: false);
        }
        catch
        {
            target.Dispose();
            throw;
        }
        return target;
    }

    /// <summary>
    /// PNG bytes of a drawing area on a white background, so dark ink stays readable in viewers with a dark theme.
    /// Blocks the calling thread: call it from a background thread (Markdown export runs on one).
    /// </summary>
    public static byte[]? RenderPngForExport(Block block)
    {
        try
        {
            return Task.Run(async () =>
            {
                using var target = await RenderAsync(block, Microsoft.UI.Colors.White);
                using var stream = new InMemoryRandomAccessStream();
                await target.SaveAsync(stream, CanvasBitmapFileFormat.Png);
                var bytes = new byte[stream.Size];
                using var reader = new DataReader(stream.GetInputStreamAt(0));
                await reader.LoadAsync((uint)stream.Size);
                reader.ReadBytes(bytes);
                return bytes;
            }).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            // Markdown export falls back to SVG for this drawing.
            App.Log("Drawing render for Markdown export failed: " + ex);
            return null;
        }
    }
}
