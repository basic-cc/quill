using Quill.Core.Model;
using Quill.Core.Storage;

namespace Quill.Core.Tests;

/// <summary>Page view / pageless: each note's own choice is kept in its file.</summary>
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
}
