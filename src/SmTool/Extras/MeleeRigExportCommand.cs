using System.Numerics;
using SmContent;
using SmContent.Extras.MeleeOverhaul;
using SmContent.Extras.Musou;

namespace SmTool;

/// <summary>
/// <c>smtool melee-rig-export [--out dir]</c> (melee overhaul M0 spike 3, authoring aid; ours): writes the install's multiplayer Space Marine skeleton and its basic multiplayer armour
/// (one skinned mesh per armour piece, geometry only) as <c>marine.glb</c> for Blender (<see cref="RigGlbWriter"/>), plus the skeleton as <c>rig.json</c> (the same layout as
/// <c>spear-rig-dump</c>'s, bind pose only). **Private**: both files hold the install's data, so they go to <c>%LOCALAPPDATA%\sm-reimpl\cache\melee-m0</c> by default and are refused
/// inside any source checkout or the install (<see cref="PrivateOutputGuard"/>). The install is opened read-only.
/// </summary>
static class MeleeRigExportCommand
{
    public static int Run(string[] rest)
    {
        string outDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "sm-reimpl", "cache", "melee-m0");
        for (int i = 0; i < rest.Length; i++)
        {
            if (rest[i] == "--out" && i + 1 < rest.Length) outDir = Path.GetFullPath(rest[++i]);
            else { Console.Error.WriteLine($"melee-rig-export: unknown argument \"{rest[i]}\" (usage: melee-rig-export [--out dir])"); return 2; }
        }
        var game = GameInstall.TryLocate();
        if (game is null) { Console.Error.WriteLine("melee-rig-export: the Space Marine install was not found"); return 1; }
        if (PrivateOutputGuard.Refuses(outDir, game.Dir) is { } why)
        { Console.Error.WriteLine($"melee-rig-export: the output holds the install's data and is refused: {why} (use the private cache)"); return 2; }

        var notes = new List<string>();
        var model = CharacterModel.LoadMarine(game.Dir, notes);
        var sk = model.Rig.Skeleton;
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int b = 0; b < sk.BoneNames.Count; b++) index[sk.BoneNames[b]] = b;
        var bind = sk.ModelSpace(sk.ReferencePose);
        var meshes = new List<RigGlbMesh>();
        int skipped = 0;
        foreach (var piece in model.Pieces)
        {
            var pos = new List<Vector3>(); var nrm = new List<Vector3>(); var jnt = new List<int>(); var wgt = new List<Vector4>(); var idx = new List<int>();
            foreach (var surface in piece.Model.Surfaces)
            {
                if (piece.Hidden?.Contains(surface.BlockIndex) == true) continue;
                var block = piece.Model.Mesh.Blocks[surface.BlockIndex];
                int n = block.Positions.Length;
                if (n == 0 || surface.Range.IndexCount < 3) continue;
                int baseVertex = pos.Count;
                if (block.Skin is { } s)
                {
                    var map = s.Bones.Select(b => index.TryGetValue(b.Name, out int k) ? k : -1).ToArray();
                    for (int v = 0; v < n; v++)
                    {
                        var w = s.Weights[v];
                        float[] ws = [w.X, w.Y, w.Z, w.W];
                        for (int k = 0; k < 4; k++)
                        {
                            int local = s.BoneIndices[4 * v + k];
                            int j = ws[k] > 0f && local < map.Length ? map[local] : 0;
                            if (j < 0) { j = 0; ws[k] = 0f; }   // a bone the skeleton lacks: drop that weight (the writer renormalises)
                            jnt.Add(j);
                        }
                        wgt.Add(new Vector4(ws[0], ws[1], ws[2], ws[3]));
                        pos.Add(block.Positions[v]); nrm.Add(block.Normals[v]);
                    }
                }
                else
                {
                    string? boneName; Matrix4x4 toModel;
                    if (piece.Rigid is not null && piece.Rigid.TryGetValue(surface.BlockIndex, out var placed))
                    {
                        boneName = placed.Bone;
                        toModel = index.TryGetValue(placed.Bone, out int pb) ? (placed.ModelSpace ? placed.Local : placed.Local * bind[pb]) : Matrix4x4.Identity;
                    }
                    else { boneName = piece.RigidBone; toModel = Matrix4x4.Identity; }
                    if (boneName is null || !index.TryGetValue(boneName, out int bone)) { skipped++; continue; }
                    for (int v = 0; v < n; v++)
                    {
                        pos.Add(Vector3.Transform(block.Positions[v], toModel));
                        nrm.Add(Vector3.TransformNormal(block.Normals[v], toModel));
                        jnt.AddRange([bone, 0, 0, 0]);
                        wgt.Add(new Vector4(1, 0, 0, 0));
                    }
                }
                int count = surface.Range.IndexCount - surface.Range.IndexCount % 3;
                for (int i = 0; i < count; i++) idx.Add(baseVertex + block.Indices[surface.Range.StartIndex + i]);
            }
            if (pos.Count > 0) meshes.Add(new RigGlbMesh(piece.Name, pos.ToArray(), nrm.ToArray(), jnt.ToArray(), wgt.ToArray(), idx.ToArray()));
        }

        Directory.CreateDirectory(outDir);
        File.WriteAllBytes(Path.Combine(outDir, "marine.glb"), RigGlbWriter.Write(sk, meshes));
        var sb = new System.Text.StringBuilder();
        string F(float v) => v.ToString("0.#######", System.Globalization.CultureInfo.InvariantCulture);
        sb.Append("{\n  \"format\": \"sm-melee-rig/1\",\n  \"units\": \"metres\",\n  \"space\": \"skeleton space (Z up, +Y forward, +X right), local bind transforms as stored by the Havok pose; rotations x,y,z,w\",\n  \"bones\": [\n");
        for (int b = 0; b < sk.BoneNames.Count; b++)
        {
            var r = sk.ReferencePose[b];
            sb.Append($"    {{\"name\": \"{sk.BoneNames[b]}\", \"parent\": {sk.Parents[b]}, \"bind\": [{F(r.Translation.X)}, {F(r.Translation.Y)}, {F(r.Translation.Z)}, {F(r.Rotation.X)}, {F(r.Rotation.Y)}, {F(r.Rotation.Z)}, {F(r.Rotation.W)}, {F(r.Scale.X)}, {F(r.Scale.Y)}, {F(r.Scale.Z)}]}}{(b + 1 < sk.BoneNames.Count ? "," : "")}\n");
        }
        sb.Append("  ]\n}\n");
        File.WriteAllText(Path.Combine(outDir, "rig.json"), sb.ToString());
        foreach (var note in notes) Console.WriteLine($"melee-rig-export: note: {note}");
        Console.WriteLine($"melee-rig-export: {sk.BoneNames.Count} bones, {meshes.Count} pieces, {meshes.Sum(m => m.Positions.Length)} vertices, {meshes.Sum(m => m.Indices.Length) / 3} triangles, " +
                          $"{skipped} block(s) with no bone left out -> marine.glb, rig.json (private; not for the repository)");
        return 0;
    }
}
