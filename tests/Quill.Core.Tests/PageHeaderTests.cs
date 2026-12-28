using Quill.Core.Model;
using Quill.Core.Storage;

namespace Quill.Core.Tests;

/// <summary>Where the title and date show: each note's own choice is kept in its file.</summary>
public class PageHeaderTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PerPageHeaderRoundTrips(bool corner)
    {
        var page = new Page { Title = "Notes", HeaderInCorner = corner };
        Assert.Equal(corner, PageFile.Deserialize(PageFile.Serialize(page)).HeaderInCorner);
    }

    [Fact]
    public void PagesWithoutAChoiceFollowTheDefault()
    {
        var bytes = PageFile.Serialize(new Page { Title = "Notes" });
        Assert.DoesNotContain("\"" + PageFile.HeaderProperty + "\"", System.Text.Encoding.UTF8.GetString(bytes));
        Assert.Null(PageFile.Deserialize(bytes).HeaderInCorner);
    }
}
