using Quill.Core.Ink;
using Quill.Core.Model;
using Xunit;

namespace Quill.Core.Tests;

public class HandwritingLinesTests
{
    private static Stroke At(float x, float top, float bottom, StrokeTool tool = StrokeTool.Pen) => new()
    {
        Tool = tool,
        Points = { new StrokePoint(x, top), new StrokePoint(x + 5, bottom) },
    };

    [Fact]
    public void Lines_come_out_top_to_bottom_with_strokes_in_writing_order()
    {
        var lower = At(0, 100, 130);
        var second = At(40, 5, 30);
        var first = At(0, 10, 30);
        var lines = HandwritingLines.Split(new[] { lower, second, first });
        Assert.Equal(2, lines.Count);
        Assert.Equal(new[] { second.Points[0], first.Points[0] }, lines[0].Strokes.Select(s => s.Points[0]));
        Assert.Equal(lower.Points, Assert.Single(lines[1].Strokes).Points);
    }

    [Fact]
    public void The_dot_of_an_i_stays_with_its_letter() =>
        Assert.Single(HandwritingLines.Split(new[] { At(0, 20, 40), At(0, 11, 12) }));

    [Fact]
    public void Writing_on_one_line_leaves_the_other_lines_keys_alone()
    {
        var a = At(0, 0, 30);
        var b = At(0, 100, 130);
        var before = HandwritingLines.Split(new[] { a, b });
        var after = HandwritingLines.Split(new[] { a, b, At(20, 100, 130) });
        Assert.Equal(before[0].Key, after[0].Key);
        Assert.NotEqual(before[1].Key, after[1].Key);
        b.Points[0] = b.Points[0] with { X = 3 };
        Assert.NotEqual(before[1].Key, HandwritingLines.Split(new[] { a, b })[1].Key);
    }

    [Fact]
    public void Lines_are_copies_and_leave_out_highlighter()
    {
        var a = At(0, 0, 30);
        var line = Assert.Single(HandwritingLines.Split(new[] { a, At(0, 100, 110, StrokeTool.Highlighter), new Stroke() }));
        a.Points.Clear();
        Assert.Equal(2, line.Strokes[0].Points.Count);
    }
}
