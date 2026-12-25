using Quill.Core.Export;
using Xunit;

namespace Quill.Core.Tests;

public class PagePositionTests
{
    private const double View = 700;

    private static (int, int) At(IReadOnlyList<(double, double, bool)> blocks, double height, double scrolled) =>
        PageLayout.PageAt(blocks, scrolled * Math.Max(0, height - View), View, scrolled);

    [Fact]
    public void EmptyAndShortNotesHaveOnePage()
    {
        Assert.Equal((1, 1), At([], 0, 0));
        Assert.Equal((1, 1), At([(90, 30, false)], 500, 0));
        Assert.Equal((1, 1), At([(90, 30, false)], 900, 1));
    }

    [Fact]
    public void TextCountsLetterPagesFromFirstToLast()
    {
        var blocks = new[] { (0.0, PageLayout.LetterHeight * 3.5, false) };
        var height = PageLayout.LetterHeight * 3.5 + 420; // the empty space under the last block
        Assert.Equal((1, 4), At(blocks, height, 0));
        Assert.Equal((4, 4), At(blocks, height, 1));
        var pages = Enumerable.Range(0, 101).Select(i => At(blocks, height, i / 100.0).Item1).ToList();
        Assert.Equal(pages.Order(), pages);
        Assert.Equal([1, 2, 3, 4], pages.Distinct());
    }

    [Fact]
    public void ImportedPdfCountsItsOwnPages()
    {
        // Ten PDF pages, with a typed line between the first two.
        var blocks = new List<(double, double, bool)>();
        var y = 90.0;
        for (var i = 0; i < 10; i++)
        {
            blocks.Add((y, 1131, true));
            y += 1131;
            if (i == 0) { blocks.Add((y, 30, false)); y += 30; }
        }
        Assert.Equal((1, 10), At(blocks, y + 420, 0));
        Assert.Equal((10, 10), At(blocks, y + 420, 1));
    }

    [Fact]
    public void OnePdfPageInALongNoteIsNotTheCount()
    {
        var blocks = new[] { (0.0, 3000.0, false), (3000, 1000, true) };
        Assert.Equal((1, 4), At(blocks, 4420, 0));
    }
}
