using System.Buffers.Binary;
using System.Text.Json.Nodes;
using SmMapmaker;
using Xunit;

namespace SmMapmaker.Tests;

/// <summary>The map's own sky picture (mapmaker-custom-sky-1221, docs/mapmaker.md "Sky picture"): format 6, the set-sky op, its refusals, the hash, save and reopen. Synthetic images only.</summary>
public sealed class MapSkyTests
{
    const string Floor = """{"op":"place","piece":{"kind":"box"},"name":"floor","transform":{"position":[0,0,-1],"scale":[60,60,1]}}""";

    static OpResult Run(MapSession s, string json)
    {
        var r = s.Apply(json);
        Assert.True(r.Ok, string.Join("; ", r.Errors.Select(e => e.Code + ": " + e.Message)));
        return r;
    }

    static void Fails(MapSession s, string json, string code)
    {
        var r = s.Apply(json);
        Assert.False(r.Ok);
        Assert.Equal(code, r.Errors[0].Code);
    }

    /// <summary>A synthetic 2:1 PNG header (the core reads headers only; never original bytes).</summary>
    static string Png(Lab lab, string name, int seed)
    {
        var d = new byte[64];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' }.CopyTo(d, 0);
        BinaryPrimitives.WriteUInt32BigEndian(d.AsSpan(16), 512);
        BinaryPrimitives.WriteUInt32BigEndian(d.AsSpan(20), 256);
        d[40] = (byte)seed;
        var path = Path.Combine(lab.Dir, name);
        File.WriteAllBytes(path, d);
        return path;
    }

    static (MapSession S, string Image) WithImage(Lab lab)
    {
        var s = lab.Session(withSm1: false);
        Run(s, Floor);
        var id = Run(s, """{"op":"image-add","path":@P@,"name":"Storm"}""".Replace("@P@", JsonValue.Create(Png(lab, "storm.png", 7)).ToJsonString())).CreatedImages[0];
        return (s, id);
    }

    static string SetSky(string id, string extra = "") => $$"""{"op":"set-sky","image":"{{id}}"{{extra}}}""";

    [Fact]
    public void A_sky_is_format_6_game_visible_and_round_trips_through_save_and_open()
    {
        using var lab = new Lab();
        var (s, id) = WithImage(lab);
        Assert.Equal(4, s.Document.WriteVersion);   // images alone stay at 4
        ulong before = CustomMap.Compile(s.Document).Hash;
        Run(s, SetSky(id, ""","rotation":126.7,"sunAzimuth":-29.9,"sunElevation":33.2,"energy":1.2"""));
        var sky = s.Document.Sky!;
        Assert.Equal(id, sky.Image);
        Assert.Equal(126.7f, sky.Rotation, 3);
        Assert.Equal(330.1f, sky.SunAzimuth, 3);   // normalised to 0..360
        Assert.Equal(33.2f, sky.SunElevation, 3);
        Assert.Equal(1.2f, sky.Energy, 3);
        Assert.Equal(6, s.Document.WriteVersion);
        Assert.NotEqual(before, CustomMap.Compile(s.Document).Hash);   // in the hash: every player sees the same sky
        Assert.Contains("\"sky\"", s.Document.ToGameJson());

        var file = Path.Combine(lab.Dir, "yard.smmap");
        s.Save(file);
        Assert.Equal(6, MapUpgrade.VersionOfFile(file));
        Assert.True(File.Exists(Path.Combine(MapImages.BesideDir(file), id + ".png")));   // the picture travels beside the map like a material's
        var reopened = MapSession.Load(file, lab.Library);
        Assert.Equal(s.Document.ToJson(), reopened.Document.ToJson());
        Assert.Equal(sky, reopened.Document.Sky);
    }

    [Fact]
    public void Set_sky_keeps_fields_it_is_not_given_and_undo_and_clear_work()
    {
        using var lab = new Lab();
        var (s, id) = WithImage(lab);
        Run(s, SetSky(id, ""","rotation":90,"sunElevation":20"""));
        Run(s, """{"op":"set-sky","energy":2}""");
        Assert.Equal(new MapSky(id, 90f, 45f, 20f, 2f), s.Document.Sky);
        Assert.True(s.Undo().Ok);
        Assert.Equal(new MapSky(id, 90f, 45f, 20f, 1f), s.Document.Sky);
        Run(s, """{"op":"set-sky","image":null}""");
        Assert.Null(s.Document.Sky);
        Assert.Equal(4, s.Document.WriteVersion);
    }

    [Fact]
    public void Set_sky_refuses_bad_values_unknown_pictures_and_a_classic_look()
    {
        using var lab = new Lab();
        var (s, id) = WithImage(lab);
        Fails(s, """{"op":"set-sky","rotation":10}""", "bad-op");                          // no sky yet and no image
        Fails(s, SetSky(new string('a', 64)), "unknown-image");
        Fails(s, SetSky("not-an-id"), "bad-op");
        Fails(s, SetSky(id, ""","sunElevation":0"""), "bad-op");
        Fails(s, SetSky(id, ""","sunElevation":91"""), "bad-op");
        Fails(s, SetSky(id, ""","energy":0"""), "bad-op");
        Fails(s, SetSky(id, ""","rotation":"east" """), "bad-op");
        Run(s, """{"op":"set-look","sm1Map":"mp_tdm_09"}""");
        Fails(s, SetSky(id), "bad-op");                                                     // a Classic look brings its own sky
        Run(s, """{"op":"set-look","sm1Map":null}""");
        Run(s, SetSky(id));
        Fails(s, """{"op":"set-look","sm1Map":"mp_tdm_09"}""", "bad-op");
        Fails(s, $$"""{"op":"image-remove","id":"{{id}}"}""", "image-in-use");               // the sky's picture stays while the sky uses it
    }

    [Fact]
    public void A_file_with_a_bad_sky_is_refused_and_an_older_reader_refuses_format_6()
    {
        using var lab = new Lab();
        var (s, id) = WithImage(lab);
        Run(s, SetSky(id));
        var node = JsonNode.Parse(s.Document.ToJson())!.AsObject();
        Assert.Equal(6, MapDocument.FormatVersion);

        var unlisted = node.DeepClone().AsObject();
        unlisted["sky"]!["image"] = new string('b', 64);
        Assert.Equal("bad-file", Assert.Throws<MapException>(() => MapDocument.Parse(unlisted.ToJsonString())).Code);

        var both = node.DeepClone().AsObject();
        both["look"] = new JsonObject { ["sm1Map"] = "mp_tdm_09" };
        Assert.Equal("bad-file", Assert.Throws<MapException>(() => MapDocument.Parse(both.ToJsonString())).Code);

        // a build that reads up to 5 refuses the file with the "newer Mapmaker" message instead of dropping the sky
        var refused = Assert.Throws<MapException>(() => MapUpgrade.ToCurrent(node.DeepClone().AsObject(), 6, 5));
        Assert.Contains("newer Mapmaker", refused.Message);

        // a version 5 file (no sky) reads through the identity step and keeps its hash
        Run(s, """{"op":"set-sky","image":null}""");
        var v5 = JsonNode.Parse(s.Document.ToJson())!.AsObject();
        v5["formatVersion"] = 5;
        Assert.Equal(CustomMap.Compile(s.Document).Hash, CustomMap.Compile(MapDocument.Parse(v5.ToJsonString())).Hash);
    }

    [Fact]
    public void The_sun_direction_follows_azimuth_and_elevation_in_game_space()
    {
        var up = new MapSky(new string('c', 64), SunAzimuth: 0f, SunElevation: 90f).TowardSun();
        Assert.Equal(1f, up.Z, 4);
        var east = new MapSky(new string('c', 64), SunAzimuth: 90f, SunElevation: 30f).TowardSun();
        Assert.Equal(0f, east.X, 4);
        Assert.Equal(MathF.Cos(MathF.PI / 6), east.Y, 4);
        Assert.Equal(0.5f, east.Z, 4);
    }

    [Fact]
    public void Importing_a_classic_map_keeps_the_sky_and_adds_no_classic_look()
    {
        using var lab = new Lab();
        var s = lab.Session();   // with the fake SM1 source
        var id = Run(s, """{"op":"image-add","path":@P@}""".Replace("@P@", JsonValue.Create(Png(lab, "sky.png", 9)).ToJsonString())).CreatedImages[0];
        Run(s, SetSky(id));
        Run(s, """{"op":"import-sm1-map","map":"mp_fake"}""");
        Assert.NotNull(s.Document.Sky);
        Assert.Null(s.Document.Look);
        var file = Path.Combine(lab.Dir, "remix.smmap");
        s.Save(file);
        Assert.Equal(id, MapSession.Load(file, lab.Library).Document.Sky!.Image);   // the editor can open what it wrote
    }

    [Fact]
    public void A_hostile_sky_block_is_refused()
    {
        using var lab = new Lab();
        var (s, id) = WithImage(lab);
        Fails(s, SetSky(id, ""","rotation":1e9"""), "bad-op");
        Run(s, SetSky(id));
        var node = JsonNode.Parse(s.Document.ToJson())!.AsObject();
        foreach (var bad in new JsonNode?[] { JsonValue.Create("sky"), new JsonArray(), new JsonObject { ["image"] = id, ["sunAzimuth"] = 1e9 }, new JsonObject { ["image"] = id, ["energy"] = "bright" }, new JsonObject() })
        {
            var copy = node.DeepClone().AsObject();
            copy["sky"] = bad?.DeepClone();
            Assert.Equal("bad-file", Assert.Throws<MapException>(() => MapDocument.Parse(copy.ToJsonString())).Code);
        }
    }

    [Fact]
    public void Undo_brings_a_cleared_sky_back_and_a_refused_look_changes_nothing()
    {
        using var lab = new Lab();
        var (s, id) = WithImage(lab);
        Run(s, SetSky(id, ""","rotation":30"""));
        var text = s.Document.ToJson();
        Fails(s, """{"op":"set-look","sm1Map":"mp_tdm_09"}""", "bad-op");
        Assert.Equal(text, s.Document.ToJson());
        Run(s, """{"op":"set-sky","image":null}""");
        Assert.True(s.Undo().Ok);
        Assert.Equal(text, s.Document.ToJson());
    }
    [Fact]
    public void Remove_unused_images_keeps_the_sky_picture_and_removes_only_the_unused_ones()
    {
        // review-1 S3: the Materials tab's button sends image-remove for every picture not in UsedImageIds; the sky's picture must count as used, or the one-transaction
        // batch is refused (image-in-use) and no unused picture is removed while the map has a sky.
        using var lab = new Lab();
        var (s, sky) = WithImage(lab);
        var spare = Run(s, """{"op":"image-add","path":@P@,"name":"Spare"}""".Replace("@P@", JsonValue.Create(Png(lab, "spare.png", 9)).ToJsonString())).CreatedImages[0];
        Run(s, SetSky(sky));
        var used = s.Document.UsedImageIds();
        Assert.Contains(sky, used);
        Assert.DoesNotContain(spare, used);
        var ops = s.Document.Images.Where(i => !used.Contains(i.Id)).Select(i => new JsonObject { ["op"] = "image-remove", ["id"] = i.Id }).ToArray();
        var r = s.Apply(ops);
        Assert.True(r.Ok, string.Join("; ", r.Errors.Select(e => e.Code + ": " + e.Message)));
        Assert.Equal([sky], s.Document.Images.Select(i => i.Id));
        Assert.Equal(sky, s.Document.Sky!.Image);
    }

    [Fact]
    public void Set_sky_built_in_memory_accepts_float_int_and_double_numbers()
    {
        // review-1 N1: an op made by an editor control holds the CLR number it was made from (a float or an int), not parsed text; MapSky reads it as Json.Num does.
        using var lab = new Lab();
        var (s, id) = WithImage(lab);
        var r = s.Apply(new JsonObject { ["op"] = "set-sky", ["image"] = id, ["rotation"] = 30f, ["sunAzimuth"] = 200, ["sunElevation"] = 12.5, ["energy"] = 2 });
        Assert.True(r.Ok, string.Join("; ", r.Errors.Select(e => e.Code + ": " + e.Message)));
        var sky = s.Document.Sky!;
        Assert.Equal(30f, sky.Rotation, 3);
        Assert.Equal(200f, sky.SunAzimuth, 3);
        Assert.Equal(12.5f, sky.SunElevation, 3);
        Assert.Equal(2f, sky.Energy, 3);
        Assert.Equal(sky, MapSky.FromNode(sky.ToNode()));   // the node the sky writes reads back (floats in memory)
        Assert.False(s.Apply(new JsonObject { ["op"] = "set-sky", ["image"] = id, ["rotation"] = 200_000f }).Ok);   // the bound still holds
        Assert.False(s.Apply(new JsonObject { ["op"] = "set-sky", ["image"] = id, ["energy"] = float.NaN }).Ok);
    }
}
