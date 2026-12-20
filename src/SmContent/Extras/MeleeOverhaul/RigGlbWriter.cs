using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using SmFormats.Havok;

namespace SmContent.Extras.MeleeOverhaul;

/// <summary>One skinned mesh for <see cref="RigGlbWriter"/>: model-space bind-pose vertices, four skeleton bone indices and weights per vertex, a triangle list.</summary>
public sealed record RigGlbMesh(string Name, Vector3[] Positions, Vector3[] Normals, int[] Joints, Vector4[] Weights, int[] Indices);

/// <summary>
/// Melee overhaul M0 spike 3 (authoring aid; ours): writes a skeleton and skinned meshes as a binary glTF 2.0 (<c>.glb</c>) for Blender. The bones are nodes with their
/// parent-space bind transforms (Havok's translation, rotation, scale), under one root node <see cref="RootNodeName"/> that turns the game's Z-up model space into glTF's Y-up
/// (so Blender's own Y-up to Z-up import gives back the game's axes). One skin covers every bone; its inverse bind matrices are the inverses of the bones' model-space bind,
/// so the mesh shows in its bind pose. Geometry only (positions, normals, joints, weights, indices): no materials or textures. **The output holds the install's data: it goes to
/// the private cache only** (<c>smtool melee-rig-export</c>), never into the repository or a build.
/// </summary>
public static class RigGlbWriter
{
    public const string RootNodeName = "GameSpace";

    public static byte[] Write(HavokSkeleton skeleton, IReadOnlyList<RigGlbMesh> meshes)
    {
        int bones = skeleton.BoneNames.Count;
        foreach (var m in meshes) Check(m, bones);
        var bin = new MemoryStream();
        var views = new JsonArray();
        var accessors = new JsonArray();

        int View(byte[] data, int? target)
        {
            while (bin.Length % 4 != 0) bin.WriteByte(0);
            var view = new JsonObject { ["buffer"] = 0, ["byteOffset"] = bin.Length, ["byteLength"] = data.Length };
            if (target is { } t) view["target"] = t;
            bin.Write(data);
            views.Add(view);
            return views.Count - 1;
        }
        int Accessor(byte[] data, int componentType, int count, string type, int? target, JsonArray? min = null, JsonArray? max = null)
        {
            var a = new JsonObject { ["bufferView"] = View(data, target), ["componentType"] = componentType, ["count"] = count, ["type"] = type };
            if (min is not null) a["min"] = min;
            if (max is not null) a["max"] = max;
            accessors.Add(a);
            return accessors.Count - 1;
        }

        // Nodes: the bones first (index = bone index), then the root, then one node per mesh.
        var nodes = new JsonArray();
        var children = new List<int>[bones];
        for (int b = 0; b < bones; b++) children[b] = new List<int>();
        for (int b = 0; b < bones; b++) if (skeleton.Parents[b] >= 0) children[skeleton.Parents[b]].Add(b);
        for (int b = 0; b < bones; b++)
        {
            var t = skeleton.ReferencePose[b];
            var r = Quaternion.Normalize(t.Rotation);
            var node = new JsonObject
            {
                ["name"] = skeleton.BoneNames[b],
                ["translation"] = Arr(t.Translation.X, t.Translation.Y, t.Translation.Z),
                ["rotation"] = Arr(r.X, r.Y, r.Z, r.W),
            };
            if (Vector3.Distance(t.Scale, Vector3.One) > 1e-6f) node["scale"] = Arr(t.Scale.X, t.Scale.Y, t.Scale.Z);
            if (children[b].Count > 0) node["children"] = new JsonArray(children[b].Select(c => (JsonNode)c).ToArray());
            nodes.Add(node);
        }
        float h = MathF.Sqrt(0.5f);
        int rootNode = nodes.Count;
        nodes.Add(new JsonObject
        {
            ["name"] = RootNodeName,
            ["rotation"] = Arr(-h, 0f, 0f, h),   // game (x, y, z) -> glTF (x, z, -y): -90 degrees about X
            ["children"] = new JsonArray(Enumerable.Range(0, bones).Where(b => skeleton.Parents[b] < 0).Select(b => (JsonNode)b).ToArray()),
        });

        // The skin: every bone, inverse bind = inverse of the model-space bind (row-vector System.Numerics memory order = glTF's column-major column-vector order).
        var model = skeleton.ModelSpace(skeleton.ReferencePose);
        var ibm = new byte[64 * bones];
        for (int b = 0; b < bones; b++)
        {
            if (!Matrix4x4.Invert(model[b], out var inv)) throw new ArgumentException($"bone {skeleton.BoneNames[b]} has a singular bind");
            for (int k = 0; k < 16; k++) BitConverter.TryWriteBytes(ibm.AsSpan(64 * b + 4 * k), inv[k / 4, k % 4]);
        }
        int ibmAccessor = Accessor(ibm, 5126, bones, "MAT4", null);
        var skins = new JsonArray(new JsonObject
        {
            ["name"] = skeleton.Name ?? "skeleton",
            ["joints"] = new JsonArray(Enumerable.Range(0, bones).Select(b => (JsonNode)b).ToArray()),
            ["inverseBindMatrices"] = ibmAccessor,
            ["skeleton"] = rootNode,
        });

        var meshArray = new JsonArray();
        var sceneNodes = new JsonArray(rootNode);
        foreach (var m in meshes)
        {
            int n = m.Positions.Length;
            var pos = new byte[12 * n]; var nrm = new byte[12 * n]; var jnt = new byte[8 * n]; var wgt = new byte[16 * n];
            var min = new Vector3(float.MaxValue); var max = new Vector3(float.MinValue);
            for (int v = 0; v < n; v++)
            {
                var p = m.Positions[v]; min = Vector3.Min(min, p); max = Vector3.Max(max, p);
                Put(pos, 12 * v, p.X, p.Y, p.Z);
                var q = m.Normals[v]; float len = q.Length(); if (len > 1e-8f) q /= len;
                Put(nrm, 12 * v, q.X, q.Y, q.Z);
                for (int k = 0; k < 4; k++) BitConverter.TryWriteBytes(jnt.AsSpan(8 * v + 2 * k), (ushort)m.Joints[4 * v + k]);
                var w = m.Weights[v]; float sum = w.X + w.Y + w.Z + w.W;
                if (sum > 1e-6f) w /= sum; else w = new Vector4(1, 0, 0, 0);
                Put(wgt, 16 * v, w.X, w.Y, w.Z, w.W);
            }
            var idx = new byte[4 * m.Indices.Length];
            for (int i = 0; i < m.Indices.Length; i++) BitConverter.TryWriteBytes(idx.AsSpan(4 * i), (uint)m.Indices[i]);
            var attributes = new JsonObject
            {
                ["POSITION"] = Accessor(pos, 5126, n, "VEC3", 34962, Arr(min.X, min.Y, min.Z), Arr(max.X, max.Y, max.Z)),
                ["NORMAL"] = Accessor(nrm, 5126, n, "VEC3", 34962),
                ["JOINTS_0"] = Accessor(jnt, 5123, n, "VEC4", 34962),
                ["WEIGHTS_0"] = Accessor(wgt, 5126, n, "VEC4", 34962),
            };
            int indices = Accessor(idx, 5125, m.Indices.Length, "SCALAR", 34963);
            meshArray.Add(new JsonObject { ["name"] = m.Name, ["primitives"] = new JsonArray(new JsonObject { ["attributes"] = attributes, ["indices"] = indices, ["mode"] = 4 }) });
            nodes.Add(new JsonObject { ["name"] = m.Name, ["mesh"] = meshArray.Count - 1, ["skin"] = 0 });
            sceneNodes.Add(nodes.Count - 1);
        }
        while (bin.Length % 4 != 0) bin.WriteByte(0);

        var json = new JsonObject
        {
            ["asset"] = new JsonObject { ["version"] = "2.0", ["generator"] = "sm-reimpl melee-rig-export (authoring aid)" },
            ["scene"] = 0,
            ["scenes"] = new JsonArray(new JsonObject { ["nodes"] = sceneNodes }),
            ["nodes"] = nodes,
            ["skins"] = skins,
            ["accessors"] = accessors,
            ["bufferViews"] = views,
            ["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = bin.Length }),
        };
        if (meshArray.Count > 0) json["meshes"] = meshArray;
        return Glb(Encoding.UTF8.GetBytes(json.ToJsonString()), bin.ToArray());
    }

    static void Check(RigGlbMesh m, int bones)
    {
        int n = m.Positions.Length;
        if (m.Normals.Length != n || m.Weights.Length != n || m.Joints.Length != 4 * n) throw new ArgumentException($"mesh {m.Name}: stream lengths differ");
        foreach (int j in m.Joints) if ((uint)j >= (uint)bones) throw new ArgumentException($"mesh {m.Name}: joint {j} outside the {bones} bones");
        if (m.Indices.Length % 3 != 0) throw new ArgumentException($"mesh {m.Name}: not a triangle list");
        foreach (int i in m.Indices) if ((uint)i >= (uint)n) throw new ArgumentException($"mesh {m.Name}: index {i} outside the {n} vertices");
    }

    static byte[] Glb(byte[] json, byte[] bin)
    {
        int jsonPadded = (json.Length + 3) & ~3;
        int total = 12 + 8 + jsonPadded + 8 + bin.Length;
        var o = new byte[total];
        BitConverter.TryWriteBytes(o.AsSpan(0), 0x46546C67u);
        BitConverter.TryWriteBytes(o.AsSpan(4), 2u);
        BitConverter.TryWriteBytes(o.AsSpan(8), (uint)total);
        BitConverter.TryWriteBytes(o.AsSpan(12), jsonPadded);
        BitConverter.TryWriteBytes(o.AsSpan(16), 0x4E4F534Au);
        json.CopyTo(o, 20);
        for (int i = 20 + json.Length; i < 20 + jsonPadded; i++) o[i] = (byte)' ';
        int at = 20 + jsonPadded;
        BitConverter.TryWriteBytes(o.AsSpan(at), bin.Length);
        BitConverter.TryWriteBytes(o.AsSpan(at + 4), 0x004E4942u);
        bin.CopyTo(o, at + 8);
        return o;
    }

    static void Put(byte[] d, int at, params float[] v) { for (int i = 0; i < v.Length; i++) BitConverter.TryWriteBytes(d.AsSpan(at + 4 * i), v[i]); }
    static JsonArray Arr(params float[] v) => new(v.Select(x => (JsonNode)x).ToArray());
}
