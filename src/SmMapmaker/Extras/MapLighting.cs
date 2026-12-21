using System.Text.Json.Nodes;

namespace SmMapmaker;

/// <summary>What a lighting setting holds: on or off, a whole number (an enum's value), a number, or a colour (red, green, blue).</summary>
public enum LightingKind { Bool, Int, Float, Color }

/// <summary>One setting the map's lighting may hold: Godot's own property name (snake_case, as in a <c>.tres</c>), its kind and its allowed range (per channel for a colour).</summary>
public sealed record LightingSetting(string Key, LightingKind Kind, float Min, float Max);

/// <summary>
/// The map's own lighting and screen effects (format 6, optional top-level <c>lighting</c>; docs/mapmaker.md "Map lighting"), taken from the WorldEnvironment and the directional lights of
/// the map's editor scene when it is saved. GAME-VISIBLE: part of the map's hash, so every player gets the same map. Each section holds Godot's property names from a fixed list
/// (<see cref="EnvironmentSettings"/>, <see cref="LightSettings"/>), every value bounded, so a shared map can neither carry code nor ask for an absurd cost; the client still turns the
/// costly effects off below the player's own lighting quality. Cannot be combined with a Classic <see cref="MapLook"/> (that brings the original map's lighting).
/// </summary>
/// <param name="Environment">The environment's settings by property name (empty: the game's own).</param>
/// <param name="Sun">The sun (the shadow-casting directional light), or null: the sky picture's sun or the daylight sun.</param>
/// <param name="Fill">A second, shadowless directional light (a soft fill from the sky), or null.</param>
public sealed record MapLighting(IReadOnlyDictionary<string, float[]> Environment, MapLight? Sun, MapLight? Fill)
{
    public static readonly IReadOnlyList<LightingSetting> EnvironmentSettings =
    [
        new("adjustment_brightness", LightingKind.Float, 0.01f, 8f),
        new("adjustment_contrast", LightingKind.Float, 0.01f, 8f),
        new("adjustment_enabled", LightingKind.Bool, 0f, 1f),
        new("adjustment_saturation", LightingKind.Float, 0.01f, 8f),
        new("ambient_light_color", LightingKind.Color, 0f, 16f),
        new("ambient_light_energy", LightingKind.Float, 0f, 16f),
        new("ambient_light_sky_contribution", LightingKind.Float, 0f, 1f),
        new("ambient_light_source", LightingKind.Int, 0f, 3f),   // background, disabled, colour, sky (without a sky picture in play, sky means the background; review)
        new("fog_aerial_perspective", LightingKind.Float, 0f, 1f),
        new("fog_density", LightingKind.Float, 0f, 1f),
        new("fog_depth_begin", LightingKind.Float, 0f, 4000f),
        new("fog_depth_curve", LightingKind.Float, 0.01f, 16f),
        new("fog_depth_end", LightingKind.Float, 0f, 4000f),
        new("fog_enabled", LightingKind.Bool, 0f, 1f),
        new("fog_height", LightingKind.Float, -1024f, 1024f),
        new("fog_height_density", LightingKind.Float, -16f, 16f),
        new("fog_light_color", LightingKind.Color, 0f, 16f),
        new("fog_light_energy", LightingKind.Float, 0f, 16f),
        new("fog_mode", LightingKind.Int, 0f, 1f),
        new("fog_sky_affect", LightingKind.Float, 0f, 1f),
        new("fog_sun_scatter", LightingKind.Float, 0f, 1f),
        new("glow_blend_mode", LightingKind.Int, 0f, 4f),
        new("glow_bloom", LightingKind.Float, 0f, 1f),
        new("glow_enabled", LightingKind.Bool, 0f, 1f),
        new("glow_hdr_luminance_cap", LightingKind.Float, 0f, 256f),
        new("glow_hdr_scale", LightingKind.Float, 0f, 4f),
        new("glow_hdr_threshold", LightingKind.Float, 0f, 4f),
        new("glow_intensity", LightingKind.Float, 0f, 8f),
        new("glow_mix", LightingKind.Float, 0f, 1f),
        new("glow_normalized", LightingKind.Bool, 0f, 1f),
        new("glow_strength", LightingKind.Float, 0f, 2f),
        new("reflected_light_source", LightingKind.Int, 0f, 2f),   // background, disabled, sky
        new("sdfgi_bounce_feedback", LightingKind.Float, 0f, 1.99f),
        new("sdfgi_cascades", LightingKind.Int, 1f, 8f),
        new("sdfgi_enabled", LightingKind.Bool, 0f, 1f),
        new("sdfgi_energy", LightingKind.Float, 0f, 8f),
        new("sdfgi_min_cell_size", LightingKind.Float, 0.01f, 64f),
        new("sdfgi_normal_bias", LightingKind.Float, 0f, 4f),
        new("sdfgi_probe_bias", LightingKind.Float, 0f, 4f),
        new("sdfgi_read_sky_light", LightingKind.Bool, 0f, 1f),
        new("sdfgi_use_occlusion", LightingKind.Bool, 0f, 1f),
        new("sdfgi_y_scale", LightingKind.Int, 0f, 2f),
        new("ssao_ao_channel_affect", LightingKind.Float, 0f, 1f),
        new("ssao_detail", LightingKind.Float, 0f, 5f),
        new("ssao_enabled", LightingKind.Bool, 0f, 1f),
        new("ssao_horizon", LightingKind.Float, 0f, 1f),
        new("ssao_intensity", LightingKind.Float, 0f, 16f),
        new("ssao_light_affect", LightingKind.Float, 0f, 1f),
        new("ssao_power", LightingKind.Float, 0.01f, 16f),
        new("ssao_radius", LightingKind.Float, 0.01f, 16f),
        new("ssao_sharpness", LightingKind.Float, 0f, 1f),
        new("ssil_enabled", LightingKind.Bool, 0f, 1f),
        new("ssil_intensity", LightingKind.Float, 0f, 16f),
        new("ssil_normal_rejection", LightingKind.Float, 0f, 1f),
        new("ssil_radius", LightingKind.Float, 0.01f, 16f),
        new("ssil_sharpness", LightingKind.Float, 0f, 1f),
        new("ssr_depth_tolerance", LightingKind.Float, 0.01f, 128f),
        new("ssr_enabled", LightingKind.Bool, 0f, 1f),
        new("ssr_fade_in", LightingKind.Float, 0f, 16f),
        new("ssr_fade_out", LightingKind.Float, 0f, 16f),
        new("ssr_max_steps", LightingKind.Int, 1f, 128f),   // Godot allows 512; 128 bounds the cost a shared map can ask for
        new("tonemap_agx_contrast", LightingKind.Float, 0f, 4f),
        new("tonemap_agx_white", LightingKind.Float, 0.01f, 1000f),
        new("tonemap_exposure", LightingKind.Float, 0.01f, 16f),
        new("tonemap_mode", LightingKind.Int, 0f, 4f),
        new("tonemap_white", LightingKind.Float, 0.01f, 16f),
        new("volumetric_fog_albedo", LightingKind.Color, 0f, 1f),
        new("volumetric_fog_ambient_inject", LightingKind.Float, 0f, 16f),
        new("volumetric_fog_anisotropy", LightingKind.Float, -0.9f, 0.9f),
        new("volumetric_fog_density", LightingKind.Float, 0f, 1f),
        new("volumetric_fog_detail_spread", LightingKind.Float, 0.5f, 6f),
        new("volumetric_fog_emission", LightingKind.Color, 0f, 16f),
        new("volumetric_fog_emission_energy", LightingKind.Float, 0f, 16f),
        new("volumetric_fog_enabled", LightingKind.Bool, 0f, 1f),
        new("volumetric_fog_gi_inject", LightingKind.Float, 0f, 16f),
        new("volumetric_fog_length", LightingKind.Float, 0f, 256f),   // Godot allows 1024; 256 m bounds the cost
        new("volumetric_fog_sky_affect", LightingKind.Float, 0f, 1f),
        new("volumetric_fog_temporal_reprojection_amount", LightingKind.Float, 0.5f, 0.99f),
        new("volumetric_fog_temporal_reprojection_enabled", LightingKind.Bool, 0f, 1f),
    ];

    public static readonly IReadOnlyList<LightingSetting> LightSettings =
    [
        new("directional_shadow_blend_splits", LightingKind.Bool, 0f, 1f),
        new("directional_shadow_fade_start", LightingKind.Float, 0f, 1f),
        new("directional_shadow_max_distance", LightingKind.Float, 0.1f, 1000f),
        new("directional_shadow_mode", LightingKind.Int, 0f, 2f),
        new("light_angular_distance", LightingKind.Float, 0f, 90f),
        new("light_color", LightingKind.Color, 0f, 16f),
        new("light_energy", LightingKind.Float, 0f, 16f),
        new("light_indirect_energy", LightingKind.Float, 0f, 16f),
        new("light_specular", LightingKind.Float, 0f, 16f),
        new("light_volumetric_fog_energy", LightingKind.Float, 0f, 16f),
        new("shadow_bias", LightingKind.Float, 0f, 10f),
        new("shadow_blur", LightingKind.Float, 0f, 8f),
        new("shadow_enabled", LightingKind.Bool, 0f, 1f),
        new("shadow_normal_bias", LightingKind.Float, 0f, 10f),
        new("shadow_opacity", LightingKind.Float, 0f, 1f),
        new("sky_mode", LightingKind.Int, 0f, 2f),
    ];

    static readonly Dictionary<string, LightingSetting> EnvByKey = EnvironmentSettings.ToDictionary(s => s.Key, StringComparer.Ordinal);
    static readonly Dictionary<string, LightingSetting> LightByKey = LightSettings.ToDictionary(s => s.Key, StringComparer.Ordinal);

    public static LightingSetting? EnvironmentSetting(string key) => EnvByKey.GetValueOrDefault(key);
    public static LightingSetting? LightSetting(string key) => LightByKey.GetValueOrDefault(key);

    public bool IsEmpty => Environment.Count == 0 && Sun is null && Fill is null;

    public JsonObject ToNode()
    {
        var o = new JsonObject();
        if (Environment.Count > 0) o["environment"] = Values(Environment, EnvByKey);
        if (Sun is not null) o["sun"] = Sun.ToNode();
        if (Fill is not null) o["fill"] = Fill.ToNode();
        return o;
    }

    /// <summary>The canonical text: two lightings with the same text are the same (the editor saves the scene's lighting only when it changed).</summary>
    public string Canonical() => CanonicalJson.Write(ToNode());

    /// <summary>Reads <c>lighting</c> (a file: <c>bad-file</c>; a <c>set-lighting</c> op: <c>bad-op</c>). Unknown settings and values out of range are refused, not dropped.</summary>
    public static MapLighting FromNode(JsonNode? n, string code = "bad-file")
    {
        var o = Json.Obj(n, "lighting", code);
        foreach (var (k, _) in o)
            if (k is not ("environment" or "sun" or "fill")) throw new MapException(code, $"lighting.{k} is not a lighting section (environment, sun, fill).");
        var env = o["environment"] is { } e ? ReadValues(Json.Obj(e, "lighting.environment", code), "lighting.environment", EnvByKey, code, []) : new SortedDictionary<string, float[]>(StringComparer.Ordinal);
        var sun = o["sun"] is { } s ? MapLight.FromNode(s, "lighting.sun", MapLight.MinSunElevation, code) : null;
        var fill = o["fill"] is { } f ? MapLight.FromNode(f, "lighting.fill", -90f, code) : null;
        return new MapLighting(env, sun, fill);
    }

    internal static JsonObject Values(IReadOnlyDictionary<string, float[]> values, Dictionary<string, LightingSetting> schema)
    {
        var o = new JsonObject();
        foreach (var (k, v) in values.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            o[k] = schema[k].Kind switch
            {
                LightingKind.Bool => JsonValue.Create(v[0] != 0f),
                LightingKind.Int => JsonValue.Create((int)v[0]),
                LightingKind.Color => new JsonArray(JsonValue.Create(v[0]), JsonValue.Create(v[1]), JsonValue.Create(v[2])),
                _ => JsonValue.Create(v[0]),
            };
        }
        return o;
    }

    internal static SortedDictionary<string, float[]> ReadValues(JsonObject o, string what, Dictionary<string, LightingSetting> schema, string code, HashSet<string> skip)
    {
        var d = new SortedDictionary<string, float[]>(StringComparer.Ordinal);
        foreach (var (k, node) in o)
        {
            if (skip.Contains(k)) continue;
            if (!schema.TryGetValue(k, out var s)) throw new MapException(code, $"{what}.{k} is not a lighting setting this Mapmaker knows.");
            d[k] = Read(s, node, $"{what}.{k}", code);
        }
        return d;
    }

    static float[] Read(LightingSetting s, JsonNode? node, string what, string code)
    {
        switch (s.Kind)
        {
            case LightingKind.Bool:
                if (node is JsonValue bv && bv.TryGetValue<bool>(out var b)) return [b ? 1f : 0f];
                throw new MapException(code, $"{what} must be true or false.");
            case LightingKind.Int:
            {
                float f = Json.Num(node, what, code);
                if (f != MathF.Floor(f)) throw new MapException(code, $"{what} must be a whole number.");
                return [InRange(s, f, what, code)];
            }
            case LightingKind.Color:
            {
                if (node is not JsonArray { Count: 3 } a) throw new MapException(code, $"{what} must be a colour: [red, green, blue].");
                return [InRange(s, Json.Num(a[0], what, code), what, code), InRange(s, Json.Num(a[1], what, code), what, code), InRange(s, Json.Num(a[2], what, code), what, code)];
            }
            default: return [InRange(s, Json.Num(node, what, code), what, code)];
        }
    }

    static float InRange(LightingSetting s, float f, string what, string code) =>
        f >= s.Min && f <= s.Max ? f : throw new MapException(code, $"{what} must be {s.Min:0.###} to {s.Max:0.###} (it is {f:0.####}).");

    /// <summary>Clamps a value read from a scene into its setting's range (the editor saves what it can and says what it changed).</summary>
    public static float[] Clamp(LightingSetting s, float[] v, out bool clamped)
    {
        clamped = false;
        var r = new float[v.Length];
        for (int i = 0; i < v.Length; i++)
        {
            float x = float.IsFinite(v[i]) ? v[i] : s.Min;
            if (s.Kind == LightingKind.Int) x = MathF.Round(x);
            if (s.Kind == LightingKind.Bool) x = x != 0f ? 1f : 0f;
            float c = Math.Clamp(x, s.Min, s.Max);
            if (c != v[i]) clamped = true;
            r[i] = c;
        }
        return r;
    }
}

/// <summary>A directional light of the map's lighting: where it shines from (game space, Z up: <paramref name="Azimuth"/> 0 toward +X, 90 toward +Y; <paramref name="Elevation"/> above the horizon) and its settings by Godot property name.</summary>
public sealed record MapLight(float Azimuth, float Elevation, IReadOnlyDictionary<string, float[]> Settings)
{
    /// <summary>The sun shines from above the horizon (as the sky picture's sun); a fill light may come from anywhere.</summary>
    public const float MinSunElevation = 1f;

    public JsonObject ToNode()
    {
        var o = new JsonObject { ["azimuth"] = Azimuth, ["elevation"] = Elevation };
        foreach (var (k, v) in MapLighting.Values(Settings, MapLightingSchema.Light)) o[k] = v?.DeepClone();
        return o;
    }

    /// <summary>The unit direction toward the light in game space (Z up).</summary>
    public System.Numerics.Vector3 Toward()
    {
        double az = Azimuth * Math.PI / 180.0, el = Elevation * Math.PI / 180.0;
        return new System.Numerics.Vector3((float)(Math.Cos(el) * Math.Cos(az)), (float)(Math.Cos(el) * Math.Sin(az)), (float)Math.Sin(el));
    }

    /// <summary>Azimuth and elevation (degrees) of a game-space direction toward the light.</summary>
    public static (float Azimuth, float Elevation) Angles(System.Numerics.Vector3 toward)
    {
        var t = System.Numerics.Vector3.Normalize(toward);
        float el = (float)(Math.Asin(Math.Clamp(t.Z, -1f, 1f)) * 180.0 / Math.PI);
        float az = (float)(Math.Atan2(t.Y, t.X) * 180.0 / Math.PI);
        return (Wrap(az), el);
    }

    public static MapLight FromNode(JsonNode? n, string what, float minElevation, string code)
    {
        var o = Json.Obj(n, what, code);
        float az = Json.Num(o["azimuth"] ?? throw new MapException(code, $"{what}.azimuth is missing."), $"{what}.azimuth", code);
        float el = Json.Num(o["elevation"] ?? throw new MapException(code, $"{what}.elevation is missing."), $"{what}.elevation", code);
        if (Math.Abs(az) > 100_000f) throw new MapException(code, $"{what}.azimuth must be a number of degrees.");
        if (el < minElevation || el > 90f) throw new MapException(code, $"{what}.elevation must be {minElevation:0} to 90 degrees.");
        var settings = MapLighting.ReadValues(o, what, MapLightingSchema.Light, code, ["azimuth", "elevation"]);
        return new MapLight(Wrap(az), el, settings);
    }

    static float Wrap(float deg)
    {
        float w = deg % 360f;
        if (w < 0f) w += 360f;
        return w >= 360f ? 0f : w;
    }
}

/// <summary>The setting tables by name (shared by <see cref="MapLighting"/> and <see cref="MapLight"/>).</summary>
static class MapLightingSchema
{
    public static readonly Dictionary<string, LightingSetting> Light = MapLighting.LightSettings.ToDictionary(s => s.Key, StringComparer.Ordinal);
}
