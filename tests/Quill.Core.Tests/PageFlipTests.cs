using Quill.Core.Navigation;

namespace Quill.Core.Tests;

public class PageFlipTests
{
    [Fact]
    public void APageTakesTwoNotchesAndAFolderSix()
    {
        var f = new PageFlip();
        Assert.False(f.Scroll(120, false, 0));
        Assert.True(f.Scroll(120, false, 100));
        for (var i = 0; i < 5; i++) Assert.False(f.Scroll(120, true, 1000 + i * 100));
        Assert.True(f.Scroll(120, true, 1500));
    }

    [Fact]
    public void AFastSpinIsLimited()
    {
        var f = new PageFlip();
        var flips = Enumerable.Range(0, 100).Count(i => f.Scroll(120, false, i * 10)); // 100 notches in a second
        Assert.InRange(flips, 2, 5);
    }

    [Fact]
    public void PausingOrTurningBackStartsAgain()
    {
        var f = new PageFlip();
        Assert.False(f.Scroll(120, false, 0));
        Assert.False(f.Scroll(-120, false, 100));
        Assert.True(f.Scroll(-120, false, 200));
        Assert.False(f.Scroll(120, false, 1000));
        Assert.False(f.Scroll(120, false, 1000 + PageFlip.ForgetMs + 1));
    }

    [Fact]
    public void NeighbourWalksTheFolderThenTheNotebook()
    {
        using var t = new TempLibrary();
        var store = t.Library.Store;
        var nb = store.CreateNotebook("School");
        var a = store.CreateSection(nb.Id, "A");
        store.CreateSection(nb.Id, "Empty");
        var b = store.CreateSection(nb.Id, "B");
        var other = store.CreateNotebook("Other");
        store.CreatePage(store.CreateSection(other.Id, "X").Id, "Elsewhere");
        var a1 = store.CreatePage(a.Id, "a1");
        var a2 = store.CreatePage(a.Id, "a2");
        var b1 = store.CreatePage(b.Id, "b1");

        var next = PageFlip.Neighbour(store, a1.Id, true)!.Value;
        Assert.Equal((a2.Id, false), (next.Page.Id, next.OtherFolder));
        next = PageFlip.Neighbour(store, a2.Id, true)!.Value;
        Assert.Equal((b1.Id, b.Id, true), (next.Page.Id, next.Folder.Id, next.OtherFolder));
        Assert.Null(PageFlip.Neighbour(store, b1.Id, true)); // never leaves the notebook
        Assert.Equal(a2.Id, PageFlip.Neighbour(store, b1.Id, false)!.Value.Page.Id);
        Assert.Null(PageFlip.Neighbour(store, a1.Id, false));

        var slices = PageFlip.Around(store, a2.Id, 4);
        Assert.Equal(new[] { (-1, "a1", "A", 1, 2), (0, "a2", "A", 2, 2), (1, "b1", "B", 1, 1) },
            slices.Select(s => (s.Offset, s.Title, s.Folder, s.Number, s.Count)));
        Assert.Equal(new[] { (true, false), (false, false), (false, true) }, slices.Select(s => (s.First, s.Last))); // the notebook's ends
        Assert.All(slices, s => Assert.Equal("School", s.Notebook));
        Assert.Equal(new[] { 0, 1 }, PageFlip.Around(store, a1.Id, 1).Select(s => s.Offset));
    }

    [Fact]
    public void ProgressFollowsTheScrollAndItsResistance()
    {
        var f = new PageFlip();
        f.Scroll(120, false, 0);
        Assert.Equal(0.5, f.Progress);
        f.Scroll(120, false, 100);
        Assert.Equal(0, f.Progress);
        f.Scroll(-180, true, 1000);
        Assert.Equal(-0.25, f.Progress);
    }
}
