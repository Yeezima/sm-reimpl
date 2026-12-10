using System.Numerics;
using SmSim;
using static SmNet.Tests.PierceTests;

namespace SmNet.Tests;

/// <summary>
/// mapmaker-cover-mark-1210: a Mapmaker shoot-through object (<see cref="CollisionProp.WholeObject"/>) is passed whole by the three piercing shots for one prop's cost, whatever its shape (open
/// sheets, several parts, gaps), while players and ordinary shots meet its own triangles. Classic props keep their closed-shape rule and their hash. Synthetic geometry only.
/// </summary>
public class WholeObjectPierceTests
{
    static StaticMesh Floor() => new([new(-80, -80, 0), new(80, -80, 0), new(80, 80, 0), new(-80, 80, 0)], [0, 1, 2, 0, 2, 3], [0, 0]);
    static CollisionWorld Level(params CollisionProp[] props) => new(Floor(), Floor(), props: props);

    /// <summary>Two closed boxes 4 m apart along +Y in one object (a U-shaped wall seen from the side: two uprights and a gap), each 1 m deep, 4 m wide, 2.5 m tall.</summary>
    static CollisionProp TwoPart(float y, string name = "shoot") => Merge(name, PropTests.Box("a", new Vector3(-2f, y, 0f), new Vector3(2f, y + 1f, 2.5f)), PropTests.Box("b", new Vector3(-2f, y + 4f, 0f), new Vector3(2f, y + 5f, 2.5f)));

    /// <summary>An open sheet across the shot (one quad at y, no back face): what an SM1 wall's one-sided surface is.</summary>
    static CollisionProp Sheet(float y, string name = "sheet") => new(name, [new(-2f, y, 0f), new(2f, y, 0f), new(2f, y, 2.5f), new(-2f, y, 2.5f)], [0, 1, 2, 0, 2, 3], -1) { WholeObject = true };

    /// <summary>An arch: two pillars and a lintel, a 2 m wide doorway in the middle (x in [-1, 1], z below 2).</summary>
    static CollisionProp Arch(float y) => Merge("arch", PropTests.Box("l", new Vector3(-3f, y, 0f), new Vector3(-1f, y + 1f, 3f)), PropTests.Box("r", new Vector3(1f, y, 0f), new Vector3(3f, y + 1f, 3f)),
        PropTests.Box("top", new Vector3(-1f, y, 2f), new Vector3(1f, y + 1f, 3f)));

    static CollisionProp Merge(string name, params CollisionProp[] parts)
    {
        var v = new List<Vector3>(); var i = new List<int>();
        foreach (var p in parts) { int first = v.Count; v.AddRange(p.Vertices); i.AddRange(p.Indices.Select(x => first + x)); }
        return new CollisionProp(name, [.. v], [.. i], -1) { WholeObject = true };
    }

    [Fact]
    public void A_stalker_passes_a_two_part_object_for_one_crate_and_its_exit_is_where_it_leaves_the_last_part()
    {
        var world = Level(TwoPart(3f));
        var origin = new Vector3(0f, 0f, 1f);
        var t = world.TraceShot(origin, Vector3.UnitY, 100f, Stalker);
        var p = Assert.Single(t.Pierced);   // one object, one entry in the list, one cost: the stalker's 10 points pay 5 once
        Assert.Equal((3f, 8f, true), (p.Entry, p.Exit, p.IntoOpen));
        Assert.Null(t.Stop);   // reached its range: the second part was not a second crate
        // two such objects cost two crates: the stalker (5 each) passes both, a third stops it at its entry
        var three = Level(TwoPart(3f, "a"), TwoPart(12f, "b"), TwoPart(21f, "c")).TraceShot(origin, Vector3.UnitY, 100f, Stalker);
        Assert.Equal(2, three.Pierced.Count);
        Assert.Equal(21f, three.Stop!.Value.Distance, 3);
    }

    [Fact]
    public void Players_and_ordinary_shots_meet_the_objects_own_triangles()
    {
        var world = Level(Arch(5f));
        var origin = new Vector3(0f, 0f, 2.5f);
        // a plain shot stops at the lintel's own face, and through the doorway it meets nothing
        Assert.Equal(5f, world.TraceShot(origin, Vector3.UnitY, 100f, null).Stop!.Value.Distance, 3);
        Assert.Null(world.TraceShot(new Vector3(0f, 0f, 1f), Vector3.UnitY, 100f, null).Stop);
        // a player walks through the doorway and is stopped by a pillar: the character mesh holds the exact shape
        Assert.Null(world.Character.Raycast(new Vector3(0f, 0f, 1f), Vector3.UnitY, 100f));
        Assert.Equal(5f, world.Character.Raycast(new Vector3(2f, 0f, 1f), Vector3.UnitY, 100f)!.Value.Distance, 3);
    }

    [Fact]
    public void A_lascannon_through_the_doorway_of_a_marked_arch_pays_nothing_and_one_through_the_lintel_pays_one()
    {
        var world = Level(Arch(5f));
        Assert.Empty(world.TraceShot(new Vector3(0f, 0f, 1f), Vector3.UnitY, 100f, Lascannon).Pierced);
        var high = world.TraceShot(new Vector3(0f, 0f, 2.5f), Vector3.UnitY, 100f, Lascannon);
        Assert.Equal((5f, 6f), (Assert.Single(high.Pierced).Entry, high.Pierced[0].Exit));
    }

    [Fact]
    public void An_open_sheet_costs_one_crate_where_a_closed_prop_rule_would_let_the_shot_through_free()
    {
        var origin = new Vector3(0f, 0f, 1f);
        var t = Level(Sheet(4f)).TraceShot(origin, Vector3.UnitY, 100f, Kraken with { Points = 1f });
        var p = Assert.Single(t.Pierced);
        Assert.Equal((4f, 4f), (p.Entry, p.Exit));
        // with no points left the sheet stops the shot at its face
        var two = Level(Sheet(4f, "a"), Sheet(6f, "b")).TraceShot(origin, Vector3.UnitY, 100f, Kraken with { Points = 1f });
        Assert.Single(two.Pierced);
        Assert.Equal(6f, two.Stop!.Value.Distance, 3);
        // the same sheet as a Classic prop: one crossing is a graze under the closed-shape rule (unchanged)
        Assert.Empty(Level(Sheet(4f) with { WholeObject = false }).TraceShot(origin, Vector3.UnitY, 100f, Kraken).Pierced);
    }

    [Fact]
    public void Kraken_bolts_pass_two_marked_objects_and_stop_in_the_third()
    {
        var world = Level(TwoPart(3f, "a"), Sheet(12f), Arch(20f));
        var t = world.TraceShot(new Vector3(0f, 0f, 2.25f), Vector3.UnitY, 100f, Kraken);   // below the two-part object's and the sheet's tops, through the arch's lintel
        Assert.Equal(2, t.Pierced.Count);
        Assert.Equal(20f, t.Stop!.Value.Distance, 3);
    }

    [Fact]
    public void The_level_cuts_the_span_and_a_shooter_inside_a_closed_part_enters_at_its_far_face()
    {
        var wall = new StaticMesh([new(-80, 6, 0), new(80, 6, 0), new(80, 6, 10), new(-80, 6, 10)], [0, 1, 2, 0, 2, 3]);
        var cut = new CollisionWorld(wall, wall, props: [TwoPart(3f)]).TraceShot(new Vector3(0f, 0f, 1f), Vector3.UnitY, 100f, Lascannon);
        var p = Assert.Single(cut.Pierced);
        Assert.Equal((3f, 4f, true), (p.Entry, p.Exit, p.IntoOpen));   // the second part lies behind the level's wall: the span ends where the first part is left
        Assert.Equal(6f, cut.Stop!.Value.Distance, 3);
        var inside = Level(TwoPart(3f)).TraceShot(new Vector3(0f, 3.5f, 1f), Vector3.UnitY, 100f, Lascannon);
        Assert.Equal((0.5f, 4.5f), (inside.Pierced[0].Entry, inside.Pierced[0].Exit));
    }

    [Fact]
    public void The_flag_changes_the_world_hash_only_where_it_is_set_and_classic_props_hash_as_before()
    {
        var crate = PropTests.Box("crate", new Vector3(-2f, 3f, 0f), new Vector3(2f, 4.2f, 2.5f));
        ulong plain = Level(crate).ContentHash;
        Assert.Equal(plain, Level(crate with { WholeObject = false }).ContentHash);
        Assert.NotEqual(plain, Level(crate with { WholeObject = true }).ContentHash);
        // a whole-object crate paid like a Classic one: same entry, exit and cost for a straight shot through it
        var classic = Level(crate).TraceShot(new Vector3(0f, 0f, 1f), Vector3.UnitY, 100f, Stalker).Pierced.Single();
        var whole = Level(crate with { WholeObject = true }).TraceShot(new Vector3(0f, 0f, 1f), Vector3.UnitY, 100f, Stalker).Pierced.Single();
        Assert.Equal((classic.Entry, classic.IntoOpen), (whole.Entry, whole.IntoOpen));
        Assert.Equal(classic.Exit, whole.Exit, 3);   // the exit comes from a ray cast back from the range: the same face to a few float steps
    }

    [Fact]
    public void A_stalker_shot_through_a_marked_object_reaches_the_player_behind_with_the_exit_blast()
    {
        // the full world: the player behind a two-part object takes the stalker's exit cone (20), not the shot's 100
        var (_, shot, hits) = Line(Armed(Stalker), Level(TwoPart(3f)), [new(0, 11, 0)]);
        Assert.Equal([(2, 20f)], hits.Select(h => (h.Target, h.HealthDamage)));
        Assert.Equal((ShotHit.Body, 2), (shot.Hit, shot.Target));
        // a plain bolter stops at the first part
        Assert.Empty(Line(Armed(null), Level(TwoPart(3f)), [new(0, 11, 0)]).Hits);
    }

    // ---- review S1 (owner 2026-12-10, "Hit players in the gap"): the exit action at each place the shot leaves into a gap of the object, one crate's cost for the whole object ----

    [Fact]
    public void A_player_in_the_gap_of_a_marked_object_takes_the_exit_blast_and_the_player_behind_still_does()
    {
        // the gap of the two-part object runs from y 4 to y 7: the player there takes the stalker's exit cone (20) from where the shot leaves the first part
        var (_, shot, hits) = Line(Armed(Stalker), Level(TwoPart(3f)), [new(0, 5.5f, 0)]);
        Assert.Equal([(2, 20f)], hits.Select(h => (h.Target, h.HealthDamage)));
        Assert.Equal((ShotHit.Body, 2), (shot.Hit, shot.Target));
        // one in the gap and one behind: each takes the blast once
        var both = Line(Armed(Stalker), Level(TwoPart(3f)), [new(0, 5.5f, 0), new(0, 11, 0)]).Hits;
        Assert.Equal([(2, 20f), (3, 20f)], both.OrderBy(h => h.Target).Select(h => (h.Target, h.HealthDamage)));
        // a plain bolter still stops at the first part: nobody is hit
        Assert.Empty(Line(Armed(null), Level(TwoPart(3f)), [new(0, 5.5f, 0)]).Hits);
    }

    [Fact]
    public void A_shooter_in_the_gap_firing_outward_reaches_the_player_behind_the_part_ahead()
    {
        // parts at y -2..-1 and 2..3: the shooter at the origin stands in the gap and fires along +Y through the second part only
        var (_, shot, hits) = Line(Armed(Stalker), Level(TwoPart(-2f)), [new(0, 7, 0)]);
        Assert.Equal([(2, 20f)], hits.Select(h => (h.Target, h.HealthDamage)));
        Assert.Equal((ShotHit.Body, 2), (shot.Hit, shot.Target));
        // the trace starts at the part ahead: one crate, its exit where the shot leaves it
        var t = Level(TwoPart(-2f)).TraceShot(new Vector3(0f, 0f, 1f), Vector3.UnitY, 100f, Stalker with { Points = 5f });
        Assert.Equal((2f, 3f, true), (Assert.Single(t.Pierced).Entry, t.Pierced[0].Exit, t.Pierced[0].IntoOpen));
    }

    [Fact]
    public void The_inner_exits_cost_nothing_more_the_whole_object_is_one_crate()
    {
        var origin = new Vector3(0f, 0f, 1f);
        // 5 points pay exactly one crate: the whole two-part object passes, with its inner crossings listed and one entry in Pierced
        var t = Level(TwoPart(3f)).TraceShot(origin, Vector3.UnitY, 100f, Stalker with { Points = 5f });
        var p = Assert.Single(t.Pierced);
        Assert.Equal((3f, 8f, true), (p.Entry, p.Exit, p.IntoOpen));
        Assert.Equal([3f, 4f, 7f], t.InnerExits.Select(d => MathF.Round(d, 3)));
        Assert.Null(t.Stop);
        Assert.Equal([3f, 4f, 7f, 8f], t.ExitsIntoOpen().Select(e => MathF.Round(e.Distance, 3)));
        // a Classic crate in the gap that the shot cannot pay for stops it there: the inner exits past it are dropped
        var crate = PropTests.Box("crate", new Vector3(-2f, 5f, 0f), new Vector3(2f, 6f, 2.5f));
        var stopped = Level(TwoPart(3f), crate).TraceShot(origin, Vector3.UnitY, 100f, Stalker with { Points = 5f });
        Assert.Equal(5f, stopped.Stop!.Value.Distance, 3);
        Assert.Equal([3f, 4f], stopped.InnerExits.Select(d => MathF.Round(d, 3)));
        // an open sheet has a single crossing: nothing inside it
        Assert.Empty(Level(Sheet(4f)).TraceShot(origin, Vector3.UnitY, 100f, Kraken).InnerExits);
    }

    [Fact]
    public void Classic_props_list_no_inner_exits_and_fire_their_exit_as_before()
    {
        var origin = new Vector3(0f, 0f, 1f);
        var crates = Level(PropTests.Box("a", new Vector3(-2f, 3f, 0f), new Vector3(2f, 4.2f, 2.5f)), PropTests.Box("b", new Vector3(-2f, 7f, 0f), new Vector3(2f, 8.2f, 2.5f)));
        var t = crates.TraceShot(origin, Vector3.UnitY, 100f, Lascannon);
        Assert.Empty(t.InnerExits);
        Assert.Equal(t.Pierced.Where(p => p.IntoOpen).Select(p => p.Exit), t.ExitsIntoOpen().Select(e => e.Distance));
        Assert.All(t.ExitsIntoOpen(), e => Assert.False(e.Inner));
        // a player between two Classic crates is hit by the first crate's exit blast, as before
        Assert.Equal([(2, 20f)], Line(Armed(Stalker), crates, [new(0, 5.5f, 0)]).Hits.Select(h => (h.Target, h.HealthDamage)));
    }

    [Fact]
    public void A_marked_object_flush_on_the_floor_with_the_shot_ending_in_the_floor_under_it_pays_once_and_does_not_leave_it()
    {
        // a box standing on the level's floor (its bottom face on the floor's plane, z = 0), 5 m deep; the shot runs down into the floor at y = 5, under the box
        var box = PropTests.Box("box", new Vector3(-2f, 3f, 0f), new Vector3(2f, 8f, 2.5f)) with { WholeObject = true };
        var origin = new Vector3(0f, 0f, 1f);
        var down = Vector3.Normalize(new Vector3(0f, 5f, -1f));
        var t = Level(box).TraceShot(origin, down, 100f, Lascannon);
        var p = Assert.Single(t.Pierced);
        Assert.Equal(3f / 5f * MathF.Sqrt(26f), p.Entry, 3);   // the front face at y = 3
        Assert.False(p.IntoOpen);                               // it ends in the floor inside the box: no exit blast
        Assert.Equal(MathF.Sqrt(26f), t.Stop!.Value.Distance, 3);   // the floor stops it
        Assert.All(t.InnerExits, d => Assert.True(d < t.Stop!.Value.Distance));
        // nobody behind the box is reached (the floor stopped the shot inside it)
        Assert.Empty(Line(Armed(Stalker), Level(box), [new(0, 11, 0)], aim: new Vector3(0f, 5f, 0f)).Hits);
    }
}
