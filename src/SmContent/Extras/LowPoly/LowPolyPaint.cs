using System;
using System.Globalization;

namespace SmContent.Extras.LowPoly;

/// <summary>A linear RGB colour (0..1 a channel) for the engine-free colour rules.</summary>
public readonly record struct Rgb(float R, float G, float B);

/// <summary>
/// lowpoly-shapes-1218 T2: the low-poly look's colour rule for a painted character piece (owner card 2026-12-19, "Primary only, no trim"). A texel whose
/// paint mask (R primary, G secondary, B tertiary) sums to at least <see cref="PaintedThreshold"/> is painted and reads in the scheme's primary only, times
/// <see cref="LowPolyRules.PaintGain"/>; every other texel (metal, gold, cloth, skin) reads in the mean of the piece's unpainted texels. The step is hard, so no
/// painted texel mixes with the diffuse's dark pre-paint shade (B1 mixed zones through a mip-3 mask and let the dark texture mean show through: brown players).
/// The flat shader (<c>LowPolyMaterials</c>) runs <see cref="ShaderLines"/>, the same rule per fragment.
/// </summary>
public static class LowPolyPaint
{
    /// <summary>A mask texel is painted when its R + G + B is at least this (the mask's zones are near 0 or 1; this splits a blurred edge in the middle).</summary>
    public const float PaintedThreshold = 0.5f;

    /// <summary>
    /// The paint mask's mip level each vertex reads its vote at: coarse, so a vertex on a plate's rim (the simplified mesh keeps mostly rim vertices) still
    /// sees the plate's paint around it; thin trim and emblems go (worker smoke 2026-12-19: at mip 2 a shoulder pad read unpainted).
    /// </summary>
    public const float MaskMip = 4f;

    /// <summary>Whether a mask texel is painted.</summary>
    public static bool IsPainted(Rgb mask) => mask.R + mask.G + mask.B >= PaintedThreshold;

    /// <summary>The flat colour of painted armour: the primary times <see cref="LowPolyRules.PaintGain"/>, clamped to 1.</summary>
    public static Rgb PaintColour(Rgb primary) =>
        new(Math.Min(1f, primary.R * LowPolyRules.PaintGain), Math.Min(1f, primary.G * LowPolyRules.PaintGain), Math.Min(1f, primary.B * LowPolyRules.PaintGain));

    /// <summary>A texel's flat colour: <see cref="PaintColour"/> where painted (any zone), else <paramref name="unpainted"/>.</summary>
    public static Rgb Resolve(Rgb mask, Rgb primary, Rgb unpainted) => IsPainted(mask) ? PaintColour(primary) : unpainted;

    /// <summary>
    /// The mean of the unpainted texels of a diffuse (RGBA, 4 floats a texel), the mask (RGBA, same size) deciding which are painted, each texel weighted by
    /// <paramref name="coverage"/> (one weight a texel: the share the mesh's UVs use, <see cref="Coverage"/>; null or another size: every texel 1), so an
    /// atlas's unused padding does not count (review 1 R3). Falls back to the mean of the used texels when none of them is unpainted, then to the overall mean.
    /// Grey 0.5 for an empty diffuse.
    /// </summary>
    public static Rgb UnpaintedMean(ReadOnlySpan<float> albedo, float[]? mask, float[]? coverage = null)
    {
        int n = albedo.Length / 4;
        if (n == 0) return new Rgb(0.5f, 0.5f, 0.5f);
        bool useMask = mask is not null && mask.Length == albedo.Length;
        bool useCover = coverage is not null && coverage.Length == n;
        double r = 0, g = 0, b = 0, w = 0, ur = 0, ug = 0, ub = 0, uw = 0, ar = 0, ag = 0, ab = 0;
        for (int i = 0; i < n; i++)
        {
            float tr = albedo[i * 4], tg = albedo[i * 4 + 1], tb = albedo[i * 4 + 2];
            ar += tr; ag += tg; ab += tb;
            double cw = useCover ? coverage![i] : 1.0;
            if (cw <= 0) continue;
            ur += tr * cw; ug += tg * cw; ub += tb * cw; uw += cw;
            if (useMask && IsPainted(new Rgb(mask![i * 4], mask[i * 4 + 1], mask[i * 4 + 2]))) continue;
            r += tr * cw; g += tg * cw; b += tb * cw; w += cw;
        }
        if (w > 1e-9) return new Rgb((float)(r / w), (float)(g / w), (float)(b / w));
        if (useCover && uw > 1e-9) return new Rgb((float)(ur / uw), (float)(ug / uw), (float)(ub / uw));
        return new Rgb((float)(ar / n), (float)(ag / n), (float)(ab / n));
    }

    /// <summary>
    /// The coverage-weighted share of a piece's painted texels in each paint zone (T2 pad repair, MCL QA g3 C1): each painted texel of the mask sample (RGBA, 4
    /// floats a texel; <see cref="IsPainted"/>) counts for the zone of its strongest channel (a tie goes to the earlier zone), weighted by
    /// <paramref name="coverage"/> as in <see cref="UnpaintedMean"/>. The shares sum to 1, or are all 0 when no used texel is painted.
    /// </summary>
    public static Rgb ZoneShares(ReadOnlySpan<float> mask, float[]? coverage = null)
    {
        int n = mask.Length / 4;
        bool useCover = coverage is not null && coverage.Length == n;
        double r = 0, g = 0, b = 0;
        for (int i = 0; i < n; i++)
        {
            float mr = mask[i * 4], mg = mask[i * 4 + 1], mb = mask[i * 4 + 2];
            double cw = useCover ? coverage![i] : 1.0;
            if (cw <= 0 || !IsPainted(new Rgb(mr, mg, mb))) continue;
            if (mr >= mg && mr >= mb) r += cw; else if (mg >= mb) g += cw; else b += cw;
        }
        double t = r + g + b;
        return t > 1e-9 ? new Rgb((float)(r / t), (float)(g / t), (float)(b / t)) : new Rgb(0f, 0f, 0f);
    }

    /// <summary>
    /// How much larger than the primary's share another zone's must be (a factor) before a piece reads in that zone (<see cref="MainZone"/>). Ours, from the
    /// live shares on e7dd39ab: the pads' secondary dome is 1.27 to 1.33 times their primary rim; torso and helmet surfaces are near even (at most 1.075), so
    /// a piece whose zones are about equal keeps the primary and its surfaces do not split between two colours.
    /// </summary>
    public const float ZoneMargin = 1.15f;

    /// <summary>
    /// The paint zone a piece reads in under the look: 0 primary, 1 secondary, 2 tertiary. The primary, unless the larger of the other two zones'
    /// <see cref="ZoneShares"/> is more than <see cref="ZoneMargin"/> times the primary's. One colour a piece, no trim (owner card 2026-12-19); the piece's own
    /// main zone, because the game's shoulder pads and backpacks paint their large dome in the secondary zone and carry a dark trim colour as their primary
    /// (Salamanders, Relictors, Scythes of the Emperor: live data on e7dd39ab, MCL QA g3 C1), so "the primary" drew those pads near-black while the normal
    /// look draws them in the scheme's colour.
    /// </summary>
    public static int MainZone(Rgb shares)
    {
        int other = shares.B > shares.G ? 2 : 1;
        float share = other == 2 ? shares.B : shares.G;
        return share > shares.R * ZoneMargin ? other : 0;
    }

    /// <summary>The colour of <paramref name="zone"/> (<see cref="MainZone"/>) among the piece's three paint colours.</summary>
    public static Rgb ZoneColour(int zone, Rgb primary, Rgb secondary, Rgb tertiary) => zone switch { 1 => secondary, 2 => tertiary, _ => primary };

    /// <summary>A piece's flat paint colour before <see cref="PaintColour"/>: the colour of its <see cref="MainZone"/> (mask sample and coverage as <see cref="ZoneShares"/>).</summary>
    public static Rgb PieceColour(ReadOnlySpan<float> mask, float[]? coverage, Rgb primary, Rgb secondary, Rgb tertiary) =>
        ZoneColour(MainZone(ZoneShares(mask, coverage)), primary, secondary, tertiary);

    /// <summary>The side of the square sample the unpainted colour is taken from (texels).</summary>
    public const int SampleSide = 16;

    /// <summary>
    /// The mip level the unpainted colour is read from: the smallest whose sides are both at least <see cref="SampleSide"/> (a 512 x 512 texture: level 5,
    /// 16 x 16), at most <paramref name="mipCount"/>; 0 (the image itself) without mipmaps or when a side is under the sample's. Review 1 R3: B1's sample took
    /// the smallest mip of at least 4 x 4 and blew it up to 16 x 16, so painted and unpainted texels were split on 4 x 4 data.
    /// </summary>
    public static int SampleLevel(int width, int height, int mipCount)
    {
        int level = 0;
        for (int m = 1; m <= mipCount; m++)
            if (width >> m >= SampleSide && height >> m >= SampleSide) level = m;
        return level;
    }

    /// <summary>
    /// An RGBA image (4 floats a texel) brought to <see cref="SampleSide"/> x <see cref="SampleSide"/>: each output texel is the box mean of the source texels
    /// it covers when the source is larger, or the nearest source texel when a side is smaller (no blur across a zone's edge).
    /// </summary>
    public static float[] Downsample(ReadOnlySpan<float> src, int width, int height)
    {
        const int s = SampleSide;
        var d = new float[s * s * 4];
        if (width <= 0 || height <= 0 || src.Length < width * height * 4) return d;
        for (int y = 0; y < s; y++)
        {
            int y0 = y * height / s, y1 = Math.Max(y0 + 1, (y + 1) * height / s);
            for (int x = 0; x < s; x++)
            {
                int x0 = x * width / s, x1 = Math.Max(x0 + 1, (x + 1) * width / s);
                float r = 0, g = 0, b = 0, a = 0; int k = 0;
                for (int yy = y0; yy < y1 && yy < height; yy++)
                    for (int xx = x0; xx < x1 && xx < width; xx++)
                    {
                        int i = (yy * width + xx) * 4;
                        r += src[i]; g += src[i + 1]; b += src[i + 2]; a += src[i + 3]; k++;
                    }
                int o = (y * s + x) * 4;
                if (k > 0) { d[o] = r / k; d[o + 1] = g / k; d[o + 2] = b / k; d[o + 3] = a / k; }
            }
        }
        return d;
    }

    /// <summary>Sub-samples a side of a coverage cell (4 x 4 points a cell).</summary>
    const int CoverageSub = 4;

    /// <summary>
    /// The share of each texel of a <see cref="SampleSide"/> x <see cref="SampleSide"/> grid over UV space that a mesh's triangles cover (row-major, v down as in
    /// the image): 4 x 4 points a cell tested against each triangle, and every corner's cell counted at least a little, so a sliver thinner than a cell still
    /// counts. A triangle is moved by whole units to start in the unit square and wraps there (the textures repeat). <paramref name="uv"/> holds two floats a
    /// vertex; <paramref name="indices"/> three a triangle (out-of-range triangles are skipped).
    /// </summary>
    public static float[] Coverage(ReadOnlySpan<float> uv, ReadOnlySpan<int> indices)
    {
        const int s = SampleSide, g = s * CoverageSub;
        var hits = new int[g * g];
        var corner = new bool[s * s];
        int vertices = uv.Length / 2;
        for (int t = 0; t + 2 < indices.Length; t += 3)
        {
            int ia = indices[t], ib = indices[t + 1], ic = indices[t + 2];
            if ((uint)ia >= (uint)vertices || (uint)ib >= (uint)vertices || (uint)ic >= (uint)vertices) continue;
            float ax = uv[ia * 2], ay = uv[ia * 2 + 1], bx = uv[ib * 2], by = uv[ib * 2 + 1], cx = uv[ic * 2], cy = uv[ic * 2 + 1];
            if (!float.IsFinite(ax + ay + bx + by + cx + cy)) continue;
            float ox = MathF.Floor(Math.Min(ax, Math.Min(bx, cx))), oy = MathF.Floor(Math.Min(ay, Math.Min(by, cy)));
            ax -= ox; bx -= ox; cx -= ox; ay -= oy; by -= oy; cy -= oy;
            float mx = (ax + bx + cx) / 3f, my = (ay + by + cy) / 3f;
            Edge(ax, ay, bx, by, mx, my); Edge(bx, by, cx, cy, mx, my); Edge(cx, cy, ax, ay, mx, my);
            float area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
            if (MathF.Abs(area) < 1e-12f) continue;
            int x0 = Math.Max(0, (int)MathF.Floor(Math.Min(ax, Math.Min(bx, cx)) * g)), x1 = Math.Min(2 * g - 1, (int)MathF.Ceiling(Math.Max(ax, Math.Max(bx, cx)) * g));
            int y0 = Math.Max(0, (int)MathF.Floor(Math.Min(ay, Math.Min(by, cy)) * g)), y1 = Math.Min(2 * g - 1, (int)MathF.Ceiling(Math.Max(ay, Math.Max(by, cy)) * g));
            for (int py = y0; py <= y1; py++)
                for (int px = x0; px <= x1; px++)
                {
                    float x = (px + 0.5f) / g, y = (py + 0.5f) / g;
                    float w0 = (bx - ax) * (y - ay) - (by - ay) * (x - ax);
                    float w1 = (cx - bx) * (y - by) - (cy - by) * (x - bx);
                    float w2 = (ax - cx) * (y - cy) - (ay - cy) * (x - cx);
                    bool inside = area > 0 ? w0 >= 0 && w1 >= 0 && w2 >= 0 : w0 <= 0 && w1 <= 0 && w2 <= 0;
                    if (inside) hits[(py % g) * g + px % g] = 1;
                }
        }
        var c = new float[s * s];
        for (int py = 0; py < g; py++)
            for (int px = 0; px < g; px++)
                if (hits[py * g + px] != 0) c[(py / CoverageSub) * s + px / CoverageSub] += 1f / (CoverageSub * CoverageSub);
        for (int i = 0; i < c.Length; i++) if (corner[i] && c[i] < 1f / (CoverageSub * CoverageSub)) c[i] = 1f / (CoverageSub * CoverageSub);
        return c;

        // the cells along an edge, each point moved a hair toward the centroid (an edge on a cell line counts the cell inside the triangle)
        void Edge(float x0, float y0, float x1, float y1, float mx, float my)
        {
            int steps = 1 + (int)MathF.Ceiling(MathF.Max(MathF.Abs(x1 - x0), MathF.Abs(y1 - y0)) * g);
            for (int i = 0; i <= steps; i++)
            {
                float f = (float)i / steps, x = x0 + (x1 - x0) * f, y = y0 + (y1 - y0) * f;
                x += (mx - x) * 1e-3f; y += (my - y) * 1e-3f;
                int cxi = (int)MathF.Floor(x * s) % s, cyi = (int)MathF.Floor(y * s) % s;
                corner[Math.Clamp(cyi, 0, s - 1) * s + Math.Clamp(cxi, 0, s - 1)] = true;
            }
        }
    }

    /// <summary>
    /// The shader varying that carries each vertex's vote: 1 when the mask at the vertex's own UV is painted (<see cref="IsPainted"/>), else 0, read in the
    /// vertex function and interpolated over the face; a fragment is painted where the vote is at least 0.5. A simplified face's UVs can span several UV
    /// islands, so a per-fragment read of the mask drew stripes there (worker smoke 2026-12-19); each vertex is a source vertex, so its UV is a real one.
    /// Bound (review 1 R10): a corner on a UV seam takes its surface's first vertex at that position (<c>LowPolyGeometry.Split</c>), so it can vote from the
    /// other island; a wrong vote flips at most the part of each touching face nearer that corner than the other two (the step is at 0.5).
    /// </summary>
    public const string Vote = "paint_vote";

    /// <summary>The vote's declaration and the vertex function (after the uniforms <c>use_mask</c>, <c>paint_mask</c> and <c>mask_mip</c>).</summary>
    public static string VertexLines =>
        $"varying float {Vote};\n"
        + "void vertex() {\n"
        + $"    {Vote} = 0.0;\n"
        + "    if (use_mask) {\n"
        + "        vec4 vm = textureLod(paint_mask, UV, mask_mip);\n"
        + $"        {Vote} = step({Inv(PaintedThreshold)}, vm.r + vm.g + vm.b);\n"
        + "    }\n"
        + "}";

    /// <summary>
    /// The rule in the flat shader's fragment function: <c>c</c> holds the unpainted colour (after the flat gain and lift); <c>primary</c> and
    /// <c>paint_gain</c> are its uniforms.
    /// </summary>
    public static string ShaderLines => $"if ({Vote} >= 0.5) c = clamp(primary * paint_gain, 0.0, 1.0);";

    static string Inv(float v) => v.ToString("0.0###", CultureInfo.InvariantCulture);
}