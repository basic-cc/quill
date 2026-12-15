using Quill.Core.Export;
using Quill.Core.Model;
using Quill.Core.Storage;

namespace Quill.Core.Tests;

/// <summary>Page / pageless layout: the per-page choice is kept in the file, and page breaks fall a Letter sheet apart.</summary>
public class PageLayoutTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PerPageLayoutRoundTrips(bool paged)
    {
        var page = new Page { Title = "Notes", Paged = paged };
        Assert.Equal(paged, PageFile.Deserialize(PageFile.Serialize(page)).Paged);
        Assert.Equal(paged, PageFile.Deserialize(PageFile.Serialize(page), headerOnly: true).Paged);
    }

    [Fact]
    public void PagesWithoutAChoiceFollowTheDefault()
    {
        var bytes = PageFile.Serialize(new Page { Title = "Notes" });
        Assert.DoesNotContain("\"" + PageFile.PagedProperty + "\"", System.Text.Encoding.UTF8.GetString(bytes));
        Assert.Null(PageFile.Deserialize(bytes).Paged);
    }

    [Fact]
    public void PageBreaksAreOneLetterSheetApart()
    {
        Assert.Equal(11 / 8.5, PageLayout.SheetHeight / PageLayout.SheetWidth, 6);
        Assert.Empty(PageLayout.PageBreaks(PageLayout.SheetHeight));
        var breaks = PageLayout.PageBreaks(PageLayout.SheetHeight * 3.5).ToList();
        Assert.Equal(3, breaks.Count);
        Assert.Equal(PageLayout.SheetHeight * 2, breaks[1], 6);
        Assert.Empty(PageLayout.PageBreaks(double.NaN));
    }
}
