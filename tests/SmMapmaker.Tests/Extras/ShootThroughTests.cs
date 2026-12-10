using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using SmContent;
using SmMapmaker;
using SmSim;

namespace SmMapmaker.Tests;

/// <summary>
/// mapmaker-cover-mark-1210 (docs/mapmaker.md "Shoot-through objects"): the per-object mark, its operation and undo, the file format and hash rules (unmarked maps unchanged), the compile that moves a
/// marked object's own triangles into one whole-object prop, and what the three piercing shots do with it. Synthetic fixtures only (FakeScenes, generated glTF).
/// </summary>
public sealed class ShootThroughTests : IDisposable
{
    readonly Lab _lab = new();
    public void Dispose() => _lab.Dispose();

    CompileOptions Options() => new() { Scenes = new FakeScenes(), Library = _lab.Library, Strict = true };

    MapSession Session(params string[] ops)
    {
        var s = _lab.Session();
        foreach (var op in ops) { var r = s.Apply(Lab.Op(op)); Assert.True(r.Ok, r.ToJson()); }
        return s;
    }

    static OpResult Mark(MapSession s, bool on, params string[] ids) =>
        s.Apply(new JsonObject { ["op"] = ShootThrough.OpName, ["ids"] = new JsonArray(ids.Select(i => (JsonNode)JsonValue.Create(i)!).ToArray()), ["on"] = on });

    const string Floor = """{"op":"place","piece":{"kind":"box"},"name":"Floor","transform":{"position":[0,0,-1],"scale":[60,60,1]}}""";
    const string Block = """{"op":"place","piece":{"kind":"box"},"name":"Block","transform":{"position":[0,5,0],"scale":[4,1,3]}}""";
    const string Wall = """{"op":"place","asset":{"source":"sm1","map":"mp_fake","definition":"def_wall"},"name":"Ruin wall","transform":{"position":[0,10,0]}}""";
    const string Spawn = """{"op":"place","piece":{"kind":"spawn-area","side":"marines"},"transform":{"position":[0,-20,0],"scale":[10,10,3]}}""";

    static ulong V7Hash(MapDocument doc) => BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes($"sm-reimpl custom map v7\n{doc.ToGameJson()}")), 0);

    // ---- the document ----

    [Fact]
    public void The_mark_round_trips_and_needs_format_5_only_while_an_object_carries_it()
    {
        var s = Session(Floor, Block);
        string before = s.Document.ToJson();
        Assert.DoesNotContain("shootThrough", before);
        Assert.Equal(MapDocument.BaseFormatVersion, s.Document.WriteVersion);
        Assert.True(Mark(s, true, "o2").Ok);
        var text = s.Document.ToJson();
        Assert.Contains("\"shootThrough\": true", text);
        Assert.Equal(5, (int)JsonNode.Parse(text)!["formatVersion"]!);
        var back = MapDocument.Parse(text);
        Assert.True(back.Get("o2").ShootThrough);
        Assert.False(back.Get("o1").ShootThrough);
        Assert.Equal(text, back.ToJson());
        Assert.True(Mark(s, false, "o2").Ok);
        Assert.Equal(before, s.Document.ToJson());   // unmarked again: the file is byte for byte what it was (format 3, no field)
        // an explicit false is read as no mark and written as none
        var node = JsonNode.Parse(before)!.AsObject();
        node["objects"]![1]!["shootThrough"] = false;
        Assert.Equal(before, MapDocument.Parse(node.ToJsonString()).ToJson());
    }

    [Fact]
    public void A_file_refuses_the_mark_on_a_kind_that_can_never_carry_it_and_an_older_build_refuses_format_5()
    {
        var s = Session(Floor, Spawn, """{"op":"place","piece":{"kind":"cover"}}""");
        foreach (var id in new[] { "o2", "o3", "o9" })   // a spawn area, the orange cover box, an empty group
        {
            var node = JsonNode.Parse(s.Document.ToJson())!.AsObject();
            node["formatVersion"] = 5;
            node["nextId"] = 10;
            node["objects"]!.AsArray().Add(JsonNode.Parse("""{"id":"o9","name":"Group","parent":null,"layer":"default","visible":true}"""));
            foreach (var o in node["objects"]!.AsArray()) if ((string)o!["id"]! == id) o["shootThrough"] = true;
            var e = Assert.Throws<MapException>(() => MapDocument.Parse(node.ToJsonString()));
            Assert.Equal("bad-file", e.Code);
            Assert.Contains("cannot be shoot-through", e.Message);
        }
        var marked = Session(Floor, Block);
        Assert.True(Mark(marked, true, "o2").Ok);
        var newer = JsonNode.Parse(marked.Document.ToJson())!.AsObject();
        Assert.Contains("newer Mapmaker", Assert.Throws<MapException>(() => MapUpgrade.ToCurrent(newer, 5, 4)).Message);   // what a build that reads up to format 4 says
    }

    // ---- the operation ----

    [Fact]
    public void Set_shoot_through_is_one_undo_step_and_refuses_what_cannot_be_marked()
    {
        var s = Session(Floor, Block, Spawn, """{"op":"place","piece":{"kind":"move-wall"}}""", """{"op":"place","piece":{"kind":"collision-box"}}""");
        Assert.True(Mark(s, true, "o1", "o2", "o5").Ok);   // a floor too (owner: "mark anything"), and the solid invisible wall
        Assert.True(s.Document.Get("o1").ShootThrough && s.Document.Get("o2").ShootThrough && s.Document.Get("o5").ShootThrough);
        Assert.True(s.Undo().Ok);
        Assert.DoesNotContain(s.Document.Objects, o => o.ShootThrough);
        Assert.True(s.Redo().Ok);
        Assert.Equal(3, s.Document.Objects.Count(o => o.ShootThrough));
        var spawn = Mark(s, true, "o3");
        Assert.False(spawn.Ok);
        Assert.Equal(("not-markable", "o3"), (spawn.Errors[0].Code, spawn.Errors[0].Id));
        Assert.Contains("nothing for shots to meet", spawn.Errors[0].Message);
        Assert.Equal("not-markable", Mark(s, true, "o4").Errors[0].Code);    // players-only wall: shots pass it already
        Assert.Equal("unknown-id", Mark(s, true, "o99").Errors[0].Code);
        Assert.Equal("bad-op", s.Apply(Lab.Op("""{"op":"set-shoot-through","ids":["o2"]}""")).Errors[0].Code);
        // a failing batch changes nothing: the good id in it stays unmarked
        Assert.True(Mark(s, false, "o1", "o2", "o5").Ok);
        Assert.False(Mark(s, true, "o2", "o3").Ok);
        Assert.False(s.Document.Get("o2").ShootThrough);
    }

    [Fact]
    public void Duplicate_keeps_the_mark_and_a_marked_object_grouped_into_a_prefab_marks_the_instance()
    {
        var s = Session(Floor, Wall, Wall.Replace("[0,10,0]", "[8,10,0]"));
        Assert.True(Mark(s, true, "o2").Ok);
        var dup = s.Apply(Lab.Op("""{"op":"duplicate","ids":["o2"]}"""));
        Assert.True(s.Document.Get(dup.Created[0]).ShootThrough);
        var g = s.Apply(Lab.Op("""{"op":"group-to-prefab","ids":["o2","o3"],"prefab":"ruin","name":"Ruin","origin":[0,0,0],"replace":true}"""));
        Assert.True(g.Ok, g.ToJson());
        Assert.True(s.Document.Get(g.Created[0]).ShootThrough);
        Assert.Contains(g.Warnings, w => w.Contains("whole prefab is shoot-through"));
    }

    [Fact]
    public void Group_to_prefab_marks_the_instance_only_when_a_marked_object_became_one_of_its_parts()
    {
        // a marked block goes away with the selection but is not a prefab part (prefabs hold assets and prefabs only): the instance stays unmarked
        var s = Session(Floor, Block, Wall);
        Assert.True(Mark(s, true, "o2").Ok);
        var g = s.Apply(Lab.Op("""{"op":"group-to-prefab","ids":["o2","o3"],"prefab":"ruin","name":"Ruin","origin":[0,0,0],"replace":true}"""));
        Assert.True(g.Ok, g.ToJson());
        Assert.False(s.Document.Get(g.Created[0]).ShootThrough);
        Assert.DoesNotContain(g.Warnings, w => w.Contains("shoot-through"));
    }

    [Fact]
    public void Expand_covers_a_selected_parent_skips_markers_with_a_reason_and_decides_on_or_off()
    {
        var s = Session(Floor);
        var doc = s.Document;   // a group object with children, built by hand (place always needs an asset, prefab or piece)
        doc.Objects.Add(new MapObject("o10", "Group", null, "default", true, MapTransform.Identity, null, null, []));
        doc.Objects.Add(new MapObject("o11", "Crate", "o10", "default", true, MapTransform.Identity, null, null, [], new PieceSpec(PieceKind.Box)));
        doc.Objects.Add(new MapObject("o12", "Marine spawn area", "o10", "default", true, MapTransform.Identity, null, null, [], new PieceSpec(PieceKind.SpawnArea, PieceSpec.Marines)));
        doc.Objects.Add(new MapObject("o13", "Column", "o10", "default", true, MapTransform.Identity, null, null, [], new PieceSpec(PieceKind.Column)) { ShootThrough = true });
        var sel = ShootThrough.Expand(doc, ["o10"]);
        Assert.Equal(["o11", "o13"], sel.Targets.Select(t => t.Id));
        Assert.Equal("o12", Assert.Single(sel.Skipped).Object.Id);
        Assert.True(sel.TurnsOn);   // mixed: marks all
        Assert.Equal(true, (bool)ShootThrough.Op(sel)!["on"]!);
        Assert.Equal("Shoot-through on: Crate_o11, Column_o13. Ctrl+Z undoes. Skipped Marine spawn area_o12: a spawn area has nothing for shots to meet.", ShootThrough.Status(sel, applied: true));
        var all = ShootThrough.Expand(doc, ["o13"]);
        Assert.False(all.TurnsOn);   // all marked: unmarks
        Assert.Null(ShootThrough.Op(ShootThrough.Expand(doc, ["o12"])));
        Assert.Contains("Nothing to mark shoot-through", ShootThrough.Status(ShootThrough.Expand(doc, ["o12"]), applied: false));
        Assert.Equal("a_o1, b_o1, c_o1 +2 more", ShootThrough.Names("abcde".Select(c => new MapObject("o1", c.ToString(), null, "default", true, MapTransform.Identity, null, null, []))));
    }

    // ---- the compile and the hash ----

    [Fact]
    public void An_unmarked_map_hashes_exactly_as_compiler_7_and_a_marked_one_differs()
    {
        var s = Session(Floor, Block, Spawn);
        Assert.Equal(V7Hash(s.Document), CustomMap.Compile(s.Document).Hash);
        Assert.True(Mark(s, true, "o2").Ok);
        Assert.Equal(8, CustomMap.HashVersionOf(s.Document));
        ulong marked = CustomMap.Compile(s.Document).Hash;
        Assert.NotEqual(V7Hash(s.Document), marked);
        Assert.Equal(BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes($"sm-reimpl custom map v8\n{s.Document.ToGameJson()}")), 0), marked);
    }

    [Fact]
    public void A_marked_block_leaves_the_level_and_becomes_one_whole_object_prop_that_still_counts_as_solid()
    {
        var s = Session(Floor, Block);
        var plain = CustomMap.Compile(s.Document);
        Assert.True(Mark(s, true, "o2").Ok);
        var map = CustomMap.Compile(s.Document);
        var prop = Assert.Single(map.Content.Props);
        Assert.Equal(("cm_shoot_1", true, -1, 12), (prop.Name, prop.WholeObject, prop.Surface, prop.Indices.Length / 3));
        Assert.Equal("o2", map.ShootThroughIds["cm_shoot_1"]);
        Assert.Equal((plain.SolidCount, plain.SolidBounds), (map.SolidCount, map.SolidBounds));
        var level = map.Content.Layers.First(l => l.Name == MapContent.WeaponLayer);
        Assert.Equal(plain.Content.Layers.First(l => l.Name == MapContent.WeaponLayer).Indices.Length - 36, level.Indices.Length);
        Assert.DoesNotContain(level.Vertices, v => v.Y > 4.4f && v.Y < 5.6f && v.Z > 0.5f);   // the block's corners are in the prop, not the level
        // what players walk into is unchanged: the world's character mesh still holds the block
        var world = map.ToCollisionWorld();
        Assert.Equal(4.5f, world.Character.Raycast(new Vector3(0, 0, 1), Vector3.UnitY, 50f)!.Value.Distance, 3);
    }

    [Fact]
    public void A_marked_SM1_placement_and_prefab_instance_each_become_one_prop_and_the_decoration_itself_does_not_change()
    {
        var s = Session(Floor, Wall, Wall.Replace("[0,10,0]", "[0,20,0]"), Wall.Replace("[0,10,0]", "[3,30,0]"), Wall.Replace("[0,10,0]", "[-3,30,0]"));
        var g = s.Apply(Lab.Op("""{"op":"group-to-prefab","ids":["o4","o5"],"prefab":"pair","name":"Pair","origin":[0,30,0],"replace":true}"""));
        Assert.True(g.Ok, g.ToJson());
        string pair = g.Created[0];
        var options = Options();
        string keyBefore = DecorCache.KeyOf(s.Document, options.CacheTag);
        var plain = CustomMap.Compile(s.Document, options);
        Assert.True(Mark(s, true, "o2", pair).Ok);
        Assert.Equal(keyBefore, DecorCache.KeyOf(s.Document, options.CacheTag));   // toggling a mark rebuilds no decoration
        var map = CustomMap.Compile(s.Document, options);
        Assert.Equal(plain.Decor!.Digest(), map.Decor!.Digest());
        Assert.Equal(2, map.Content.Props.Count);
        Assert.Equal(["o2", pair], map.ShootThroughIds.OrderBy(kv => kv.Key).Select(kv => kv.Value));
        Assert.Equal(12, map.Content.Props[0].Indices.Length / 3);
        Assert.Equal(24, map.Content.Props[1].Indices.Length / 3);   // the prefab's two walls: one object, one prop
        int levelTriangles(CustomMap m) => m.Content.Layers.First(l => l.Name == MapContent.WeaponLayer).Indices.Length / 3;
        Assert.Equal(levelTriangles(plain) - 36, levelTriangles(map));
        // the unmarked wall at y = 20 stays in the level
        Assert.Contains(map.Content.Layers.First(l => l.Name == MapContent.WeaponLayer).Vertices, v => MathF.Abs(v.Y - 20.5f) < 1e-3f);
    }

    [Fact]
    public void A_map_whose_solid_triangles_are_all_marked_keeps_only_the_dummy_level_triangle()
    {
        // review S2: the decoration's vertices are appended to the level, but every decoration triangle is marked: [0, 1, 2] must not name three of the wall's vertices
        foreach (var (ops, marks) in new[] { (new[] { Wall }, new[] { "o1" }), (new[] { Floor, Wall }, new[] { "o1", "o2" }) })
        {
            var s = Session(ops);
            Assert.True(Mark(s, true, marks).Ok);
            var map = CustomMap.Compile(s.Document, Options());
            foreach (var layer in map.Content.Layers)
            {
                Assert.Equal([0, 1, 2], layer.Indices);
                Assert.All(layer.Indices, i => Assert.True(layer.Vertices[i].Length() <= 0.01f, $"{layer.Name}: {layer.Vertices[i]}"));   // the 1 cm dummy at the origin
            }
            var world = map.ToCollisionWorld();
            Assert.Equal(9.5f, world.TraceShot(new Vector3(0f, 0f, 1.5f), Vector3.UnitY, 100f, null).Stop!.Value.Distance, 3);   // the wall is still met: as a prop
            Assert.Equal(9.5f, Assert.Single(world.TraceShot(new Vector3(0f, 0f, 1.5f), Vector3.UnitY, 100f, new PierceSpec(10f, 5f, null, true)).Pierced).Entry, 3);   // and pierced once
        }
    }

    [Fact]
    public void The_compile_is_deterministic_and_a_parsed_copy_builds_the_same_world()
    {
        var s = Session(Floor, Wall, Block);
        Assert.True(Mark(s, true, "o2", "o3").Ok);
        var a = CustomMap.Compile(s.Document, Options());
        var b = CustomMap.Compile(MapDocument.Parse(s.Document.ToJson()), Options());
        Assert.Equal(a.Hash, b.Hash);
        Assert.Equal(a.ToCollisionWorld().ContentHash, b.ToCollisionWorld().ContentHash);
        for (int i = 0; i < a.Content.Props.Count; i++)
        {
            Assert.Equal(a.Content.Props[i].Vertices, b.Content.Props[i].Vertices);
            Assert.Equal(a.Content.Props[i].Indices, b.Content.Props[i].Indices);
        }
    }

    [Fact]
    public void In_play_a_stalker_passes_a_marked_wall_for_one_crate_and_an_unmarked_wall_stops_it()
    {
        // two walls along the shot, 1 m deep each (y 9.5..10.5 and 19.5..20.5); only the first is marked
        var s = Session(Floor, Wall, Wall.Replace("[0,10,0]", "[0,20,0]"));
        Assert.True(Mark(s, true, "o2").Ok);
        var world = CustomMap.Compile(s.Document, Options()).ToCollisionWorld();
        var stalker = new PierceSpec(10f, 5f, null, true);
        var origin = new Vector3(0f, 0f, 1.5f);
        var t = world.TraceShot(origin, Vector3.UnitY, 100f, stalker);
        var p = Assert.Single(t.Pierced);
        Assert.Equal((9.5f, 10.5f), (p.Entry, p.Exit));
        Assert.Equal(19.5f, t.Stop!.Value.Distance, 3);   // the unmarked wall is level collision: it stops every shot
        Assert.Equal(9.5f, world.TraceShot(origin, Vector3.UnitY, 100f, null).Stop!.Value.Distance, 3);   // a plain shot stops at the marked wall's own face
        // the same map unmarked: the stalker stops at the first wall
        Assert.True(Mark(s, false, "o2").Ok);
        var plain = CustomMap.Compile(s.Document, Options()).ToCollisionWorld().TraceShot(origin, Vector3.UnitY, 100f, stalker);
        Assert.Empty(plain.Pierced);
        Assert.Equal(9.5f, plain.Stop!.Value.Distance, 3);
    }

    [Fact]
    public void The_check_counts_marked_objects_and_warns_about_a_mark_that_does_nothing()
    {
        var s = Session(Floor, Wall, Block, """{"op":"set-visible","id":"o2","visible":false}""");
        Assert.True(Mark(s, true, "o2", "o3").Ok);
        var map = CustomMap.Compile(s.Document, Options());
        Assert.Equal(["o2"], map.ShootThroughEmpty);   // hidden SM1 pieces are neither drawn nor solid
        var report = MapCheck.Run(map);
        Assert.Contains(report.Facts, f => f.StartsWith("Shoot-through: 2 objects"));
        var warn = Assert.Single(report.Issues, i => i.Code == "shoot-empty");
        Assert.Equal((Severity.Warning, "o2"), (warn.Severity, warn.Ids![0]));
    }

    [Fact]
    public void The_outline_shows_a_boxs_twelve_edges_an_open_sheets_rim_and_is_capped_longest_first()
    {
        var s = Session(Floor, Block, Wall);
        Assert.True(Mark(s, true, "o2", "o3").Ok);
        var map = CustomMap.Compile(s.Document, Options());
        foreach (var prop in map.Content.Props) Assert.Equal(12, ShootThrough.OutlineEdges(prop.Vertices, prop.Indices).Count);   // a block and an SM1 box: no diagonals
        Vector3[] sheet = [new(0, 0, 0), new(4, 0, 0), new(4, 0, 2), new(0, 0, 2)];
        Assert.Equal(4, ShootThrough.OutlineEdges(sheet, [0, 1, 2, 0, 2, 3]).Count);
        var capped = ShootThrough.OutlineEdges(map.Content.Props[0].Vertices, map.Content.Props[0].Indices, maxEdges: 4);
        Assert.Equal(4, capped.Count);
        Assert.All(capped, e => Assert.Equal(4f, Vector3.Distance(e.A, e.B), 3));   // the block's four 4 m edges
        // an 8-sided column's sides join at 45 degrees: its two rims and its eight seams; the same edges whatever order the triangles come in
        var (cv, ci) = PieceMesh.Cylinder(8);
        var forward = ShootThrough.OutlineEdges(cv, ci);
        var reversed = ShootThrough.OutlineEdges(cv, Enumerable.Range(0, ci.Length / 3).Reverse().SelectMany(t => new[] { ci[3 * t], ci[3 * t + 1], ci[3 * t + 2] }).ToArray());
        Assert.Equal(forward.Count, reversed.Count);
        Assert.Equal(24, forward.Count);   // 8 + 8 rim edges and 8 seams; the caps' spokes lie in flat faces and are not drawn
    }
}
