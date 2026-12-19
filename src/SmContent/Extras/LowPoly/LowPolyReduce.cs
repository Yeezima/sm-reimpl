using System;
using System.Collections.Generic;
using System.Numerics;

namespace SmContent.Extras.LowPoly;

/// <summary>
/// One mesh's reduction: the triangles to draw (over the join's welded positions), the fallback step that gave them (0 = the first target,
/// <see cref="LowPolyRules.StepRatios"/>; the number of steps = the exact source), the last shape check made (null when none was needed) and the steps tried.
/// </summary>
public sealed record LowPolyReduction(int[] Indices, int Step, bool Exact, LowPolyShapeResult? Check, int Tried);

/// <summary>
/// The per-mesh fallback (lowpoly-shapes-1218 T1; engine-free, tested in LowPolyShapeTests): the protected simplifier at the first target, its result held
/// against the source by the two-way shape check; a mesh that fails is simplified again at the next, higher target, and so on; one that fails every step is drawn
/// with its exact source triangles. Only that mesh changes: the rest of the map keeps its own steps.
/// </summary>
public static class LowPolyReduce
{
    /// <summary>A failing step's check stops after this many far samples (only the verdict decides; the log's counts are then "at least").</summary>
    public const int StopAfter = 64;

    /// <summary>The largest side of the box round <paramref name="positions"/> (0 for none).</summary>
    public static float Extent(IReadOnlyList<Vector3> positions)
    {
        if (positions.Count == 0) return 0f;
        var lo = new Vector3(float.MaxValue); var hi = new Vector3(float.MinValue);
        foreach (var v in positions) { lo = Vector3.Min(lo, v); hi = Vector3.Max(hi, v); }
        var d = hi - lo;
        return MathF.Max(d.X, MathF.Max(d.Y, d.Z));
    }

    /// <summary>
    /// Reduces <paramref name="join"/>'s soup. <paramref name="simplify"/> (tests only) replaces the simplifier: it gets the step's target index count and returns
    /// a triangle list over the join's positions.
    /// </summary>
    public static LowPolyReduction Run(LowPolyJoin join, bool skinned, Func<int, int[]>? simplify = null)
    {
        var ratios = LowPolyRules.StepRatios(skinned);
        float extent = Extent(join.Positions);
        float maxError = LowPolyRules.SimplifyMaxError(extent, skinned);
        float tolerance = LowPolyRules.ShapeTolerance(extent, skinned);
        float creaseMin = LowPolyRules.CreaseMinLength(extent, skinned);
        int sourceIndices = join.Indices.Length;
        LowPolyShapeResult? last = null;
        int tried = 0, previous = -1;
        for (int step = 0; step < ratios.Length; step++)
        {
            int target = Math.Max(1, (int)MathF.Round(sourceIndices / 3 * ratios[step])) * 3;
            // the simplifier stops at the first state at or under the target: when the last step's result never got down to this target, this step would make the
            // same mesh again (the collapses run in the same order), so it is skipped (a test simplifier is always asked)
            if (simplify is null && previous > target) continue;
            tried++;
            var indices = simplify?.Invoke(target)
                ?? LowPolySimplifier.Simplify(join.Positions, join.Indices, join.TriangleSurfaces, new LowPolySimplifyOptions(target, maxError, CreaseMinLength: creaseMin));
            previous = indices.Length;
            if (indices.Length >= sourceIndices) return new LowPolyReduction(join.Indices, step, false, null, tried);   // nothing went: the source shape itself
            last = LowPolyShapeCheck.Compare(join.Positions, join.Indices, indices, tolerance, StopAfter);
            if (last.Value.Pass) return new LowPolyReduction(indices, step, false, last, tried);
        }
        return new LowPolyReduction(join.Indices, ratios.Length, true, last, tried);
    }
}
