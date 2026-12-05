using CSharpMath.Rendering.FrontEnd;
using CSharpMath.SkiaSharp;
using SkiaSharp;

namespace Quill.Core.Equations;

/// <summary>A rendered equation: PNG bytes plus its size in DIPs (the PNG is <c>scale</c> times larger).</summary>
public sealed record MathImage(byte[] Png, double Width, double Height, string? Error);

/// <summary>Typesets LaTeX math (CSharpMath, TeX layout rules with the Latin Modern Math font) into PNG images.</summary>
public static class MathRenderer
{
    private const float Padding = 4;
    private static readonly object Gate = new(); // CSharpMath's font cache is shared static state


    /// <summary>
    /// Renders <paramref name="latex"/> in display style. Returns null for empty input. Syntax errors are drawn
    /// inline (in red) and reported in <see cref="MathImage.Error"/>.
    /// </summary>
    /// <param name="fontSize">Font size in DIPs.</param>
    /// <param name="argb">Text colour, 0xAARRGGBB.</param>
    /// <param name="scale">Pixels per DIP. Use 2 or more for crisp output on high-DPI screens and when zoomed.</param>
    public static MathImage? Render(string latex, float fontSize = 20, uint argb = 0xFF000000, float scale = 2)
    {
        if (string.IsNullOrWhiteSpace(latex)) return null;
        lock (Gate) return RenderCore(latex, fontSize, argb, scale);
    }

    private static MathImage? RenderCore(string latex, float fontSize, uint argb, float scale)
    {
        scale = Math.Clamp(scale, 0.5f, 8f);
        var painter = new MathPainter
        {
            FontSize = fontSize * scale,
            TextColor = new SKColor(argb),
            ErrorColor = new SKColor(0xFFD13438),
            DisplayErrorInline = true,
            LineStyle = CSharpMath.Atom.LineStyle.Display,
        };
        painter.LaTeX = latex.Trim();
        var rect = painter.Measure();
        var pad = Padding * scale;
        var w = (int)Math.Ceiling(Math.Max(1, rect.Width) + 2 * pad);
        var h = (int)Math.Ceiling(Math.Max(1, rect.Height) + 2 * pad);
        // Guard against absurd sizes (a runaway \underbrace etc.).
        if ((long)w * h > 40_000_000) return new MathImage(Array.Empty<byte>(), 0, 0, "Equation is too large to display.");

        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (surface is null) return null;
        surface.Canvas.Clear(SKColors.Transparent);
        painter.Draw(surface.Canvas, TextAlignment.Center);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return new MathImage(data.ToArray(), w / scale, h / scale, painter.ErrorMessage);
    }
}
