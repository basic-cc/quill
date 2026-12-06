using Quill.Core.Updates;
using Xunit;

namespace Quill.Core.Tests;

public class UpdateTests
{
    [Theory]
    [InlineData("v1.0.1", "1.0.0", true)]
    [InlineData("v1.10.0", "1.9.0", true)]
    [InlineData("2.0.0", "1.99.99", true)]
    [InlineData("v1.0.0", "1.0.0", false)]
    [InlineData("v1.0.0", "1.0.1", false)]
    [InlineData("v1.0.1-beta", "1.0.0", true)]
    [InlineData("nightly", "1.0.0", false)]
    [InlineData("v1.0.1", null, false)]
    public void Compares_versions(string latest, string? installed, bool newer)
    {
        Assert.Equal(newer, Releases.IsNewer(latest, installed));
    }

    [Fact]
    public void Reads_latest_release()
    {
        var r = Releases.Parse("""{"tag_name":"v1.2.0","html_url":"https://github.com/basic-cc/quill/releases/tag/v1.2.0","draft":false,"prerelease":false}""");
        Assert.NotNull(r);
        Assert.Equal("1.2.0", r!.Version);
        Assert.Equal("https://github.com/basic-cc/quill/releases/tag/v1.2.0", r.Url);
    }

    [Theory]
    [InlineData("""{"tag_name":"v1.2.0","html_url":"https://evil.example/quill"}""")]
    [InlineData("""{"tag_name":"v1.2.0","html_url":"file:///C:/x.exe"}""")]
    [InlineData("""{"tag_name":"v1.2.0","html_url":"https://github.com/x","prerelease":true}""")]
    [InlineData("""{"tag_name":"latest","html_url":"https://github.com/x"}""")]
    [InlineData("""{"message":"Not Found"}""")]
    [InlineData("not json")]
    public void Ignores_anything_else(string json)
    {
        Assert.Null(Releases.Parse(json));
    }
}
