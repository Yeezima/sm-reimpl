using System.Diagnostics;
using System.Numerics;
using SmClient.Extras.MeleeOverhaul.Cloth;
using SmFormats.Dcm;
using SmSim;
using Xunit.Abstractions;

namespace SmFormats.Tests.Extras.MeleeOverhaul;

/// <summary>
/// Melee overhaul M3 (cloth whip): the engine-free rig built from a synthetic Havok Cloth simulation (no original bytes), the drawn-vertex weights, the particle
/// solver (rest, whip on a sudden move, settle, teleport, capsules), the switch (Extended and Warfront only; rigid in the faithful game) and the step split.
/// </summary>
public class ClothWhipTests(ITestOutputHelper output)
{
    static readonly string[] Bones = ["RIG_Root", "RIG_Pelvis", "RIG_L_Thigh", "RIG_L_Hand"];
    static readonly Dictionary<string, Vector3> Bind = new()
    {
        ["RIG_Root"] = Vector3.Zero, ["RIG_Pelvis"] = new(0, 0, 1.2f), ["RIG_L_Thigh"] = new(-0.15f, 0, 1.0f), ["RIG_L_Hand"] = new(-0.6f, 0.1f, 1.0f),
    };

    /// <summary>
    /// A tabard: <paramref name="columns"/> columns hanging in -Z from fixed particles at the pelvis (1.2 m), <paramref name="rows"/> free particles each, 0.1 m apart;
    /// standard links down each column and across rows; stretch links from each top to its column. Optional capsule on <paramref name="capsuleTransform"/>.
    /// </summary>
    internal static DcmClothSimulation Tabard(int columns = 3, int rows = 4, int capsuleTransform = -1, Vector3? capsuleAt = null, int orphan = 0)
    {
        var particles = new List<DcmClothParticle>();
        var standard = new List<DcmClothLink>(); var stretch = new List<DcmClothLink>();
        int Index(int c, int r) => c * (rows + 1) + r;
        for (int c = 0; c < columns; c++)
            for (int r = 0; r <= rows; r++)
                particles.Add(new DcmClothParticle(new Vector3(0.1f * c, -0.2f, 1.2f - 0.1f * r), r == 0 ? 0f : 0.2f, r == 0 ? 0f : 5f, 0f, 0.5f));
        for (int c = 0; c < columns; c++)
            for (int r = 1; r <= rows; r++)
            {
                standard.Add(new DcmClothLink(Index(c, r - 1), Index(c, r), 0.1f, 0.1f));
                if (c > 0) standard.Add(new DcmClothLink(Index(c - 1, r), Index(c, r), 0.1f, 0.1f));
                stretch.Add(new DcmClothLink(Index(c, 0), Index(c, r), 0.1f * r, 0.2f));
            }
        for (int o = 0; o < orphan; o++) particles.Add(new DcmClothParticle(new Vector3(1f, 1f, 1f + o), 0.2f, 5f, 0f, 0.5f));
        var collidables = new List<DcmClothCollidable>();
        if (capsuleTransform >= 0)
        {
            var at = capsuleAt ?? new Vector3(0.1f, -0.05f, 1.0f);
            collidables.Add(new DcmClothCollidable("COL1", capsuleTransform, Matrix4x4.CreateTranslation(at), "hclCapsuleShape", new Vector3(0, 0, 0.1f), new Vector3(0, 0, -0.1f), 0.12f));
        }
        return new DcmClothSimulation("GEO_cloth", new Vector3(0, 0, -9.81f), 0.001f, particles, [], standard, stretch, [], [], collidables);
    }

    static ClothRig Rig(DcmClothSimulation? sim = null) => ClothRig.From(sim ?? Tabard(), "RIG_Pelvis", Bones, Bind)!;

    [Fact]
    public void The_rig_hangs_each_free_particle_from_the_neighbour_one_link_nearer_the_hang_point()
    {
        var rig = Rig();
        Assert.Equal(15, rig.Rest.Length);
        Assert.Equal(12, rig.Free.Length);
        Assert.Equal(4, rig.MaxDepth);
        for (int c = 0; c < 3; c++)
        {
            Assert.True(rig.Fixed[c * 5]);
            Assert.Equal(-1, rig.Parent[c * 5]);
            Assert.Equal(0, rig.Slot[c * 5]);
            for (int r = 1; r <= 4; r++) { Assert.Equal(c * 5 + r - 1, rig.Parent[c * 5 + r]); Assert.Equal(r, rig.Depth[c * 5 + r]); }
        }
        Assert.Equal(Enumerable.Range(1, 12), rig.Free.Select(p => rig.Slot[p]));
    }

    [Fact]
    public void A_free_particle_no_link_reaches_stays_rigid_and_an_unsimulatable_block_gives_no_rig()
    {
        var rig = Rig(Tabard(orphan: 1));
        Assert.True(rig.Fixed[15]);
        Assert.Equal(0, rig.Slot[15]);
        Assert.Null(ClothRig.From(Tabard(rows: 0), "RIG_Pelvis", Bones, Bind));   // nothing free
        var allFree = Tabard() with { Particles = [.. Tabard().Particles.Select(p => p with { InverseMass = 5f })] };
        Assert.Null(ClothRig.From(allFree, "RIG_Pelvis", Bones, Bind));             // nothing fixed: every particle unreachable, so all rigid
    }

    [Fact]
    public void A_capsule_far_from_its_bone_follows_the_nearest_bone_instead()
    {
        var onThigh = Rig(Tabard(capsuleTransform: 2, capsuleAt: new Vector3(-0.15f, 0, 1.0f)));
        Assert.Equal("RIG_L_Thigh", Assert.Single(onThigh.Capsules).Bone);
        // The slip: a pelvis capsule authored on RIG_L_Hand (0.6 m away) follows the pelvis.
        var slip = Rig(Tabard(capsuleTransform: 3, capsuleAt: new Vector3(0f, 0f, 1.2f)));
        Assert.Equal("RIG_Pelvis", Assert.Single(slip.Capsules).Bone);
        Assert.True(Vector3.Distance(new Vector3(0, 0, 1.3f), slip.Capsules[0].A) < 1e-5f);
    }

    [Fact]
    public void A_drawn_vertex_follows_its_nearest_particles_and_the_weights_sum_to_one()
    {
        var rig = Rig();
        var w = rig.Weigh([rig.Rest[7], new Vector3(0.05f, -0.2f, 1.15f), rig.Rest[0] + new Vector3(0, 0, 0.01f)]);
        Assert.Equal(rig.Slot[7], w[0].S0);
        Assert.True(w[0].W0 > 0.99f);
        foreach (var v in w) Assert.Equal(1f, v.W0 + v.W1 + v.W2 + v.W3, 4);
        // Between two columns' first free particles and the fixed tops: the fixed ones merge into the hang slot 0.
        Assert.Contains(0, new[] { w[1].S0, w[1].S1, w[1].S2, w[1].S3 });
        Assert.Equal(0, w[2].S0);
    }

    static Vector3[] Targets(ClothRig rig, Vector3 offset) => [.. rig.Rest.Select(p => p + offset)];
    static readonly Vector3 Gravity = new(0, 0, -9.81f);

    static float MaxDeviation(ClothSolver s, Vector3[] targets) => Enumerable.Range(0, targets.Length).Max(i => Vector3.Distance(s.Positions[i], targets[i]));

    [Fact]
    public void Held_still_the_cloth_stays_at_rest()
    {
        var rig = Rig();
        var solver = new ClothSolver(rig, ClothTuning.Default);
        var targets = Targets(rig, Vector3.Zero);
        for (int f = 0; f < 240; f++) solver.Step(1f / 60f, targets, [], Gravity);
        Assert.True(MaxDeviation(solver, targets) < 0.01f, $"drift {MaxDeviation(solver, targets):F4} m");
    }

    [Fact]
    public void A_sudden_move_throws_the_tip_back_and_it_settles()
    {
        var rig = Rig();
        var solver = new ClothSolver(rig, ClothTuning.Default);
        var at = Vector3.Zero;
        var targets = Targets(rig, at);
        solver.Step(1f / 60f, targets, [], Gravity);
        float most = 0f, mostBack = 0f;
        int tip = 4;   // column 0's deepest particle
        for (int f = 0; f < 12; f++)   // a 0.2 s lunge at 8 m/s along +Y
        {
            at += new Vector3(0, 8f / 60f, 0);
            targets = Targets(rig, at);
            solver.Step(1f / 60f, targets, [], Gravity);
            var lag = solver.Positions[tip] - targets[tip];
            most = MathF.Max(most, lag.Length());
            mostBack = MathF.Max(mostBack, -lag.Y);
        }
        output.WriteLine($"tip lag during the lunge: {most:F3} m ({mostBack:F3} m behind)");
        Assert.True(mostBack > 0.15f, $"the tip trails the lunge by {mostBack:F3} m");
        Assert.True(most <= ClothTuning.Default.Leash * 4 + 1e-4f);   // the leash holds
        for (int f = 0; f < 90; f++) solver.Step(1f / 60f, targets, [], Gravity);   // 1.5 s still
        Assert.True(MaxDeviation(solver, targets) < 0.02f, $"settled to {MaxDeviation(solver, targets):F4} m");
        Assert.Equal(targets[0], solver.Positions[0]);   // fixed particles sit on their place
    }

    [Fact]
    public void A_teleport_restarts_the_cloth_at_rest()
    {
        var rig = Rig();
        var solver = new ClothSolver(rig, ClothTuning.Default);
        solver.Step(1f / 60f, Targets(rig, Vector3.Zero), [], Gravity);
        solver.Step(1f / 60f, Targets(rig, new Vector3(0, 0.3f, 0)), [], Gravity);
        var far = Targets(rig, new Vector3(50, 0, 0));
        solver.Step(1f / 60f, far, [], Gravity);
        Assert.Equal(0f, MaxDeviation(solver, far));
    }

    [Fact]
    public void Capsules_push_the_cloth_out()
    {
        Assert.Equal(new Vector3(0.12f, 0, 0), ClothSolver.PushOut(new Vector3(0.05f, 0, 0), new Vector3(0, 0, -1), new Vector3(0, 0, 1), 0.12f));
        Assert.Equal(new Vector3(0.5f, 0, 0), ClothSolver.PushOut(new Vector3(0.5f, 0, 0), new Vector3(0, 0, -1), new Vector3(0, 0, 1), 0.12f));
        var rig = Rig();
        var solver = new ClothSolver(rig, ClothTuning.Default);
        var targets = Targets(rig, Vector3.Zero);
        // A leg capsule through the middle column's lower half.
        (Vector3, Vector3, float)[] leg = [(new Vector3(0.1f, -0.2f, 1.0f), new Vector3(0.1f, -0.2f, 0.7f), 0.06f)];
        for (int f = 0; f < 30; f++) solver.Step(1f / 60f, targets, leg, Gravity);
        var p = solver.Positions[5 + 3];   // column 1, row 3: on the capsule's axis at rest
        Assert.True(Vector3.Distance(p, new Vector3(0.1f, -0.2f, p.Z)) >= 0.06f - 1e-4f, $"{p}");
        Assert.True(MaxDeviation(solver, targets) < 0.2f);
    }

    /// <summary>melee-1221 integration: the gate is M1's MeleeOverhaul flag, not the executions flag (rigid with Executions alone or with everything but MeleeOverhaul).</summary>
    [Fact]
    public void The_whip_gate_is_the_melee_overhaul_flag_not_executions()
    {
        Assert.False(ClothTuning.On(ContentExtras.Executions, false));
        Assert.False(ClothTuning.On(ContentExtras.All & ~ContentExtras.MeleeOverhaul, false));
        Assert.False(ClothTuning.On(ContentProfiles.WarfrontProfile & ~ContentExtras.MeleeOverhaul, false));
        Assert.True(ClothTuning.On(ContentExtras.MeleeOverhaul, false));
        Assert.True(ContentExtras.All.HasFlag(ContentExtras.MeleeOverhaul) && ContentProfiles.WarfrontProfile.HasFlag(ContentExtras.MeleeOverhaul));
    }

    [Fact]
    public void The_whip_is_on_in_Extended_and_Warfront_only_and_the_rollback_switch_turns_it_off()
    {
        Assert.False(ClothTuning.On(ContentExtras.None, false));   // faithful: rigid
        Assert.True(ClothTuning.On(ContentExtras.All, false));   // extended
        Assert.True(ClothTuning.On(ContentProfiles.WarfrontProfile, false));
        Assert.False(ClothTuning.On(ContentExtras.Musou, false));   // Musou Mode alone
        Assert.False(ClothTuning.On(ContentExtras.Orks, false));
        Assert.False(ClothTuning.On(ContentExtras.All, true));   // --no-cloth-whip
    }

    [Fact]
    public void The_table_has_a_row_per_cloth_piece_and_frames_split_into_bounded_steps()
    {
        Assert.Equal(10f, ClothTuning.For("sm_armour_mp_spacewolves_cloth").Pull);
        Assert.Equal(ClothTuning.Default with { Mesh = "sm_armour_mp_veteran_belt" }, ClothTuning.For("sm_armour_mp_veteran_belt"));
        Assert.Equal(ClothTuning.Default, ClothTuning.For("anything_else"));
        Assert.Equal((0, 0f), ClothTuning.Steps(0));
        Assert.Equal(1, ClothTuning.Steps(1.0 / 60).Steps);
        Assert.Equal(2, ClothTuning.Steps(1.0 / 30).Steps);
        Assert.Equal(ClothTuning.MaxSteps, ClothTuning.Steps(1.0).Steps);
        Assert.True(ClothTuning.Simulates(39f));
        Assert.False(ClothTuning.Simulates(41f));
    }

    [Fact]
    public void The_forty_metre_cut_off_has_hysteresis()
    {
        // melee-1221 repair g2 (review-1 R11): a character hovering at 40 m does not swap its skin and restart its cloth on every crossing.
        Assert.True(ClothTuning.Simulates(40f, wasNear: false));
        Assert.False(ClothTuning.Simulates(41f, wasNear: false));   // far: comes near only within 40 m
        Assert.True(ClothTuning.Simulates(41f, wasNear: true));     // near: stays near up to 40 m + the band
        Assert.True(ClothTuning.Simulates(ClothTuning.SimulateDistance + ClothTuning.Hysteresis, wasNear: true));
        Assert.False(ClothTuning.Simulates(ClothTuning.SimulateDistance + ClothTuning.Hysteresis + 0.1f, wasNear: true));
        Assert.InRange(ClothTuning.Hysteresis, 2f, 8f);
        // Hovering across 40 m (39.5 to 42.5 m and back, 100 frames): one switch at most.
        bool near = true; int switches = 0;
        for (int f = 0; f < 100; f++)
        {
            bool next = ClothTuning.Simulates(41f + 1.5f * MathF.Sin(f * 0.7f), near);
            if (next != near) switches++;
            near = next;
        }
        Assert.True(switches <= 1, $"{switches} switches");
    }

    [Fact]
    public void Sixteen_large_cloths_step_and_report_their_cost()
    {
        // The largest player cloth is 81 particles (Black Templars, back); sixteen of them, one 60 Hz step each, 600 frames.
        var rig = Rig(Tabard(columns: 9, rows: 8));
        Assert.Equal(81, rig.Rest.Length);
        var solvers = Enumerable.Range(0, 16).Select(_ => new ClothSolver(rig, ClothTuning.Default)).ToArray();
        (Vector3, Vector3, float)[] capsules = [(new Vector3(0, 0, 1.3f), new Vector3(0, 0, 1.1f), 0.25f), (new Vector3(-0.15f, 0, 1.0f), new Vector3(-0.15f, 0, 0.6f), 0.18f),
            (new Vector3(0.15f, 0, 1.0f), new Vector3(0.15f, 0, 0.6f), 0.18f), (new Vector3(-0.15f, 0, 0.5f), new Vector3(-0.15f, 0, 0.1f), 0.12f), (new Vector3(0.15f, 0, 0.5f), new Vector3(0.15f, 0, 0.1f), 0.12f)];
        var targets = Targets(rig, Vector3.Zero);
        foreach (var s in solvers) s.Step(1f / 60f, targets, capsules, Gravity);
        var watch = Stopwatch.StartNew();
        for (int f = 0; f < 600; f++)
        {
            targets = Targets(rig, new Vector3(MathF.Sin(f * 0.2f) * 0.3f, f * 0.1f, 0));
            foreach (var s in solvers) s.Step(1f / 60f, targets, capsules, Gravity);
        }
        double perFrame = watch.Elapsed.TotalMilliseconds / 600;
        output.WriteLine($"16 cloths of 81 particles: {perFrame:F3} ms per frame (solver only)");
        // Reported, not gated: a shared PC's load makes a wall-clock bound flaky (the frame-time gate is the PC line's timing run, docs/milestones.md M3).
        Assert.All(solvers, s => Assert.True(float.IsFinite(s.Positions[80].X)));
    }
}
