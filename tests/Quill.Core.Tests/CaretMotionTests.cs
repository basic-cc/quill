using Quill.Core.Text;
using Xunit;

namespace Quill.Core.Tests;

public class CaretMotionTests
{
    [Fact]
    public void Normalize_keeps_a_normal_caret_as_reported()
    {
        Assert.Equal(new CaretBox(10, 4, 20), CaretMotion.Normalize(10, 4, 20, 15));
    }

    [Fact]
    public void Normalize_turns_a_zero_height_caret_into_a_bar_hanging_from_the_reported_top()
    {
        var c = CaretMotion.Normalize(10, 4, 0, 15);
        Assert.Equal(4, c.Y);
        Assert.True(c.Height >= 15, $"height {c.Height}");
    }

    [Fact]
    public void Normalize_grows_a_dot_sized_caret_around_its_middle()
    {
        var c = CaretMotion.Normalize(10, 10, 2, 20);
        Assert.Equal(22, c.Height, 3);
        Assert.Equal(11, c.Y + c.Height / 2, 3);
    }

    [Fact]
    public void Normalize_sits_a_tall_caret_on_the_line_bottom()
    {
        var c = CaretMotion.Normalize(0, 0, 60, 20);
        Assert.Equal(30, c.Height, 3);
        Assert.Equal(60, c.Y + c.Height, 3);
    }

    [Fact]
    public void Normalize_survives_bad_numbers()
    {
        var c = CaretMotion.Normalize(double.NaN, double.PositiveInfinity, double.NaN, 0);
        Assert.Equal(0, c.X);
        Assert.Equal(0, c.Y);
        Assert.True(c.Height > 0);
    }

    [Fact]
    public void Glide_places_the_first_position_without_moving()
    {
        var g = new CaretGlide();
        g.MoveTo(new CaretBox(5, 0, 20), 0, animate: true);
        Assert.False(g.IsMoving(0));
        Assert.Equal(new CaretBox(5, 0, 20), g.At(0));
    }

    [Fact]
    public void Glide_eases_to_the_target_and_stops_there()
    {
        var g = new CaretGlide();
        g.MoveTo(new CaretBox(0, 0, 20), 0, true);
        g.MoveTo(new CaretBox(10, 0, 20), 100, true);
        Assert.True(g.IsMoving(120));
        var mid = g.At(100 + CaretMotion.SameLineMs / 2);
        Assert.InRange(mid.X, 5, 10); // ease-out: past halfway at half time
        Assert.Equal(new CaretBox(10, 0, 20), g.At(100 + CaretMotion.SameLineMs));
        Assert.False(g.IsMoving(100 + CaretMotion.SameLineMs));
    }

    [Fact]
    public void Glide_takes_longer_across_lines_and_retargets_from_where_it_is()
    {
        var g = new CaretGlide();
        g.MoveTo(new CaretBox(100, 0, 20), 0, true);
        g.MoveTo(new CaretBox(0, 24, 20), 10, true);
        Assert.True(g.IsMoving(10 + CaretMotion.SameLineMs + 1));
        var now = 10 + CaretMotion.NewLineMs / 2;
        var here = g.At(now);
        g.MoveTo(new CaretBox(8, 24, 20), now, true);
        Assert.Equal(here, g.At(now)); // no jump when the target changes mid-glide
    }

    [Fact]
    public void Glide_jumps_when_animation_is_off()
    {
        var g = new CaretGlide();
        g.MoveTo(new CaretBox(0, 0, 20), 0, true);
        g.MoveTo(new CaretBox(50, 0, 20), 1, animate: false);
        Assert.False(g.IsMoving(1));
        Assert.Equal(50, g.At(1).X);
    }

    [Fact]
    public void ChangesLine_tells_same_line_from_next_line()
    {
        Assert.False(CaretMotion.ChangesLine(new CaretBox(0, 0, 20), new CaretBox(9, 2, 20)));
        Assert.True(CaretMotion.ChangesLine(new CaretBox(0, 0, 20), new CaretBox(0, 22, 20)));
    }
}
