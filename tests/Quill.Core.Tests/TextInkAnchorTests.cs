using System.Text;
using Quill.Core.Ink;
using Quill.Core.Model;
using Quill.Core.Storage;

namespace Quill.Core.Tests;

/// <summary>Write-over-text ink following the text it was written over (TextInkAnchors).</summary>
public class TextInkAnchorTests
{
    /// <summary>Blocks a, b, c... stacked from y = 100 with the given heights.</summary>
    private static List<AnchorSlot> Layout(params (string Id, double Height)[] blocks)
    {
        var list = new List<AnchorSlot>();
        double y = 100;
        foreach (var (id, h) in blocks)
        {
            list.Add(new AnchorSlot(id, new EditorSlot(y, h), Linkable: id != "ink"));
            y += h;
        }
        return list;
    }

    private static Stroke Mark(float top, float bottom) =>
        new() { Width = 2, Points = { new(50, top), new(120, bottom) } };

    private static float Top(Stroke s) => s.Points.Min(p => p.Y);

    [Fact]
    public void InkMovesWithItsBlockWhenTextAboveGrows()
    {
        var anchors = new TextInkAnchors();
        var onB = Mark(140, 150);   // over b (130..160)
        var onA = Mark(105, 115);   // over a (100..130)
        var ink = new List<Stroke> { onA, onB };
        anchors.Reset(Layout(("a", 30), ("b", 30), ("c", 30)));

        // Typing a line into a: a grows by 20, everything below moves down.
        var moved = anchors.Update(ink, Layout(("a", 50), ("b", 30), ("c", 30)));

        Assert.True(moved);
        Assert.Equal(160, Top(onB), 3);
        Assert.Equal(105, Top(onA), 3); // a's top didn't move, so neither does its ink
    }

    [Fact]
    public void InkOverTheTitleNeverMoves()
    {
        var anchors = new TextInkAnchors();
        var title = Mark(40, 60);
        var ink = new List<Stroke> { title };
        anchors.Reset(Layout(("a", 30)));
        anchors.Update(ink, new List<AnchorSlot> { new("a", new EditorSlot(140, 30)) });
        Assert.Equal(40, Top(title), 3);
        Assert.Null(anchors.AnchorOf(title));
    }

    [Fact]
    public void InkTravelsWithADraggedBlock()
    {
        var anchors = new TextInkAnchors();
        var onA = Mark(105, 120);
        var ink = new List<Stroke> { onA };
        anchors.Reset(Layout(("a", 30), ("b", 40), ("c", 50)));

        // a dragged below c: b and c move up 30, a now starts at 100 + 40 + 50.
        anchors.Update(ink, Layout(("b", 40), ("c", 50), ("a", 30)));

        Assert.Equal(195, Top(onA), 3);
        Assert.Equal("a", anchors.AnchorOf(onA));
    }

    [Fact]
    public void InkOfADeletedBlockLeavesWithItAndComesBackOnUndo()
    {
        var anchors = new TextInkAnchors();
        var onB = Mark(140, 150);
        var onC = Mark(170, 180);
        var ink = new List<Stroke> { onB, onC };
        anchors.Reset(Layout(("a", 30), ("b", 30), ("c", 30)));

        anchors.Update(ink, Layout(("a", 30), ("c", 30)), deleted: new[] { "b" });
        Assert.Equal(new[] { onC }, ink);
        Assert.Equal(140, Top(onC), 3); // c moved up into b's place
        Assert.True(anchors.HasDetached);

        anchors.Update(ink, Layout(("a", 30), ("b", 30), ("c", 30)));
        Assert.Equal(new[] { onB, onC }, ink);
        Assert.Equal(140, Top(onB), 3);
        Assert.Equal(170, Top(onC), 3);
        Assert.False(anchors.HasDetached);
    }

    [Fact]
    public void InkOfAMergedBlockStaysPut()
    {
        var anchors = new TextInkAnchors();
        var onB = Mark(140, 150);
        var ink = new List<Stroke> { onB };
        anchors.Reset(Layout(("a", 30), ("b", 30)));

        // Backspace at the start of b: its text joins a, which grows by b's height.
        anchors.Update(ink, Layout(("a", 60)));

        Assert.Single(ink);
        Assert.Equal(140, Top(onB), 3);
        Assert.Equal("a", anchors.AnchorOf(onB));
    }

    [Fact]
    public void SplittingABlockHandsInkOverToTheNewBlock()
    {
        var anchors = new TextInkAnchors();
        var lower = Mark(165, 175); // over the second half of a (100..190)
        var ink = new List<Stroke> { lower };
        anchors.Reset(Layout(("a", 90)));

        anchors.Update(ink, Layout(("a", 60), ("new", 30)));
        Assert.Equal(165, Top(lower), 3);
        Assert.Equal("new", anchors.AnchorOf(lower));

        // Text typed into a now pushes that ink down with the new block.
        anchors.Update(ink, Layout(("a", 80), ("new", 30)));
        Assert.Equal(185, Top(lower), 3);
    }

    [Fact]
    public void RoundingInTheSavedLayoutDoesntMoveInk()
    {
        var anchors = new TextInkAnchors();
        var s = Mark(140, 150);
        var ink = new List<Stroke> { s };
        anchors.Reset(Layout(("a", 30), ("b", 30)));
        var opened = new List<AnchorSlot> { new("a", new EditorSlot(100.04, 30.3)), new("b", new EditorSlot(130.34, 30)) };
        anchors.Update(ink, opened);
        Assert.Equal(140, Top(s), 3);

        // After that, every change counts.
        anchors.Update(ink, new List<AnchorSlot> { new("a", new EditorSlot(100.04, 30.6)), new("b", new EditorSlot(130.64, 30)) });
        Assert.Equal(140.3, Top(s), 3);
    }

    [Fact]
    public void WithoutASavedLayoutTheFirstUpdateOnlyRecords()
    {
        var anchors = new TextInkAnchors();
        var s = Mark(140, 150);
        var ink = new List<Stroke> { s };
        anchors.Reset();
        Assert.False(anchors.Update(ink, Layout(("a", 60), ("b", 30))));
        Assert.Equal(140, Top(s), 3);
    }

    [Fact]
    public void ChangesCompose()
    {
        // While a page loads, blocks can pass through odd sizes; the ink ends up right once they settle.
        var anchors = new TextInkAnchors();
        var onC = Mark(170, 180);
        var ink = new List<Stroke> { onC };
        anchors.Reset(Layout(("a", 30), ("b", 30), ("c", 30)));
        anchors.Update(ink, Layout(("a", 0), ("b", 0), ("c", 30)));
        anchors.Update(ink, Layout(("a", 45), ("b", 30), ("c", 30)));
        Assert.Equal(185, Top(onC), 3);
    }

    [Fact]
    public void RelocateTiesMovedInkToTheBlockUnderIt()
    {
        var anchors = new TextInkAnchors();
        var s = Mark(105, 115);
        var ink = new List<Stroke> { s };
        anchors.Reset(Layout(("a", 30), ("b", 30)));
        Assert.Equal("a", anchors.AnchorOf(s));
        InkGeometry.Translate(s, 0, 35);
        anchors.Relocate(new[] { s });
        Assert.Equal("b", anchors.AnchorOf(s));
    }

    [Fact]
    public void InkReachingIntoTheNextBlockJoinsThem()
    {
        var anchors = new TextInkAnchors();
        var layout = Layout(("a", 30), ("b", 30), ("c", 30), ("d", 30));
        anchors.Reset(layout);
        var across = Mark(110, 150);   // middle in b's slot (130..160)... starts in a
        var alone = Mark(195, 205);    // over d only
        var groups = anchors.Groups(new[] { across, alone }, layout);
        Assert.Equal(groups[0], groups[1]);
        Assert.True(groups[0] >= 0);
        Assert.Equal(-1, groups[2]);
        Assert.True(groups[3] >= 0);
        Assert.NotEqual(groups[0], groups[3]);
    }

    [Fact]
    public void DescendersDontJoinBlocks()
    {
        var anchors = new TextInkAnchors();
        var layout = Layout(("a", 30), ("b", 30));
        anchors.Reset(layout);
        var descender = Mark(110, 134); // 4 DIP into b
        var groups = anchors.Groups(new[] { descender }, layout);
        Assert.NotEqual(groups[0], groups[1]);
    }

    [Fact]
    public void DrawingAreasNeverJoinAGroup()
    {
        var anchors = new TextInkAnchors();
        var layout = Layout(("a", 30), ("ink", 100), ("c", 30));
        anchors.Reset(layout);
        var across = Mark(110, 250); // from a, across the drawing area, into c: tied to the drawing area under its middle
        var fromA = Mark(105, 150);  // from a well into the drawing area
        var groups = anchors.Groups(new[] { across, fromA }, layout);
        Assert.Equal(-1, groups[1]);
        Assert.True(groups[0] >= 0);
        Assert.Equal(-1, groups[2]);
    }

    [Fact]
    public void ExtendWidensToWholeGroups()
    {
        var groups = new[] { -1, 0, 0, 0, -1, 1 };
        Assert.Equal((1, 3), TextInkAnchors.Extend(groups, 2, 2));
        Assert.Equal((0, 3), TextInkAnchors.Extend(groups, 0, 1));
        Assert.Equal((4, 4), TextInkAnchors.Extend(groups, 4, 4));
    }

    [Fact]
    public void StretchedAreasJoinBlocksWithoutInkCrossing()
    {
        var anchors = new TextInkAnchors();
        var layout = Layout(("a", 30), ("b", 30), ("c", 30), ("d", 30));
        anchors.Reset(layout);
        var onA = Mark(105, 115);
        var groups = anchors.Groups(new[] { onA }, layout, new[] { true, true, false, false });
        Assert.Equal(groups[0], groups[1]);
        Assert.Equal(groups[0], groups[2]);
        Assert.Equal(-1, groups[3]);
        Assert.Equal(new[] { (0, 2) }, TextInkAnchors.Areas(groups));
    }

    [Fact]
    public void StretchingStopsAtDrawingAreas()
    {
        var anchors = new TextInkAnchors();
        var layout = Layout(("a", 30), ("ink", 100), ("c", 30));
        anchors.Reset(layout);
        var groups = anchors.Groups(new[] { Mark(105, 115) }, layout, new[] { true, true, false });
        Assert.Equal(-1, groups[1]);
        Assert.Equal(new[] { 0 }, TextInkAnchors.EdgeStops(layout, groups, 0, 0, top: false));
    }

    [Fact]
    public void EdgesGrowOverNeighboursAndShrinkWithoutCuttingWriting()
    {
        var layout = Layout(("a", 30), ("b", 30), ("c", 30), ("d", 30), ("e", 30));
        // Writing joins c and d; the area was stretched over b by hand.
        var inkGroups = new[] { -1, -1, 0, 0, -1 };
        Assert.Equal(new[] { 0, 1, 2 }, TextInkAnchors.EdgeStops(layout, inkGroups, 1, 3, top: true));
        Assert.Equal(new[] { 1, 3, 4 }, TextInkAnchors.EdgeStops(layout, inkGroups, 1, 3, top: false));
    }

    [Fact]
    public void JoinNextIsSavedAndLoaded()
    {
        var page = new Page();
        page.Blocks.Add(new Block { Type = BlockType.Paragraph, Text = "a", JoinNext = true });
        page.Blocks.Add(new Block { Type = BlockType.Paragraph, Text = "b" });
        var bytes = PageFile.Serialize(page);
        Assert.Contains("\"joinNext\": true", Encoding.UTF8.GetString(bytes));
        var back = PageFile.Deserialize(bytes);
        Assert.True(back.Blocks[0].JoinNext);
        Assert.False(back.Blocks[1].JoinNext);
    }

    [Fact]
    public void AnAreaWithNoWritingLeftIsGone()
    {
        var anchors = new TextInkAnchors();
        var layout = Layout(("a", 30), ("b", 30), ("c", 30));
        anchors.Reset(layout);
        var joins = new[] { true, true, false };
        var groups = anchors.Groups(Array.Empty<Stroke>(), layout, joins);
        Assert.Equal(new[] { -1, -1, -1 }, groups);
        Assert.Empty(TextInkAnchors.Areas(groups));
        Assert.Equal(new[] { 0, 1 }, TextInkAnchors.StaleJoins(groups, joins));

        // With writing on b the stretched area is still there, and nothing is stale.
        var withInk = anchors.Groups(new[] { Mark(140, 150) }, layout, joins);
        Assert.Equal(new[] { (0, 2) }, TextInkAnchors.Areas(withInk));
        Assert.Empty(TextInkAnchors.StaleJoins(withInk, joins));
    }
}
