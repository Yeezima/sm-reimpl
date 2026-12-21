using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using SmContent;
using SmContent.Customization;
using SmFormats.Dcm;
using SmFormats.Obpk;
using SmSim;

namespace SmTool;

/// <summary>
/// <c>smtool cloth-dump &lt;game-dir|auto&gt; [--out file] [--still-dir dir]</c> (melee-overhaul M0 spike 2): every type-2 block of the install read as
/// Havok Cloth (<see cref="DcmCloth"/>): which armour set of each race and which heavy weapon carries simulated cloth, and per cloth its particles, hang
/// bones, damping, link and bend stiffness, collidables and chains (root particle, its bone, the free particles in order with their reach). Writes the table
/// to the console or <c>--out</c>; <c>--still-dir</c> renders one offline still per race (front and side, bind pose) with the chains drawn on the model.
/// Read-only on the install; the outputs hold decoded original data, so give a private folder: a path inside the install or a git checkout is refused (<see cref="DumpOutputGuard"/>).
/// </summary>
static class ClothDumpCommand
{
    sealed record Found(string Mesh, int Block, string Archive, DcmCloth Cloth, DcmBlock Geometry) { public int Copies { get; set; } = 1; }

    public static int Run(string gameDir, string[] rest)
    {
        if (gameDir == "auto") gameDir = GameInstall.Locate();
        string? outPath = Opt(rest, "--out"), stillDir = Opt(rest, "--still-dir");
        // Repair g2 (review-1 R4): both outputs hold decoded original data: never inside the install or a git checkout (checked before anything is read).
        if (outPath is not null && DumpOutputGuard.Refuses(outPath, gameDir, file: true) is { } outWhy) { Console.Error.WriteLine("cloth-dump --out: " + outWhy); return 2; }
        if (stillDir is not null && DumpOutputGuard.Refuses(stillDir, gameDir, file: false) is { } stillWhy) { Console.Error.WriteLine("cloth-dump --still-dir: " + stillWhy); return 2; }
        var rig = CharacterModel.LoadMarineRig(gameDir).Skeleton;
        string Bone(int t) => t >= 0 && t < rig.BoneNames.Count ? rig.BoneNames[t] : $"transform {t}";

        // 1. Every dcm entry of every archive with a type-2 block; identical ranges of one mesh and block are counted once.
        var found = new Dictionary<string, Found>(StringComparer.Ordinal);
        var failures = new List<string>();
        var heavy = new SortedDictionary<string, bool>(StringComparer.Ordinal);   // heavy-weapon meshes: any type-2 block?
        var head = new byte[5];
        foreach (var path in Directory.EnumerateFiles(Path.Combine(gameDir, "data"), "*.oppc", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                if (fs.Read(head) < 5 || !ObpkArchive.HasMagic(head)) continue;
            string rel = Path.GetRelativePath(gameDir, path).Replace('\\', '/');
            using var archive = ObpkArchive.Open(path);
            archive.ReadEntries(e => archive.GroupName(e).Equals("dcm", StringComparison.OrdinalIgnoreCase), (e, data) =>
            {
                bool isHeavy = IsHeavyWeapon(e.FileName);
                DcmMesh mesh;
                try { mesh = DcmMesh.Read(data); }
                catch (Exception ex) when (ex is InvalidDataException or NotSupportedException)
                {
                    if (ex.Message.Contains("type-2", StringComparison.Ordinal)) failures.Add($"{rel} {e.FileName}: {ex.Message}");
                    return;
                }
                if (isHeavy) heavy[e.FileName] = (heavy.TryGetValue(e.FileName, out var had) && had) || mesh.Blocks.Any(b => b.Simulation is not null);
                for (int b = 0; b < mesh.Blocks.Count; b++)
                {
                    if (mesh.Blocks[b].Simulation is null) continue;
                    var range = DcmCloth.RangeOf(data, mesh.Blocks[b]);
                    string key = $"{e.FileName}#{b}#{Convert.ToHexString(SHA256.HashData(range))}";
                    if (found.TryGetValue(key, out var known)) { known.Copies++; continue; }
                    try { found[key] = new Found(e.FileName, b, rel, DcmCloth.Read(range), mesh.Blocks[b]); }
                    catch (Exception ex) when (ex is InvalidDataException or NotSupportedException) { failures.Add($"{rel} {e.FileName} block {b}: {ex.Message}"); }
                }
            });
        }
        var cloths = found.Values.OrderBy(f => f.Mesh, StringComparer.Ordinal).ThenBy(f => f.Block).ToList();
        var byMesh = cloths.GroupBy(f => f.Mesh, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var o = new StringBuilder();
        o.AppendLine($"cloth-dump: {cloths.Count} distinct type-2 blocks in {byMesh.Count} meshes decoded as Havok Cloth; {failures.Count} failed");
        foreach (var f in failures) o.AppendLine("  FAIL " + f);

        // 2. Armour sets of both races: the cloth pieces each set wears, then every offered piece with cloth.
        var catalog = CustomizationCatalog.Load(gameDir);
        string? MeshOf(string package) => CharacterModel.PackagePath(gameDir, package) is { } p && File.Exists(p) ? CharacterModel.MeshNameOf(p) : null;
        foreach (var raceName in new[] { CustomizationCatalog.SpaceMarine, CustomizationCatalog.Chaos })
        {
            if (catalog.Race(raceName) is not { } race) continue;
            o.AppendLine().AppendLine($"== {raceName}: armour sets ({race.Sets.Count})");
            foreach (var set in race.Sets)
            {
                var clothPieces = set.Pieces.Values.SelectMany(p => p.Packages.Select(pk => (Piece: p.Name, Mesh: MeshOf(pk))))
                    .Where(x => x.Mesh is not null && byMesh.ContainsKey(x.Mesh)).Select(x => $"{x.Piece} -> {x.Mesh}").Distinct().ToList();
                o.AppendLine($"  {set.Name} ({set.DisplayName}){(set.Customizable ? "" : " [whole]")}: {(clothPieces.Count == 0 ? "no simulated cloth" : string.Join("; ", clothPieces))}");
            }
            var offered = race.Pieces.Values.SelectMany(l => l).Where(p => !p.Reserved)
                .SelectMany(p => p.Packages.Select(pk => (p, Mesh: MeshOf(pk)))).Where(x => x.Mesh is not null && byMesh.ContainsKey(x.Mesh)).ToList();
            o.AppendLine($"  offered pieces with simulated cloth: {(offered.Count == 0 ? "none" : string.Join("; ", offered.Select(x => $"{x.p.Slot} {x.p.Name} ({x.p.DisplayName}) -> {x.Mesh}").Distinct()))}");
        }
        o.AppendLine().AppendLine("== heavy weapons (meshes named lascannon, heavybolter / heavy_bolter, plasmacannon / plasma_cannon)");
        foreach (var (mesh, simulated) in heavy) o.AppendLine($"  {mesh}: {(simulated ? "simulated (type-2 Havok Cloth)" : "no type-2 block (drawn as authored)")}");

        // 3. Per cloth: the chain table.
        o.AppendLine().AppendLine("== chain tables (positions in metres, model space of the mesh, Z up; transform i = rig bone i of the 50-bone MP rig)");
        // A transform set of the rig's size names the rig's bones (interpretation); another (the banners' two-transform sets) is the object's own.
        foreach (var f in cloths)
            Describe(o, f, f.Cloth.TransformSets.Count > 0 && f.Cloth.TransformSets[0].Count == rig.BoneNames.Count ? Bone : t => $"transform {t} of the object's own set");
        string text = o.ToString();
        if (outPath is null) Console.Write(text);
        else { Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!); File.WriteAllText(outPath, text); Console.WriteLine($"wrote {outPath} ({cloths.Count} cloth blocks)"); }

        if (stillDir is not null) Stills(gameDir, stillDir, catalog, rig, byMesh);
        return failures.Count == 0 ? 0 : 1;
    }

    static bool IsHeavyWeapon(string mesh) =>
        mesh.Contains("lascannon", StringComparison.OrdinalIgnoreCase) || mesh.Contains("heavybolter", StringComparison.OrdinalIgnoreCase)
        || mesh.Contains("heavy_bolter", StringComparison.OrdinalIgnoreCase) || mesh.Contains("plasmacannon", StringComparison.OrdinalIgnoreCase)
        || mesh.Contains("plasma_cannon", StringComparison.OrdinalIgnoreCase);

    static void Describe(StringBuilder o, Found f, Func<int, string> bone)
    {
        var c = f.Cloth;
        o.AppendLine().AppendLine($"-- {f.Mesh} block {f.Block} cloth '{c.Name}' ({f.Archive}; {f.Copies} cop{(f.Copies == 1 ? "y" : "ies")}; drawn mesh {f.Geometry.Positions.Length} vertices)");
        o.AppendLine($"   operators: {string.Join(", ", c.Operators.Select(op => op.ClassName.Replace("hcl", "", StringComparison.Ordinal)))}; states: {string.Join("; ", c.States.Select(s => $"{s.Name} [{string.Join(" ", s.Operators)}]"))}"
            + $"; transform set {string.Join(", ", c.TransformSets.Select(t => $"{t.Name} ({t.Count})"))}");
        foreach (var s in c.Simulations)
        {
            var free = s.Particles.Where(p => !p.Fixed).ToList();
            var fixedOnes = Enumerable.Range(0, s.Particles.Count).Where(i => s.Particles[i].Fixed).ToList();
            o.AppendLine($"   particles {s.Particles.Count} (fixed {fixedOnes.Count}, free {free.Count}), triangles {s.TriangleIndices.Length / 3}, gravity {F(s.Gravity)}, damping {s.Damping:0.###} (interpretation: per second)");
            o.AppendLine($"   free particles: mass {Distinct(free.Select(p => p.Mass))}, radius {Distinct(free.Select(p => p.Radius))} m, friction {Distinct(free.Select(p => p.Friction))}");
            o.AppendLine($"   links: standard {s.StandardLinks.Count} (stiffness {Distinct(s.StandardLinks.Select(s.LinkStiffness))}), stretch {s.StretchLinks.Count} (stiffness {Distinct(s.StretchLinks.Select(l => l.Stiffness))});"
                + $" bend {s.Bends.Count} (stored {Distinct(s.Bends.Select(b => b.Stiffness))}{(free.Count > 0 && s.Bends.Count > 0 ? $", / free mass {Distinct(s.Bends.Select(b => b.Stiffness / free[0].Mass))}" : "")})");
            int rangeSet = s.ConstraintSetClasses.ToList().FindIndex(x => x == "hclLocalRangeConstraintSet");
            var defaultSim = c.States.Count > 0 ? c.States[0].Operators.Select(i => c.Operators[(int)i]).FirstOrDefault(op => op.ClassName == "hclSimulateOperator") : null;
            bool rangeRuns = defaultSim is not null && Enumerable.Range(0, s.ConstraintSetClasses.Count).Any(i => s.ConstraintSetClasses[i] == "hclLocalRangeConstraintSet" && defaultSim.ConstraintExecution.Contains(i));
            o.AppendLine($"   local ranges {s.LocalRanges.Count} (max distance {Distinct(s.LocalRanges.Select(r => r.MaximumDistance))} m; {(rangeSet < 0 ? "no set" : rangeRuns ? "run in the default state" : "not run in the default state")});"
                + $" constraint sets {string.Join(", ", s.ConstraintSetClasses.Select(x => x.Replace("hcl", "", StringComparison.Ordinal).Replace("ConstraintSet", "", StringComparison.Ordinal)))};"
                + $" default solve order {(defaultSim is null ? "-" : string.Join(" ", defaultSim.ConstraintExecution))}");
            o.AppendLine($"   hang bones (fixed particles): {Bones(fixedOnes.Select(i => s.Particles[i]), bone)}");
            foreach (var col in s.Collidables)
                o.AppendLine($"   collidable '{col.Name}' {col.ShapeClass.Replace("hcl", "", StringComparison.Ordinal)} on {(col.Transform < 0 ? "the object" : bone(col.Transform))}"
                    + (col.ShapeClass == "hclCapsuleShape" ? $" radius {col.Radius:0.###} m, {F(Vector3.Transform(col.Start, col.Pose))} to {F(Vector3.Transform(col.End, col.Pose))}" : ""));
            var chains = s.Chains();
            var depths = s.LinkDepths();
            o.AppendLine($"   chains {chains.Count}; free particles in no chain {s.Unchained().Count}; deepest particle {depths.Max()} links below a fixed one");
            foreach (var ch in chains)
            {
                var root = s.Particles[ch.Root];
                var tip = s.Particles[ch.Particles[^1]];
                o.AppendLine($"     root #{ch.Root} {Bones([root], bone)} at {F(root.Position)}: {ch.Particles.Count} particles, reach {string.Join(" ", ch.Reach.Select(r => r.ToString("0.###")))} m; tip #{ch.Particles[^1]} at {F(tip.Position)}");
            }
        }
    }

    static string Bones(IEnumerable<DcmClothParticle> particles, Func<int, string> bone)
    {
        var list = particles.ToList();
        if (list.All(p => p.Bones.Count == 0)) return "none (no skin operator: the cloth hangs from the object itself)";
        return string.Join(", ", list.Select(p => p.Bones.Count == 0 ? "-" : string.Join("+", p.Bones.Select(b => b.Weight >= 0.999f ? bone(b.Transform) : $"{bone(b.Transform)} {b.Weight:0.##}")))
            .GroupBy(x => x).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} x{g.Count()}"));
    }

    static string Distinct(IEnumerable<float> values)
    {
        var all = values.ToList();
        var v = all.Select(x => x.ToString("0.####")).Distinct().ToList();
        return v.Count == 0 ? "-" : v.Count <= 4 ? string.Join("/", v) : $"{all.Min():0.####} to {all.Max():0.####} ({v.Count} values)";
    }

    static string F(Vector3 v) => $"({v.X:0.00}, {v.Y:0.00}, {v.Z:0.00})";

    // ---- offline stills: the bind-pose model (flat-shaded, z-buffered) with the cloth particles and chains on top ----

    sealed record Scene(List<(Vector3 A, Vector3 B, Vector3 C, uint Colour)> Triangles, List<(Vector3 A, Vector3 B, uint Colour)> Lines, List<(Vector3 P, uint Colour, int Size)> Points);

    static void Stills(string gameDir, string dir, CustomizationCatalog catalog, SmFormats.Havok.HavokSkeleton rig, Dictionary<string, List<Found>> byMesh)
    {
        Directory.CreateDirectory(dir);
        var boneNames = new HashSet<string>(rig.BoneNames, StringComparer.Ordinal);
        var bindPositions = CharacterModel.BindPositions(rig);
        var model = rig.ModelSpace(rig.ReferencePose);
        var boneModel = Enumerable.Range(0, rig.BoneNames.Count).ToDictionary(i => rig.BoneNames[i], i => model[i]);
        foreach (var raceName in new[] { CustomizationCatalog.SpaceMarine, CustomizationCatalog.Chaos })
        {
            if (catalog.Race(raceName) is not { } race || catalog.Classes.FirstOrDefault(c => c.Race == raceName) is not { } cls) continue;
            // The race's first set wearing simulated cloth, else its default look.
            int setIndex = -1;
            for (int i = 0; i < race.Sets.Count && setIndex < 0; i++)
                if (race.Sets[i].Pieces.Values.SelectMany(p => p.Packages).Any(pk => CharacterModel.PackagePath(gameDir, pk) is { } pp && File.Exists(pp) && byMesh.ContainsKey(CharacterModel.MeshNameOf(pp))))
                    setIndex = i;
            var code = setIndex >= 0 ? AppearanceCode.Default.WithPredefinedSet((byte)setIndex) : AppearanceCode.Default;
            var look = AppearanceResolver.Resolve(code, cls.Key, catalog);
            var scene = new Scene([], [], []);
            var clothHere = new List<Found>();
            foreach (var package in look.Pieces.SelectMany(p => p.Packages).Distinct())
            {
                if (CharacterModel.PackagePath(gameDir, package) is not { } path || !File.Exists(path)) continue;
                var piece = CharacterModel.LoadPiece(boneNames, path, null, null, objectTreePlacement: true, bindPositions);
                if (byMesh.TryGetValue(piece.Name, out var cl)) clothHere.AddRange(cl);
                for (int b = 0; b < piece.Model.Mesh.Blocks.Count; b++)
                {
                    var block = piece.Model.Mesh.Blocks[b];
                    if (piece.Hidden?.Contains(b) == true) continue;
                    Matrix4x4 m;
                    if (block.Skin is not null || (piece.RigidBone is not null && piece.Rigid is null)) m = Matrix4x4.Identity;
                    else if (piece.Rigid?.TryGetValue(b, out var r) == true) m = r.ModelSpace ? r.Local : r.Local * boneModel[r.Bone];
                    else continue;
                    uint colour = block.Simulation is not null ? 0xFFD9B48Fu : 0xFFB0B0B0u;
                    for (int i = 0; i + 2 < block.Indices.Length; i += 3)
                        scene.Triangles.Add((Vector3.Transform(block.Positions[block.Indices[i]], m), Vector3.Transform(block.Positions[block.Indices[i + 1]], m),
                            Vector3.Transform(block.Positions[block.Indices[i + 2]], m), colour));
                }
            }
            // The race's own cloth on the body; a race without any shows its only cloth (a banner) beside the body, 1.5 m to the side.
            var offset = Vector3.Zero;
            if (clothHere.Count == 0)
            {
                clothHere = byMesh.Values.SelectMany(l => l).Where(f => f.Mesh.StartsWith(raceName == CustomizationCatalog.Chaos ? "csm_" : "sm_", StringComparison.OrdinalIgnoreCase)).ToList();
                offset = new Vector3(1.5f, 0, 0);
                foreach (var f in clothHere)
                    for (int i = 0; i + 2 < f.Geometry.Indices.Length; i += 3)
                        scene.Triangles.Add((f.Geometry.Positions[f.Geometry.Indices[i]] + offset, f.Geometry.Positions[f.Geometry.Indices[i + 1]] + offset, f.Geometry.Positions[f.Geometry.Indices[i + 2]] + offset, 0xFFD9B48Fu));
            }
            foreach (var f in clothHere) AddChains(scene, f.Cloth, offset);
            string file = Path.Combine(dir, $"cloth-chains-{raceName}.png");
            Render(scene, file);
            if (raceName == CustomizationCatalog.SpaceMarine)
                foreach (var weapon in byMesh.Values.SelectMany(l => l).Where(f => IsHeavyWeapon(f.Mesh)))
                {
                    // The heavy weapons' belt and cables: their particles and drawn mesh lie in the character's model space (chest height), so they go on the body.
                    var withWeapon = new Scene([.. scene.Triangles.Where(t => t.Colour != 0xFFD9B48Fu)], [], []);
                    for (int i = 0; i + 2 < weapon.Geometry.Indices.Length; i += 3)
                        withWeapon.Triangles.Add((weapon.Geometry.Positions[weapon.Geometry.Indices[i]], weapon.Geometry.Positions[weapon.Geometry.Indices[i + 1]], weapon.Geometry.Positions[weapon.Geometry.Indices[i + 2]], 0xFFD9B48Fu));
                    AddChains(withWeapon, weapon.Cloth, Vector3.Zero);
                    string weaponFile = Path.Combine(dir, $"cloth-chains-{raceName}-{weapon.Mesh}.png");
                    Render(withWeapon, weaponFile);
                    Console.WriteLine($"wrote {weaponFile}: the body with {weapon.Mesh}#{weapon.Block}");
                }
            Console.WriteLine($"wrote {file}: {(setIndex >= 0 ? $"set {race.Sets[setIndex].Name}" : "default look")}, class {cls.Key}, cloth {(clothHere.Count == 0 ? "none" : string.Join(", ", clothHere.Select(f => $"{f.Mesh}#{f.Block}")))}{(offset == Vector3.Zero ? "" : " (beside the body)")}");
        }
    }

    static void AddChains(Scene scene, DcmCloth cloth, Vector3 offset)
    {
        uint[] palette = [0xFF00D7FFu, 0xFF00A5FFu, 0xFF47FF8Fu, 0xFFFF7FDFu, 0xFFFFD27Fu, 0xFF7FFFFFu, 0xFF9F9FFFu, 0xFF3FBFFFu];
        foreach (var s in cloth.Simulations)
        {
            foreach (var l in s.StandardLinks) scene.Lines.Add((s.Particles[l.A].Position + offset, s.Particles[l.B].Position + offset, 0xFF505050u));
            var chains = s.Chains();
            for (int k = 0; k < chains.Count; k++)
            {
                var ch = chains[k];
                uint colour = palette[k % palette.Length];
                var prev = s.Particles[ch.Root].Position;
                foreach (int p in ch.Particles)
                {
                    var at = s.Particles[p].Position;
                    scene.Lines.Add((prev + offset, at + offset, colour));
                    scene.Points.Add((at + offset, colour, 2));
                    prev = at;
                }
            }
            foreach (var p in s.Particles.Where(p => p.Fixed)) scene.Points.Add((p.Position + offset, 0xFF2020FFu, 4));   // fixed: red (ABGR)
            foreach (var col in s.Collidables.Where(c => c.ShapeClass == "hclCapsuleShape"))
                scene.Lines.Add((Vector3.Transform(col.Start, col.Pose) + offset, Vector3.Transform(col.End, col.Pose) + offset, 0xFFFF40FFu));
        }
    }

    /// <summary>Two orthographic panels (front: -X across, Z up; side: Y across), 800 x 1000 each, white background; colours are ABGR (red in the low byte).
    /// The body is depth-tested; links, chains, particles and capsule axes are drawn over it.</summary>
    static void Render(Scene scene, string file)
    {
        const int W = 800, H = 1000;
        var all = scene.Triangles.SelectMany(t => new[] { t.A, t.B, t.C }).Concat(scene.Points.Select(p => p.P)).ToList();
        var min = all.Aggregate(new Vector3(float.MaxValue), Vector3.Min);
        var max = all.Aggregate(new Vector3(float.MinValue), Vector3.Max);
        float scale = 0.9f * MathF.Min(W / MathF.Max(MathF.Max(max.X - min.X, max.Y - min.Y), 0.01f), H / MathF.Max(max.Z - min.Z, 0.01f));
        var rgba = new byte[2 * W * H * 4];
        for (int i = 0; i < rgba.Length; i += 4) { rgba[i] = 255; rgba[i + 1] = 255; rgba[i + 2] = 255; rgba[i + 3] = 255; }
        var light = Vector3.Normalize(new Vector3(-0.4f, -0.7f, 0.6f));
        for (int panel = 0; panel < 2; panel++)
        {
            var depth = new float[W * H];
            Array.Fill(depth, float.MaxValue);
            var centre = (min + max) / 2;
            // Screen x, screen y (down), depth (smaller is nearer). The models face +Y: the front panel looks along -Y, the side panel along -X.
            Vector3 Project(Vector3 p) => panel == 0
                ? new(W / 2f - (p.X - centre.X) * scale, H / 2f - (p.Z - centre.Z) * scale, -p.Y)
                : new(W / 2f + (p.Y - centre.Y) * scale, H / 2f - (p.Z - centre.Z) * scale, -p.X);
            void Put(int x, int y, uint abgr)
            {
                if (x < 0 || y < 0 || x >= W || y >= H) return;
                int at = 4 * (y * 2 * W + panel * W + x);
                rgba[at] = (byte)abgr; rgba[at + 1] = (byte)(abgr >> 8); rgba[at + 2] = (byte)(abgr >> 16); rgba[at + 3] = 255;
            }
            foreach (var (a, b, c, colour) in scene.Triangles)
            {
                var n = Vector3.Cross(b - a, c - a);
                if (n.LengthSquared() < 1e-12f) continue;
                float shade = 0.35f + 0.65f * MathF.Abs(Vector3.Dot(Vector3.Normalize(n), light));
                uint shaded = Shade(colour, shade);
                var (pa, pb, pc) = (Project(a), Project(b), Project(c));
                int x0 = (int)MathF.Max(0, MathF.Floor(MathF.Min(pa.X, MathF.Min(pb.X, pc.X)))), x1 = (int)MathF.Min(W - 1, MathF.Ceiling(MathF.Max(pa.X, MathF.Max(pb.X, pc.X))));
                int y0 = (int)MathF.Max(0, MathF.Floor(MathF.Min(pa.Y, MathF.Min(pb.Y, pc.Y)))), y1 = (int)MathF.Min(H - 1, MathF.Ceiling(MathF.Max(pa.Y, MathF.Max(pb.Y, pc.Y))));
                float area = (pb.X - pa.X) * (pc.Y - pa.Y) - (pc.X - pa.X) * (pb.Y - pa.Y);
                if (MathF.Abs(area) < 1e-6f) continue;
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float px = x + 0.5f, py = y + 0.5f;
                        float w0 = ((pb.X - px) * (pc.Y - py) - (pc.X - px) * (pb.Y - py)) / area;
                        float w1 = ((pc.X - px) * (pa.Y - py) - (pa.X - px) * (pc.Y - py)) / area;
                        float w2 = 1 - w0 - w1;
                        if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                        float z = w0 * pa.Z + w1 * pb.Z + w2 * pc.Z;
                        if (z >= depth[y * W + x]) continue;
                        depth[y * W + x] = z;
                        Put(x, y, shaded);
                    }
            }
            foreach (var (a, b, colour) in scene.Lines)
            {
                var (pa, pb) = (Project(a), Project(b));
                int steps = (int)MathF.Max(1, MathF.Ceiling(MathF.Max(MathF.Abs(pb.X - pa.X), MathF.Abs(pb.Y - pa.Y))));
                for (int k = 0; k <= steps; k++)
                {
                    float t = k / (float)steps;
                    int x = (int)(pa.X + (pb.X - pa.X) * t), y = (int)(pa.Y + (pb.Y - pa.Y) * t);
                    Put(x, y, colour); Put(x + 1, y, colour);
                }
            }
            foreach (var (p, colour, size) in scene.Points)
            {
                var q = Project(p);
                for (int dy = -size; dy <= size; dy++)
                    for (int dx = -size; dx <= size; dx++)
                        if (dx * dx + dy * dy <= size * size) Put((int)q.X + dx, (int)q.Y + dy, colour);
            }
        }
        GfxDumpCommand.WritePng(file, 2 * W, H, rgba);
    }

    static uint Shade(uint abgr, float f) =>
        0xFF000000u | ((uint)((abgr >> 16 & 0xFF) * f) << 16) | ((uint)((abgr >> 8 & 0xFF) * f) << 8) | (uint)((abgr & 0xFF) * f);

    static string? Opt(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
