using Quill.Core.Home;
using Quill.Core.Model;

namespace Quill.Core.Tests;

public class LibraryStatsTests
{
    private static Stroke Line(float length, StrokeTool tool = StrokeTool.Pen) =>
        new() { Tool = tool, Points = { new(0, 0), new(length * 0.6f, length * 0.8f) } };

    [Fact]
    public void StrokeLengthFollowsThePath()
    {
        var s = new Stroke { Points = { new(0, 0), new(3, 4), new(3, 14) } };
        Assert.Equal(15, LibraryStats.Length(s), 3);
        Assert.Equal(0, LibraryStats.Length(new Stroke { Points = { new(5, 5) } }));
    }

    [Fact]
    public void AddsUpInkWordsAndChecklists()
    {
        var page = new Page();
        page.Annotations.Add(Line(100));
        page.Blocks.Add(new Block { Type = BlockType.Paragraph, Text = "Velocity is  displacement\nover time." });
        page.Blocks.Add(new Block { Type = BlockType.Checklist, Text = "Do problems", Checked = true });
        page.Blocks.Add(new Block { Type = BlockType.Checklist, Text = "Revise" });
        page.Blocks.Add(new Block { Type = BlockType.Math, Text = @"\frac{a}{b} + c" });
        page.Blocks.Add(new Block { Type = BlockType.Ink, Text = "recognised words", Strokes = { Line(50), Line(25, StrokeTool.Highlighter) } });
        var empty = new Page { Blocks = { new Block { Type = BlockType.Paragraph } } };

        var stats = new LibraryStats();
        stats.Add(page);
        stats.Add(empty);

        Assert.Equal(2, stats.Pages);
        Assert.Equal(1, stats.HandwrittenPages);
        Assert.Equal(2, stats.Strokes);
        Assert.Equal(150, stats.InkLength, 2);
        Assert.Equal(25, stats.HighlighterLength, 2);
        Assert.Equal(8, stats.Words); // 5 + 2 + 1, LaTeX and recognised handwriting not counted
        Assert.Equal(2, stats.ChecklistItems);
        Assert.Equal(1, stats.ChecklistDone);
    }

    [Fact]
    public void ComputesFromTheStore()
    {
        using var t = new TempLibrary();
        var store = t.Library.Store;
        var nb = store.CreateNotebook("School");
        var sec = store.CreateSection(nb.Id, "Physics");
        var page = store.CreatePage(sec.Id, "Kinematics");
        page.Blocks.Add(new Block { Type = BlockType.Ink, Strokes = { Line(96) } });
        store.SavePage(page);
        store.CreateNotebook("Work");

        var stats = LibraryStats.Compute(store);
        Assert.Equal(2, stats.Notebooks);
        Assert.Equal(1, stats.Pages);
        Assert.Equal(0.0254, stats.InkMetres, 4); // 96 DIPs is one inch
    }

    [Theory]
    [InlineData(0.004, "4 mm")]
    [InlineData(0.42, "42 cm")]
    [InlineData(12.44, "12.4 m")]
    [InlineData(250, "250 m")]
    [InlineData(1350, "1.35 km")]
    public void FormatsLengths(double metres, string expected)
    {
        var old = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        try { Assert.Equal(expected, LibraryStats.FormatLength(metres)); }
        finally { System.Globalization.CultureInfo.CurrentCulture = old; }
    }

    [Fact]
    public void ComparesToEverydayLengths()
    {
        Assert.StartsWith("Pick up your pen", LibraryStats.Comparison(0));
        Assert.Contains("A4", LibraryStats.Comparison(3));
        Assert.Contains("tennis court", LibraryStats.Comparison(60));
        Assert.Contains("football", LibraryStats.Comparison(1000));
        Assert.Contains("marathon", LibraryStats.Comparison(50_000));
    }

    [Fact]
    public void CountsWords()
    {
        Assert.Equal(0, LibraryStats.CountWords(null));
        Assert.Equal(0, LibraryStats.CountWords("   \n "));
        Assert.Equal(3, LibraryStats.CountWords(" one\ttwo  three "));
    }
}

public class ChangelogTests
{
    [Fact]
    public void ParsesHeadingsAndBullets()
    {
        var md = "# Changelog\r\nIntro text.\r\n\r\n## 2026-12-06 · A new Home page\r\n- Widgets you can **drag**.\r\n  Positions are saved.\r\n- See [the guide](docs/guide.md) and `Settings`.\r\n\r\n## Older\r\n* First release\r\n";
        var entries = Changelog.Parse(md);
        Assert.Equal(2, entries.Count);
        Assert.Equal("2026-12-06", entries[0].Date);
        Assert.Equal("A new Home page", entries[0].Title);
        Assert.Equal(new[] { "Widgets you can drag. Positions are saved.", "See the guide and Settings." }, entries[0].Items);
        Assert.Equal("", entries[1].Date);
        Assert.Equal("Older", entries[1].Title);
        Assert.Equal(new[] { "First release" }, entries[1].Items);
    }

    [Fact]
    public void TheShippedChangelogParses()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "CHANGELOG.md"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        var entries = Changelog.Parse(File.ReadAllText(Path.Combine(dir!, "CHANGELOG.md")));
        Assert.NotEmpty(entries);
        Assert.All(entries, e => { Assert.NotEmpty(e.Title); Assert.NotEmpty(e.Items); Assert.Matches(@"^\d{4}-\d{2}-\d{2}$", e.Date); });
    }
}

public class FeedbackTests
{
    [Fact]
    public void BuildsTheFormFields()
    {
        var f = Feedback.FormFields(FeedbackKind.Bug, "Eraser misses\nstrokes", "Steps & more", "Build abc1234", " me@example.com ");
        Assert.Equal("Quill [Bug] Eraser misses strokes", f["_subject"]);
        Assert.Equal("Bug", f["kind"]);
        Assert.Equal("Steps & more\n\n---\nBuild abc1234", f["message"]);
        Assert.Equal("me@example.com", f["email"]);
    }

    [Fact]
    public void LeavesOutTheReplyAddressUnlessItLooksReal()
    {
        Assert.False(Feedback.FormFields(FeedbackKind.Idea, "", "", null, null).ContainsKey("email"));
        Assert.False(Feedback.FormFields(FeedbackKind.Idea, "", "", null, "not an email").ContainsKey("email"));
        Assert.True(Feedback.IsValidEmail("a.b@c.co"));
        Assert.False(Feedback.IsValidEmail("a@b"));
    }

    [Fact]
    public void EmptyFeedbackStillReadsWell()
    {
        Assert.Equal("[Idea] Feedback from the app", Feedback.Title(FeedbackKind.Idea, "  "));
        Assert.Equal("(No details given.)", Feedback.Body(null, null));
    }

    [Fact]
    public void OnlyAcceptsPlainFormIds()
    {
        Assert.True(Feedback.IsValidFormId("xyzabcde"));
        Assert.False(Feedback.IsValidFormId(""));
        Assert.False(Feedback.IsValidFormId("../evil"));
        Assert.Equal("https://formspree.io/f/xyzabcde", Feedback.FormUrl("xyzabcde"));
    }
}

public class WidgetLayoutTests
{
    private static readonly string[] Defaults = { "stats", "recent", "changelog", "feedback" };

    [Fact]
    public void KeepsSavedOrderDropsUnknownAndAppendsNew()
    {
        Assert.Equal(new[] { "feedback", "stats", "recent", "changelog" }, WidgetLayout.Resolve("feedback, stats,gone,stats", Defaults));
        Assert.Equal(Defaults, WidgetLayout.Resolve(null, Defaults));
        Assert.Equal("a,b", WidgetLayout.Serialize(new[] { "a", "b" }));
    }

    [Fact]
    public void MergedWidgetsTakeTheFirstOldPlace()
    {
        string[] now = { "stats", "recent", "updates" };
        var renamed = new Dictionary<string, string> { ["changelog"] = "updates", ["feedback"] = "updates" };
        Assert.Equal(new[] { "updates", "stats", "recent" }, WidgetLayout.Resolve("feedback,stats,changelog,recent", now, renamed));
        Assert.Equal(new[] { "stats", "recent", "updates" }, WidgetLayout.Resolve("stats,recent,changelog,feedback", now, renamed));
    }
}
