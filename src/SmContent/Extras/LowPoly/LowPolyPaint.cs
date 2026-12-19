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
    /// The mean of the unpainted texels of a diffuse (RGBA, 4 floats a texel), the mask (RGBA, same size) deciding which are painted; the overall mean when
    /// there is no mask, the sizes differ, or every texel is painted. Grey 0.5 for an empty diffuse.
    /// </summary>
    public static Rgb UnpaintedMean(ReadOnlySpan<float> albedo, float[]? mask)
    {
        int n = albedo.Length / 4;
        if (n == 0) return new Rgb(0.5f, 0.5f, 0.5f);
        bool useMask = mask is not null && mask.Length == albedo.Length;
        double r = 0, g = 0, b = 0, ar = 0, ag = 0, ab = 0;
        int k = 0;
        for (int i = 0; i < n; i++)
        {
            float tr = albedo[i * 4], tg = albedo[i * 4 + 1], tb = albedo[i * 4 + 2];
            ar += tr; ag += tg; ab += tb;
            if (useMask && IsPainted(new Rgb(mask![i * 4], mask[i * 4 + 1], mask[i * 4 + 2]))) continue;
            r += tr; g += tg; b += tb; k++;
        }
        return k > 0 ? new Rgb((float)(r / k), (float)(g / k), (float)(b / k)) : new Rgb((float)(ar / n), (float)(ag / n), (float)(ab / n));
    }

    /// <summary>
    /// The shader varying that carries each vertex's vote: 1 when the mask at the vertex's own UV is painted (<see cref="IsPainted"/>), else 0, read in the
    /// vertex function and interpolated over the face; a fragment is painted where the vote is at least 0.5. A simplified face's UVs can span several UV
    /// islands, so a per-fragment read of the mask drew stripes there (worker smoke 2026-12-19); each vertex is a source vertex, so its own UV is right.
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