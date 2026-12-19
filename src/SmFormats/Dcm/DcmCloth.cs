using System.Numerics;
using SmFormats.Havok;

namespace SmFormats.Dcm;

/// <summary>
/// The simulation data of a type-2 block (<see cref="DcmSimulationData"/>, melee-overhaul M0 spike 2): the trailing body range is a Havok packfile
/// (hk_2010.2.0-r1, 32-bit, read with <see cref="HavokPackfile"/>) holding one <c>hclClothData</c>, Havok Cloth's description of a simulated mesh.
/// Layout per docs/discovery.md ("Type 2: Havok Cloth"), established on the game's own files; no Havok SDK code or headers. Decoded: the cloth's
/// particles (rest position, mass, inverse mass, radius, friction; a particle with inverse mass 0 is fixed, a hang point), the bones that carry the
/// particles (the positions-only object-space skin operator), the constraint sets (standard and stretch links with rest length and stiffness, bend
/// stiffness quads, local ranges), the capsule collidables and the bones they follow, the operators and the cloth states with their operator lists.
/// Field offsets inside the hcl objects are **interpretations** from the data (named in each record); the classes are named by the file itself.
/// </summary>
public sealed record DcmCloth(string? Name, IReadOnlyList<DcmClothSimulation> Simulations, IReadOnlyList<DcmClothTransformSet> TransformSets,
    IReadOnlyList<DcmClothOperator> Operators, IReadOnlyList<DcmClothState> States)
{
    /// <summary>Most particles, links or skin entries read from one cloth (the install's largest has 416 particles).</summary>
    public const int MaxItems = 65536;

    /// <summary>True when a type-2 range starts with the Havok packfile magic (every type-2 range of the install does).</summary>
    public static bool IsCloth(ReadOnlySpan<byte> range) => HavokPackfile.HasMagic(range);

    /// <summary>The type-2 range of <paramref name="block"/> in the mesh file <paramref name="dcm"/> (header size, then the body), or null for other blocks.</summary>
    public static ReadOnlySpan<byte> RangeOf(ReadOnlySpan<byte> dcm, DcmBlock block)
    {
        if (block.Simulation is not { } s) return default;
        int header = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(dcm);
        return dcm.Slice(header + s.Offset, s.Size);
    }

    /// <exception cref="InvalidDataException">Not a packfile, no <c>hclClothData</c>, or an inconsistent field (count, index, pointer).</exception>
    public static DcmCloth Read(ReadOnlySpan<byte> range) => Read(new HavokPackfile(range.ToArray()));

    /// <exception cref="InvalidDataException">No <c>hclClothData</c>, or an inconsistent field (count, index, pointer).</exception>
    public static DcmCloth Read(HavokPackfile pack)
    {
        var classes = pack.Objects.ToDictionary(o => o.Offset, o => o.ClassName);
        var root = pack.OfClass("hclClothData").FirstOrDefault() ?? throw new InvalidDataException("Type-2 range: no hclClothData.");
        int c = root.Offset;
        // hclClothData: name @8, sim cloth datas @12, buffer definitions @24, transform set definitions @36, operators @48, cloth states @60 (pointer arrays).
        var transformSets = Pointers(pack, c + 36).Select(t => new DcmClothTransformSet(pack.String(t + 8), Count(pack.ReadInt32(t + 16), "transform count"))).ToList();
        var operatorOffsets = Pointers(pack, c + 48);
        var operators = operatorOffsets.Select(o => ReadOperator(pack, classes, o)).ToList();
        var states = Pointers(pack, c + 60).Select(s =>
        {
            var ops = U32s(pack, s + 12);
            foreach (var op in ops) if (op >= operators.Count) throw new InvalidDataException($"Cloth state names operator {op} of {operators.Count}.");
            return new DcmClothState(pack.String(s + 8), ops);
        }).ToList();
        var simulations = Pointers(pack, c + 12).Select(s => ReadSimulation(pack, classes, s, operatorOffsets, transformSets)).ToList();
        return new DcmCloth(pack.String(c + 8), simulations, transformSets, operators, states);
    }

    static DcmClothOperator ReadOperator(HavokPackfile pack, Dictionary<int, string> classes, int o)
    {
        string cls = classes.TryGetValue(o, out var k) ? k : throw new InvalidDataException($"Cloth operator at {o} is no object.");
        // hclSimulateOperator: the constraint execution order @32 (s32 array; -1 is not a constraint set, interpretation: the collision pass).
        int[] order = cls == "hclSimulateOperator" ? [.. U32s(pack, o + 32).Select(u => (int)u)] : [];
        return new DcmClothOperator(cls, pack.String(o + 8)) { ConstraintExecution = order };
    }

    static DcmClothSimulation ReadSimulation(HavokPackfile pack, Dictionary<int, string> classes, int s, IReadOnlyList<int> operatorOffsets,
        IReadOnlyList<DcmClothTransformSet> transformSets)
    {
        if (!classes.TryGetValue(s, out var cls) || cls != "hclSimClothData") throw new InvalidDataException($"Sim cloth at {s} is {cls ?? "no object"}.");
        // hclSimClothData: gravity @16 (xyz), damping @32, name @48, particle datas @52 (16 bytes: mass, inverse mass, radius, friction), triangle indices @64 (u16),
        // collidable transform indices @96 (u32), collidables @120, constraint sets @132 (pointer arrays), poses @156 (pointer array).
        var gravity = new Vector3(pack.ReadSingle(s + 16), pack.ReadSingle(s + 20), pack.ReadSingle(s + 24));
        var (pd, particleCount) = pack.Array(s + 52, 16);
        Count(particleCount, "particle count");
        var poses = Pointers(pack, s + 156);
        Vector3[] rest = new Vector3[particleCount];
        if (poses.Count > 0)
        {
            var (pp, n) = pack.Array(poses[0] + 12, 16);
            if (n != particleCount) throw new InvalidDataException($"Cloth pose has {n} positions for {particleCount} particles.");
            for (int i = 0; i < n; i++) rest[i] = V3(pack, pp!.Value + 16 * i);
        }
        var bones = ParticleBones(pack, classes, operatorOffsets, particleCount, transformSets);
        var particles = new DcmClothParticle[particleCount];
        for (int i = 0; i < particleCount; i++)
        {
            int at = pd!.Value + 16 * i;
            particles[i] = new DcmClothParticle(rest[i], pack.ReadSingle(at), pack.ReadSingle(at + 4), pack.ReadSingle(at + 8), pack.ReadSingle(at + 12))
            { Bones = bones[i] ?? [] };
        }
        var (ti, triangleCount) = pack.Array(s + 64, 2);
        var triangles = new ushort[Count(triangleCount, "triangle index count")];
        for (int i = 0; i < triangles.Length; i++)
        {
            triangles[i] = (ushort)pack.ReadInt16(ti!.Value + 2 * i);
            if (triangles[i] >= particleCount) throw new InvalidDataException($"Cloth triangle index {triangles[i]} >= {particleCount} particles.");
        }

        var standard = new List<DcmClothLink>(); var stretch = new List<DcmClothLink>(); var bends = new List<DcmClothBend>(); var ranges = new List<DcmClothRange>();
        var setClasses = new List<string>();
        foreach (var set in Pointers(pack, s + 132))
        {
            string setClass = classes.TryGetValue(set, out var sc) ? sc : throw new InvalidDataException($"Constraint set at {set} is no object.");
            setClasses.Add(setClass);
            switch (setClass)
            {
                case "hclStandardLinkConstraintSet": standard.AddRange(Links(pack, set, particleCount)); break;
                case "hclStretchLinkConstraintSet": stretch.AddRange(Links(pack, set, particleCount)); break;
                case "hclBendStiffnessConstraintSet":
                {
                    // 32-byte entries: four weights, bend stiffness, rest curvature, four u16 particles.
                    var (at, n) = pack.Array(set + 16, 32);
                    for (int i = 0; i < Count(n, "bend count"); i++)
                    {
                        int e = at!.Value + 32 * i;
                        bends.Add(new DcmClothBend(Particle(pack, e + 24, particleCount), Particle(pack, e + 26, particleCount), Particle(pack, e + 28, particleCount),
                            Particle(pack, e + 30, particleCount), pack.ReadSingle(e + 16), pack.ReadSingle(e + 20)));
                    }
                    break;
                }
                case "hclLocalRangeConstraintSet":
                {
                    // 16-byte entries: u16 particle, u16 reference vertex, maximum distance, then two floats (+-3.4e38 in every sample: normal limits, interpretation).
                    var (at, n) = pack.Array(set + 16, 16);
                    for (int i = 0; i < Count(n, "range count"); i++)
                    {
                        int e = at!.Value + 16 * i;
                        ranges.Add(new DcmClothRange(Particle(pack, e, particleCount), (ushort)pack.ReadInt16(e + 2), pack.ReadSingle(e + 4)));
                    }
                    break;
                }
            }
        }

        var collidables = new List<DcmClothCollidable>();
        var collidableObjects = Pointers(pack, s + 120);
        var transformIndices = U32s(pack, s + 96);
        for (int i = 0; i < collidableObjects.Count; i++)
        {
            int o = collidableObjects[i];
            // hclCollidable: name @8, transform @16 (three rotation columns, translation @64), shape @120. hclCapsuleShape: start @16, end @32, radius @64.
            var m = new Matrix4x4(pack.ReadSingle(o + 16), pack.ReadSingle(o + 20), pack.ReadSingle(o + 24), 0, pack.ReadSingle(o + 32), pack.ReadSingle(o + 36), pack.ReadSingle(o + 40), 0,
                pack.ReadSingle(o + 48), pack.ReadSingle(o + 52), pack.ReadSingle(o + 56), 0, pack.ReadSingle(o + 64), pack.ReadSingle(o + 68), pack.ReadSingle(o + 72), 1);
            int shape = pack.Pointer(o + 120) ?? throw new InvalidDataException($"Cloth collidable {i} has no shape.");
            string shapeClass = classes.TryGetValue(shape, out var shc) ? shc : "?";
            Vector3 a = Vector3.Zero, b = Vector3.Zero; float radius = 0;
            if (shapeClass == "hclCapsuleShape") { a = V3(pack, shape + 16); b = V3(pack, shape + 32); radius = pack.ReadSingle(shape + 64); }
            int transform = i < transformIndices.Length ? (int)transformIndices[i] : -1;
            if (transformSets.Count > 0 && transform >= transformSets[0].Count) throw new InvalidDataException($"Cloth collidable {i} follows transform {transform} of {transformSets[0].Count}.");
            collidables.Add(new DcmClothCollidable(pack.String(o + 8), transform, m, shapeClass, a, b, radius));
        }
        return new DcmClothSimulation(pack.String(s + 48), gravity, pack.ReadSingle(s + 32), particles, triangles, standard, stretch, bends, ranges, collidables) { ConstraintSetClasses = setClasses };
    }

    /// <summary>
    /// The bones of every particle, from the <c>hclObjectSpaceSkinPOperator</c> (positions only) that skins the simulation mesh. Its blend blocks: four
    /// (@36, 224 bytes), three (@48, 176), two (@60, 128), one (@72, 64): 16 u16 vertices, 16 x n u16 transform indices, then (n > 1) 16 x n u8 weights
    /// (/255); its vertex range is u16 first, last @96. A vertex becomes a particle through the <c>hclMoveParticlesOperator</c> (@16: u32 pairs, u16 vertex,
    /// u16 particle; it moves every fixed particle to its skinned vertex); a particle it does not name is the vertex of the same index when the skin
    /// covers exactly the particles. Null where neither applies (free particles of the weapons' cables, whose skinned mesh has extra vertices).
    /// </summary>
    static DcmClothInfluence[]?[] ParticleBones(HavokPackfile pack, Dictionary<int, string> classes, IReadOnlyList<int> operatorOffsets, int particleCount,
        IReadOnlyList<DcmClothTransformSet> transformSets)
    {
        var result = new DcmClothInfluence[]?[particleCount];
        int limit = transformSets.Count > 0 ? transformSets[0].Count : int.MaxValue;
        var vertexBones = new Dictionary<int, DcmClothInfluence[]>();
        int skinnedVertices = -1;
        var moves = new List<(int Vertex, int Particle)>();
        foreach (int o in operatorOffsets)
        {
            if (classes[o] == "hclMoveParticlesOperator")
            {
                var (at, n) = pack.Array(o + 16, 4);
                for (int i = 0; i < Count(n, "moved particle count"); i++)
                {
                    int vertex = (ushort)pack.ReadInt16(at!.Value + 4 * i), particle = (ushort)pack.ReadInt16(at.Value + 4 * i + 2);
                    if (particle >= particleCount) throw new InvalidDataException($"Cloth move operator names particle {particle} of {particleCount}.");
                    moves.Add((vertex, particle));
                }
                continue;
            }
            if (classes[o] != "hclObjectSpaceSkinPOperator" || skinnedVertices >= 0) continue;
            int start = (ushort)pack.ReadInt16(o + 96), end = (ushort)pack.ReadInt16(o + 98);
            if (end < start) throw new InvalidDataException($"Cloth skin operator vertex range {start}..{end}.");
            skinnedVertices = end + 1;
            foreach (var (field, n) in new[] { (36, 4), (48, 3), (60, 2), (72, 1) })
            {
                int size = 32 + 32 * n + (n > 1 ? 16 * n : 0);
                var (at, blocks) = pack.Array(o + field, size);
                for (int k = 0; k < Count(blocks, "skin block count"); k++)
                {
                    int bl = at!.Value + size * k;
                    for (int v = 0; v < 16; v++)
                    {
                        int vertex = (ushort)pack.ReadInt16(bl + 2 * v);
                        if (vertex > end) throw new InvalidDataException($"Cloth skin vertex {vertex} past the operator's last vertex {end}.");
                        var influences = new DcmClothInfluence[n];
                        for (int j = 0; j < n; j++)
                        {
                            int bone = (ushort)pack.ReadInt16(bl + 32 + 2 * (n * v + j));
                            if (bone >= limit) throw new InvalidDataException($"Cloth skin vertex {vertex} uses transform {bone} of {limit}.");
                            float weight = n == 1 ? 1f : pack.ReadByte(bl + 32 + 32 * n + n * v + j) / 255f;
                            influences[j] = new DcmClothInfluence(bone, weight);
                        }
                        vertexBones[vertex] = [.. influences.Where(x => x.Weight > 0f).GroupBy(x => x.Transform).Select(g => new DcmClothInfluence(g.Key, g.Sum(x => x.Weight)))
                            .OrderByDescending(x => x.Weight).ThenBy(x => x.Transform)];
                    }
                }
            }
        }
        if (skinnedVertices == particleCount)
            for (int p = 0; p < particleCount; p++) result[p] = vertexBones.GetValueOrDefault(p);
        foreach (var (vertex, particle) in moves)
            if (vertexBones.TryGetValue(vertex, out var bones)) result[particle] = bones;
        return result;
    }

    static IEnumerable<DcmClothLink> Links(HavokPackfile pack, int set, int particleCount)
    {
        // 12-byte entries: u16 particle A, u16 particle B, rest length, stiffness.
        var (at, n) = pack.Array(set + 16, 12);
        for (int i = 0; i < Count(n, "link count"); i++)
        {
            int e = at!.Value + 12 * i;
            yield return new DcmClothLink(Particle(pack, e, particleCount), Particle(pack, e + 2, particleCount), pack.ReadSingle(e + 4), pack.ReadSingle(e + 8));
        }
    }

    static int Particle(HavokPackfile pack, int at, int particleCount)
    {
        int p = (ushort)pack.ReadInt16(at);
        if (p >= particleCount) throw new InvalidDataException($"Cloth constraint names particle {p} of {particleCount}.");
        return p;
    }

    static List<int> Pointers(HavokPackfile pack, int field)
    {
        var (at, n) = pack.Array(field, 4);
        var list = new List<int>(Count(n, "pointer count"));
        for (int i = 0; i < n; i++) list.Add(pack.Pointer(at!.Value + 4 * i) ?? throw new InvalidDataException($"Null pointer in the array at {field}."));
        return list;
    }

    static uint[] U32s(HavokPackfile pack, int field)
    {
        var (at, n) = pack.Array(field, 4);
        var list = new uint[Count(n, "u32 count")];
        for (int i = 0; i < n; i++) list[i] = pack.ReadUInt32(at!.Value + 4 * i);
        return list;
    }

    static int Count(int n, string what) => n is >= 0 and <= MaxItems ? n : throw new InvalidDataException($"Implausible cloth {what} {n}.");
    static Vector3 V3(HavokPackfile pack, int at) => new(pack.ReadSingle(at), pack.ReadSingle(at + 4), pack.ReadSingle(at + 8));
}

/// <summary>A transform set the cloth's bones index (<c>hclTransformSetDefinition</c>: name @8, count @16). Every set of the install is named
/// <c>RIG_Root</c>, the first bone of the multiplayer rig, and has 50 transforms, the rig's bone count: **interpretation**, transform i is the rig's bone i.</summary>
public sealed record DcmClothTransformSet(string? Name, int Count);

/// <summary>An operator of the cloth (its class and name). For <c>hclSimulateOperator</c>, <see cref="ConstraintExecution"/> lists the constraint sets
/// in the order they are solved (indices into <see cref="DcmClothSimulation.ConstraintSetClasses"/>; -1: not a set).</summary>
public sealed record DcmClothOperator(string ClassName, string? Name)
{
    public IReadOnlyList<int> ConstraintExecution { get; init; } = [];
}

/// <summary>A cloth state (<c>hclClothState</c>: name @8, operator indices @12): e.g. "Default" (skin, move the fixed particles, simulate, deform the drawn
/// mesh) and "Pause Simulation".</summary>
public sealed record DcmClothState(string? Name, IReadOnlyList<uint> Operators);

/// <summary>One simulated mesh of the cloth.</summary>
/// <param name="Gravity">m/s² in model space (0, 0, -9.81 in every sample: Z up).</param>
/// <param name="Damping">The float after the gravity vector (**interpretation**: Havok Cloth's global damping per second, the drag on every particle):
/// 0.001 on the armour's cloth, 0.75 on the front-end belt, 0.9 on the heavy weapons' cables and belt, 0.001 to 0.2 on the banners.</param>
/// <param name="TriangleIndices">The simulation mesh's triangles (particle indices).</param>
/// <param name="StandardLinks">Links between neighbouring particles (<c>hclStandardLinkConstraintSet</c>).</param>
/// <param name="StretchLinks">Links from a fixed particle to a free one (<c>hclStretchLinkConstraintSet</c>): in every sample particle A is fixed and the
/// rest length grows down the cloth, so they give the hang point and order of each chain (<see cref="Chains"/>).</param>
public sealed record DcmClothSimulation(string? Name, Vector3 Gravity, float Damping, IReadOnlyList<DcmClothParticle> Particles, ushort[] TriangleIndices,
    IReadOnlyList<DcmClothLink> StandardLinks, IReadOnlyList<DcmClothLink> StretchLinks, IReadOnlyList<DcmClothBend> Bends, IReadOnlyList<DcmClothRange> LocalRanges,
    IReadOnlyList<DcmClothCollidable> Collidables)
{
    /// <summary>The class of every constraint set, in file order (also those not decoded, e.g. <c>hclVolumeConstraintMx</c>).</summary>
    public IReadOnlyList<string> ConstraintSetClasses { get; init; } = [];

    /// <summary>
    /// The chains: per fixed particle that anchors stretch links, the free particles it anchors ordered by rest length (nearest first). A free particle
    /// that no stretch link anchors is not in any chain (<see cref="Unchained"/>).
    /// </summary>
    public IReadOnlyList<DcmClothChain> Chains() =>
        [.. StretchLinks.Where(l => Particles[l.A].Fixed && !Particles[l.B].Fixed).GroupBy(l => l.A).OrderBy(g => g.Key)
            .Select(g => new DcmClothChain(g.Key, [.. g.OrderBy(l => l.RestLength).ThenBy(l => l.B).Select(l => l.B)], [.. g.OrderBy(l => l.RestLength).ThenBy(l => l.B).Select(l => l.RestLength)]))];

    /// <summary>Free particles no fixed particle anchors through a stretch link.</summary>
    public IReadOnlyList<int> Unchained()
    {
        var anchored = StretchLinks.Where(l => Particles[l.A].Fixed).Select(l => l.B).ToHashSet();
        return [.. Enumerable.Range(0, Particles.Count).Where(i => !Particles[i].Fixed && !anchored.Contains(i))];
    }

    /// <summary>
    /// A link's stiffness as authored: the stored field times the sum of its particles' inverse masses (**interpretation**: the file stores the stiffness
    /// premultiplied by the pair's reduced mass 1 / (wA + wB); this gives 1.0 for every standard and stretch link of the install). 0 when both are fixed.
    /// </summary>
    public float LinkStiffness(DcmClothLink link) => link.Stiffness * (Particles[link.A].InverseMass + Particles[link.B].InverseMass);

    /// <summary>Per particle, the fewest standard links to a fixed particle (0 for fixed ones, -1 when none reaches it).</summary>
    public int[] LinkDepths()
    {
        var depth = Enumerable.Range(0, Particles.Count).Select(i => Particles[i].Fixed ? 0 : -1).ToArray();
        var next = new Queue<int>(Enumerable.Range(0, Particles.Count).Where(i => Particles[i].Fixed));
        var neighbours = Enumerable.Range(0, Particles.Count).Select(_ => new List<int>()).ToArray();
        foreach (var l in StandardLinks) { neighbours[l.A].Add(l.B); neighbours[l.B].Add(l.A); }
        while (next.Count > 0)
        {
            int p = next.Dequeue();
            foreach (int q in neighbours[p]) if (depth[q] < 0) { depth[q] = depth[p] + 1; next.Enqueue(q); }
        }
        return depth;
    }
}

/// <param name="Position">Rest position (the default pose), model space of the mesh.</param>
/// <param name="InverseMass">0 on fixed particles (they follow their bones: hang points).</param>
public sealed record DcmClothParticle(Vector3 Position, float Mass, float InverseMass, float Radius, float Friction)
{
    public bool Fixed => InverseMass == 0f;
    /// <summary>The transforms (rig bones) that carry the particle with their weights, heaviest first; empty when no skin operator covers it.</summary>
    public IReadOnlyList<DcmClothInfluence> Bones { get; init; } = [];
}

/// <param name="Transform">Index into the cloth's transform set (the rig's bone index: <see cref="DcmClothTransformSet"/>).</param>
public readonly record struct DcmClothInfluence(int Transform, float Weight);

/// <param name="RestLength">Metres.</param>
/// <param name="Stiffness">The link's stored stiffness field (1 on every stretch link of the install; on standard links the particles' reduced mass:
/// <see cref="DcmClothSimulation.LinkStiffness"/>).</param>
public sealed record DcmClothLink(int A, int B, float RestLength, float Stiffness);

/// <summary>A bend constraint over two triangles sharing an edge (four particles).</summary>
public sealed record DcmClothBend(int A, int B, int C, int D, float Stiffness, float RestCurvature);

/// <summary>A local range: the particle stays within <see cref="MaximumDistance"/> (m) of its reference vertex in the skinned mesh. **Interpretation**: only
/// the "Pause Simulation" operator runs this set in the armour (the default simulate operator's execution order leaves it out).</summary>
public sealed record DcmClothRange(int Particle, int Reference, float MaximumDistance);

/// <param name="Transform">The transform (rig bone) the collidable follows, or -1.</param>
/// <param name="Pose">Its rest transform (row-vector: shape point x Pose = model space).</param>
/// <param name="Start">Capsule start in the collidable's frame (zero for other shapes).</param>
public sealed record DcmClothCollidable(string? Name, int Transform, Matrix4x4 Pose, string ShapeClass, Vector3 Start, Vector3 End, float Radius);

/// <summary>A chain: the fixed particle it hangs from, then its free particles nearest first with their stretch rest lengths (m).</summary>
public sealed record DcmClothChain(int Root, IReadOnlyList<int> Particles, IReadOnlyList<float> Reach);
