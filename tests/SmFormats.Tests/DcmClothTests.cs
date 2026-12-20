using System.Numerics;
using SmFormats.Dcm;
using SmFormats.Havok;
using W = SmFormats.Dcm.SyntheticClothWriter;

namespace SmFormats.Tests;

/// <summary>melee-overhaul M0 spike 2: the type-2 range read as Havok Cloth (<see cref="DcmCloth"/>), on synthetic packfiles only.</summary>
public class DcmClothTests
{
    // A strip of cloth: two fixed particles at the belt line (0, 1), four free ones in two rows below them (2, 3 then 4, 5).
    static W.Cloth Strip(Func<W.Cloth, W.Cloth>? edit = null)
    {
        const float m = 1f / 30f;
        W.Particle[] particles =
        [
            new(new(0, 0, 1.2f), 0), new(new(0.1f, 0, 1.2f), 0),
            new(new(0, 0, 1.1f), m), new(new(0.1f, 0, 1.1f), m),
            new(new(0, 0, 1.0f), m), new(new(0.1f, 0, 1.0f), m),
        ];
        var cloth = new W.Cloth("GEO_cloth", particles,
            StandardLinks: [new(0, 2, 0.1f, m), new(1, 3, 0.1f, m), new(2, 3, 0.1f, m / 2), new(2, 4, 0.1f, m / 2), new(3, 5, 0.1f, m / 2)],
            StretchLinks: [new(0, 4, 0.2f, 1), new(0, 2, 0.1f, 1), new(1, 3, 0.1f, 1), new(1, 5, 0.2f, 1)],
            Bends: [new(0, 1, 2, 3, 0.2f * m, 0.0001f)],
            Skins: [.. Enumerable.Range(0, 6).Select(v => new W.Skin(v, [(3, 255)]))],
            Capsules: [new("RIG_pelvis_COL", 3, new(0, 0, 1.26f), new(0, 0, -0.1f), new(0, 0, 0.1f), 0.25f)],
            Ranges: [(2, 0f), (3, 0f)], Triangles: [0, 2, 1, 1, 2, 3]);
        return edit is null ? cloth : edit(cloth);
    }

    [Fact]
    public void Reads_particles_fixed_points_and_pose()
    {
        var cloth = DcmCloth.Read(W.Build(Strip()));
        Assert.Equal("GEO_cloth", cloth.Name);
        var sim = Assert.Single(cloth.Simulations);
        Assert.Equal(new Vector3(0, 0, -9.81f), sim.Gravity);
        Assert.Equal(0.001f, sim.Damping);
        Assert.Equal(6, sim.Particles.Count);
        Assert.Equal([true, true, false, false, false, false], sim.Particles.Select(p => p.Fixed));
        Assert.Equal(new Vector3(0.1f, 0, 1.0f), sim.Particles[5].Position);
        Assert.Equal(30f, sim.Particles[2].InverseMass, 3);
        Assert.Equal(0.02f, sim.Particles[2].Radius);
        Assert.Equal(0.5f, sim.Particles[2].Friction);
        Assert.Equal(new ushort[] { 0, 2, 1, 1, 2, 3 }, sim.TriangleIndices);
    }

    [Fact]
    public void Chains_follow_the_stretch_links_from_each_fixed_particle_nearest_first()
    {
        var sim = DcmCloth.Read(W.Build(Strip())).Simulations[0];
        var chains = sim.Chains();
        Assert.Equal(2, chains.Count);
        Assert.Equal(0, chains[0].Root);
        Assert.Equal([2, 4], chains[0].Particles);
        Assert.Equal(1, chains[1].Root);
        Assert.Equal([3, 5], chains[1].Particles);
        Assert.Equal([0.1f, 0.2f], chains[1].Reach);
        Assert.Empty(sim.Unchained());
        Assert.Equal([0, 0, 1, 1, 2, 2], sim.LinkDepths());
    }

    [Fact]
    public void A_free_particle_without_a_stretch_link_is_unchained()
    {
        var sim = DcmCloth.Read(W.Build(Strip(c => c with { StretchLinks = c.StretchLinks[..3] }))).Simulations[0];
        Assert.Equal([5], sim.Unchained());
    }

    [Fact]
    public void Link_stiffness_undoes_the_stored_reduced_mass()
    {
        var sim = DcmCloth.Read(W.Build(Strip())).Simulations[0];
        Assert.All(sim.StandardLinks, l => Assert.Equal(1f, sim.LinkStiffness(l), 4));
        Assert.All(sim.StretchLinks, l => Assert.Equal(1f, l.Stiffness));
        var bend = Assert.Single(sim.Bends);
        Assert.Equal((0, 1, 2, 3), (bend.A, bend.B, bend.C, bend.D));
        Assert.Equal(0.0001f, bend.RestCurvature);
        Assert.Equal([(2, 0f), (3, 0f)], sim.LocalRanges.Select(r => (r.Particle, r.MaximumDistance)));
    }

    [Fact]
    public void Particles_carry_the_bones_of_the_skin_operator()
    {
        var sim = DcmCloth.Read(W.Build(Strip())).Simulations[0];
        Assert.All(sim.Particles, p => Assert.Equal([new DcmClothInfluence(3, 1f)], p.Bones));
    }

    [Fact]
    public void Two_bone_blends_and_the_move_map_reach_the_fixed_particles()
    {
        // As on the heavy weapons' cables: the skinned mesh has more vertices than particles, so only the moved (fixed) particles get bones.
        var cloth = Strip(c => c with
        {
            SkinnedVertices = 8,
            Skins = [new(6, [(15, 204), (34, 51)]), new(7, [(34, 255)])],
            Moves = [(6, 0), (7, 1)],
        });
        var sim = DcmCloth.Read(W.Build(cloth)).Simulations[0];
        Assert.Equal([15, 34], sim.Particles[0].Bones.Select(b => b.Transform));
        Assert.Equal(0.8f, sim.Particles[0].Bones[0].Weight, 3);
        Assert.Equal(0.2f, sim.Particles[0].Bones[1].Weight, 3);
        Assert.Equal([new DcmClothInfluence(34, 1f)], sim.Particles[1].Bones);
        Assert.All(sim.Particles.Skip(2), p => Assert.Empty(p.Bones));
    }

    [Fact]
    public void Reads_collidables_operators_and_states()
    {
        var cloth = DcmCloth.Read(W.Build(Strip()));
        var col = Assert.Single(cloth.Simulations[0].Collidables);
        Assert.Equal(("RIG_pelvis_COL", 3, "hclCapsuleShape", 0.25f), (col.Name, col.Transform, col.ShapeClass, col.Radius));
        Assert.Equal(new Vector3(0, 0, 1.36f), Vector3.Transform(col.End, col.Pose));
        Assert.Equal(new DcmClothTransformSet("RIG_Root", 50), Assert.Single(cloth.TransformSets));
        Assert.Equal(["hclObjectSpaceSkinPOperator", "hclMoveParticlesOperator", "hclSimulateOperator"], cloth.Operators.Select(o => o.ClassName));
        Assert.Equal([0, 1, 2, 3, -1], cloth.Operators[2].ConstraintExecution);
        Assert.Equal(["hclStandardLinkConstraintSet", "hclStretchLinkConstraintSet", "hclBendStiffnessConstraintSet", "hclLocalRangeConstraintSet"],
            cloth.Simulations[0].ConstraintSetClasses);
        var state = Assert.Single(cloth.States);
        Assert.Equal("Default", state.Name);
        Assert.Equal([0u, 1u, 2u], state.Operators);
    }

    [Fact]
    public void Reads_the_range_of_a_type_2_block_end_to_end()
    {
        // A synthetic mesh with a type-2 block whose range is replaced by a synthetic cloth packfile (the writer fills it with a pattern).
        var payload = W.Build(Strip());
        var quad = new Vector3[] { new(0, 0, 1.2f), new(0.1f, 0, 1.2f), new(0.1f, 0, 1.0f), new(0, 0, 1.0f) };
        var file = SyntheticDcmWriter.Build([new(quad, [0, 1, 2, 0, 2, 3], [new("cloth", 0, 6, 0, 4)], SimulationBytes: payload.Length, ShortTrailer: true)]);
        var mesh = DcmMesh.Read(file);
        var block = Assert.Single(mesh.Blocks);
        int header = BitConverter.ToInt32(file, 0);
        payload.CopyTo(file, header + block.Simulation!.Offset);

        var range = DcmCloth.RangeOf(file, DcmMesh.Read(file).Blocks[0]);
        Assert.True(DcmCloth.IsCloth(range));
        Assert.Equal(6, DcmCloth.Read(range).Simulations[0].Particles.Count);
        Assert.True(DcmCloth.RangeOf(file, block with { Simulation = null }).IsEmpty);
    }

    [Fact]
    public void Rejects_a_constraint_naming_a_missing_particle()
    {
        var bad = W.Build(Strip(c => c with { StretchLinks = [new(0, 9, 0.1f, 1)] }));
        Assert.Throws<InvalidDataException>(() => DcmCloth.Read(bad));
    }

    [Fact]
    public void Rejects_a_skin_bone_outside_the_transform_set()
    {
        var bad = W.Build(Strip(c => c with { TransformCount = 2 }));   // the strip's particles follow transform 3
        Assert.Throws<InvalidDataException>(() => DcmCloth.Read(bad));
    }

    [Fact]
    public void Rejects_a_pose_whose_size_differs_from_the_particles()
    {
        var file = W.Build(Strip());
        var pack = new HavokPackfile(file);
        int pose = pack.OfClass("hclSimClothPose").Single().Offset;
        int data = pack.Sections[pack.DataSectionIndex].Absolute;
        BitConverter.GetBytes(5).CopyTo(file, data + pose + 16);   // pose positions: 5 of 6
        Assert.Throws<InvalidDataException>(() => DcmCloth.Read(file));
    }

    [Fact]
    public void A_packfile_without_cloth_data_is_rejected_and_a_pattern_is_not_cloth()
    {
        var notCloth = SyntheticHavokWriter.Build([new("RIG_Root", -1, Vector3.Zero, Quaternion.Identity)], []);
        Assert.Throws<InvalidDataException>(() => DcmCloth.Read(notCloth));
        Assert.False(DcmCloth.IsCloth(new byte[] { 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0xA6, 0xA7 }));
    }
}
