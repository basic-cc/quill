using Quill.Core.Model;
using Quill.Core.Storage;
using Quill.Core.Text;
using Xunit;

namespace Quill.Core.Tests;

public class RichTextTests
{
    private static readonly TextStyle Bold = new() { Bold = true };
    private static readonly TextStyle Italic = new() { Italic = true };

    [Fact]
    public void Normalize_merges_neighbours_and_drops_plain_and_empty_runs()
    {
        var spans = RichText.Normalize(new[]
        {
            new TextSpan(4, 2, Bold),
            new TextSpan(0, 4, Bold),
            new TextSpan(6, 0, Italic),
            new TextSpan(7, 2, TextStyle.Plain),
            new TextSpan(8, 10, Italic),
        }, 10);
        Assert.Equal(new[] { new TextSpan(0, 6, Bold), new TextSpan(8, 2, Italic) }, spans);
    }

    [Fact]
    public void Normalize_lets_the_later_of_two_overlapping_runs_win()
    {
        var spans = RichText.Normalize(new[] { new TextSpan(0, 10, Bold), new TextSpan(3, 2, Italic) }, 10);
        Assert.Equal(new[] { new TextSpan(0, 3, Bold), new TextSpan(3, 2, Italic), new TextSpan(5, 5, Bold) }, spans);
    }

    [Fact]
    public void Slice_and_concat_keep_formatting_when_splitting_and_merging_blocks()
    {
        // "Hello world" with "lo wo" bold.
        var spans = new List<TextSpan> { new(3, 5, Bold) };
        var before = RichText.Slice(spans, 0, 5);
        var after = RichText.Slice(spans, 5, 11);
        Assert.Equal(new[] { new TextSpan(3, 2, Bold) }, before);
        Assert.Equal(new[] { new TextSpan(0, 3, Bold) }, after);
        Assert.Equal(spans, RichText.Concat(before, 5, after));
    }

    [Fact]
    public void Markdown_export_writes_bold_italic_and_links()
    {
        var text = "Read the docs now please";
        var spans = new List<TextSpan>
        {
            new(0, 4, Bold),
            new(5, 8, new TextStyle { Link = "https://example.com" }),
            new(14, 3, new TextStyle { Bold = true, Italic = true }),
            new(18, 6, Italic),
        };
        Assert.Equal("**Read** [the docs](https://example.com) **_now_** *please*", RichText.ToMarkdown(text, spans));
    }

    [Fact]
    public void Markdown_export_keeps_spaces_outside_markers()
    {
        Assert.Equal("a **bold** b", RichText.ToMarkdown("a bold b", new[] { new TextSpan(1, 6, Bold) }));
    }

    [Theory]
    [InlineData("**Read** [the docs](https://example.com) **_now_** *please*")]
    [InlineData("plain ~~gone~~ text")]
    [InlineData("[**bold link**](https://a.b/c) after")]
    public void Markdown_round_trips(string markdown)
    {
        var (text, spans) = RichText.FromMarkdown(markdown);
        Assert.Equal(markdown, RichText.ToMarkdown(text, spans));
    }

    [Fact]
    public void Markdown_import_leaves_snake_case_maths_and_code_alone()
    {
        foreach (var s in new[] { "snake_case_name", "2 * 3 * 4", "use `**kwargs` here", "a ** b" })
        {
            var (text, spans) = RichText.FromMarkdown(s);
            Assert.Equal(s, text);
            Assert.Empty(spans);
        }
    }

    [Fact]
    public void Page_file_round_trips_spans_alignment_and_spacing()
    {
        var page = new Page { Title = "Formatting" };
        page.Blocks.Add(new Block
        {
            Type = BlockType.Title,
            Text = "Big red link",
            Align = TextAlign.Center,
            LineSpacing = 1.5,
            Spans =
            {
                new TextSpan(0, 3, new TextStyle { Bold = true, Underline = true, Size = 32 }),
                new TextSpan(4, 3, new TextStyle { Color = 0xFFD93025, Highlight = 0xFFFFF59D }),
                new TextSpan(8, 4, new TextStyle { Link = "https://example.com/a b", Italic = true, Strikethrough = true }),
            },
        });
        page.Blocks.Add(new Block { Type = BlockType.Subtitle, Text = "plain" });

        var back = PageFile.Deserialize(PageFile.Serialize(page));
        var b = back.Blocks[0];
        Assert.Equal(BlockType.Title, b.Type);
        Assert.Equal(TextAlign.Center, b.Align);
        Assert.Equal(1.5, b.LineSpacing);
        Assert.Equal(page.Blocks[0].Spans, b.Spans);
        Assert.Equal(BlockType.Subtitle, back.Blocks[1].Type);
        Assert.Empty(back.Blocks[1].Spans);
        Assert.Equal(1.0, back.Blocks[1].LineSpacing);
    }

    [Fact]
    public void Clone_copies_spans()
    {
        var b = new Block { Text = "hi", Spans = { new TextSpan(0, 2, Bold) } };
        var c = b.Clone();
        c.Spans.Clear();
        Assert.Single(b.Spans);
    }
}

public class RichTextEditingTests
{
    private static readonly TextStyle Bold = new() { Bold = true };
    private static readonly TextStyle Link = new() { Link = "https://example.com" };

    [Fact]
    public void Restyle_splits_runs_at_the_range_edges()
    {
        // "abcdefghij", all bold; clear formatting on "cde".
        var spans = RichText.Restyle(new[] { new TextSpan(0, 10, Bold) }, 10, 2, 5, _ => TextStyle.Plain);
        Assert.Equal(new[] { new TextSpan(0, 2, Bold), new TextSpan(5, 5, Bold) }, spans);
    }

    [Fact]
    public void Restyle_can_add_a_link_over_plain_and_bold_text()
    {
        var spans = RichText.Restyle(new[] { new TextSpan(4, 2, Bold) }, 10, 2, 6, s => s with { Link = "u" });
        Assert.Equal(new[]
        {
            new TextSpan(2, 2, new TextStyle { Link = "u" }),
            new TextSpan(4, 2, new TextStyle { Bold = true, Link = "u" }),
        }, spans);
    }

    [Fact]
    public void TrackSizes_keeps_sizes_through_an_edit_and_typed_text_takes_the_size_before_it()
    {
        var big = new TextStyle { Size = 20 };
        var spans = new[] { new TextSpan(0, 3, big) };            // "abc" at 20, "def" at the style's size
        Assert.Equal(new double?[] { 20, 20, 20, 20, null, null, null }, RichText.TrackSizes(spans, "abcdef", "abcXdef"));
        Assert.Equal(new double?[] { 20, 20, 20, null, null }, RichText.TrackSizes(spans, "abcdef", "abcef"));
        Assert.Equal(new double?[] { 20, 20, 20, 20 }, RichText.TrackSizes(spans, "abc", "Xabc")); // at the start: the size after
    }

    [Fact]
    public void TrackSizes_uses_a_size_picked_for_the_next_text()
    {
        var spans = new[] { new TextSpan(0, 2, new TextStyle { Size = 20 }) };
        Assert.Equal(new double?[] { 20, 20, 9, null }, RichText.TrackSizes(spans, "abc", "abXc", hasTypedSize: true, typedSize: 9));
        Assert.Equal(new double?[] { 20, 20, null, null }, RichText.TrackSizes(spans, "abc", "abXc", hasTypedSize: true, typedSize: null));
    }

    [Fact]
    public void WithSizes_replaces_sizes_and_keeps_other_formatting()
    {
        var spans = new[] { new TextSpan(0, 4, Bold with { Size = 13.5 }) };
        Assert.Equal(new[] { new TextSpan(0, 2, Bold), new TextSpan(2, 2, Bold with { Size = 18 }), new TextSpan(4, 1, new TextStyle { Size = 18 }) },
            RichText.WithSizes(spans, new double?[] { null, null, 18, 18, 18 }));
    }

    [Fact]
    public void TrackEdit_grows_a_run_when_typing_inside_it_but_not_after_it()
    {
        var spans = new[] { new TextSpan(4, 4, Link) }; // "see docs here" -> "docs"
        Assert.Equal(new[] { new TextSpan(4, 5, Link) }, RichText.TrackEdit(spans, "see docs here", "see doxcs here"));
        Assert.Equal(new[] { new TextSpan(4, 4, Link) }, RichText.TrackEdit(spans, "see docs here", "see docs! here"));
        Assert.Equal(new[] { new TextSpan(6, 4, Link) }, RichText.TrackEdit(spans, "see docs here", "XXsee docs here"));
    }

    [Fact]
    public void TrackEdit_drops_a_run_whose_text_was_deleted()
    {
        var spans = new[] { new TextSpan(4, 4, Link) };
        Assert.Empty(RichText.TrackEdit(spans, "see docs here", "see  here"));
    }

    [Fact]
    public void Palette_maps_dark_highlights_back_to_the_stored_colour()
    {
        var (_, light, dark) = TextPalette.Highlight[0];
        Assert.Equal(light, TextPalette.MatchHighlight(dark));
        Assert.Equal(dark, TextPalette.HighlightFor(light, dark: true));
        Assert.Null(TextPalette.MatchText(0xFF000000));
    }
}
