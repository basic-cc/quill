namespace Quill.Core.Ink;

/// <summary>Easing curves for small UI animations.</summary>
public static class Motion
{
    /// <summary>Fast start, gentle stop. <paramref name="t"/> is clamped to 0..1.</summary>
    public static double EaseOutCubic(double t)
    {
        t = Math.Clamp(t, 0, 1);
        var u = 1 - t;
        return 1 - u * u * u;
    }
}
