using Quill.Core.Ink;
using Quill.Core.Model;
using Quill.Core.Text;
using SkiaSharp;

namespace Quill.Core.Export;

/// <summary>
/// Draws the top of a page (title, text, ink, images, equations) as a small PNG. It is stored in the
/// <c>.quillnote</c> file so File Explorer can show it as the file's thumbnail and in the preview pane
/// (see <c>src/Quill.Shell</c>), without having to understand the page format.
/// </summary>
public static class PagePreview
{
    /// <summary>Preview size in pixels: a US Letter shaped sheet.</summary>
    public const int Width = 480, Height = 621;

    // Layout in pixels. Font sizes are a little larger than on paper so text is still readable at thumbnail size.
    private const float Margin = 34, ContentW = Width - 2 * Margin, Bottom = Height - 18;
    private static readonly float InkScale = ContentW / (float)PageLayout.ContentWidth;

    private static readonly SKColor Ink = new(0xFF1F1F1F), Muted = new(0xFF707070), Rule = new(0xFFD0D0D0);

    /// <summary>Renders <paramref name="page"/> to PNG bytes.</summary>
    /// <param name="resolveAttachment">Maps an image block's relative path to a file, or null to skip images.</param>
    public static byte[] Render(Page page, Func<string, string>? resolveAttachment = null)
    {
        using var surface = SKSurface.Create(new SKImageInfo(Width, Height, SKColorType.Rgba8888, SKAlphaType.Premul))
            ?? throw new InvalidOperationException("Couldn't create a drawing surface.");
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        new Painter(canvas, resolveAttachment).Draw(page);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private sealed class Painter
    {
        private readonly SKCanvas _c;
        private readonly Func<string, string>? _resolve;
        private float _y = Margin - 6;

        private static readonly SKTypeface Sans = Face("Segoe UI", SKFontStyle.Normal);
        private static readonly SKTypeface SansBold = Face("Segoe UI", SKFontStyle.Bold);
        private static readonly SKTypeface SansSemibold = Face("Segoe UI", new SKFontStyle(SKFontStyleWeight.SemiBold, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright));
        private static readonly SKTypeface SansItalic = Face("Segoe UI", SKFontStyle.Italic);
        private static readonly SKTypeface Mono = Face("Consolas", SKFontStyle.Normal);

        public Painter(SKCanvas canvas, Func<string, string>? resolve)
        {
            _c = canvas;
            _resolve = resolve;
        }

        private bool Full => _y >= Bottom;

        public void Draw(Page page)
        {
            Text(page.DisplayTitle, SansBold, 26, Ink, Margin, ContentW, 1.15f, maxLines: 2);
            Text(page.UpdatedAt.ToLocalTime().ToString("dddd, MMMM d, yyyy"), Sans, 11, Muted, Margin, ContentW, 1.3f, maxLines: 1);
            _y += 14;

            int number = 0;
            var blocksStart = _y;
            var spans = new List<(float Start, float End)>(page.Blocks.Count);
            foreach (var b in page.Blocks)
            {
                if (Full) break;
                number = b.Type == BlockType.Numbered ? number + 1 : 0;
                var start = _y;
                try { Block(b, number); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
                {
                    // One broken image or equation shouldn't cost the whole preview.
                }
                spans.Add((start, _y));
            }
            InkOverText(page, spans, blocksStart);
        }

        /// <summary>Draws write-over-text ink over the blocks it was written on (see <see cref="OverTextInk"/>).</summary>
        private void InkOverText(Page page, List<(float Start, float End)> spans, float blocksStart)
        {
            if (page.Annotations.Count == 0) return;
            var heights = page.Blocks.Select((_, i) => i < spans.Count ? (double)(spans[i].End - spans[i].Start) : 0).ToList();
            var slots = OverTextInk.EditorSlots(page, heights, InkScale);
            foreach (var (stroke, anchor) in OverTextInk.Place(page, slots))
            {
                double middle;
                if (anchor.Block < 0)
                    middle = blocksStart + (OverTextInk.MiddleY(stroke) - OverTextInk.EstimatedBlocksTop) * InkScale;
                else if (anchor.Block < spans.Count)
                {
                    var (start, end) = spans[anchor.Block];
                    middle = start + (end - start) * anchor.Fraction + anchor.Beyond * InkScale;
                }
                else continue; // its block is below the bottom of the preview
                _c.Save();
                _c.Translate(Margin, (float)(middle - OverTextInk.MiddleY(stroke) * InkScale));
                _c.Scale(InkScale);
                Stroke(_c, stroke);
                _c.Restore();
            }
        }

        private void Block(Block b, int number)
        {
            var indent = Math.Clamp(b.Indent, 0, 6) * 20f;
            switch (b.Type)
            {
                case BlockType.Title: _y += 8; Text(b.Text, Sans, 24, Ink, Margin, ContentW, 1.2f, b.Align); _y += 4; break;
                case BlockType.Subtitle: Text(b.Text, Sans, 15, Muted, Margin, ContentW, 1.3f, b.Align); _y += 4; break;
                case BlockType.Heading1: _y += 8; Text(b.Text, SansSemibold, 21, Ink, Margin, ContentW, 1.25f, b.Align); _y += 4; break;
                case BlockType.Heading2: _y += 6; Text(b.Text, SansSemibold, 17, Ink, Margin, ContentW, 1.25f, b.Align); _y += 3; break;
                case BlockType.Heading3: _y += 4; Text(b.Text, SansSemibold, 14.5f, Ink, Margin, ContentW, 1.25f, b.Align); _y += 2; break;
                case BlockType.Bullet: ListItem(b.Text, "•", indent); break;
                case BlockType.Numbered: ListItem(b.Text, number + ".", indent); break;
                case BlockType.Checklist:
                    {
                        var x = Margin + indent;
                        using var box = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.2f, Color = Muted };
                        _c.DrawRoundRect(SKRect.Create(x + 1, _y + 4, 11, 11), 2, 2, box);
                        if (b.Checked)
                        {
                            using var tick = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.8f, Color = new SKColor(0xFF2563EB), StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
                            using var builder = new SKPathBuilder();
                            builder.MoveTo(x + 3.5f, _y + 9.5f);
                            builder.LineTo(x + 6, _y + 12.5f);
                            builder.LineTo(x + 10.5f, _y + 6.5f);
                            using var path = builder.Detach();
                            _c.DrawPath(path, tick);
                        }
                        Text(b.Text, Sans, 13, b.Checked ? Muted : Ink, x + 20, ContentW - indent - 20, 1.4f);
                        break;
                    }
                case BlockType.Quote:
                    {
                        var start = _y;
                        Text(b.Text, SansItalic, 13, Muted, Margin + 16, ContentW - 16, 1.4f);
                        using var bar = new SKPaint { IsAntialias = true, Color = Rule, StrokeWidth = 3 };
                        _c.DrawLine(Margin + 4, start + 2, Margin + 4, _y - 2, bar);
                        _y += 4;
                        break;
                    }
                case BlockType.Code:
                    {
                        _y += 2;
                        var start = _y;
                        using var font = new SKFont(Mono, 11.5f);
                        var lh = font.Spacing * 1.25f;
                        var lines = b.Text.Replace("\r", "").Split('\n');
                        var h = Math.Min(lines.Length * lh + 10, Bottom - start);
                        using var bg = new SKPaint { Color = new SKColor(0xFFF3F3F3) };
                        _c.DrawRoundRect(SKRect.Create(Margin, start, ContentW, h), 4, 4, bg);
                        _y += 5;
                        foreach (var line in lines)
                        {
                            if (Full) break;
                            Line(line, font, Ink, Margin + 8, ContentW - 16, TextAlign.Left, lh);
                        }
                        _y = start + h + 6;
                        break;
                    }
                case BlockType.Divider:
                    {
                        using var rule = new SKPaint { IsAntialias = true, Color = Rule, StrokeWidth = 1 };
                        _c.DrawLine(Margin, _y + 8, Margin + ContentW, _y + 8, rule);
                        _y += 16;
                        break;
                    }
                case BlockType.Math: MathBlock(b); break;
                case BlockType.Ink: InkBlock(b); break;
                case BlockType.Image: ImageBlock(b); break;
                default:
                    if (string.IsNullOrEmpty(b.Text)) { _y += 12; break; }
                    Text(b.Text, Sans, 13, Ink, Margin, ContentW, 1.45f, b.Align);
                    _y += 4;
                    break;
            }
        }

        private void ListItem(string text, string marker, float indent)
        {
            var x = Margin + indent;
            using var font = new SKFont(Sans, 13);
            var top = _y;
            Line(marker, font, Ink, x, 18, TextAlign.Left, font.Spacing * 1.4f);
            _y = top;
            Text(text, Sans, 13, Ink, x + 18, ContentW - indent - 18, 1.4f);
        }

        private void Text(string text, SKTypeface face, float size, SKColor color, float x, float width, float lineFactor,
            TextAlign align = TextAlign.Left, int maxLines = int.MaxValue)
        {
            using var font = new SKFont(face, size) { Subpixel = true, Edging = SKFontEdging.Antialias };
            var lh = font.Spacing * lineFactor;
            int n = 0;
            foreach (var line in Wrap(text, font, width))
            {
                if (Full || n++ >= maxLines) break;
                Line(line, font, color, x, width, align, lh);
            }
        }

        private void Line(string line, SKFont font, SKColor color, float x, float width, TextAlign align, float lineHeight)
        {
            if (line.Length > 0)
            {
                using var paint = new SKPaint { IsAntialias = true, Color = color };
                var w = font.MeasureText(line);
                var dx = align switch
                {
                    TextAlign.Center => (width - w) / 2,
                    TextAlign.Right => width - w,
                    _ => 0,
                };
                // Centre the glyphs in the line box.
                var baseline = _y + (lineHeight - font.Spacing) / 2 - font.Metrics.Ascent;
                _c.DrawText(line, x + Math.Max(0, dx), baseline, SKTextAlign.Left, font, paint);
            }
            _y += lineHeight;
        }

        private static IEnumerable<string> Wrap(string text, SKFont font, float width)
        {
            foreach (var para in (text ?? "").Replace("\r", "").Split('\n'))
            {
                if (para.Length == 0) { yield return ""; continue; }
                var line = "";
                foreach (var word in para.Split(' '))
                {
                    var candidate = line.Length == 0 ? word : line + " " + word;
                    if (font.MeasureText(candidate) <= width) { line = candidate; continue; }
                    if (line.Length > 0) yield return line;
                    line = word;
                    while (line.Length > 1 && font.MeasureText(line) > width)
                    {
                        int n = line.Length - 1;
                        while (n > 1 && font.MeasureText(line[..n]) > width) n--;
                        yield return line[..n];
                        line = line[n..];
                    }
                }
                yield return line;
            }
        }

        private void InkBlock(Block b)
        {
            var blockH = (float)PageLayout.InkHeight(b);
            SKImage? bg = null;
            float bgH = 0;
            try
            {
                if (b.ImagePath is not null && LoadImage(b.ImagePath) is { } img)
                {
                    bg = img;
                    bgH = (float)PdfPageSize.Width(b) * img.Height / Math.Max(1, img.Width);
                    blockH = Math.Max(blockH, bgH);
                }
                var h = blockH * InkScale;
                _c.Save();
                _c.ClipRect(SKRect.Create(Margin, _y, ContentW, Math.Min(h, Height - _y)));
                _c.Translate(Margin, _y);
                _c.Scale(InkScale);
                if (bg is not null)
                    _c.DrawImage(bg, SKRect.Create((float)PdfPageSize.Left(b), 0, (float)PdfPageSize.Width(b), bgH), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                foreach (var s in b.Strokes) Stroke(_c, s);
                _c.Restore();
                _y += h + 6;
            }
            finally { bg?.Dispose(); }
        }

        private void ImageBlock(Block b)
        {
            if (b.ImagePath is null) return;
            using var img = LoadImage(b.ImagePath);
            if (img is null) return;
            var w = Math.Min(ContentW, b.ImageWidth > 0 ? (float)b.ImageWidth * InkScale : img.Width * InkScale);
            var h = w * img.Height / Math.Max(1, img.Width);
            _c.DrawImage(img, SKRect.Create(Margin, _y, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            _y += h + 8;
        }

        private void MathBlock(Block b)
        {
            var math = Equations.MathRenderer.Render(b.Text, 16, 0xFF000000, 2);
            if (math is null || math.Png.Length == 0)
            {
                if (!string.IsNullOrWhiteSpace(b.Text)) Text(b.Text, Mono, 11.5f, Ink, Margin, ContentW, 1.3f);
                return;
            }
            using var img = SKImage.FromEncodedData(math.Png);
            if (img is null) return;
            var w = (float)math.Width;
            var h = (float)math.Height;
            if (w > ContentW) { h *= ContentW / w; w = ContentW; }
            _y += 4;
            _c.DrawImage(img, SKRect.Create(Margin + (ContentW - w) / 2, _y, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            _y += h + 6;
        }

        private SKImage? LoadImage(string relativePath)
        {
            if (_resolve is null) return null;
            var path = _resolve(relativePath);
            if (!File.Exists(path)) return null;
            // Decode at a reduced size: the preview is small and photos can be huge.
            using var codec = SKCodec.Create(path);
            if (codec is null) return null;
            var scale = Math.Min(1f, 2 * ContentW / Math.Max(1, codec.Info.Width));
            var size = codec.GetScaledDimensions(scale);
            using var bitmap = SKBitmap.Decode(codec, new SKImageInfo(size.Width, size.Height, SKColorType.Rgba8888, SKAlphaType.Premul))
                               ?? SKBitmap.Decode(path);
            return bitmap is null ? null : SKImage.FromBitmap(bitmap);
        }

        private static void Stroke(SKCanvas c, Stroke s)
        {
            if (s.Points.Count == 0) return;
            var (a, r, g, bl) = InkColors.Split(s.Color);
            var color = new SKColor(r, g, bl, (byte)(a * s.Opacity));
            if (s.Fill != 0 && s.IsClosedShape)
            {
                using var fill = new SKPaint { IsAntialias = true, Color = new SKColor(s.Fill), Style = SKPaintStyle.Fill };
                using var builder = new SKPathBuilder();
                builder.AddPoly(s.Points.Select(p => new SKPoint(p.X, p.Y)).ToArray(), close: true);
                using var shape = builder.Detach();
                c.DrawPath(shape, fill);
            }
            if (s.Points.Count == 1)
            {
                var p = s.Points[0];
                using var dot = new SKPaint { IsAntialias = true, Color = color };
                c.DrawCircle(p.X, p.Y, s.WidthAt(p) / 2, dot);
                return;
            }
            if (s.Uniform || s.Tool == StrokeTool.Highlighter)
            {
                using var pen = new SKPaint { IsAntialias = true, Color = color, Style = SKPaintStyle.Stroke, StrokeWidth = s.Width, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
                using var builder = new SKPathBuilder();
                builder.AddPoly(s.Points.Select(p => new SKPoint(p.X, p.Y)).ToArray(), close: false);
                using var path = builder.Detach();
                c.DrawPath(path, pen);
                return;
            }
            using var seg = new SKPaint { IsAntialias = true, Color = color, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round };
            for (int i = 1; i < s.Points.Count; i++)
            {
                var p0 = s.Points[i - 1];
                var p1 = s.Points[i];
                seg.StrokeWidth = s.WidthAt(p1);
                c.DrawLine(p0.X, p0.Y, p1.X, p1.Y, seg);
            }
        }

        /// <summary>The named font if installed (Windows), otherwise Skia's default sans in the same style.</summary>
        private static SKTypeface Face(string family, SKFontStyle style) =>
            SKTypeface.FromFamilyName(family, style) ?? SKTypeface.FromFamilyName(null, style) ?? SKTypeface.Default;
    }
}
