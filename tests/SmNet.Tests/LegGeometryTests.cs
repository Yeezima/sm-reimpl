using System.Numerics;
using SmContent;
using SmFormats.Havok;

namespace SmNet.Tests;

/// <summary>
/// Batch strafe-legs-1206: the leg rules' engine-free maths (<see cref="LegGeometry"/>, <see cref="HavokFootIkLeg"/>). Synthetic legs in the rig's frame (X right, Y forward, Z up);
/// no original data.
/// </summary>
public class LegGeometryTests
{
    static readonly Vector3 Up = Vector3.UnitZ;
    static readonly Vector3 LHip = new(-0.12f, 0f, 1.0f), RHip = new(0.12f, 0f, 1.0f);

    /// <summary>A leg from <paramref name="hip"/> with its knee forward of the hip-ankle line by <paramref name="kneeForward"/> (m) and its ankle at <paramref name="ankle"/>.</summary>
    static LegPoints Leg(Vector3 hip, Vector3 ankle, float kneeForward = 0.08f) =>
        new(hip, (hip + ankle) * 0.5f + new Vector3(0f, kneeForward, 0f), ankle, ankle + new Vector3(0f, 0.2f, -0.05f));

    [Fact]
    public void LateralSeparationIsPositiveApartAndNegativeCrossed()
    {
        Assert.Equal(0.30f, LegGeometry.LateralSeparation(LHip, RHip, new(-0.15f, 0f, 0.1f), new(0.15f, 0f, 0.1f), Up), 3);
        Assert.True(LegGeometry.LateralSeparation(LHip, RHip, new(0.1f, 0.2f, 0.1f), new(-0.1f, -0.2f, 0.1f), Up) < 0f);
        // The hips' axis follows a turned pelvis: hips along Y make "right" the Y axis.
        Assert.Equal(0.2f, LegGeometry.LateralSeparation(new(0, -0.1f, 1), new(0, 0.1f, 1), new(0, -0.1f, 0), new(0, 0.1f, 0), Up), 3);
    }

    [Fact]
    public void SegmentDistanceHandlesParallelCrossingAndEndCases()
    {
        Assert.Equal(1f, LegGeometry.SegmentDistance(new(0, 0, 0), new(0, 0, 1), new(1, 0, 0), new(1, 0, 1)), 4);   // parallel
        Assert.Equal(0.5f, LegGeometry.SegmentDistance(new(-1, 0, 0), new(1, 0, 0), new(0, -1, 0.5f), new(0, 1, 0.5f)), 4);   // crossing above
        Assert.Equal(1f, LegGeometry.SegmentDistance(new(0, 0, 0), new(1, 0, 0), new(2, 0, 0), new(3, 0, 0)), 4);   // end to end
        Assert.Equal(0f, LegGeometry.SegmentDistance(new(-1, 0, 0), new(1, 0, 0), new(0, -1, 0), new(0, 1, 0)), 4);   // touching
    }

    [Fact]
    public void LegDistanceFallsWhenAStepPassesThroughTheOtherLeg()
    {
        var planted = Leg(RHip, new(0.12f, 0f, 0.1f));
        var apart = Leg(LHip, new(-0.15f, 0f, 0.1f));
        var through = Leg(LHip, new(0.12f, 0.02f, 0.12f));   // the left boot passing the right ankle
        Assert.True(LegGeometry.LegDistance(apart, planted) > 0.2f);
        Assert.True(LegGeometry.LegDistance(through, planted) < 0.05f);
    }

    [Fact]
    public void KneeHingeMeasuresOnHingeReversedAndSideways()
    {
        // Hinge axis -X with sign +1: hip-knee x knee-ankle of a forward knee points along -X.
        var hip = new Vector3(0f, 0f, 1f); var ankle = new Vector3(0f, 0f, 0.1f);
        var axis = -Vector3.UnitX;
        var right = Vector3.UnitX;
        var forward = LegGeometry.Knee(hip, new(0f, 0.15f, 0.55f), ankle, axis, 1f, right, Up, false);
        Assert.InRange(forward.HingeDegrees, 0f, 0.1f);
        Assert.InRange(forward.ForwardDegrees, -0.1f, 0.1f);
        Assert.True(forward.FlexDegrees > 20f);
        var reversed = LegGeometry.Knee(hip, new(0f, -0.15f, 0.55f), ankle, axis, 1f, right, Up, false);
        Assert.InRange(reversed.HingeDegrees, 179.9f, 180f);
        Assert.InRange(MathF.Abs(reversed.ForwardDegrees), 179.9f, 180f);
        var outward = LegGeometry.Knee(hip, new(0.15f, 0f, 0.55f), ankle, axis, 1f, right, Up, false);
        Assert.InRange(outward.HingeDegrees, 89.9f, 90.1f);
        Assert.InRange(outward.ForwardDegrees, 89.9f, 90.1f);   // the right knee pointing right: outward
        var straight = LegGeometry.Knee(hip, new(0f, 0f, 0.55f), ankle, axis, 1f, right, Up, false);
        Assert.True(float.IsNaN(straight.HingeDegrees));
        Assert.Equal(1f, LegGeometry.HingeSign(hip, new(0f, 0.15f, 0.55f), ankle, axis));
        Assert.Equal(-1f, LegGeometry.HingeSign(hip, new(0f, -0.15f, 0.55f), ankle, axis));
    }

    [Fact]
    public void HingeBendKeepsAPoseWithinToleranceAndTurnsOneBeyondIt()
    {
        var u = -Vector3.UnitZ; var axis = -Vector3.UnitX;   // the hinge's bend: u x axis = +Y (forward)
        var within = Vector3.Normalize(new Vector3(0.1f, 1f, 0f));   // 5.7 degrees off
        var kept = LegGeometry.HingeBend(within, u, axis, 1f, 15f, out bool changed);
        Assert.False(changed);
        Assert.True(Vector3.Distance(within, kept) < 1e-5f);
        var sideways = LegGeometry.HingeBend(new Vector3(1f, 0.2f, 0f), u, axis, 1f, 15f, out changed);
        Assert.True(changed);
        Assert.InRange(MathF.Acos(Vector3.Dot(sideways, Vector3.UnitY)) * 180f / MathF.PI, 14.9f, 15.1f);
        Assert.True(sideways.X > 0f);   // turned toward the hinge from the side it was on
        var reversed = LegGeometry.HingeBend(new Vector3(0.01f, -1f, 0f), u, axis, 1f, 15f, out changed);
        Assert.True(changed);
        Assert.True(reversed.Y > 0.9f);
        var none = LegGeometry.HingeBend(Vector3.Zero, u, axis, 1f, 15f, out changed);   // a straight leg bends along the hinge (not backwards)
        Assert.True(changed);
        Assert.Equal(1f, none.Y, 4);
    }

    [Fact]
    public void KeepApartMovesOnlyTheMovableAnkleAndOnlyWhenTooClose()
    {
        var l = new Vector3(0.1f, 0f, 0.1f); var r = new Vector3(0.12f, 0f, 0.1f);
        float before = LegGeometry.KeepApart(ref l, ref r, LHip, RHip, Up, 0.1f, leftShare: 1f, rightShare: 0f);
        Assert.Equal(0.02f, before, 4);
        Assert.Equal(new Vector3(0.12f, 0f, 0.1f), r);
        Assert.Equal(0.1f, LegGeometry.LateralSeparation(LHip, RHip, l, r, Up), 4);
        var l2 = new Vector3(-0.2f, 0f, 0.1f); var r2 = new Vector3(0.2f, 0f, 0.1f);
        LegGeometry.KeepApart(ref l2, ref r2, LHip, RHip, Up, 0.1f);
        Assert.Equal(new Vector3(-0.2f, 0f, 0.1f), l2);
        var l3 = l2; var r3 = r2;
        LegGeometry.KeepApart(ref l3, ref r3, LHip, RHip, Up, 1.0f, 0f, 0f);   // both held: unchanged
        Assert.Equal(l2, l3);
    }

    [Fact]
    public void HingeInThighCarriesTheCalfAxisThroughTheReferenceRotation()
    {
        var q = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f);
        var h = LegGeometry.HingeInThigh(q, LegGeometry.KneeAxisInCalf);
        Assert.Equal(1f, h.X, 4);
        Assert.Equal(Vector3.UnitZ, LegGeometry.KneeAxisInCalf);
    }

    [Fact]
    public void FootIkLegPlausibility()
    {
        var ok = new HavokFootIkLeg(Vector3.UnitZ, new(0.33f, 0, 0), 0.2f, 0.5f, 0.7f, -0.1f, 180f, 0f, 4, 5, 6);
        Assert.True(ok.Plausible);
        Assert.False((ok with { KneeAxisLocal = new Vector3(0, 0, 3) }).Plausible);
        Assert.False((ok with { MinKneeAngleDegrees = 190f }).Plausible);
        Assert.False((ok with { KneeIndex = 4 }).Plausible);
    }
}
