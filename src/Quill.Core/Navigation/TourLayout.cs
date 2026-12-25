namespace Quill.Core.Navigation;

/// <summary>Where the tour's card goes: beside the part of the window it talks about, without covering it.</summary>
public static class TourLayout
{
    public readonly record struct Box(double X, double Y, double Width, double Height)
    {
        public double Right => X + Width;
        public double Bottom => Y + Height;
        public double CenterX => X + Width / 2;
        public double CenterY => Y + Height / 2;
    }

    public enum Side { None, Below, Right, Left, Above }

    /// <summary>The card's top left corner, and which side of the target it's on (None: it points at nothing).</summary>
    public readonly record struct Spot(double X, double Y, Side Side);

    /// <summary>Space kept between the card and the window's edges.</summary>
    public const double Margin = 16;

    /// <param name="target">What the card is about, or null to put it in the middle of the window.</param>
    /// <param name="gap">Space between the target and the card.</param>
    public static Spot Place(double windowWidth, double windowHeight, double cardWidth, double cardHeight, Box? target, double gap)
    {
        double ClampX(double x) => Math.Max(Margin, Math.Min(x, windowWidth - cardWidth - Margin));
        double ClampY(double y) => Math.Max(Margin, Math.Min(y, windowHeight - cardHeight - Margin));
        if (target is not { } t)
            return new Spot(ClampX((windowWidth - cardWidth) / 2), ClampY((windowHeight - cardHeight) / 2), Side.None);

        var x = ClampX(t.CenterX - cardWidth / 2);
        var y = ClampY(t.CenterY - cardHeight / 2);
        if (t.Bottom + gap + cardHeight + Margin <= windowHeight) return new Spot(x, t.Bottom + gap, Side.Below);
        if (t.Right + gap + cardWidth + Margin <= windowWidth) return new Spot(t.Right + gap, y, Side.Right);
        if (t.X - gap - cardWidth >= Margin) return new Spot(t.X - gap - cardWidth, y, Side.Left);
        if (t.Y - gap - cardHeight >= Margin) return new Spot(x, t.Y - gap - cardHeight, Side.Above);

        // No room on any side: the corner that covers least of it. The top right one wins a draw, as a writing area's
        // buttons are at its bottom right.
        double left = ClampX(0), right = ClampX(windowWidth), top = ClampY(0), bottom = ClampY(windowHeight);
        double Covered((double X, double Y) at) =>
            Math.Max(0, Math.Min(at.X + cardWidth, t.Right) - Math.Max(at.X, t.X)) *
            Math.Max(0, Math.Min(at.Y + cardHeight, t.Bottom) - Math.Max(at.Y, t.Y));
        var corner = new[] { (right, top), (left, top), (right, bottom), (left, bottom) }.MinBy(Covered);
        return new Spot(corner.Item1, corner.Item2, Side.None);
    }
}
