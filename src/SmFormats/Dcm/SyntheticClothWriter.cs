using System.Numerics;
using System.Text;

namespace SmFormats.Dcm;

/// <summary>
/// Builds small synthetic Havok Cloth packfiles (hk_2010.2.0-r1, 32-bit) in the layout <see cref="DcmCloth"/> reads (docs/discovery.md "Type 2: Havok Cloth"),
/// to stand in for a type-2 block's range in tests. For tests only; a passing test proves internal consistency, not compatibility with original files.
/// </summary>
public static class SyntheticClothWriter
{
    /// <param name="Mass">0 makes the particle fixed (inverse mass 0).</param>
    public sealed record Particle(Vector3 Position, float Mass, float Radius = 0.02f, float Friction = 0.5f);
    public sealed record Link(int A, int B, float RestLength, float Stiffness);
    public sealed record Bend(int A, int B, int C, int D, float Stiffness, float RestCurvature);
    /// <param name="Bones">One to four (transform, weight 0..255) pairs; the block kind follows the count.</param>
    public sealed record Skin(int Vertex, (int Transform, byte Weight)[] Bones);
    public sealed record Capsule(string Name, int Transform, Vector3 Translation, Vector3 Start, Vector3 End, float Radius);

    /// <param name="Skins">Entries of the positions-only skin operator (vertex = particle unless <paramref name="Moves"/> says otherwise); empty: no operator.</param>
    /// <param name="SkinnedVertices">The skin operator's vertex count (null: the particle count).</param>
    /// <param name="Moves">The move-particles operator's (vertex, particle) pairs; null: every fixed particle from the vertex of its own index.</param>
    /// <param name="Execution">The simulate operator's constraint order (null: the sets in file order, then -1).</param>
    public sealed record Cloth(string Name, Particle[] Particles, Link[] StandardLinks, Link[] StretchLinks, Bend[] Bends, Skin[] Skins, Capsule[] Capsules,
        float Damping = 0.001f, int TransformCount = 50, int? SkinnedVertices = null, (int Vertex, int Particle)[]? Moves = null, int[]? Execution = null,
        (int Particle, float MaximumDistance)[]? Ranges = null, ushort[]? Triangles = null);

    public static byte[] Build(Cloth c)
    {
        var d = new Data();
        int cloth = d.Object("hclClothData", 208);
        int sim = d.Object("hclSimClothData", 240);
        d.String(cloth + 8, c.Name);
        d.Array(cloth + 12, 1, 4, 4, (at, _) => d.Pointer(at, sim));

        // Simulation: gravity, damping, name, particles, triangles, collidables, constraint sets, pose.
        d.F32(sim + 24, -9.81f); d.F32(sim + 28, 1f); d.F32(sim + 32, c.Damping); d.F32(sim + 36, 0.2f);
        d.String(sim + 48, "Simulation Cloth");
        d.Array(sim + 52, c.Particles.Length, 16, 16, (at, i) =>
        {
            var p = c.Particles[i];
            d.F32(at, p.Mass); d.F32(at + 4, p.Mass > 0 ? 1f / p.Mass : 0f); d.F32(at + 8, p.Radius); d.F32(at + 12, p.Friction);
        });
        var triangles = c.Triangles ?? [];
        d.Array(sim + 64, triangles.Length, 2, 16, (at, i) => d.I16(at, (short)triangles[i]));
        d.Array(sim + 96, c.Capsules.Length, 4, 16, (at, i) => d.I32(at, c.Capsules[i].Transform));
        var collidables = c.Capsules.Select(cap =>
        {
            int o = d.Object("hclCollidable", 144);
            int shape = d.Object("hclCapsuleShape", 80);
            d.String(o + 8, cap.Name);
            d.F32(o + 16, 1); d.F32(o + 36, 1); d.F32(o + 56, 1);   // identity rotation columns
            d.F32(o + 64, cap.Translation.X); d.F32(o + 68, cap.Translation.Y); d.F32(o + 72, cap.Translation.Z); d.F32(o + 76, 1);
            d.Pointer(o + 120, shape);
            d.Vector(shape + 16, cap.Start); d.Vector(shape + 32, cap.End); d.F32(shape + 64, cap.Radius);
            return o;
        }).ToList();
        d.Array(sim + 120, collidables.Count, 4, 4, (at, i) => d.Pointer(at, collidables[i]));
        var sets = new List<int>();
        if (c.StandardLinks.Length > 0) sets.Add(LinkSet(d, "hclStandardLinkConstraintSet", c.StandardLinks));
        if (c.StretchLinks.Length > 0) sets.Add(LinkSet(d, "hclStretchLinkConstraintSet", c.StretchLinks));
        if (c.Bends.Length > 0)
        {
            int set = d.Object("hclBendStiffnessConstraintSet", 32);
            d.String(set + 8, "Bend");
            d.Array(set + 16, c.Bends.Length, 32, 16, (at, i) =>
            {
                var b = c.Bends[i];
                d.F32(at, 0.5f); d.F32(at + 4, 0.5f); d.F32(at + 8, -0.5f); d.F32(at + 12, -0.5f); d.F32(at + 16, b.Stiffness); d.F32(at + 20, b.RestCurvature);
                d.I16(at + 24, (short)b.A); d.I16(at + 26, (short)b.B); d.I16(at + 28, (short)b.C); d.I16(at + 30, (short)b.D);
            });
            sets.Add(set);
        }
        if (c.Ranges is { Length: > 0 } ranges)
        {
            int set = d.Object("hclLocalRangeConstraintSet", 48);
            d.String(set + 8, "Local Range");
            d.Array(set + 16, ranges.Length, 16, 16, (at, i) =>
            {
                d.I16(at, (short)ranges[i].Particle); d.I16(at + 2, (short)ranges[i].Particle); d.F32(at + 4, ranges[i].MaximumDistance);
                d.F32(at + 8, float.MaxValue); d.F32(at + 12, float.MinValue);
            });
            sets.Add(set);
        }
        d.Array(sim + 132, sets.Count, 4, 4, (at, i) => d.Pointer(at, sets[i]));
        int pose = d.Object("hclSimClothPose", 32);
        d.String(pose + 8, "DefaultClothPose");
        d.Array(pose + 12, c.Particles.Length, 16, 16, (at, i) => { d.Vector(at, c.Particles[i].Position); d.F32(at + 12, 1); });
        d.Array(sim + 156, 1, 4, 4, (at, _) => d.Pointer(at, pose));

        // Transform set, operators (skin, move, simulate) and the default state.
        int transforms = d.Object("hclTransformSetDefinition", 48);
        d.String(transforms + 8, "RIG_Root");
        d.I32(transforms + 16, c.TransformCount);
        d.Array(cloth + 36, 1, 4, 4, (at, _) => d.Pointer(at, transforms));
        var operators = new List<int>();
        if (c.Skins.Length > 0) operators.Add(SkinOperator(d, c));
        int move = d.Object("hclMoveParticlesOperator", 64);
        d.String(move + 8, "Move Fixed Particles");
        var moves = c.Moves ?? [.. Enumerable.Range(0, c.Particles.Length).Where(i => c.Particles[i].Mass == 0f).Select(i => (i, i))];
        d.Array(move + 16, moves.Length, 4, 4, (at, i) => { d.I16(at, (short)moves[i].Vertex); d.I16(at + 2, (short)moves[i].Particle); });
        operators.Add(move);
        int simulate = d.Object("hclSimulateOperator", 48);
        d.String(simulate + 8, "Simulate");
        var order = c.Execution ?? [.. Enumerable.Range(0, sets.Count), -1];
        d.Array(simulate + 32, order.Length, 4, 4, (at, i) => d.I32(at, order[i]));
        operators.Add(simulate);
        d.Array(cloth + 48, operators.Count, 4, 4, (at, i) => d.Pointer(at, operators[i]));
        int state = d.Object("hclClothState", 64);
        d.String(state + 8, "Default");
        d.Array(state + 12, operators.Count, 4, 4, (at, i) => d.I32(at, i));
        d.Array(cloth + 60, 1, 4, 4, (at, _) => d.Pointer(at, state));
        return d.Assemble();
    }

    static int LinkSet(Data d, string cls, Link[] links)
    {
        int set = d.Object(cls, 32);
        d.String(set + 8, cls);
        d.Array(set + 16, links.Length, 12, 4, (at, i) =>
        {
            d.I16(at, (short)links[i].A); d.I16(at + 2, (short)links[i].B); d.F32(at + 4, links[i].RestLength); d.F32(at + 8, links[i].Stiffness);
        });
        return set;
    }

    static int SkinOperator(Data d, Cloth c)
    {
        int o = d.Object("hclObjectSpaceSkinPOperator", 128);
        d.String(o + 8, "ObjectSpaceSkinPOperator (Skin Sim Mesh)");
        d.I16(o + 96, 0); d.I16(o + 98, (short)((c.SkinnedVertices ?? c.Particles.Length) - 1));
        foreach (var (field, n) in new[] { (36, 4), (48, 3), (60, 2), (72, 1) })
        {
            var entries = c.Skins.Where(s => s.Bones.Length == n).ToList();
            if (entries.Count == 0) continue;
            int size = 32 + 32 * n + (n > 1 ? 16 * n : 0), blocks = (entries.Count + 15) / 16;
            d.Array(o + field, blocks, size, 16, (at, k) =>
            {
                for (int v = 0; v < 16; v++)
                {
                    var e = entries[Math.Min(16 * k + v, entries.Count - 1)];   // a part block repeats its last entry, as the game's files do
                    d.I16(at + 2 * v, (short)e.Vertex);
                    for (int j = 0; j < n; j++)
                    {
                        d.I16(at + 32 + 2 * (n * v + j), (short)e.Bones[j].Transform);
                        if (n > 1) d.U8(at + 32 + 32 * n + n * v + j, e.Bones[j].Weight);
                    }
                }
            });
        }
        return o;
    }

    /// <summary>Objects and out-of-line data in one byte list, with pointer fields and object classes; assembled into a three-section packfile.</summary>
    sealed class Data
    {
        readonly List<byte> _bytes = [];
        readonly List<(int Src, int Dst)> _pointers = [];
        readonly List<(int Offset, string Class)> _objects = [];

        int Allocate(int size, int align)
        {
            while (_bytes.Count % align != 0) _bytes.Add(0);
            int at = _bytes.Count;
            _bytes.AddRange(new byte[size]);
            return at;
        }
        public int Object(string cls, int size) { int at = Allocate(size, 16); _objects.Add((at, cls)); return at; }
        public void Pointer(int field, int target) => _pointers.Add((field, target));
        public void String(int field, string s)
        {
            int at = Allocate(s.Length + 1, 1);
            for (int i = 0; i < s.Length; i++) _bytes[at + i] = (byte)s[i];
            Pointer(field, at);
        }
        public void Array(int field, int count, int stride, int align, Action<int, int> write)
        {
            I32(field + 4, count);
            I32(field + 8, unchecked((int)0x80000000) | count);
            if (count == 0) return;
            int at = Allocate(count * stride, align);
            Pointer(field, at);
            for (int i = 0; i < count; i++) write(at + i * stride, i);
        }
        public void I32(int at, int v) { var b = BitConverter.GetBytes(v); for (int i = 0; i < 4; i++) _bytes[at + i] = b[i]; }
        public void F32(int at, float v) { var b = BitConverter.GetBytes(v); for (int i = 0; i < 4; i++) _bytes[at + i] = b[i]; }
        public void I16(int at, short v) { var b = BitConverter.GetBytes(v); _bytes[at] = b[0]; _bytes[at + 1] = b[1]; }
        public void U8(int at, byte v) => _bytes[at] = v;
        public void Vector(int at, Vector3 v) { F32(at, v.X); F32(at + 4, v.Y); F32(at + 8, v.Z); }

        public byte[] Assemble()
        {
            var classes = _objects.Select(o => o.Class).Distinct().ToList();
            var names = new List<byte>();
            var nameOffsets = new Dictionary<string, int>();
            foreach (var cls in classes)
            {
                names.AddRange(BitConverter.GetBytes(0x12345678)); names.Add(0x09);
                nameOffsets[cls] = names.Count;
                names.AddRange(Encoding.ASCII.GetBytes(cls)); names.Add(0);
            }
            while (names.Count % 16 != 0) names.Add(0xFF);

            var data = new List<byte>(_bytes);
            while (data.Count % 16 != 0) data.Add(0);
            int local = data.Count;
            foreach (var (src, dst) in _pointers) { data.AddRange(BitConverter.GetBytes(src)); data.AddRange(BitConverter.GetBytes(dst)); }
            while (data.Count % 16 != 0) data.Add(0xFF);
            int global = data.Count, virt = data.Count;
            foreach (var (offset, cls) in _objects) { data.AddRange(BitConverter.GetBytes(offset)); data.AddRange(BitConverter.GetBytes(0)); data.AddRange(BitConverter.GetBytes(nameOffsets[cls])); }
            while (data.Count % 16 != 0) data.Add(0xFF);
            int end = data.Count;

            var file = new List<byte>();
            file.AddRange([0x57, 0xE0, 0xE0, 0x57, 0x10, 0xC0, 0xC0, 0x10]);
            file.AddRange(BitConverter.GetBytes(0)); file.AddRange(BitConverter.GetBytes(8));
            file.AddRange([4, 1, 0, 1]);
            file.AddRange(BitConverter.GetBytes(3)); file.AddRange(BitConverter.GetBytes(2)); file.AddRange(BitConverter.GetBytes(0));
            file.AddRange(BitConverter.GetBytes(0)); file.AddRange(BitConverter.GetBytes(nameOffsets["hclClothData"]));
            var version = new byte[16]; Encoding.ASCII.GetBytes("hk_2010.2.0-r1").CopyTo(version, 0); version[15] = 0xFF;
            file.AddRange(version);
            file.AddRange(BitConverter.GetBytes(0)); file.AddRange(BitConverter.GetBytes(-1));

            int namesAt = 0x40 + 3 * 0x30, dataAt = namesAt + names.Count;
            void Section(string tag, int abs, int l, int g, int v, int e)
            {
                var t = new byte[20]; Encoding.ASCII.GetBytes(tag).CopyTo(t, 0); t[19] = 0xFF;
                file.AddRange(t); file.AddRange(BitConverter.GetBytes(abs));
                foreach (var x in new[] { l, g, v, e, e, e }) file.AddRange(BitConverter.GetBytes(x));
            }
            Section("__classnames__", namesAt, names.Count, names.Count, names.Count, names.Count);
            Section("__types__", dataAt, 0, 0, 0, 0);
            Section("__data__", dataAt, local, global, virt, end);
            file.AddRange(names);
            file.AddRange(data);
            return [.. file];
        }
    }
}
