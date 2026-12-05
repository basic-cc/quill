namespace Quill.Core.Ink;

/// <summary>
/// Dark-mode ink colours. Strokes keep their "paper" colour in the file (black ink stays black in exports);
/// on a dark background, dark colours are shown with their lightness flipped (black becomes white, navy becomes
/// light blue), while bright colours are left alone.
/// </summary>
public static class InkTheme
{
    /// <summary>Colours darker than this (HSL lightness, 0..1) are flipped on a dark background.</summary>
    public const double FlipBelowLightness = 0.3;

    public static uint ForDarkBackground(uint argb)
    {
        byte a = (byte)(argb >> 24);
        double r = ((argb >> 16) & 0xFF) / 255.0, g = ((argb >> 8) & 0xFF) / 255.0, b = (argb & 0xFF) / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double l = (max + min) / 2;
        if (l >= FlipBelowLightness) return argb;

        double h = 0, s = 0, d = max - min;
        if (d > 1e-9)
        {
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            if (max == r) h = (g - b) / d + (g < b ? 6 : 0);
            else if (max == g) h = (b - r) / d + 2;
            else h = (r - g) / d + 4;
            h /= 6;
        }
        l = 1 - l * 0.9; // pure black → 95% white, not glaring #FFF
        return (uint)a << 24 | HslToRgb(h, s, l);
    }

    private static uint HslToRgb(double h, double s, double l)
    {
        double r, g, b;
        if (s < 1e-9) r = g = b = l;
        else
        {
            double q = l < 0.5 ? l * (1 + s) : l + s - l * s;
            double p = 2 * l - q;
            r = Hue(p, q, h + 1 / 3.0);
            g = Hue(p, q, h);
            b = Hue(p, q, h - 1 / 3.0);
        }
        static uint B(double v) => (uint)Math.Clamp(Math.Round(v * 255), 0, 255);
        return B(r) << 16 | B(g) << 8 | B(b);
    }

    private static double Hue(double p, double q, double t)
    {
        if (t < 0) t += 1;
        if (t > 1) t -= 1;
        if (t < 1 / 6.0) return p + (q - p) * 6 * t;
        if (t < 1 / 2.0) return q;
        if (t < 2 / 3.0) return p + (q - p) * (2 / 3.0 - t) * 6;
        return p;
    }
}
