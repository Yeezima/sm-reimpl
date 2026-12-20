using System.Collections.Generic;
using Godot;
using SmMapmaker;

namespace SmClient;

/// <summary>
/// A Mapmaker map's own lighting in play (mapmaker-custom-sky-1221; added content, docs/mapmaker.md "Map lighting"): the environment settings, the sun and a shadowless fill light that
/// the map took from its editor scene, applied over the daylight look and the sky picture. Client only (presentation; the server never reads it). The player's own lighting quality
/// still decides the costly effects: on the Compatibility renderer none of SSAO, SSIL, SSR, SDFGI or volumetric fog; at Low, SSAO and glow only; at Medium also SSIL, SSR and
/// volumetric fog; SDFGI at High only (as the Classic maps' overhaul, <see cref="MapLightingView"/>); the Classic look (preset Off) keeps none of them.
/// </summary>
public static class CustomMapLighting
{
    public const string FillName = "MapFillLight";

    /// <summary>
    /// Applies <paramref name="lighting"/>; the fill light goes under <paramref name="gameSpace"/> (game space, Z up), replacing an earlier one. Returns the line to log. On a failure every
    /// listed setting of the environment and the sun is put back as it was and the fill is removed before the exception goes on, so nothing half-applied stays (review).
    /// </summary>
    public static string Apply(MapLighting lighting, DirectionalLight3D sun, Node3D gameSpace, Godot.Environment env)
    {
        var envBefore = Snapshot(env, MapLighting.EnvironmentSettings);
        var sunBefore = Snapshot(sun, MapLighting.LightSettings);
        var basisBefore = sun.Basis;
        try { return ApplyAll(lighting, sun, gameSpace, env); }
        catch
        {
            Restore(env, envBefore);
            Restore(sun, sunBefore);
            sun.Basis = basisBefore;
            if (gameSpace.GetNodeOrNull(FillName) is { } fill) { gameSpace.RemoveChild(fill); fill.QueueFree(); }
            throw;
        }
    }

    /// <summary>The listed settings' current values, modes first (the order they are put back in).</summary>
    static List<(string Key, Variant Value)> Snapshot(GodotObject o, IReadOnlyList<LightingSetting> list)
    {
        var r = new List<(string, Variant)>();
        foreach (var s in list)
            if (o.Get(s.Key) is { VariantType: not Variant.Type.Nil } v) r.Add((s.Key, v));
        r.Sort((a, b) => Rank(MapLighting.EnvironmentSetting(a.Item1) ?? MapLighting.LightSetting(a.Item1)).CompareTo(Rank(MapLighting.EnvironmentSetting(b.Item1) ?? MapLighting.LightSetting(b.Item1))));
        return r;
    }

    static void Restore(GodotObject o, List<(string Key, Variant Value)> values)
    {
        for (int pass = 0; pass < 2; pass++)
            foreach (var (k, v) in values) o.Set(k, v);
    }

    static string ApplyAll(MapLighting lighting, DirectionalLight3D sun, Node3D gameSpace, Godot.Environment env)
    {
        var q = MapLightingView.Preset;
        bool compat = SafeMode.Compatibility;
        var allowed = new Dictionary<string, bool>
        {
            ["ssao_enabled"] = !compat && q >= MapLightingView.LightingPreset.Low,
            ["glow_enabled"] = q >= MapLightingView.LightingPreset.Low,
            ["ssil_enabled"] = !compat && q >= MapLightingView.LightingPreset.Medium,
            ["ssr_enabled"] = MapLightingView.SsrOn(q, 1f),
            ["volumetric_fog_enabled"] = !compat && q >= MapLightingView.LightingPreset.Medium,
            ["sdfgi_enabled"] = !compat && q == MapLightingView.LightingPreset.High,
        };
        var unknown = new List<string>();
        var notTaken = new List<string>();
        Put(env, lighting.Environment, MapLighting.EnvironmentSetting, "");
        // the sky as ambient or reflection source needs the sky picture drawn; without it (none, or missing on this PC) the daylight background stands in
        if (env.BackgroundMode != Godot.Environment.BGMode.Sky || env.Sky is null)
        {
            if (env.AmbientLightSource == Godot.Environment.AmbientSource.Sky) env.AmbientLightSource = Godot.Environment.AmbientSource.Bg;
            if (env.ReflectedLightSource == Godot.Environment.ReflectionSource.Sky) env.ReflectedLightSource = Godot.Environment.ReflectionSource.Bg;
        }
        var held = new List<string>();
        foreach (var (key, ok) in allowed)
            if (!ok && (bool)env.Get(key)) { env.Set(key, false); held.Add(key.Replace("_enabled", "")); }

        string sunNote = "the sky's or daylight sun";
        if (lighting.Sun is { } ms)
        {
            Settings(sun, ms);
            sun.Basis = WorldBasis(ms.Toward());
            sunNote = $"sun from azimuth {ms.Azimuth:0.#} at {ms.Elevation:0.#} degrees, energy {sun.LightEnergy:0.##}";
        }

        if (gameSpace.GetNodeOrNull(FillName) is { } old) { gameSpace.RemoveChild(old); old.QueueFree(); }
        string fillNote = "no fill light";
        if (lighting.Fill is { } mf)
        {
            var fill = new DirectionalLight3D { Name = FillName };
            Settings(fill, mf);
            fill.ShadowEnabled = false;   // ours: one shadow-casting light (the sun) bounds the cost; the fill is soft light from the sky
            fill.Basis = GameBasis(mf.Toward());
            gameSpace.AddChild(fill);
            fillNote = $"fill from azimuth {mf.Azimuth:0.#} at {mf.Elevation:0.#} degrees, energy {fill.LightEnergy:0.##}";
        }
        return $"map lighting: {lighting.Environment.Count} environment settings, {sunNote}, {fillNote}; lighting quality {q}{(compat ? " (Compatibility renderer)" : "")}"
            + (held.Count > 0 ? $"; off at this quality: {string.Join(", ", held)}" : "")
            + (unknown.Count > 0 ? $"; not known to this Godot: {string.Join(", ", unknown)}" : "")
            + (notTaken.Count > 0 ? $"; not taken as given: {string.Join(", ", notTaken)}" : "");

        void Settings(DirectionalLight3D light, MapLight ml) => Put(light, ml.Settings, MapLighting.LightSetting, light.Name + ".");

        // Twice: in Godot some setters reset others (setting fog_mode resets fog_density to the mode's default), and the map's settings are in name order, not in the order
        // Godot's own resource files use; the second pass gives every value back (bug found in the first in-game check: fog_density read back as 1, a white screen). What
        // still differs after it (a value Godot clamps or ignores) is named in the log.
        void Put(GodotObject target, IReadOnlyDictionary<string, float[]> values, System.Func<string, LightingSetting?> schema, string prefix)
        {
            // modes and other enums first, then the switches, then the numbers and colours (as Godot's resource files order them: fog_mode before fog_density)
            var ordered = new List<KeyValuePair<string, float[]>>(values);
            ordered.Sort((a, b) => Rank(schema(a.Key)).CompareTo(Rank(schema(b.Key))) is var c && c != 0 ? c : string.CompareOrdinal(a.Key, b.Key));
            for (int pass = 0; pass < 2; pass++)
                foreach (var (key, value) in ordered)
                {
                    if (schema(key) is not { } s) continue;
                    if (target.Get(key).VariantType == Variant.Type.Nil) { if (pass == 0) unknown.Add(prefix + key); continue; }   // a name this Godot does not have (the list is checked against 4.7.2)
                    target.Set(key, ToVariant(s, value));
                }
            foreach (var (key, value) in values)
                if (schema(key) is { } s && target.Get(key) is { VariantType: not Variant.Type.Nil } got && !Same(s, got, value)) notTaken.Add(prefix + key);
        }
    }

    static int Rank(LightingSetting? s) => s?.Kind switch { LightingKind.Int => 0, LightingKind.Bool => 1, _ => 2 };

    static bool Same(LightingSetting s, Variant got, float[] v) => s.Kind switch
    {
        LightingKind.Bool => got.AsBool() == (v[0] != 0f),
        LightingKind.Int => got.AsInt64() == (long)v[0],
        LightingKind.Color => System.Math.Abs(got.AsColor().R - v[0]) < 1e-4f && System.Math.Abs(got.AsColor().G - v[1]) < 1e-4f && System.Math.Abs(got.AsColor().B - v[2]) < 1e-4f,
        _ => System.Math.Abs(got.AsSingle() - v[0]) <= 1e-5f * System.Math.Max(1f, System.Math.Abs(v[0])),
    };

    static Variant ToVariant(LightingSetting s, float[] v) => s.Kind switch
    {
        LightingKind.Bool => Variant.From(v[0] != 0f),
        LightingKind.Int => Variant.From((int)v[0]),
        LightingKind.Color => Variant.From(new Color(v[0], v[1], v[2])),
        _ => Variant.From(v[0]),
    };

    /// <summary>A directional light's basis in the world (Y up) shining away from <paramref name="towardGame"/> (game space, Z up: game (x, y, z) is world (x, z, -y)).</summary>
    static Basis WorldBasis(System.Numerics.Vector3 towardGame)
    {
        var to = new Vector3(towardGame.X, towardGame.Z, -towardGame.Y).Normalized();
        return Basis.LookingAt(-to, Mathf.Abs(to.Y) > 0.999f ? Vector3.Forward : Vector3.Up);   // a directional light shines along its -Z
    }

    /// <summary>The same in game space (a child of the game space node).</summary>
    static Basis GameBasis(System.Numerics.Vector3 towardGame)
    {
        var to = new Vector3(towardGame.X, towardGame.Y, towardGame.Z).Normalized();
        return Basis.LookingAt(-to, Mathf.Abs(to.Z) > 0.999f ? Vector3.Right : Vector3.Back);   // game up is +Z (Godot's Back)
    }
}
