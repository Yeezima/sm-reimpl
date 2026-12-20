using System.Text.Json.Nodes;
using SmMapmaker;
using Xunit;

namespace SmMapmaker.Tests;

/// <summary>The map's own lighting (mapmaker-custom-sky-1221, docs/mapmaker.md "Map lighting"): format 6, the set-lighting op, its refusals, the hash, save and reopen.</summary>
public sealed class MapLightingTests
{
    const string Floor = """{"op":"place","piece":{"kind":"box"},"name":"floor","transform":{"position":[0,0,-1],"scale":[60,60,1]}}""";

    const string Lighting = """
        {"environment":{"ssao_enabled":true,"ssao_radius":1.4,"tonemap_mode":4,"fog_light_color":[0.5,0.55,0.6],"volumetric_fog_density":0.0045},
         "sun":{"azimuth":-30,"elevation":33,"light_energy":1.8,"light_color":[1,0.87,0.7],"shadow_enabled":true,"directional_shadow_max_distance":180},
         "fill":{"azimuth":150,"elevation":-10,"light_energy":0.2,"sky_mode":1}}
        """;

    static OpResult Run(MapSession s, string json)
    {
        var r = s.Apply(json);
        Assert.True(r.Ok, string.Join("; ", r.Errors.Select(e => e.Code + ": " + e.Message)));
        return r;
    }

    static void Fails(MapSession s, string json, string code)
    {
        var r = s.Apply(json);
        Assert.False(r.Ok, json);
        Assert.Equal(code, r.Errors[0].Code);
    }

    static string Set(string lighting) => $$"""{"op":"set-lighting","lighting":{{lighting}}}""";

    static MapSession Plain(Lab lab)
    {
        var s = lab.Session(withSm1: false);
        Run(s, Floor);
        return s;
    }

    [Fact]
    public void Lighting_is_format_6_game_visible_and_round_trips_through_save_and_open()
    {
        using var lab = new Lab();
        var s = Plain(lab);
        Assert.Equal(3, s.Document.WriteVersion);
        ulong before = CustomMap.Compile(s.Document).Hash;
        Run(s, Set(Lighting));
        var l = s.Document.Lighting!;
        Assert.Equal(5, l.Environment.Count);
        Assert.Equal(330f, l.Sun!.Azimuth, 3);   // normalised to 0..360
        Assert.Equal(-10f, l.Fill!.Elevation, 3);   // a fill may come from below
        Assert.Equal(6, s.Document.WriteVersion);
        Assert.NotEqual(before, CustomMap.Compile(s.Document).Hash);   // in the hash: every player gets the same lighting

        // canonical: settings sorted by name, bools as true/false, enums as integers, colours as [r, g, b]
        var env = JsonNode.Parse(s.Document.ToGameJson())!["lighting"]!["environment"]!.AsObject();
        Assert.Equal(env.Select(x => x.Key).Order(StringComparer.Ordinal), env.Select(x => x.Key));
        Assert.True(env["ssao_enabled"]!.GetValue<bool>());
        Assert.Equal(4, env["tonemap_mode"]!.GetValue<int>());
        Assert.Equal(3, env["fog_light_color"]!.AsArray().Count);

        var file = Path.Combine(lab.Dir, "lit.smmap");
        s.Save(file);
        Assert.Equal(6, MapUpgrade.VersionOfFile(file));
        var reopened = MapSession.Load(file, lab.Library);
        Assert.Equal(s.Document.ToJson(), reopened.Document.ToJson());
        Assert.Equal(l.Canonical(), reopened.Document.Lighting!.Canonical());
        Assert.Equal(CustomMap.Compile(s.Document).Hash, CustomMap.Compile(reopened.Document).Hash);
    }

    [Fact]
    public void Set_lighting_replaces_whole_clears_and_undoes()
    {
        using var lab = new Lab();
        var s = Plain(lab);
        Run(s, Set(Lighting));
        var first = s.Document.Lighting!.Canonical();
        Run(s, Set("""{"environment":{"glow_enabled":true}}"""));
        Assert.Single(s.Document.Lighting!.Environment);
        Assert.Null(s.Document.Lighting.Sun);
        Assert.True(s.Undo().Ok);
        Assert.Equal(first, s.Document.Lighting!.Canonical());
        Run(s, Set("null"));
        Assert.Null(s.Document.Lighting);
        Assert.Equal(3, s.Document.WriteVersion);
        Run(s, Set("{}"));   // an empty lighting is no lighting
        Assert.Null(s.Document.Lighting);
    }

    [Fact]
    public void Set_lighting_refuses_unknown_settings_bad_values_and_a_classic_look()
    {
        using var lab = new Lab();
        var s = Plain(lab);
        Fails(s, """{"op":"set-lighting"}""", "bad-op");
        Fails(s, Set("""{"environment":{"background_mode":2}}"""), "bad-op");                 // not on the list (the sky picture owns the background)
        Fails(s, Set("""{"environment":{"glow_intensity":9}}"""), "bad-op");                  // out of range
        Fails(s, Set("""{"environment":{"ssr_max_steps":512}}"""), "bad-op");                 // above the cost bound
        Fails(s, Set("""{"environment":{"tonemap_mode":1.5}}"""), "bad-op");                  // an enum is a whole number
        Fails(s, Set("""{"environment":{"ssao_enabled":1}}"""), "bad-op");                    // a switch is true or false
        Fails(s, Set("""{"environment":{"fog_light_color":[1,1]}}"""), "bad-op");             // a colour has three channels
        Fails(s, Set("""{"environment":{"fog_density":"thick"}}"""), "bad-op");
        Fails(s, Set("""{"environment":{"ambient_light_source":4}}"""), "bad-op");          // background, disabled, colour, sky
        Run(s, Set("""{"environment":{"ambient_light_source":2,"reflected_light_source":2}}"""));
        Run(s, Set("null"));
        Fails(s, Set("""{"weather":{}}"""), "bad-op");                                         // not a section
        Fails(s, Set("""{"sun":{"elevation":30}}"""), "bad-op");                               // a light needs its direction
        Fails(s, Set("""{"sun":{"azimuth":0,"elevation":0}}"""), "bad-op");                    // the sun stays above the horizon
        Fails(s, Set("""{"sun":{"azimuth":0,"elevation":30,"light_projector":1}}"""), "bad-op");
        Fails(s, Set("""{"sun":{"azimuth":1e9,"elevation":30}}"""), "bad-op");
        Run(s, """{"op":"set-look","sm1Map":"mp_tdm_09"}""");
        Fails(s, Set(Lighting), "bad-op");                                                     // a Classic look brings its own lighting
        Run(s, """{"op":"set-look","sm1Map":null}""");
        Run(s, Set(Lighting));
        var text = s.Document.ToJson();
        Fails(s, """{"op":"set-look","sm1Map":"mp_tdm_09"}""", "bad-op");
        Assert.Equal(text, s.Document.ToJson());
    }

    [Fact]
    public void A_file_with_bad_lighting_is_refused_and_an_older_reader_refuses_format_6()
    {
        using var lab = new Lab();
        var s = Plain(lab);
        Run(s, Set(Lighting));
        var node = JsonNode.Parse(s.Document.ToJson())!.AsObject();
        foreach (var bad in new JsonNode?[] { new JsonObject(), JsonValue.Create("bright"), new JsonArray(),
                     new JsonObject { ["environment"] = new JsonObject { ["ssao_radius"] = 1e9 } }, new JsonObject { ["environment"] = new JsonObject { ["script"] = "x" } } })
        {
            var copy = node.DeepClone().AsObject();
            copy["lighting"] = bad?.DeepClone();
            Assert.Equal("bad-file", Assert.Throws<MapException>(() => MapDocument.Parse(copy.ToJsonString())).Code);
        }
        var both = node.DeepClone().AsObject();
        both["look"] = new JsonObject { ["sm1Map"] = "mp_tdm_09" };
        Assert.Equal("bad-file", Assert.Throws<MapException>(() => MapDocument.Parse(both.ToJsonString())).Code);
        Assert.Contains("newer Mapmaker", Assert.Throws<MapException>(() => MapUpgrade.ToCurrent(node.DeepClone().AsObject(), 6, 5)).Message);
    }

    [Fact]
    public void Importing_a_classic_map_keeps_the_lighting_and_adds_no_classic_look()
    {
        using var lab = new Lab();
        var s = lab.Session();   // with the fake SM1 source
        Run(s, Set(Lighting));
        Run(s, """{"op":"import-sm1-map","map":"mp_fake"}""");
        Assert.NotNull(s.Document.Lighting);
        Assert.Null(s.Document.Look);
        var file = Path.Combine(lab.Dir, "remix.smmap");
        s.Save(file);
        Assert.NotNull(MapSession.Load(file, lab.Library).Document.Lighting);
    }

    [Fact]
    public void Light_angles_and_directions_agree()
    {
        foreach (var (az, el) in new[] { (0f, 45f), (90f, 30f), (329.1f, 32.8f), (200f, -20f) })
        {
            var light = new MapLight(az, el, new Dictionary<string, float[]>());
            var (a, e) = MapLight.Angles(light.Toward());
            Assert.Equal(az, a, 2);
            Assert.Equal(el, e, 2);
        }
        Assert.Equal(1f, new MapLight(0f, 90f, new Dictionary<string, float[]>()).Toward().Z, 4);
    }

    [Fact]
    public void Clamp_brings_scene_values_into_range_and_says_so()
    {
        var glow = MapLighting.EnvironmentSetting("glow_intensity")!;
        Assert.Equal([8f], MapLighting.Clamp(glow, [12f], out bool c1));
        Assert.True(c1);
        Assert.Equal([0.5f], MapLighting.Clamp(glow, [0.5f], out bool c2));
        Assert.False(c2);
        var steps = MapLighting.EnvironmentSetting("ssr_max_steps")!;
        Assert.Equal([64f], MapLighting.Clamp(steps, [64.4f], out _));
        Assert.Null(MapLighting.EnvironmentSetting("background_mode"));
        // every name appears once in each list
        Assert.Equal(MapLighting.EnvironmentSettings.Count, MapLighting.EnvironmentSettings.Select(x => x.Key).Distinct().Count());
        Assert.Equal(MapLighting.LightSettings.Count, MapLighting.LightSettings.Select(x => x.Key).Distinct().Count());
    }
}
