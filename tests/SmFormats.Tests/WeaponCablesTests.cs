using System.Numerics;
using SmContent;
using Xunit;

namespace SmFormats.Tests;

/// <summary>
/// heavy-cables-1210: the heavy weapons' cables bent along a path (<see cref="CableRest"/>, <see cref="CableSolver"/>). Synthetic cables only (tubes of rings along an arc, twin tubes,
/// a belt of separate links); the install's three cables are checked by the probe recorded in the batch report, not here (no original bytes in tests).
/// </summary>
public class WeaponCablesTests
{
    /// <summary>A tube of <paramref name="rings"/> rings of 8 vertices along a half circle (the cable's loop round the marine's side), radius <paramref name="tube"/>.</summary>
    static Vector3[] Tube(float bend = 0.6f, float tube = 0.03f, int rings = 60, Vector3 offset = default, float gapEvery = 0f, float droop = 0f)
    {
        var points = new List<Vector3>();
        for (int r = 0; r < rings; r++)
        {
            if (gapEvery > 0f && r % 6 == 5) continue;   // a belt's separate links: every sixth ring missing
            float a = MathF.PI * r / (rings - 1);
            var centre = new Vector3(bend * MathF.Sin(a), bend * MathF.Cos(a), 1.3f - droop * MathF.Sin(a)) + offset;   // droop: the loop hangs below its ends   // from (0, bend) round +X to (0, -bend): front to back
            var tangent = Vector3.Normalize(new Vector3(MathF.Cos(a), -MathF.Sin(a), 0f));
            var n1 = Vector3.UnitZ;
            var n2 = Vector3.Cross(tangent, n1);
            for (int i = 0; i < 8; i++)
            {
                float b = MathF.Tau * i / 8;
                points.Add(centre + tube * (MathF.Cos(b) * n1 + MathF.Sin(b) * n2));
            }
        }
        return points.ToArray();
    }

    /// <summary>The weapon's body: a cloud near the front end (0, 0.6, 1.3).</summary>
    static readonly Vector3[] Gun = Enumerable.Range(0, 20).Select(i => new Vector3(-0.3f + i * 0.02f, 0.75f, 1.35f)).ToArray();

    static CableRest Rest(Vector3[]? vertices = null) => CableRest.Analyse(vertices ?? Tube(), Gun) ?? throw new Xunit.Sdk.XunitException("no strand");

    [Fact]
    public void A_tube_reads_as_one_strand_from_the_weapon_end_with_its_length_and_radius()
    {
        var rest = Rest();
        Assert.Equal(WeaponCables.Samples, rest.Count);
        Assert.True(rest.Positions[0].Y > 0.5f, $"sample 0 is the end near the gun: {rest.Positions[0]}");
        Assert.True(rest.Positions[^1].Y < -0.5f, $"the last sample is the far end: {rest.Positions[^1]}");
        Assert.InRange(rest.Length, MathF.PI * 0.6f * 0.97f, MathF.PI * 0.6f * 1.03f);   // the half circle's length
        Assert.InRange(rest.Radius, 0.025f, 0.035f);
        Assert.True(rest.MaxRestError < 1e-4f, $"the binding reproduces the rest shape: {rest.MaxRestError}");
        Assert.All(rest.VertexWeight, w => Assert.InRange(w, 0f, 1f));
        Assert.All(rest.VertexSample, k => Assert.InRange(k, 0, rest.Count - 2));
        for (int k = 1; k < rest.Count - 1; k++)   // the frames' +X follows the strand
        {
            var x = Vector3.Transform(Vector3.UnitX, rest.Rotations[k]);
            Assert.True(Vector3.Dot(x, Vector3.Normalize(rest.Positions[k + 1] - rest.Positions[k - 1])) > 0.99f);
        }
    }

    [Fact]
    public void Twin_tubes_and_a_belt_of_separate_links_read_as_one_strand()
    {
        var twin = Tube(offset: new Vector3(0f, 0f, 0.025f)).Concat(Tube(offset: new Vector3(0f, 0f, -0.025f))).ToArray();
        var twinRest = Rest(twin);
        Assert.InRange(twinRest.Length, MathF.PI * 0.6f * 0.95f, MathF.PI * 0.6f * 1.05f);
        var belt = Rest(Tube(gapEvery: 6f));
        Assert.InRange(belt.Length, MathF.PI * 0.6f * 0.95f, MathF.PI * 0.6f * 1.05f);
        Assert.True(belt.Positions[0].Y > 0.5f);
    }

    [Fact]
    public void Too_few_or_too_short_vertices_are_no_strand()
    {
        Assert.Null(CableRest.Analyse(new Vector3[5], Gun));
        Assert.Null(CableRest.Analyse(Enumerable.Range(0, 20).Select(i => new Vector3(i * 0.005f, 0f, 0f)).ToArray(), Gun));
    }

    static CableCapsule[] NoCapsules => [];

    [Fact]
    public void In_the_bind_pose_the_curve_is_the_rest_centreline()
    {
        var rest = Rest();
        var solver = new CableSolver(rest);
        solver.Solve(Matrix4x4.Identity, Matrix4x4.Identity, NoCapsules, -Vector3.UnitZ, CableTuning.Default);
        for (int k = 0; k < rest.Count; k++)
        {
            Assert.True(Vector3.Distance(rest.Positions[k], solver.Points[k]) < 1e-5f, $"sample {k}");
            Assert.True(MathF.Abs(Quaternion.Dot(rest.Rotations[k], solver.Rotations[k])) > 0.99999f, $"frame {k}");
        }
        Assert.Equal(1f, solver.LengthRatio, 3);
        Assert.Equal(0f, solver.Sag);
    }

    public static IEnumerable<object[]> Poses()
    {
        // weapon transform (aim up, swing, raise), pack transform (lean, twist)
        yield return [Matrix4x4.CreateRotationX(-0.6f, new Vector3(0, 0.4f, 1.6f)), Matrix4x4.Identity];
        yield return [Matrix4x4.CreateRotationZ(0.8f, new Vector3(0, 0, 1.3f)) * Matrix4x4.CreateTranslation(0.1f, 0.1f, 0.2f), Matrix4x4.CreateRotationZ(0.3f)];
        yield return [Matrix4x4.CreateTranslation(0.25f, -0.2f, 0.3f), Matrix4x4.CreateRotationY(0.25f, new Vector3(0, 0, 1.2f))];
        yield return [Matrix4x4.CreateRotationY(1.2f, new Vector3(0, 0.6f, 1.3f)), Matrix4x4.CreateRotationX(0.4f, new Vector3(0, 0, 1.2f))];
    }

    [Theory]
    [MemberData(nameof(Poses))]
    public void Both_ends_are_exactly_on_the_weapon_and_the_pack(Matrix4x4 weapon, Matrix4x4 pack)
    {
        var rest = Rest();
        var solver = new CableSolver(rest);
        solver.Solve(weapon, pack, BodyAcross(), -Vector3.UnitZ, CableTuning.Default);
        Assert.True(Vector3.Distance(Vector3.Transform(rest.Positions[0], weapon), solver.Points[0]) < 1e-5f, "weapon end");
        Assert.True(Vector3.Distance(Vector3.Transform(rest.Positions[^1], pack), solver.Points[^1]) < 1e-5f, "pack end");
        // The end frames are the rest frames carried by the weapon and the pack (the cable leaves the plug the way the model does).
        var x0 = Vector3.Transform(Vector3.UnitX, solver.Rotations[0]);
        Assert.True(Vector3.Dot(x0, Vector3.Normalize(Vector3.TransformNormal(Vector3.Transform(Vector3.UnitX, rest.Rotations[0]), weapon))) > 0.9999f);
        var x1 = Vector3.Transform(Vector3.UnitX, solver.Rotations[^1]);
        Assert.True(Vector3.Dot(x1, Vector3.Normalize(Vector3.TransformNormal(Vector3.Transform(Vector3.UnitX, rest.Rotations[^1]), pack))) > 0.9999f);
    }

    /// <summary>Capsules across the cable's path: a forearm through the loop's middle, a shoulder pad over its side, a torso inside the loop.</summary>
    static CableCapsule[] BodyAcross() =>
    [
        new(new Vector3(0.55f, -0.2f, 1.1f), new Vector3(0.62f, 0.2f, 1.5f), 0.12f),
        new(new Vector3(0.45f, -0.4f, 1.35f), new Vector3(0.45f, -0.4f, 1.45f), 0.18f),
        new(new Vector3(0f, 0f, 1.0f), new Vector3(0f, 0f, 1.9f), 0.27f),
        new(new Vector3(0.3f, 0.4f, 1.0f), new Vector3(0.35f, 0.42f, 1.5f), 0.1f),
    ];

    [Theory]
    [MemberData(nameof(Poses))]
    public void The_curve_stays_outside_the_capsules(Matrix4x4 weapon, Matrix4x4 pack)
    {
        var rest = Rest();
        var solver = new CableSolver(rest);
        var capsules = BodyAcross();
        var tuning = CableTuning.Default;
        solver.Solve(weapon, pack, capsules, -Vector3.UnitZ, tuning);
        for (int k = 0; k < rest.Count; k++)
        {
            if (MathF.Min(rest.Arc[k], rest.Length - rest.Arc[k]) < WeaponCables.EndRide) continue;   // the ends ride their weapon and pack
            foreach (var c in capsules)
                Assert.True(CableGeometry.AxisDistance(c, solver.Points[k]) >= c.Radius + rest.Radius + tuning.Clearance - 1e-4f,
                    $"sample {k} at {solver.Points[k]} is inside the capsule {c} ({CableGeometry.AxisDistance(c, solver.Points[k]):F3})");
        }
        // Between samples the cable's axis never enters a capsule's core either.
        for (int k = 0; k + 1 < rest.Count; k++)
            for (int j = 1; j < 4; j++)
            {
                var p = Vector3.Lerp(solver.Points[k], solver.Points[k + 1], j / 4f);
                if (MathF.Min(rest.Arc[k], rest.Length - rest.Arc[k + 1]) < WeaponCables.EndRide) continue;
                foreach (var c in capsules) Assert.True(CableGeometry.AxisDistance(c, p) >= c.Radius, $"between samples {k} and {k + 1}");
            }
    }

    [Fact]
    public void A_pose_that_puts_a_capsule_on_the_rest_curve_pushes_it_out_and_keeps_both_ends()
    {
        var rest = Rest();
        var solver = new CableSolver(rest);
        var arm = new CableCapsule(rest.Positions[16] - new Vector3(0, 0, 0.3f), rest.Positions[16] + new Vector3(0, 0, 0.3f), 0.12f);   // an arm right through the cable's middle
        Assert.True(solver.Solve(Matrix4x4.Identity, Matrix4x4.Identity, [arm], -Vector3.UnitZ, CableTuning.Default));
        Assert.True(solver.Pushed > 0, "the rest curve runs through the arm: samples are pushed");
        Assert.True(CableGeometry.AxisDistance(arm, solver.Points[16]) >= arm.Radius + rest.Radius + CableTuning.Default.Clearance - 1e-4f);
        Assert.Equal(rest.Positions[0], solver.Points[0]);
        Assert.Equal(rest.Positions[^1], solver.Points[^1]);
    }

    [Fact]
    public void Slack_becomes_sag_downward_and_too_much_length_is_pulled_toward_the_chord()
    {
        var rest = Rest();
        var solver = new CableSolver(rest);
        // The weapon brought 0.5 m toward the pack: slack.
        solver.Solve(Matrix4x4.CreateTranslation(0f, -0.5f, 0f), Matrix4x4.Identity, NoCapsules, -Vector3.UnitZ, CableTuning.Default);
        Assert.True(solver.Sag > 0f && solver.Sag <= CableTuning.Default.MaxSag, $"sag {solver.Sag}");
        float midRest = 0.5f * (Vector3.Transform(rest.Positions[16], Matrix4x4.CreateTranslation(0f, -0.5f, 0f)).Z + rest.Positions[16].Z);
        Assert.True(solver.Points[16].Z < midRest, "the middle hangs lower");
        // The weapon carried 0.8 m forward: too long, straightened, within the stretch limit where the chord allows.
        var far = Matrix4x4.CreateTranslation(0f, 0.8f, 0f);
        solver.Solve(far, Matrix4x4.Identity, NoCapsules, -Vector3.UnitZ, CableTuning.Default);
        Assert.True(solver.Straightened > 0f);
        float chord = Vector3.Distance(Vector3.Transform(rest.Positions[0], far), rest.Positions[^1]) / rest.Length;   // ends farther apart than the cable is long: it stretches straight
        Assert.True(solver.LengthRatio <= MathF.Max(1f + CableTuning.Default.MaxStretch, chord) + 0.01f, $"ratio {solver.LengthRatio}, chord {chord}");
        // Moved less far (within what straightening can take up): the length stays within the limit.
        solver.Solve(Matrix4x4.CreateTranslation(0f, 0.3f, 0f), Matrix4x4.Identity, NoCapsules, -Vector3.UnitZ, CableTuning.Default);
        Assert.True(solver.LengthRatio <= 1f + CableTuning.Default.MaxStretch + 0.01f, $"ratio {solver.LengthRatio}");
    }

    [Fact]
    public void Solving_allocates_nothing()
    {
        var rest = Rest();
        var solver = new CableSolver(rest);
        var capsules = BodyAcross();
        var w = Matrix4x4.CreateRotationZ(0.4f);
        capsules = [.. capsules, Sweep(rest)];   // the segment pass too
        solver.Solve(w, Matrix4x4.Identity, capsules, -Vector3.UnitZ, CableTuning.Default, 1.4f);   // warm up (the capsule index list grows once)
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++) solver.Solve(w, Matrix4x4.CreateRotationX(i * 0.002f), capsules, -Vector3.UnitZ, CableTuning.Default, 1.4f);
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }

    [Fact]
    public void The_body_capsules_are_mirrored_pairs_on_the_marine_rig()
    {
        Assert.Equal(11, WeaponCables.Body.Count);
        foreach (var c in WeaponCables.Body.Where(c => c.BoneA.StartsWith("RIG_R_")))
        {
            var left = WeaponCables.Body.Single(o => o.BoneA == c.BoneA.Replace("RIG_R_", "RIG_L_"));
            Assert.Equal(c.Radius, left.Radius);
            Assert.Equal(c.BoneB.Replace("RIG_R_", "RIG_L_"), left.BoneB);
            if (c.BindA is { } a) Assert.Equal(new Vector3(-a.X, a.Y, a.Z), left.BindA);
        }
        Assert.All(WeaponCables.Body, c => Assert.InRange(c.Radius, 0.05f, 0.3f));
        Assert.Equal("RIG_SpineD", WeaponCables.PackBone);
    }

    /// <summary>An arm whose axis (along Z) crosses the rest curve between samples 15 and 16: the per-sample push sends the two neighbours out on opposite sides.</summary>
    static CableCapsule Sweep(CableRest rest)
    {
        var m = 0.5f * (rest.Positions[15] + rest.Positions[16]);
        return new CableCapsule(m - new Vector3(0, 0, 0.3f), m + new Vector3(0, 0, 0.3f), 0.12f);
    }

    [Fact]
    public void A_limb_sweeping_through_the_path_leaves_no_segment_through_it()
    {
        var rest = Rest();
        var solver = new CableSolver(rest);
        var arm = Sweep(rest);
        Assert.True(solver.Solve(Matrix4x4.Identity, Matrix4x4.Identity, [arm], -Vector3.UnitZ, CableTuning.Default));
        Assert.True(solver.Crossings > 0, "the neighbours left on opposite sides and were taken round one side");
        for (int k = 0; k + 1 < rest.Count; k++)
        {
            if (MathF.Min(rest.Arc[k], rest.Length - rest.Arc[k + 1]) < WeaponCables.EndRide) continue;
            for (int j = 0; j <= 8; j++)
            {
                var p = Vector3.Lerp(solver.Points[k], solver.Points[k + 1], j / 8f);
                Assert.True(CableGeometry.AxisDistance(arm, p) >= arm.Radius + rest.Radius - 1e-3f, $"between samples {k} and {k + 1}: {CableGeometry.AxisDistance(arm, p):F3}");
            }
        }
        Assert.Equal(rest.Positions[0], solver.Points[0]);
        Assert.Equal(rest.Positions[^1], solver.Points[^1]);
    }

    [Fact]
    public void The_loop_is_lifted_to_the_hip_and_no_further_than_the_limit()
    {
        var rest = Rest(Tube(droop: 0.5f));   // ends at 1.3 m, the middle at 0.8 m
        var solver = new CableSolver(rest);
        var up = Vector3.UnitZ;
        // Ends raised to 1.5 m by the pose: the loop's middle at about 1.0 m, the hip at 1.2 m.
        var raised = Matrix4x4.CreateTranslation(0f, 0f, 0.2f);
        Assert.True(solver.Solve(raised, raised, NoCapsules, -up, CableTuning.Default, 1.2f));
        Assert.True(solver.Lifted > 0f && solver.Lifted < CableTuning.Default.MaxLift, $"lifted {solver.Lifted}");
        float lowest = solver.Points.Min(p => p.Z);
        Assert.InRange(lowest, 1.2f - 1e-3f, 1.25f);
        Assert.True(Vector3.Distance(Vector3.Transform(rest.Positions[0], raised), solver.Points[0]) < 1e-5f);
        Assert.True(Vector3.Distance(Vector3.Transform(rest.Positions[^1], raised), solver.Points[^1]) < 1e-5f);
        // A hip above what MaxLift reaches: lifted by the limit only.
        Assert.True(solver.Solve(raised, raised, NoCapsules, -up, CableTuning.Default, 1.49f));
        Assert.Equal(CableTuning.Default.MaxLift, solver.Lifted, 4);
        // No hip given: as modelled.
        Assert.True(solver.Solve(raised, raised, NoCapsules, -up, CableTuning.Default));
        Assert.Equal(0f, solver.Lifted);
        Assert.InRange(solver.Points.Min(p => p.Z), 0.95f, 1.05f);
    }

    [Fact]
    public void The_sag_fades_in_smoothly_and_stays_within_the_stretch_limit()
    {
        var rest = Rest(Tube(droop: 0.3f));
        var solver = new CableSolver(rest);
        // Millimetres of slack: almost no sag (the old square-root onset gave several centimetres).
        solver.Solve(Matrix4x4.CreateTranslation(0f, -0.002f, 0f), Matrix4x4.Identity, NoCapsules, -Vector3.UnitZ, CableTuning.Default);
        Assert.True(solver.Sag < 0.01f, $"sag {solver.Sag}");
        // Small steps of slack: the sag moves by small steps (no pumping).
        float previous = 0f;
        for (int i = 1; i <= 40; i++)
        {
            solver.Solve(Matrix4x4.CreateTranslation(0f, -0.005f * i, 0f), Matrix4x4.Identity, NoCapsules, -Vector3.UnitZ, CableTuning.Default);
            Assert.True(MathF.Abs(solver.Sag - previous) < 0.03f, $"step {i}: sag {previous} -> {solver.Sag}");
            Assert.True(solver.LengthRatio <= 1f + CableTuning.Default.MaxStretch + 1e-3f, $"step {i}: ratio {solver.LengthRatio}");
            previous = solver.Sag;
        }
    }

    [Fact]
    public void A_twist_past_half_a_turn_does_not_flip()
    {
        var rest = Rest();
        var solver = new CableSolver(rest);
        var end = rest.Positions[^1];
        var axis = Vector3.Transform(Vector3.UnitX, rest.Rotations[^1]);
        int mid = rest.Count / 2;
        Quaternion? previous = null;
        for (int deg = 0; deg <= 340; deg += 10)
        {
            var pack = Matrix4x4.CreateTranslation(-end) * Matrix4x4.CreateFromAxisAngle(axis, deg * MathF.PI / 180f) * Matrix4x4.CreateTranslation(end);
            Assert.True(solver.Solve(Matrix4x4.Identity, pack, NoCapsules, -Vector3.UnitZ, CableTuning.Default));
            var q = solver.Rotations[mid];
            if (previous is { } p) Assert.True(MathF.Abs(Quaternion.Dot(p, q)) > 0.9f, $"at {deg} degrees the middle frame jumped ({Quaternion.Dot(p, q):F3})");
            previous = q;
        }
    }

    [Fact]
    public void Degenerate_transforms_are_refused_and_leave_the_last_shape()
    {
        var rest = Rest();
        var solver = new CableSolver(rest);
        Assert.True(solver.Solve(Matrix4x4.Identity, Matrix4x4.Identity, BodyAcross(), -Vector3.UnitZ, CableTuning.Default));
        var kept = solver.Points.ToArray();
        var nan = Matrix4x4.Identity; nan.M11 = float.NaN;
        var flat = Matrix4x4.CreateScale(0f, 1f, 1f);
        var collinear = new Matrix4x4(1, 0, 0, 0, 2, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
        foreach (var bad in new[] { Matrix4x4.CreateScale(0f), nan, flat, collinear })
        {
            Assert.False(solver.Solve(bad, Matrix4x4.Identity, BodyAcross(), -Vector3.UnitZ, CableTuning.Default));
            Assert.False(solver.Solve(Matrix4x4.Identity, bad, BodyAcross(), -Vector3.UnitZ, CableTuning.Default));
            Assert.Equal(kept, solver.Points);
        }
        // A broken gravity direction falls back to model down; the result stays finite.
        Assert.True(solver.Solve(Matrix4x4.Identity, Matrix4x4.Identity, BodyAcross(), new Vector3(float.NaN, 0, 0), CableTuning.Default));
        Assert.All(solver.Points, p => Assert.True(float.IsFinite(p.X + p.Y + p.Z)));
        Assert.All(solver.Rotations, q => Assert.True(float.IsFinite(q.X + q.Y + q.Z + q.W)));
    }

    [Fact]
    public void Off_screen_marines_are_skipped_and_far_ones_thinned()
    {
        float tx = 1.36f, ty = 0.77f, m = CableCulling.FrustumMargin;
        Assert.True(CableCulling.InView(new Vector3(0, 0, -10), tx, ty, m), "ahead");
        Assert.True(CableCulling.InView(new Vector3(0, 0, 2), tx, ty, m), "just behind the eye, within the margin");
        Assert.False(CableCulling.InView(new Vector3(0, 0, 8), tx, ty, m), "behind");
        Assert.False(CableCulling.InView(new Vector3(40, 0, -10), tx, ty, m), "far to the right");
        Assert.True(CableCulling.InView(new Vector3(10 * tx + 2f, 0, -10), tx, ty, m), "just past the right edge, within the margin");
        Assert.False(CableCulling.InView(new Vector3(0, 30, -10), tx, ty, m), "far above");
        for (ulong f = 0; f < 9; f++) Assert.True(CableCulling.Due(CableCulling.NearDistance - 1f, f, 0), "close: every frame");
        for (int stagger = 0; stagger < 3; stagger++)
        {
            int due = 0;
            for (ulong f = 100; f < 100 + (ulong)(3 * CableCulling.FarInterval); f++) if (CableCulling.Due(45f, f, stagger)) due++;
            Assert.Equal(3, due);
        }
        Assert.NotEqual(CableCulling.Due(45f, 99, 0), CableCulling.Due(45f, 99, 1));
        Assert.Equal(30f, CableCulling.NearDistance);
    }

    /// <summary>Round 2 (owner 2026-12-10, "speed it up first"): the solver's written-out segment test gives the shared helper's distance (the cheaper path changes no result).</summary>
    [Fact]
    public void The_written_out_segment_distance_matches_the_shared_helper()
    {
        var random = new Random(1210);
        float R() => (float)(random.NextDouble() * 2 - 1);
        var cap = new float[13];
        for (int i = 0; i < 2000; i++)
        {
            var p0 = new Vector3(R(), R(), R());
            var p1 = i % 7 == 0 ? p0 : p0 + 0.1f * new Vector3(R(), R(), R());   // some degenerate (zero-length) segments
            var a = new Vector3(R(), R(), R());
            var b = i % 5 == 0 ? a : a + new Vector3(R(), R(), R());             // some sphere capsules
            cap[0] = a.X; cap[1] = a.Y; cap[2] = a.Z; cap[3] = b.X; cap[4] = b.Y; cap[5] = b.Z;
            CableGeometry.SegmentClosest(p0, p1, a, b, out var onP, out var onQ);
            float expected = Vector3.DistanceSquared(onP, onQ);
            Assert.True(MathF.Abs(CableSolver.SegmentDistanceSquared(p0, p1, cap, 0) - expected) <= 1e-5f * (1f + expected), $"case {i}");
        }
    }
}
