using System;
using System.Collections.Generic;
using Godot;
using SmContent.Extras.LowPoly;

namespace SmClient.Extras.LowPoly;

/// <summary>
/// The low-poly look's flat materials (lowpoly-mode-1213 B1). One colour per material: the diffuse texture's mean (from a small mip), times the vertex tint
/// where the source multiplies by it; a map material's second layer by the vertex blend weight; a painted character piece in one of the player's own paint colours, its main zone's
/// (<see cref="LowPolyPaint.MainZone"/>), only where its paint mask paints (any zone; no trim, owner card 2026-12-19) and its unpainted texels' mean elsewhere (<see cref="LowPolyPaint"/>). Faceted Lambert shading (normals from
/// screen derivatives), no specular, normal, emissive or second texture. Alpha cut-outs stay cut-outs (spike B0 defect: floor grates drew opaque; a see-through
/// grate is a line of sight). Unshaded and alpha-blended materials (vista cards, water, effects, beams, the laser sight) are not touched.
/// </summary>
public static class LowPolyMaterials
{
    static readonly Dictionary<ulong, Material?> Flat = new();
    static readonly Dictionary<ulong, Color> Means = new();
    static readonly Dictionary<ulong, (bool CutOut, bool TwoSided)> ShaderFacts = new();
    static readonly Dictionary<(bool, bool), Shader> Shaders = new();

    internal static readonly bool DebugLog = Array.IndexOf(OS.GetCmdlineUserArgs(), "--low-poly-debug") >= 0;

    /// <summary>Materials made (for the log).</summary>
    public static int Made { get; private set; }

    /// <summary>Milliseconds spent on mean colours (for the log).</summary>
    public static double MeanMs { get; private set; }

    /// <summary>Forgets the made materials (a new map): textures and shaders of the next map are other objects.</summary>
    public static void Clear() { Flat.Clear(); Means.Clear(); }

    static (bool CutOut, bool TwoSided) Facts(Shader shader)
    {
        ulong id = shader.GetInstanceId();
        if (ShaderFacts.TryGetValue(id, out var f)) return f;
        string code = shader.Code ?? "";
        f = (code.Contains("ALPHA_SCISSOR_THRESHOLD", StringComparison.Ordinal), code.Contains("cull_disabled", StringComparison.Ordinal));
        ShaderFacts[id] = f;
        return f;
    }

    /// <summary>A material the low-poly look replaces: lit, opaque or cut out, and one of ours it can read a colour from.</summary>
    public static bool Recognised(Material? m) => m switch
    {
        null => false,
        _ when m.HasMeta(OursMeta) => false,
        StandardMaterial3D sm => sm.ShadingMode != BaseMaterial3D.ShadingModeEnum.Unshaded
                                 && sm.Transparency is BaseMaterial3D.TransparencyEnum.Disabled or BaseMaterial3D.TransparencyEnum.AlphaScissor or BaseMaterial3D.TransparencyEnum.AlphaHash or BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass,
        ShaderMaterial shm => shm.Shader is { } sh && !(sh.Code ?? "").Contains("unshaded", StringComparison.Ordinal)
                              && (shm.GetShaderParameter("albedo1").Obj is Texture2D || shm.GetShaderParameter("albedo_tex").Obj is Texture2D),
        _ => false,
    };

    /// <summary>Whether a material cuts out by alpha (a grate, a fence, foliage): its mesh is not simplified (its pattern follows the UVs).</summary>
    public static bool IsCutOut(Material? m) => m switch
    {
        StandardMaterial3D sm => sm.Transparency is BaseMaterial3D.TransparencyEnum.AlphaScissor or BaseMaterial3D.TransparencyEnum.AlphaHash,
        ShaderMaterial { Shader: { } sh } => Facts(sh).CutOut,
        _ => false,
    };

    /// <summary>The meta key on what this look made (so nothing is converted twice).</summary>
    public const string OursMeta = "lowpoly_out";

    /// <summary>
    /// The flat twin of a material (made once per source material); null when it is not one the look replaces. <paramref name="coverage"/>: for a painted piece,
    /// the share of each texel of the 16 x 16 sample its mesh's UVs use (<see cref="LowPolyPaint.Coverage"/>), so atlas padding does not count in its unpainted
    /// colour; the rig passes it before the twin is made (the first mesh to show a material decides).
    /// </summary>
    public static Material? FlatFor(Material? source, float[]? coverage = null)
    {
        if (source is null) return null;
        ulong key = source.GetInstanceId();
        if (Flat.TryGetValue(key, out var done)) return done;
        Material? made = Recognised(source) ? Make(source, coverage) : null;
        Flat[key] = made;
        return made;
    }

    /// <summary>Whether <paramref name="source"/> already has its flat twin (or is known not to get one).</summary>
    public static bool HasFlat(Material source) => Flat.ContainsKey(source.GetInstanceId());

    /// <summary>A painted character piece's material (the paint shader: a diffuse and a paint mask).</summary>
    public static bool IsPainted(Material? m) => m is ShaderMaterial shm && shm.GetShaderParameter("albedo_tex").Obj is Texture2D && shm.GetShaderParameter("paint_mask").Obj is Texture2D;

    static Material Make(Material m, float[]? coverage)
    {
        bool cutOut = IsCutOut(m), twoSided = false;
        Texture2D? alphaTex = null;
        float threshold = 0.5f;
        Color baseColour = new(0.5f, 0.5f, 0.5f), secondColour = baseColour;
        bool vcol = false, layer2 = false, mask = false;
        Texture2D? emissionTex = null;
        Color emission = Colors.Black;
        ShaderMaterial? paint = null;
        switch (m)
        {
            case StandardMaterial3D sm:
                baseColour = sm.AlbedoColor * (sm.AlbedoTexture is { } t ? Mean(t) : Colors.White);
                vcol = sm.VertexColorUseAsAlbedo;
                twoSided = sm.CullMode == BaseMaterial3D.CullModeEnum.Disabled;
                if (cutOut && sm.AlbedoTexture is { } at) { alphaTex = at; threshold = sm.Transparency == BaseMaterial3D.TransparencyEnum.AlphaScissor ? sm.AlphaScissorThreshold : 0.5f; }
                else cutOut = false;
                if (sm.EmissionEnabled && sm.EmissionEnergyMultiplier > 0f) { emission = sm.Emission * sm.EmissionEnergyMultiplier; emissionTex = sm.EmissionTexture; }   // lamp fixtures and signs keep their glow (cheap: one coarse sample)
                break;
            case ShaderMaterial shm:
                twoSided = shm.Shader is { } sh && Facts(sh).TwoSided;
                if (shm.GetShaderParameter("albedo1").Obj is Texture2D a1)
                {
                    // the map's layered material (MapMaterials.BuildLayered): two layers blended by the vertex alpha (mode 0; modes 1 and 2 read as mode 0 here)
                    baseColour = Mean(a1);
                    if (shm.GetShaderParameter("albedo2").Obj is Texture2D a2 && a2 != a1)
                    {
                        secondColour = Mean(a2);
                        // the second layer's weight: 1 - vertex alpha (modes 0 and 1; mode 1's noise is left out), or the mask texture (mode 2: folded in by its mean)
                        if (shm.GetShaderParameter("mode").VariantType == Variant.Type.Int && shm.GetShaderParameter("mode").AsInt32() == 2)
                        {
                            float weight = shm.GetShaderParameter("mask").Obj is Texture2D mk ? Mean(mk).R : 0.5f;
                            baseColour = baseColour.Lerp(secondColour, weight);
                        }
                        else layer2 = true;
                    }
                    vcol = shm.GetShaderParameter("use_tint").VariantType == Variant.Type.Bool && shm.GetShaderParameter("use_tint").AsBool();
                    if (cutOut) alphaTex = a1;
                }
                else if (shm.GetShaderParameter("albedo_tex").Obj is Texture2D at2)
                {
                    if (shm.GetShaderParameter("paint_mask").Obj is Texture2D pm) { mask = true; paint = shm; baseColour = UnpaintedMean(at2, pm, coverage); }   // lowpoly-shapes-1218 T2: the unpainted parts' own colour
                    else baseColour = Mean(at2);
                    if (cutOut) alphaTex = at2;
                }
                if (cutOut && alphaTex is null) cutOut = false;
                break;
        }
        baseColour.A = 1f; secondColour.A = 1f;
        if (!Shaders.TryGetValue((cutOut, twoSided), out var shader)) Shaders[(cutOut, twoSided)] = shader = new Shader { Code = Code(cutOut, twoSided) };
        var f = new ShaderMaterial { Shader = shader };
        f.SetShaderParameter("base_colour", baseColour);
        f.SetShaderParameter("second_colour", secondColour);
        f.SetShaderParameter("use_layer2", layer2);
        f.SetShaderParameter("use_vcol", vcol);
        if (mask && paint is not null)
        {
            f.SetShaderParameter("use_mask", true);
            f.SetShaderParameter("paint_mask", paint.GetShaderParameter("paint_mask"));
            f.SetShaderParameter("mask_mip", LowPolyPaint.MaskMip);
            f.SetShaderParameter("primary", PieceColour(paint, coverage));   // one colour a piece, no trim (owner card 2026-12-19): its main zone's (T2 pad repair)
        }
        if (cutOut && alphaTex is not null) { f.SetShaderParameter("alpha_tex", alphaTex); f.SetShaderParameter("alpha_cut", threshold); }
        if (emission.R + emission.G + emission.B > 0f)
        {
            f.SetShaderParameter("use_emission", true);
            f.SetShaderParameter("emission_colour", new Color(emission.R, emission.G, emission.B));
            if (emissionTex is not null) { f.SetShaderParameter("emission_tex", emissionTex); f.SetShaderParameter("use_emission_tex", true); f.SetShaderParameter("emission_mip", LowPolyRules.EmissionMip); }
        }
        f.SetMeta(OursMeta, true);
        Made++;
        if (DebugLog && (Made <= 60 || mask))   // every painted piece too (they come after the map's materials)
            GD.Print($"low poly debug: material {m.GetType().Name} {(m is ShaderMaterial dm && dm.Shader is { } dsh ? dsh.ResourceName : "")} base {baseColour.R:F2},{baseColour.G:F2},{baseColour.B:F2} second {(layer2 ? $"{secondColour.R:F2},{secondColour.G:F2},{secondColour.B:F2}" : "-")} vcol {vcol} mask {mask} cut {cutOut} two {twoSided} emission {emission.R:F2},{emission.G:F2},{emission.B:F2}{(emissionTex is not null ? " tex" : "")}");
        return f;
    }

    /// <summary>A texture's mean colour, from its smallest mip of at least 4 x 4 texels (decompressed on the CPU once per texture).</summary>
    public static Color Mean(Texture2D t)
    {
        ulong key = t.GetInstanceId();
        if (Means.TryGetValue(key, out var c)) return c;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        c = new Color(0.5f, 0.5f, 0.5f);
        try
        {
            if (t.GetImage() is { } img && !img.IsEmpty()) c = MeanOf(img);
        }
        catch (Exception ex) { GD.Print($"low poly: mean colour failed: {ex.Message}"); }
        Means[key] = c;
        MeanMs += watch.Elapsed.TotalMilliseconds;
        return c;
    }

    /// <summary>
    /// A painted piece's unpainted colour (lowpoly-shapes-1218 T2, <see cref="LowPolyPaint.UnpaintedMean"/>): the diffuse's mean over the texels its paint mask
    /// leaves unpainted (metal, gold, cloth, skin) and its mesh uses (<paramref name="coverage"/>; null: every texel), both read from the smallest mip whose
    /// sides are at least 16 (<see cref="LowPolyPaint.SampleLevel"/>) and box-averaged to 16 x 16 (<see cref="LowPolyPaint.Downsample"/>); the whole
    /// diffuse's mean when that fails.
    /// </summary>
    public static Color UnpaintedMean(Texture2D albedo, Texture2D mask, float[]? coverage = null)
    {
        ulong key = albedo.GetInstanceId() ^ (mask.GetInstanceId() * 0x9E3779B97F4A7C15UL) ^ CoverageKey(coverage);
        if (Means.TryGetValue(key, out var c)) return c;
        c = Mean(albedo);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            if (albedo.GetImage() is { } ai && !ai.IsEmpty() && mask.GetImage() is { } mi && !mi.IsEmpty())
            {
                var u = LowPolyPaint.UnpaintedMean(Sample(ai), Sample(mi), coverage);
                c = new Color(u.R, u.G, u.B);
                if (DebugLog)
                    GD.Print($"low poly debug: unpainted {u.R:F2},{u.G:F2},{u.B:F2} from mip {LowPolyPaint.SampleLevel(ai.GetWidth(), ai.GetHeight(), ai.GetMipmapCount())} of a {ai.GetWidth()} x {ai.GetHeight()} diffuse; "
                             + $"texels used {(coverage is null ? "all" : $"{Used(coverage)} of {coverage.Length}")}");
            }
        }
        catch (Exception ex) { GD.Print($"low poly: unpainted colour failed: {ex.Message}"); }
        Means[key] = c;
        MeanMs += watch.Elapsed.TotalMilliseconds;
        return c;
    }

    /// <summary>
    /// A painted piece's one flat paint colour (<see cref="LowPolyPaint.PieceColour"/>): the colour of the paint zone that covers most of the texels its UVs use
    /// (the mask's 16 x 16 sample, as the unpainted colour's), so a shoulder pad whose dome is the secondary zone reads in the secondary; the primary when the
    /// mask cannot be read.
    /// </summary>
    static Color PieceColour(ShaderMaterial paint, float[]? coverage)
    {
        var primary = paint.GetShaderParameter("primary").AsColor();
        try
        {
            if (paint.GetShaderParameter("paint_mask").Obj is Texture2D mask && mask.GetImage() is { } mi && !mi.IsEmpty())
            {
                var sample = Sample(mi);
                var shares = LowPolyPaint.ZoneShares(sample, coverage);
                int zone = LowPolyPaint.MainZone(shares);
                var chosen = zone switch { 1 => paint.GetShaderParameter("secondary").AsColor(), 2 => paint.GetShaderParameter("tertiary").AsColor(), _ => primary };
                if (DebugLog)
                    GD.Print($"low poly debug: paint zones {shares.R:F2},{shares.G:F2},{shares.B:F2} -> {(zone == 0 ? "primary" : zone == 1 ? "secondary" : "tertiary")} {chosen.R:F3},{chosen.G:F3},{chosen.B:F3} (primary {primary.R:F3},{primary.G:F3},{primary.B:F3})");
                return chosen;
            }
        }
        catch (Exception ex) { GD.Print($"low poly: paint zones failed: {ex.Message}"); }
        return primary;
    }

    /// <summary>A texture's 16 x 16 sample (RGBA, 4 floats a texel): its mip of <see cref="LowPolyPaint.SampleLevel"/>, box-averaged by <see cref="LowPolyPaint.Downsample"/>.</summary>
    static float[] Sample(Image img)
    {
        var level = Level(img, LowPolyPaint.SampleLevel(img.GetWidth(), img.GetHeight(), img.GetMipmapCount()));
        return LowPolyPaint.Downsample(Texels(level), level.GetWidth(), level.GetHeight());
    }

    static int Used(float[] coverage) { int n = 0; foreach (var v in coverage) if (v > 0f) n++; return n; }

    static ulong CoverageKey(float[]? coverage)
    {
        if (coverage is null) return 0;
        ulong h = 1469598103934665603UL;
        foreach (var v in coverage) h = (h ^ (uint)BitConverter.SingleToInt32Bits(v)) * 1099511628211UL;
        return h;
    }

    static float[] Texels(Image small)
    {
        int w = small.GetWidth(), h = small.GetHeight();
        var t = new float[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) { var p = small.GetPixel(x, y); int i = (y * w + x) * 4; t[i] = p.R; t[i + 1] = p.G; t[i + 2] = p.B; t[i + 3] = p.A; }
        return t;
    }

    static Color MeanOf(Image img)
    {
        var small = Small(img);
        float r = 0, g = 0, b = 0; int n = 0;
        for (int y = 0; y < small.GetHeight(); y++)
            for (int x = 0; x < small.GetWidth(); x++) { var p = small.GetPixel(x, y); r += p.R; g += p.G; b += p.B; n++; }
        return n > 0 ? new Color(r / n, g / n, b / n) : new Color(0.5f, 0.5f, 0.5f);
    }

    /// <summary>An RGBA8 copy of an image's smallest mip of at least 4 x 4, at most 16 x 16 (a map material's mean colour, as B1).</summary>
    static Image Small(Image img)
    {
        int level = 0, mips = img.GetMipmapCount();
        // the smallest mip whose sides are both at least 4 (a block-compressed mip under 4 x 4 does not decode on its own)
        for (int m = 1; m <= mips; m++)
            if (Math.Max(1, img.GetWidth() >> m) >= 4 && Math.Max(1, img.GetHeight() >> m) >= 4) level = m;
        var small = Level(img, level);
        if (small.GetWidth() > 16 || small.GetHeight() > 16) small.Resize(16, 16, Image.Interpolation.Bilinear);
        return small;
    }

    /// <summary>An RGBA8 copy of mip <paramref name="level"/> of an image (the probe's access to <see cref="Level"/>).</summary>
    internal static Image LevelOf(Image img, int level) => Level(img, level);

    /// <summary>An RGBA8 copy of mip <paramref name="level"/> of an image (0, or a level it does not hold: the image itself).</summary>
    static Image Level(Image img, int level)
    {
        Image small = img;
        int mips = img.GetMipmapCount();
        if (level > 0 && level <= mips)
        {
            long from = img.GetMipmapOffset(level), to = level < mips ? img.GetMipmapOffset(level + 1) : img.GetData().Length;
            var all = img.GetData();
            if (from >= 0 && to > from && to <= all.Length)
            {
                var slice = new byte[to - from];
                Array.Copy(all, from, slice, 0, slice.Length);
                small = Image.CreateFromData(Math.Max(1, img.GetWidth() >> level), Math.Max(1, img.GetHeight() >> level), false, img.GetFormat(), slice);
            }
        }
        if (small == img) small = (Image)img.Duplicate();
        if (small.IsCompressed()) small.Decompress();
        small.Convert(Image.Format.Rgba8);
        return small;
    }

    /// <summary>The colour rule of a painted piece (<see cref="LowPolyPaint.ShaderLines"/>), indented for the shader.</summary>
    static readonly string PaintLines = LowPolyPaint.ShaderLines.Replace("\n", "\n                ", StringComparison.Ordinal);

    static string Inv(float v) => v.ToString("0.0###", System.Globalization.CultureInfo.InvariantCulture);

    static string Code(bool cutOut, bool twoSided) => $$"""
        shader_type spatial;
        render_mode diffuse_lambert, specular_disabled, {{(twoSided ? "cull_disabled" : "cull_back")}};
        uniform vec3 base_colour : source_color = vec3(0.5);
        uniform vec3 second_colour : source_color = vec3(0.5);
        uniform bool use_layer2 = false;
        uniform bool use_vcol = false;
        uniform bool use_mask = false;
        uniform sampler2D paint_mask : filter_linear_mipmap, repeat_enable, hint_default_black;
        uniform float mask_mip = 2.0;
        uniform vec3 primary : source_color = vec3(0.5);
        uniform float colour_gain = {{Inv(LowPolyRules.ColourGain)}};
        uniform float colour_lift = {{Inv(LowPolyRules.ColourLift)}};
        uniform float paint_gain = {{Inv(LowPolyRules.PaintGain)}};
        uniform float ambient_fill = {{Inv(LowPolyRules.AmbientFill)}};
        uniform bool use_emission = false;
        uniform bool use_emission_tex = false;
        uniform sampler2D emission_tex : source_color, filter_linear_mipmap, repeat_enable, hint_default_black;
        uniform vec3 emission_colour = vec3(0.0);
        uniform float emission_mip = 2.0;
        {{(cutOut ? "uniform sampler2D alpha_tex : filter_linear_mipmap, repeat_enable;\nuniform float alpha_cut = 0.5;" : "")}}
        {{LowPolyPaint.VertexLines}}
        void fragment() {
            vec3 c = use_layer2 ? mix(base_colour, second_colour, 1.0 - COLOR.a) : base_colour;   // as MapMaterials' layered shader: vertex alpha 1 selects layer 1
            if (use_vcol) c *= COLOR.rgb;
            c = clamp(c * colour_gain + vec3(colour_lift), 0.0, 1.0);   // brighter flat colours (owner card 2026-12-14)
            if (use_mask) {
                {{PaintLines}}
            }
            ALBEDO = c;
            EMISSION = c * ambient_fill;   // a cheap ambient fill: no face darker than this share of its colour (no near-black walls or players)
            vec3 n = normalize(cross(dFdx(VERTEX), dFdy(VERTEX)));
            if (dot(n, VERTEX) > 0.0) n = -n;
            NORMAL = n;
            if (use_emission) EMISSION += emission_colour * (use_emission_tex ? textureLod(emission_tex, UV, emission_mip).rgb : vec3(1.0));
            ROUGHNESS = 1.0;
            METALLIC = 0.0;
            {{(cutOut ? "ALPHA = texture(alpha_tex, UV).a;\n    ALPHA_SCISSOR_THRESHOLD = alpha_cut;" : "")}}
        }
        """;
}
