using Quill.Core.Import;
using Quill.Core.Model;
using Quill.Core.Text;
using Xunit;

namespace Quill.Core.Tests;

public class SecurityTests
{
    [Theory]
    [InlineData("https://example.com/a?b=1", "https://example.com/a?b=1")]
    [InlineData("http://example.com/", "http://example.com/")]
    [InlineData("example.com", "https://example.com/")]
    [InlineData("  MAILTO:me@example.com ", "mailto:me@example.com")]
    public void Web_and_email_links_open(string link, string expected)
    {
        Assert.Equal(expected, Links.ToOpenableUri(link)?.ToString());
    }

    [Theory]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("ms-settings://privacy")]
    [InlineData("search-ms://query=x")]
    [InlineData("javascript://alert(1)")]
    [InlineData("")]
    [InlineData(null)]
    public void Other_links_do_not_open(string? link)
    {
        Assert.Null(Links.ToOpenableUri(link));
    }

    [Fact]
    public void Attachment_paths_stay_inside_the_attachments_folder()
    {
        var root = Path.Combine(Path.GetTempPath(), "quill-att-" + Guid.NewGuid().ToString("N"));
        var inside = Path.GetFullPath(root) + Path.DirectorySeparatorChar;

        Assert.Equal(Path.Combine(Path.GetFullPath(root), "abc.png"), Library.ResolveAttachment(root, "abc.png"));
        Assert.Equal(Path.Combine(Path.GetFullPath(root), "old", "abc.png"), Library.ResolveAttachment(root, Path.Combine("old", "abc.png")));

        foreach (var bad in new[] { "../../secret.png", "..", "", Path.GetFullPath(Path.Combine(root, "..", "x.png")), "/etc/passwd" })
        {
            var resolved = Library.ResolveAttachment(root, bad);
            Assert.StartsWith(inside, resolved);
            Assert.False(File.Exists(resolved));
        }
    }

    [Fact]
    public void Markdown_import_keeps_network_image_paths_as_text()
    {
        using var t = new TempLibrary();
        var page = new MarkdownImporter(t.Library).Parse("![x](\\\\server\\share\\a.png)\n\n![y](//server/share/b.png)", "x");
        Assert.All(page.Blocks, b => Assert.NotEqual(BlockType.Image, b.Type));
    }
}
