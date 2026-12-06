using Quill.Core.Ink;

namespace Quill.Core.Tests;

public sealed class InkJoinTests
{
    private static BlockSlot Ink(float top, float bottom, bool pdf = false) => new(top, bottom, SlotKind.Ink, pdf);
    private static BlockSlot Empty(float top, float bottom) => new(top, bottom, SlotKind.EmptyText);
    private static BlockSlot Text(float top, float bottom) => new(top, bottom, SlotKind.Other);

    [Fact]
    public void InsideAnAreaJoinsIt()
    {
        var plan = InkJoin.Plan(new[] { Text(0, 30), Ink(40, 300) }, 100, 90, 120);
        Assert.Equal(new JoinPlan(1, 1, 1), plan);
        Assert.False(plan!.Value.Restructures);
    }

    [Fact]
    public void JustBelowAnAreaAcrossAnEmptyLineJoinsIt()
    {
        // Pen comes down on the empty paragraph under the area: the area grows down, nothing moves.
        var plan = InkJoin.Plan(new[] { Ink(0, 300), Empty(308, 338) }, 330, 320, 360);
        Assert.Equal(new JoinPlan(0, 0, 0), plan);
    }

    [Fact]
    public void FarBelowOrPastTextOpensANewArea()
    {
        Assert.Null(InkJoin.Plan(new[] { Ink(0, 300), Empty(308, 338) }, 300 + InkJoin.JoinDistance + 10, 400, 420));
        Assert.Null(InkJoin.Plan(new[] { Ink(0, 300), Text(308, 338) }, 320, 310, 330));
    }

    [Fact]
    public void JustAboveAnAreaMovesTheEmptyLinesBelowIt()
    {
        var plan = InkJoin.Plan(new[] { Text(0, 30), Empty(38, 68), Ink(76, 300) }, 50, 40, 70);
        Assert.Equal(new JoinPlan(1, 2, 2), plan);
        Assert.True(plan!.Value.Restructures);
    }

    [Fact]
    public void AbovePdfPageDoesNotJoin()
    {
        Assert.Null(InkJoin.Plan(new[] { Empty(0, 30), Ink(38, 900, pdf: true) }, 20, 10, 30));
    }

    [Fact]
    public void BridgingTwoAreasMergesThem()
    {
        var slots = new[] { Ink(0, 300), Empty(308, 338), Ink(346, 600) };
        // Starts in the gap below the first area and reaches down into the second.
        var plan = InkJoin.Plan(slots, 320, 310, 360);
        Assert.Equal(new JoinPlan(0, 0, 2), plan);
        // A short stroke that stays clear of the second area does not merge.
        Assert.Equal(new JoinPlan(0, 0, 0), InkJoin.Plan(slots, 200, 190, 220));
    }

    [Fact]
    public void BridgingNeverCrossesText()
    {
        var slots = new[] { Ink(0, 300), Text(308, 338), Ink(346, 600) };
        Assert.Equal(new JoinPlan(0, 0, 0), InkJoin.Plan(slots, 290, 280, 400));
    }
}
