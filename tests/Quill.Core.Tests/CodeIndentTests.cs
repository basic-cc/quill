using Quill.Core.Text;
using Xunit;

namespace Quill.Core.Tests;

public class CodeIndentTests
{
    private static (string Text, int Start, int End) Run(string text, int start, int end, bool outdent)
    {
        var r = CodeIndent.Apply(text, start, end, outdent);
        foreach (var e in r.Edits) text = text.Remove(e.Position, e.Remove).Insert(e.Position, e.Insert);
        return (text, r.SelectionStart, r.SelectionEnd);
    }

    [Fact]
    public void Tab_at_the_start_of_a_line_inserts_one_indent()
    {
        Assert.Equal(("    x = 1", 4, 4), Run("x = 1", 0, 0, false));
    }

    [Fact]
    public void Tab_inserts_spaces_up_to_the_next_indent_stop()
    {
        Assert.Equal(("ab  c", 4, 4), Run("abc", 2, 2, false));
        Assert.Equal(("if:\n      y", 10, 10), Run("if:\n  y", 6, 6, false));
    }

    [Fact]
    public void Tab_replaces_a_selection_inside_one_line()
    {
        Assert.Equal(("a   d", 4, 4), Run("abcd", 1, 3, false));
    }

    [Fact]
    public void Tab_with_several_lines_selected_indents_each_line()
    {
        var (text, start, end) = Run("a\nb\nc", 0, 3, false);
        Assert.Equal("    a\n    b\nc", text);
        Assert.Equal((0, 11), (start, end));
    }

    [Fact]
    public void A_selection_ending_at_the_start_of_a_line_leaves_that_line_alone()
    {
        Assert.Equal("    a\n    b\nc", Run("a\nb\nc", 0, 4, false).Text);
    }

    [Fact]
    public void Shift_tab_removes_one_indent_from_the_caret_line()
    {
        Assert.Equal(("a\n    b", 3, 3), Run("a\n        b", 9, 9, true));
        Assert.Equal(("b", 0, 0), Run("  b", 1, 1, true));
        Assert.Equal(("b", 0, 0), Run("\tb", 1, 1, true));
    }

    [Fact]
    public void Shift_tab_outdents_every_selected_line()
    {
        var (text, start, end) = Run("    a\n  b\nc", 4, 9, true);
        Assert.Equal("a\nb\nc", text);
        Assert.Equal((0, 3), (start, end));
    }

    [Fact]
    public void Shift_tab_with_no_indent_changes_nothing()
    {
        var r = CodeIndent.Apply("abc", 1, 1, true);
        Assert.Empty(r.Edits);
        Assert.Equal((1, 1), (r.SelectionStart, r.SelectionEnd));
    }

    [Fact]
    public void Edits_come_last_position_first()
    {
        var r = CodeIndent.Apply("a\nb\nc", 0, 5, false);
        Assert.Equal(new[] { 4, 2, 0 }, r.Edits.Select(e => e.Position));
    }
}
