using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SmFormats.Dcm;

namespace SmClient.Extras.MeleeOverhaul.Cloth;

/// <summary>A capsule the cloth collides with: the bone it follows and its segment in the skeleton's bind (model) space, game units (metres, Z up).</summary>
public readonly record struct ClothCapsule(string Bone, Vector3 A, Vector3 B, float Radius);

/// <summary>Up to four (bone slot, weight) pairs of one drawn vertex; slot 0 is the block's hang bone, slot 1 + k the k-th free particle.</summary>
public readonly record struct ClothVertexWeights(int S0, float W0, int S1, float W1, int S2, float W2, int S3, float W3);

/// <summary>
/// Melee overhaul M3 (cloth whip, engine-free): one simulated block of an armour piece, built from the type-2 Havok Cloth decode (<see cref="DcmClothSimulation"/>,
/// melee-overhaul M0 spike 2). Positions are the skeleton's model space in the bind pose (the cloth's particles lie in the character's model space: spike S2's
/// stills). Fixed particles (inverse mass 0) ride the block's hang bone; every free particle becomes one bone whose parent particle is the neighbour one standard
/// link nearer a fixed particle (breadth first). The drawn mesh is not driven the way the original does it (<c>hclMeshMeshDeformOperator</c> is not decoded): each
/// drawn vertex follows its nearest particles (inverse-distance weights, **ours**).
/// </summary>
public sealed class ClothRig
{
    /// <summary>Most particles taken from one block (the armour's cloth has 30 to 81; the front-end belt's 350 are not on a player).</summary>
    public const int MaxParticles = 160;
    /// <summary>A capsule whose segment midpoint lies farther than this from its bone's bind position follows the nearest bone instead (metres; **ours**: the Space Wolves
    /// and Salamanders pieces put their pelvis capsule on RIG_L_Hand, read as an authoring slip in spike S2).</summary>
    public const float CapsuleSlipDistance = 0.45f;

    public required string HangBone { get; init; }
    public required Vector3[] Rest { get; init; }
    public required bool[] Fixed { get; init; }
    /// <summary>Per particle, its parent particle (one standard link nearer a fixed one); -1 for fixed particles.</summary>
    public required int[] Parent { get; init; }
    /// <summary>Per particle, standard links to a fixed particle (0 for fixed ones).</summary>
    public required int[] Depth { get; init; }
    public int MaxDepth => Depth.Length == 0 ? 0 : Depth.Max();
    public required (int A, int B, float Length)[] Links { get; init; }
    public required (int A, int B, float Length)[] Stretch { get; init; }
    public required ClothCapsule[] Capsules { get; init; }
    /// <summary>The free particles in bone-slot order: slot 1 + k is particle <c>Free[k]</c>.</summary>
    public required int[] Free { get; init; }
    /// <summary>Per particle, its bone slot (0, the hang bone, for fixed particles).</summary>
    public required int[] Slot { get; init; }

    /// <summary>
    /// The rig of one simulated block, or null when it has nothing to simulate (no fixed or no free particle, or more than <see cref="MaxParticles"/>). A free particle
    /// no standard link connects to a fixed one is treated as fixed (it stays rigid on the hang bone).
    /// </summary>
    /// <param name="rigBones">The rig's bone names by index (a collidable's transform index is a rig bone index: spike S2).</param>
    /// <param name="bindPositions">The bones' bind-pose origins in model space (<c>CharacterModel.BindPositions</c>).</param>
    public static ClothRig? From(DcmClothSimulation sim, string hangBone, IReadOnlyList<string> rigBones, IReadOnlyDictionary<string, Vector3> bindPositions)
    {
        int n = sim.Particles.Count;
        if (n == 0 || n > MaxParticles) return null;
        var depth = sim.LinkDepths();
        var isFixed = new bool[n];
        for (int i = 0; i < n; i++) isFixed[i] = sim.Particles[i].Fixed || depth[i] < 0;
        if (!isFixed.Any(f => f) || isFixed.All(f => f)) return null;
        for (int i = 0; i < n; i++) if (depth[i] < 0) depth[i] = 0;
        var rest = sim.Particles.Select(p => p.Position).ToArray();

        // Parent: the nearest neighbour (by rest distance) one standard link nearer a fixed particle.
        var parent = Enumerable.Repeat(-1, n).ToArray();
        foreach (var l in sim.StandardLinks)
        {
            Consider(l.A, l.B); Consider(l.B, l.A);
            void Consider(int child, int candidate)
            {
                if (isFixed[child] || depth[candidate] != depth[child] - 1) return;
                if (parent[child] < 0 || Vector3.DistanceSquared(rest[candidate], rest[child]) < Vector3.DistanceSquared(rest[parent[child]], rest[child])) parent[child] = candidate;
            }
        }
        var free = Enumerable.Range(0, n).Where(i => !isFixed[i]).ToArray();
        var slot = new int[n];
        for (int k = 0; k < free.Length; k++) slot[free[k]] = 1 + k;

        var capsules = new List<ClothCapsule>();
        foreach (var c in sim.Collidables)
        {
            if (c.ShapeClass != "hclCapsuleShape" || c.Radius <= 0f || c.Transform < 0 || c.Transform >= rigBones.Count) continue;
            var a = Vector3.Transform(c.Start, c.Pose); var b = Vector3.Transform(c.End, c.Pose);
            string bone = rigBones[c.Transform];
            var mid = (a + b) * 0.5f;
            if (!bindPositions.TryGetValue(bone, out var at) || Vector3.Distance(at, mid) > CapsuleSlipDistance)
                bone = bindPositions.Count == 0 ? bone : bindPositions.MinBy(kv => Vector3.DistanceSquared(kv.Value, mid)).Key;
            capsules.Add(new ClothCapsule(bone, a, b, c.Radius));
        }

        return new ClothRig
        {
            HangBone = hangBone, Rest = rest, Fixed = isFixed, Parent = parent, Depth = depth,
            Links = [.. sim.StandardLinks.Select(l => (l.A, l.B, l.RestLength))],
            Stretch = [.. sim.StretchLinks.Select(l => (l.A, l.B, l.RestLength))],
            Capsules = [.. capsules], Free = free, Slot = slot,
        };
    }

    /// <summary>
    /// The bone weights of drawn vertices (model space, bind pose): the four nearest particles weighted by inverse squared distance (a vertex on a particle follows only
    /// it); fixed particles all count as the hang bone (slot 0). Weights sum to 1.
    /// </summary>
    public ClothVertexWeights[] Weigh(IReadOnlyList<Vector3> vertices)
    {
        var result = new ClothVertexWeights[vertices.Count];
        Span<int> best = stackalloc int[4];
        Span<float> dist = stackalloc float[4];
        Span<int> slots = stackalloc int[4];
        Span<float> w = stackalloc float[4];
        for (int v = 0; v < vertices.Count; v++)
        {
            best.Fill(-1); dist.Fill(float.MaxValue);
            for (int p = 0; p < Rest.Length; p++)
            {
                float d = Vector3.DistanceSquared(vertices[v], Rest[p]);
                for (int k = 0; k < 4; k++)
                {
                    if (d >= dist[k]) continue;
                    for (int j = 3; j > k; j--) { dist[j] = dist[j - 1]; best[j] = best[j - 1]; }
                    dist[k] = d; best[k] = p;
                    break;
                }
            }
            // Merge by slot (several fixed particles are all slot 0), inverse squared distance, 1 mm floor.
            int used = 0; float sum = 0f;
            for (int k = 0; k < 4 && best[k] >= 0; k++)
            {
                float weight = 1f / MathF.Max(dist[k], 1e-6f);
                int s = Slot[best[k]];
                int at = -1;
                for (int j = 0; j < used; j++) if (slots[j] == s) { at = j; break; }
                if (at < 0) { at = used++; slots[at] = s; w[at] = 0f; }
                w[at] += weight; sum += weight;
            }
            for (int j = 0; j < used; j++) w[j] /= sum;
            for (int j = used; j < 4; j++) { slots[j] = 0; w[j] = 0f; }
            result[v] = new ClothVertexWeights(slots[0], w[0], slots[1], w[1], slots[2], w[2], slots[3], w[3]);
        }
        return result;
    }
}
