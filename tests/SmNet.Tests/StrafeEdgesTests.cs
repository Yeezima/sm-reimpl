using System.Numerics;
using SmContent;

namespace SmNet.Tests;

/// <summary>Batch strafe-legs-1206 L2: the strafe start / stop rules' engine-free maths (<see cref="StrafeEdges"/>). Synthetic positions in the rig's frame (X right, Y forward, Z up); no original data.</summary>
public class StrafeEdgesTests
{
    [Fact]
    public void StrafesAreTheSidewaysAndDiagonalHeadings()
    {
        Assert.True(StrafeEdges.IsStrafe(-4.5f, 0f));      // left
        Assert.True(StrafeEdges.IsStrafe(3f, 3f));         // forward right diagonal
        Assert.True(StrafeEdges.IsStrafe(-3f, -3f));       // back left diagonal
        Assert.False(StrafeEdges.IsStrafe(0f, 6.5f));      // forward
        Assert.False(StrafeEdges.IsStrafe(1f, -4.5f));     // back, slightly right (13 degrees)
        Assert.False(StrafeEdges.IsStrafe(0.1f, 0f));      // too slow to have a heading
        Assert.False(StrafeEdges.IsStrafe(float.NaN, 0f));
    }

    [Fact]
    public void StartsOnTheFootOfTheStrafesSide()
    {
        Assert.Equal(0.5f, StrafeEdges.StartPhase(-1f));   // left: from the right foot's plant, the left boot steps out
        Assert.Equal(0f, StrafeEdges.StartPhase(1f));
    }

    [Fact]
    public void AStepClearOfTheOtherBootIsStraight()
    {
        var start = new Vector3(-0.3f, -0.3f, 0.1f); var end = new Vector3(-0.3f, 0.4f, 0.1f); var other = new Vector3(0.15f, 0f, 0.1f);
        Assert.Equal(0f, StrafeEdges.Intrusion(start, end, other));
        Assert.Equal(Vector3.Zero, StrafeEdges.ArcOffset(start, end, other, 0.5f, Vector3.UnitY));
    }

    [Fact]
    public void AStepThroughTheOtherBootBowsAroundIt()
    {
        // The right boot crossed to the left of the planted left boot steps back to the right, straight through the left boot's spot.
        var start = new Vector3(-0.30f, 0.02f, 0.1f); var end = new Vector3(0.30f, -0.02f, 0.1f); var other = new Vector3(0f, 0f, 0.1f);
        Assert.True(StrafeEdges.Intrusion(start, end, other) > 0.2f);
        for (int i = 1; i < 20; i++)
        {
            float u = i / 20f;
            var at = Vector3.Lerp(start, end, u) + StrafeEdges.ArcOffset(start, end, other, u, Vector3.UnitY);
            Assert.Equal(0.1f, at.Z, 4);   // the bow is horizontal (the lift stays the caller's)
        }
        var mid = Vector3.Lerp(start, end, 0.5f) + StrafeEdges.ArcOffset(start, end, other, 0.5f, Vector3.UnitY);
        Assert.True(new Vector2(mid.X - other.X, mid.Y - other.Y).Length() >= StrafeEdges.StepClearance - 0.01f);
        // The path just passing on the hips' front side bows further out on that side; the ends do not move.
        Assert.Equal(Vector3.Zero, StrafeEdges.ArcOffset(start, end, other, 0f, Vector3.UnitY));
        Assert.True(StrafeEdges.ArcOffset(start, end, other, 1f, Vector3.UnitY).Length() < 1e-6f);
        var behind = StrafeEdges.ArcOffset(new(-0.3f, -0.05f, 0f), new(0.3f, -0.05f, 0f), other, 0.5f, Vector3.UnitY);
        Assert.True(behind.Y < 0f);   // the path passes behind the boot: it bows further behind, not through it to the front
    }

    [Fact]
    public void TheBowIsCapped()
    {
        var off = StrafeEdges.ArcOffset(new(-0.3f, 0f, 0f), new(0.3f, 0f, 0f), Vector3.Zero, 0.5f, Vector3.UnitY);
        Assert.True(off.Length() <= StrafeEdges.MaxArc + 1e-5f);
        Assert.True(off.Y > 0f);   // straight through: around the preferred (front) side
    }

    [Fact]
    public void TheBootThatWouldCrossStepsFirst()
    {
        // Left boot planted at its spot's side; the right boot is crossed over to the left and must come back past it. Stepping the right boot first (around the left boot where it stands)
        // and the left after is no better than the other way round here, so pick a case where one order clearly wins: the left boot's spot lies on the right boot's path.
        var l0 = new Vector3(-0.15f, 0.3f, 0f); var l1 = new Vector3(-0.15f, 0f, 0f);     // left: steps back to the middle row
        var r0 = new Vector3(-0.35f, -0.05f, 0f); var r1 = new Vector3(0.15f, -0.05f, 0f); // right: crossed, steps right along the middle row
        Assert.Equal(1, StrafeEdges.FirstStep(l0, l1, r0, r1));   // the right boot first: the left boot still stands well ahead of its path
        Assert.Null(StrafeEdges.FirstStep(new(-0.3f, 0, 0), new(-0.3f, 0.2f, 0), new(0.3f, 0, 0), new(0.3f, -0.2f, 0)));   // both clear: the caller's order
    }

    [Fact]
    public void ALatchedBowSideDoesNotFlipWhenTheOtherBootDriftsAcrossThePath()
    {
        // Review M4: the other boot a few millimetres off the path line, then drifting across it while the body settles.
        var start = new Vector3(-0.3f, 0f, 0f); var end = new Vector3(0.3f, 0f, 0f);
        var before = new Vector3(0f, -0.004f, 0f); var after = new Vector3(0f, 0.004f, 0f);
        float side = StrafeEdges.ArcSide(start, end, before, Vector3.UnitY);
        Assert.Equal(1f, side);   // the path passes in front of the boot: it bows to the front (+1, left of the step's direction +X)
        Assert.True(StrafeEdges.ArcOffset(start, end, after, 0.5f, Vector3.UnitY).Y < 0f);           // decided afresh it flips behind
        var latched = StrafeEdges.ArcOffset(start, end, after, 0.5f, Vector3.UnitY, side);
        Assert.True(latched.Y > 0.15f);                                                                // latched it stays in front
        // ...and keeps the clearance from the boot now on that side (the depth counts the drift): a boot 3 cm in front of the line.
        var drifted = new Vector3(0f, 0.03f, 0f);
        var mid = StrafeEdges.ArcOffset(start, end, drifted, 0.5f, Vector3.UnitY, side);
        Assert.True(mid.Y - drifted.Y >= StrafeEdges.StepClearance - 1e-3f);
        Assert.Equal(StrafeEdges.ArcOffset(start, end, before, 0.5f, Vector3.UnitY), StrafeEdges.ArcOffset(start, end, before, 0.5f, Vector3.UnitY, side));
        // No bow needed: no side to latch.
        Assert.Equal(0f, StrafeEdges.ArcSide(new(-0.3f, -0.3f, 0f), new(-0.3f, 0.4f, 0f), new(0.15f, 0f, 0f), Vector3.UnitY));
    }

    [Fact]
    public void NonFiniteStepPositionsGiveNoBow()
    {
        var nan = new Vector3(float.NaN, 0f, 0f);
        Assert.Equal(Vector3.Zero, StrafeEdges.ArcOffset(nan, new(0.3f, 0f, 0f), Vector3.Zero, 0.5f, Vector3.UnitY));
        Assert.Equal(Vector3.Zero, StrafeEdges.ArcOffset(new(-0.3f, 0f, 0f), new(0.3f, 0f, 0f), nan, 0.5f, Vector3.UnitY, 1f));
        Assert.Equal(0f, StrafeEdges.ArcSide(nan, new(0.3f, 0f, 0f), Vector3.Zero, Vector3.UnitY));
    }

    [Fact]
    public void OnlyAStartFromStandingIsAStart()
    {
        const double gap = 0.25; const float from = 0.5f;
        // Review M3: a roll, jump, melee or sprint exit long after the last gait frame (the standing flags cleared by the action, the damper still fast) is not a start.
        Assert.False(StrafeEdges.FromStanding(prevStanding: false, wasStanding: false, sinceGaitSeconds: 1.2, damperSpeed: 5f, gap, from, flagsKnown: true));
        Assert.False(StrafeEdges.FromStanding(false, false, double.PositiveInfinity, 0f, gap, from, true));
        // The body stood planted last frame (or still does this frame): a start.
        Assert.True(StrafeEdges.FromStanding(true, false, 3.0, 0f, gap, from, true));
        Assert.True(StrafeEdges.FromStanding(false, true, double.PositiveInfinity, 0f, gap, from, true));
        // A quick return to the gait: the damped speed decides, as before.
        Assert.True(StrafeEdges.FromStanding(false, false, 0.1, 0.2f, gap, from, true));
        Assert.False(StrafeEdges.FromStanding(true, true, 0.1, 3f, gap, from, true));
        // Without standing flags (turns off): as before, a long gap counts.
        Assert.True(StrafeEdges.FromStanding(false, false, 1.2, 5f, gap, from, false));
    }
}
