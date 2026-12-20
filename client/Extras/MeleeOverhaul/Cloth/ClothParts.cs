using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Godot;
using SmContent;
using SmFormats.Dcm;
using SmFormats.Obpk;
using Num = System.Numerics;

namespace SmClient.Extras.MeleeOverhaul.Cloth;

/// <summary>One simulated block of a piece in the cloth mesh: its rig and table row, and its bones in the cloth skeleton (hang bone, then one per free particle).</summary>
public sealed record ClothBlock(int Block, ClothRig Rig, ClothTuningRow Tuning, int FirstBone);

/// <summary>
/// Melee overhaul M3: what the cloth whip draws for one armour piece, built once per piece with the piece (<see cref="PieceCache"/>, main thread) and shared by every
/// character wearing it. <see cref="Mesh"/> holds only the cloth surfaces, skinned to the cloth skeleton's bones (<see cref="BoneNames"/>, flat, in bind order);
/// <see cref="HiddenSkin"/> is the piece's own skin with the cloth surfaces' binds collapsed to a point, so the piece's rigid cloth is not drawn while the whip draws it.
/// The piece's own mesh and skin are untouched: without the whip (the faithful game, <c>--no-cloth-whip</c>, a far character) the piece is drawn exactly as before.
/// </summary>
public sealed class ClothParts
{
    public required ArrayMesh Mesh { get; init; }
    public required Skin Skin { get; init; }
    public required Skin HiddenSkin { get; init; }
    public required string[] BoneNames { get; init; }
    /// <summary>Per cloth-mesh surface, the piece mesh's surface it copies (its paint override is mirrored from there).</summary>
    public required int[] MainSurface { get; init; }
    public required ClothBlock[] Blocks { get; init; }

    static readonly ConditionalWeakTable<CharacterPiece, Dictionary<int, ClothRig>> Decoded = new();
    static readonly ConditionalWeakTable<ArrayMesh, ClothParts> ByMesh = new();

    /// <summary>The cloth parts of the piece drawn with <paramref name="pieceMesh"/>, if it has any.</summary>
    public static bool TryGet(ArrayMesh pieceMesh, out ClothParts parts) => ByMesh.TryGetValue(pieceMesh, out parts!);

    /// <summary>Whether <paramref name="block"/> of <paramref name="piece"/> decoded as a simulated cloth (<see cref="Decode"/>).</summary>
    public static bool Has(CharacterPiece piece, int block) => Decoded.TryGetValue(piece, out var map) && map.ContainsKey(block);

    /// <summary>
    /// Worker thread: decodes every model-space rigid block with a type-2 range (the armour's cloth, belts and fur) of <paramref name="piece"/> into a <see cref="ClothRig"/>.
    /// A block that does not decode is left rigid with a note.
    /// </summary>
    public static void Decode(string path, CharacterPiece piece, SmFormats.Havok.HavokSkeleton rig, IReadOnlyDictionary<string, Num.Vector3> bindPositions, List<string> notes)
    {
        if (piece.Rigid is not { } rigid) return;
        var wanted = rigid.Where(kv => kv.Value.ModelSpace && kv.Key < piece.Model.Mesh.Blocks.Count && piece.Model.Mesh.Blocks[kv.Key].Simulation is not null)
            .ToDictionary(kv => kv.Key, kv => kv.Value.Bone);
        if (wanted.Count == 0) return;
        var map = new Dictionary<int, ClothRig>();
        try
        {
            using var archive = ObpkArchive.Open(path);
            archive.ReadEntries(e => archive.GroupName(e) == "dcm" && e.FileName.Equals(piece.Name, StringComparison.OrdinalIgnoreCase), (e, data) =>
            {
                if (map.Count > 0) return;
                foreach (var (block, hang) in wanted)
                {
                    try
                    {
                        var cloth = DcmCloth.Read(DcmCloth.RangeOf(data, piece.Model.Mesh.Blocks[block]));
                        foreach (var sim in cloth.Simulations)
                            if (ClothRig.From(sim, hang, rig.BoneNames, bindPositions) is { } built) { map[block] = built; break; }
                    }
                    catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or ArgumentOutOfRangeException)
                    {
                        notes.Add($"{piece.Name}: cloth block {block} not decoded ({ex.Message}); drawn rigid");
                    }
                }
            });
        }
        catch (Exception ex) when (ex is System.IO.IOException or InvalidDataException) { notes.Add($"{piece.Name}: cloth not read ({ex.Message}); drawn rigid"); return; }
        if (map.Count > 0) Decoded.AddOrUpdate(piece, map);
    }

    /// <summary>One cloth surface of the piece mesh as <see cref="PieceCache"/> built it.</summary>
    public sealed record Surface(int Block, int Index, int Bind, Num.Vector3[] Positions, Godot.Collections.Array Arrays);

    /// <summary>Main thread, after the piece's mesh is built: the cloth mesh, the two skins and the bone list for <paramref name="surfaces"/>; registered by the piece's mesh.</summary>
    public static ClothParts? Build(CharacterPiece piece, PieceAsset asset, IReadOnlyList<Surface> surfaces)
    {
        if (!Decoded.TryGetValue(piece, out var rigs)) return null;
        var blocks = new List<ClothBlock>();
        var bones = new List<string>();
        var skin = new Skin();
        foreach (int b in surfaces.Select(s => s.Block).Distinct().Order())
        {
            if (!rigs.TryGetValue(b, out var rig)) continue;
            blocks.Add(new ClothBlock(b, rig, ClothTuning.For(piece.Name), bones.Count));
            bones.Add($"b{b}_hang");
            skin.AddNamedBind($"b{b}_hang", Transform3D.Identity);   // the hang bone is posed (bone now) x (bone bind)^-1: model-space vertices go straight through
            foreach (int p in rig.Free)
            {
                bones.Add($"b{b}_p{p}");
                var r = rig.Rest[p];
                skin.AddNamedBind($"b{b}_p{p}", new Transform3D(Basis.Identity, new Vector3(-r.X, -r.Y, -r.Z)));
            }
        }
        if (blocks.Count == 0) return null;

        var mesh = new ArrayMesh();
        var hidden = (Skin)asset.Skin.Duplicate();
        var main = new List<int>();
        var collapse = new Transform3D(Basis.Identity.Scaled(new Vector3(1e-5f, 1e-5f, 1e-5f)), Vector3.Zero);
        foreach (var s in surfaces)
        {
            var block = blocks.FirstOrDefault(x => x.Block == s.Block);
            if (block is null) continue;
            var w = block.Rig.Weigh(s.Positions);
            var boneIndex = new int[4 * w.Length];
            var weight = new float[4 * w.Length];
            for (int v = 0; v < w.Length; v++)
            {
                var x = w[v];
                (boneIndex[4 * v], boneIndex[4 * v + 1], boneIndex[4 * v + 2], boneIndex[4 * v + 3]) = (block.FirstBone + x.S0, block.FirstBone + x.S1, block.FirstBone + x.S2, block.FirstBone + x.S3);
                (weight[4 * v], weight[4 * v + 1], weight[4 * v + 2], weight[4 * v + 3]) = (x.W0, x.W1, x.W2, x.W3);
            }
            var arrays = s.Arrays.Duplicate();
            arrays[(int)Godot.Mesh.ArrayType.Bones] = boneIndex;
            arrays[(int)Godot.Mesh.ArrayType.Weights] = weight;
            mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays);
            int index = mesh.GetSurfaceCount() - 1;
            mesh.SurfaceSetMaterial(index, asset.Mesh.SurfaceGetMaterial(s.Index));
            mesh.SurfaceSetName(index, asset.Mesh.SurfaceGetName(s.Index));
            main.Add(s.Index);
            hidden.SetBindPose(s.Bind, collapse);
        }
        if (main.Count == 0) return null;
        var parts = new ClothParts { Mesh = mesh, Skin = skin, HiddenSkin = hidden, BoneNames = [.. bones], MainSurface = [.. main], Blocks = [.. blocks] };
        ByMesh.AddOrUpdate(asset.Mesh, parts);
        return parts;
    }
}
