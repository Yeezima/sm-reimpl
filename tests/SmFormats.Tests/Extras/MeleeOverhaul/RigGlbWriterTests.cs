using System;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using SmContent.Extras.MeleeOverhaul;
using SmFormats.Havok;

namespace SmFormats.Tests;

/// <summary>
/// Melee overhaul M0 spike 3: the skinned glTF the authoring export writes (<see cref="RigGlbWriter"/>). Synthetic skeleton and triangle only: a valid GLB container, one node per bone
/// under a Z-up to Y-up root, a skin over every bone whose inverse bind matrices undo the bones' model-space bind, and the mesh's streams with matching counts.
/// </summary>
public class RigGlbWriterTests
{
    static HavokSkeleton Skeleton() => new("synthetic", ["Root", "Spine", "Arm"], [-1, 0, 1],
    [
        new HavokTransform(new Vector3(0, 0, 1), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f), Vector3.One),
        new HavokTransform(new Vector3(0.2f, 0, 0), Quaternion.Identity, Vector3.One),
        new HavokTransform(new Vector3(0.3f, 0.1f, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.4f), Vector3.One),
    ]);

    static RigGlbMesh Triangle() => new("tri",
        [new Vector3(0, 0, 1), new Vector3(0.1f, 0, 1.2f), new Vector3(0, 0.1f, 1.3f)],
        [Vector3.UnitY, Vector3.UnitY, Vector3.UnitY],
        [0, 0, 0, 0, 1, 2, 0, 0, 2, 0, 0, 0],
        [new Vector4(1, 0, 0, 0), new Vector4(0.5f, 0.5f, 0, 0), new Vector4(1, 0, 0, 0)],
        [0, 1, 2]);

    static (JsonObject Json, byte[] Bin) Open(byte[] glb)
    {
        Assert.Equal(0x46546C67u, BitConverter.ToUInt32(glb, 0));   // "glTF"
        Assert.Equal(2u, BitConverter.ToUInt32(glb, 4));
        Assert.Equal((uint)glb.Length, BitConverter.ToUInt32(glb, 8));
        int jsonLength = BitConverter.ToInt32(glb, 12);
        Assert.Equal(0x4E4F534Au, BitConverter.ToUInt32(glb, 16));
        Assert.Equal(0, jsonLength % 4);
        var json = (JsonObject)JsonNode.Parse(Encoding.UTF8.GetString(glb, 20, jsonLength))!;
        int binAt = 20 + jsonLength;
        int binLength = BitConverter.ToInt32(glb, binAt);
        Assert.Equal(0x004E4942u, BitConverter.ToUInt32(glb, binAt + 4));
        return (json, glb.AsSpan(binAt + 8, binLength).ToArray());
    }

    [Fact]
    public void The_container_holds_one_node_per_bone_under_a_y_up_root()
    {
        var (json, _) = Open(RigGlbWriter.Write(Skeleton(), [Triangle()]));
        var nodes = (JsonArray)json["nodes"]!;
        var names = nodes.Select(n => (string?)n!["name"]).ToList();
        Assert.Contains("Root", names); Assert.Contains("Spine", names); Assert.Contains("Arm", names);
        var root = nodes.First(n => (string?)n!["name"] == RigGlbWriter.RootNodeName)!;
        var r = ((JsonArray)root["rotation"]!).Select(v => (float)v!).ToArray();
        Assert.Equal(-MathF.Sqrt(0.5f), r[0], 5); Assert.Equal(MathF.Sqrt(0.5f), r[3], 5);
        // Parents: Spine is a child of Root, Arm of Spine.
        int Index(string n) => names.IndexOf(n);
        Assert.Contains(Index("Spine"), ((JsonArray)nodes[Index("Root")]!["children"]!).Select(v => (int)v!));
        Assert.Contains(Index("Arm"), ((JsonArray)nodes[Index("Spine")]!["children"]!).Select(v => (int)v!));
        Assert.Equal("2.0", (string?)json["asset"]!["version"]);
    }

    [Fact]
    public void The_inverse_bind_matrices_undo_each_bones_model_space_bind()
    {
        var skeleton = Skeleton();
        var (json, bin) = Open(RigGlbWriter.Write(skeleton, [Triangle()]));
        var skin = (JsonObject)((JsonArray)json["skins"]!)[0]!;
        Assert.Equal(3, ((JsonArray)skin["joints"]!).Count);
        var accessor = (JsonObject)((JsonArray)json["accessors"]!)[(int)skin["inverseBindMatrices"]!]!;
        var view = (JsonObject)((JsonArray)json["bufferViews"]!)[(int)accessor["bufferView"]!]!;
        int at = (int?)view["byteOffset"] ?? 0;
        var model = skeleton.ModelSpace(skeleton.ReferencePose);
        for (int b = 0; b < 3; b++)
        {
            var m = new float[16];
            for (int k = 0; k < 16; k++) m[k] = BitConverter.ToSingle(bin, at + 64 * b + 4 * k);
            var inverse = new Matrix4x4(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15]);
            var product = model[b] * inverse;
            Assert.True(Near(product, Matrix4x4.Identity), $"bone {b}: {product}");
        }
    }

    static bool Near(Matrix4x4 a, Matrix4x4 b)
    {
        for (int r = 0; r < 4; r++) for (int c = 0; c < 4; c++) if (MathF.Abs(a[r, c] - b[r, c]) > 1e-4f) return false;
        return true;
    }

    [Fact]
    public void The_mesh_streams_have_matching_counts_and_bounds()
    {
        var (json, _) = Open(RigGlbWriter.Write(Skeleton(), [Triangle()]));
        var mesh = (JsonObject)((JsonArray)json["meshes"]!)[0]!;
        var prim = (JsonObject)((JsonArray)mesh["primitives"]!)[0]!;
        var accessors = (JsonArray)json["accessors"]!;
        var attrs = (JsonObject)prim["attributes"]!;
        foreach (var key in new[] { "POSITION", "NORMAL", "JOINTS_0", "WEIGHTS_0" })
            Assert.Equal(3, (int)accessors[(int)attrs[key]!]!["count"]!);
        Assert.Equal(3, (int)accessors[(int)prim["indices"]!]!["count"]!);
        var pos = accessors[(int)attrs["POSITION"]!]!;
        Assert.Equal(1.3f, (float)((JsonArray)pos["max"]!)[2]!, 5);
    }

    [Fact]
    public void Bad_meshes_are_refused()
    {
        var tri = Triangle();
        Assert.Throws<ArgumentException>(() => RigGlbWriter.Write(Skeleton(), [tri with { Joints = [0, 0, 0, 0] }]));
        Assert.Throws<ArgumentException>(() => RigGlbWriter.Write(Skeleton(), [tri with { Joints = [9, 0, 0, 0, 1, 2, 0, 0, 2, 0, 0, 0] }]));
        Assert.Throws<ArgumentException>(() => RigGlbWriter.Write(Skeleton(), [tri with { Indices = [0, 1, 7] }]));
    }
}
