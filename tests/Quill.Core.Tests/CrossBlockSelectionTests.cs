using Quill.Core.Text;
using Xunit;

namespace Quill.Core.Tests;

public class CrossBlockSelectionTests
{
    private static readonly string?[] Page = { "Hello world", null, "Second line", "Third" };

    [Fact]
    public void Dragging_upwards_puts_the_ends_in_page_order()
    {
        var r = CrossBlockSelection.Normalize(Page, new(2, 6), new(0, 6));
        Assert.Equal((new BlockPosition(0, 6), new BlockPosition(2, 6)), r);
    }

    [Fact]
    public void An_end_on_a_drawing_moves_onto_the_nearest_text_inside_the_selection()
    {
        Assert.Equal((new BlockPosition(2, 0), new BlockPosition(3, 2)), CrossBlockSelection.Normalize(Page, new(1, 0), new(3, 2)));
        Assert.Equal((new BlockPosition(0, 3), new BlockPosition(0, 11)), CrossBlockSelection.Normalize(Page, new(0, 3), new(1, 0)));
    }

    [Fact]
    public void Nothing_between_the_ends_is_no_selection()
    {
        Assert.Null(CrossBlockSelection.Normalize(Page, new(0, 4), new(0, 4)));
        Assert.Null(CrossBlockSelection.Normalize(new string?[] { null, null }, new(0, 0), new(1, 0)));
    }

    [Fact]
    public void Offsets_past_the_text_are_clamped()
    {
        Assert.Equal((new BlockPosition(0, 11), new BlockPosition(3, 5)), CrossBlockSelection.Normalize(Page, new(0, 99), new(3, 99)));
    }

    [Fact]
    public void Copied_text_has_one_line_per_text_block_and_skips_drawings()
    {
        Assert.Equal("world\nSecond line\nThi", CrossBlockSelection.Text(Page, new(0, 6), new(3, 3)));
    }

    [Fact]
    public void RangeIn_gives_each_block_its_selected_part()
    {
        BlockPosition s = new(0, 6), e = new(3, 3);
        Assert.Equal((6, 11), CrossBlockSelection.RangeIn(s, e, 0, 11));
        Assert.Equal((0, 11), CrossBlockSelection.RangeIn(s, e, 2, 11));
        Assert.Equal((0, 3), CrossBlockSelection.RangeIn(s, e, 3, 5));
        Assert.Equal((0, 0), CrossBlockSelection.RangeIn(s, e, 4, 5));
    }

    [Fact]
    public void Join_keeps_the_first_block_and_the_rest_of_the_last()
    {
        var bold = new TextStyle { Bold = true };
        var italic = new TextStyle { Italic = true };
        var (text, spans) = CrossBlockSelection.Join(
            "Hello world", new List<TextSpan> { new(0, 5, bold) }, true,
            "Third line", new List<TextSpan> { new(6, 4, italic) }, true, 5);
        Assert.Equal("Hello world line", text);
        Assert.Equal(new[] { new TextSpan(0, 5, bold), new TextSpan(12, 4, italic) }, spans);
    }

    [Fact]
    public void Join_into_a_plain_block_drops_formatting()
    {
        var (text, spans) = CrossBlockSelection.Join("code", new List<TextSpan>(), false,
            "Third", new List<TextSpan> { new(0, 5, new TextStyle { Bold = true }) }, true, 2);
        Assert.Equal("codeird", text);
        Assert.Empty(spans);
    }
}
