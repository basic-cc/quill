using Quill.Core.Navigation;
using static Quill.Core.Navigation.TourLayout;

namespace Quill.Core.Tests;

public class TourLayoutTests
{
    private const double CardW = 328, CardH = 360;

    private static Spot At(Box? target, double w = 1500, double h = 980) => Place(w, h, CardW, CardH, target, 14);

    [Fact]
    public void WithNothingToPointAtItSitsInTheMiddle()
    {
        Assert.Equal(new Spot((1500 - CardW) / 2, (980 - CardH) / 2, Side.None), At(null));
    }

    [Fact]
    public void ItGoesBelowATopBarAndBesideTheBottomAndTheEdges()
    {
        Assert.Equal(Side.Below, At(new Box(1100, 130, 40, 40)).Side);         // the pen bar
        Assert.Equal(Side.Right, At(new Box(230, 930, 30, 32)).Side);          // the arrow beside New page
        Assert.Equal(Side.Right, At(new Box(0, 48, 28, 932)).Side);            // the left edge
        Assert.Equal(Side.Left, At(new Box(1470, 48, 28, 932)).Side);          // a pen bar docked on the right
        Assert.Equal(Side.Above, At(new Box(330, 600, 800, 300), w: 1240).Side); // a wide writing area low on the page
    }

    [Theory]
    [InlineData(1500, 980)]
    [InlineData(900, 640)]
    [InlineData(500, 500)]
    public void ItStaysInTheWindowAndOffItsTarget(double w, double h)
    {
        var random = new Random(7);
        for (var i = 0; i < 500; i++)
        {
            var t = new Box(random.NextDouble() * (w - 60), random.NextDouble() * (h - 60), 20 + random.NextDouble() * 300, 20 + random.NextDouble() * 200);
            var s = At(t, w, h);
            Assert.InRange(s.X, Margin, w - CardW - Margin);
            Assert.InRange(s.Y, Margin, h - CardH - Margin);
            if (s.Side == Side.None) continue;
            Assert.True(s.X >= t.Right || s.X + CardW <= t.X || s.Y >= t.Bottom || s.Y + CardH <= t.Y);
        }
    }

    [Fact]
    public void AWindowSmallerThanTheCardShowsItsTopLeft()
    {
        Assert.Equal(new Spot(Margin, Margin, Side.None), At(null, 200, 200));
    }
}
