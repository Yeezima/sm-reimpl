using System.Numerics;
using SmBots;
using SmNet;
using SmSim;
using Xunit.Abstractions;
using Vector2 = System.Numerics.Vector2;
using static SmNet.Tests.BotMeleeComboTests;
using static SmNet.Tests.Extras.FirstShot.MoveFireKit;

namespace SmNet.Tests;

/// <summary>
/// Classic bots always busy (bot-busy-1210, owner 2026-12-10: no bot stands dead still or stares at nothing; strafes keep facing one direction, no circles; a capper strafes inside its
/// point facing the approach; the heavy bolter's brace lasts at least 5 s): <see cref="BotBusyRules"/>, <see cref="BotBusyLine"/>, <see cref="BotHeldFacing"/>, <see cref="BotStartAreas"/>
/// and the brain's busy pass. Synthetic worlds only.
/// </summary>
public class BotBusyTests(ITestOutputHelper output)
{
    const float Walk = 4f;   // m/s for the line's kinematics (any speed shows the shape)

    /// <summary>Moves a bot <paramref name="ticks"/> ticks along a busy line with the facing given per tick; the positions.</summary>
    static List<Vector3> RunLine(BotBusyLine line, Vector3 start, Func<int, float> face, int ticks, float half, Func<Vector2, bool>? walkable = null, Func<Vector3, bool>? keep = null)
    {
        var p = start;
        var path = new List<Vector3>();
        for (int k = 0; k < ticks; k++)
        {
            float yaw = face(k);
            var (mx, my) = line.Step(k * Dt, p, yaw, half, walkable, keep);
            var ahead = new Vector2(-MathF.Sin(yaw), MathF.Cos(yaw));
            var right = new Vector2(ahead.Y, -ahead.X);
            var v = (right * mx + ahead * my) * Walk * Dt;
            p += new Vector3(v.X, v.Y, 0);
            path.Add(p);
        }
        return path;
    }

    [Fact]
    public void The_busy_strafe_goes_left_and_right_along_one_line_across_the_facing_and_never_stands()
    {
        var line = new BotBusyLine(1);
        float yaw = 0.7f;
        var path = RunLine(line, new Vector3(10, 5, 0), _ => yaw, 600, BotBusyRules.Half);
        var ahead = new Vector2(-MathF.Sin(yaw), MathF.Cos(yaw));
        var right = new Vector2(ahead.Y, -ahead.X);
        var anchor = line.State.Anchor;
        int turns = 0, still = 0; float lastLat = 0, lastDir = 0;
        foreach (var p in path)
        {
            var o = new Vector2(p.X - anchor.X, p.Y - anchor.Y);
            float lat = Vector2.Dot(o, right), along = Vector2.Dot(o, ahead);
            Assert.InRange(lat, -BotBusyRules.Half - 0.2f, BotBusyRules.Half + 0.2f);
            Assert.InRange(along, -BotBusyRules.Line - 0.05f, BotBusyRules.Line + 0.05f);
            float dir = MathF.Sign(lat - lastLat);
            if (MathF.Abs(lat - lastLat) < 1e-5f) still++;
            else if (lastDir != 0 && dir != lastDir) turns++;
            if (dir != 0) lastDir = dir;
            lastLat = lat;
        }
        output.WriteLine($"turns {turns}, still ticks {still}");
        Assert.Equal(0, still);
        Assert.InRange(turns, 6, 40);   // 20 s at 2.8 m/s over 3 m legs: about 18 turns
    }

    [Fact]
    public void A_blocked_side_turns_the_strafe_back_and_a_capper_strafe_never_leaves_its_point()
    {
        // A wall 0.5 m to the right: the strafe works the left side only.
        var line = new BotBusyLine(2);   // first side right
        var start = new Vector3(0, 0, 0);
        var path = RunLine(line, start, _ => 0f, 300, BotBusyRules.Half, keep: p => p.X <= 0.5f);
        Assert.All(path, p => Assert.True(p.X <= 0.5f + 0.15f, $"{p} past the wall"));
        Assert.Contains(path, p => p.X < -1f);
        // A capper near the edge of a 4 m point: the anchor is 1 m from the edge; the strafe never goes out of the inner zone.
        var centre = new Vector3(50, 50, 0);
        float inside = 4f * 0.6f;
        var capper = new BotBusyLine(3);
        capper.Anchor(new Vector3(50 + inside - 1f, 50, 0), 0);
        var cpath = RunLine(capper, new Vector3(50 + inside - 1f, 50, 0), _ => 0f, 600, 2f, keep: p => new Vector2(p.X - centre.X, p.Y - centre.Y).Length() <= inside * 0.95f);
        float far = cpath.Max(p => new Vector2(p.X - centre.X, p.Y - centre.Y).Length());
        output.WriteLine($"capper farthest {far:F2} m of {inside:F2}");
        Assert.True(far <= inside + 0.15f);
        Assert.True(cpath.Max(p => p.X) - cpath.Min(p => p.X) > 1.5f, "it strafes, not stands");
    }

    [Fact]
    public void A_narrow_cover_still_strafes_short_or_rocks_along_the_facing_and_only_a_closed_box_stands()
    {
        // The bot's own position is read by the walkable test (a world offset from where it stands), as the nav graph does.
        float yaw = 0.4f;
        var ahead = new Vector2(-MathF.Sin(yaw), MathF.Cos(yaw));
        var right = new Vector2(ahead.Y, -ahead.X);
        (int Still, float LatSpan, float AlongSpan) Run(Func<Vector2, Vector2, bool> open)
        {
            var line = new BotBusyLine(1);
            var p = new Vector3(20, 20, 0);
            var start = new Vector2(p.X, p.Y);
            int still = 0; float latMin = 0, latMax = 0, alMin = 0, alMax = 0;
            for (int k = 0; k < 450; k++)
            {
                var here = new Vector2(p.X, p.Y);
                var (mx, my) = line.Step(k * Dt, p, yaw, BotBusyRules.RetreatHalf, d => open(here - start, d));
                if (MathF.Abs(mx) < 0.05f && MathF.Abs(my) < 0.05f) still++;
                var v = (right * mx + ahead * my) * Walk * Dt;
                p += new Vector3(v.X, v.Y, 0);
                var o = new Vector2(p.X, p.Y) - start;
                float lat = Vector2.Dot(o, right), al = Vector2.Dot(o, ahead);
                latMin = MathF.Min(latMin, lat); latMax = MathF.Max(latMax, lat); alMin = MathF.Min(alMin, al); alMax = MathF.Max(alMax, al);
            }
            return (still, latMax - latMin, alMax - alMin);
        }
        // A cell 2.4 m wide across the facing: the 1.5 m side check fails both ways at the middle, the 0.6 m one does not.
        var cell = Run((at, d) => MathF.Abs(Vector2.Dot(at + d, right)) < 1.2f && MathF.Abs(Vector2.Dot(at + d, ahead)) < 1.2f);
        // A slot open only along the facing (walls 0.3 m to either side).
        var slot = Run((at, d) => MathF.Abs(Vector2.Dot(at + d, right)) < 0.3f && MathF.Abs(Vector2.Dot(at + d, ahead)) < 1.2f);
        // A closed box: nothing open.
        var box = Run((_, _) => false);
        output.WriteLine($"cell still {cell.Still}, lateral {cell.LatSpan:F2} m; slot still {slot.Still}, along {slot.AlongSpan:F2} m, lateral {slot.LatSpan:F2} m; box still {box.Still}");
        Assert.Equal(0, cell.Still);
        Assert.True(cell.LatSpan > 0.5f, "the cell gets a short strafe");
        Assert.Equal(0, slot.Still);
        Assert.True(slot.AlongSpan > 0.4f && slot.LatSpan < 0.05f, "the slot rocks along the facing, not sideways");
        Assert.Equal(450, box.Still);
    }

    [Fact]
    public void The_held_facing_ignores_small_changes_follows_big_ones_and_settles_on_a_lasting_one()
    {
        var f = new BotHeldFacing();
        float deg = MathF.PI / 180f;
        Assert.Equal(0f, f.Step(0, 0f));
        // Jitter of +-6 degrees every tick (aim wander, a re-planned line): the facing never moves.
        for (int k = 1; k < 300; k++) Assert.Equal(0f, f.Step(k * Dt, (k % 2 == 0 ? 6f : -6f) * deg));
        // A lasting 15 degree change waits FaceSettle s, then is taken.
        double t0 = 10;
        Assert.Equal(0f, f.Step(t0, 15f * deg));
        Assert.Equal(0f, f.Step(t0 + BotBusyRules.FaceSettle - 0.1, 15f * deg));
        Assert.Equal(15f * deg, f.Step(t0 + BotBusyRules.FaceSettle + 0.01, 15f * deg), 5);
        // A heard enemy behind: at once.
        Assert.Equal(160f * deg, f.Step(t0 + 4, 160f * deg), 5);
    }

    [Fact]
    public void Start_areas_come_from_the_spawns_when_the_map_has_none_and_the_own_side_is_where_the_bot_spawned()
    {
        var spawns = new List<Vector3>
        {
            new(-60, 2, 0), new(-58, -3, 0), new(-63, 5, 0), new(-61, -1, 0),
            new(70, 0, 4), new(72, 6, 4), new(68, -4, 4), new(71, 2, 4),
        };
        var west = BotStartAreas.Derive(spawns, null, null, new Vector3(-59, 0, 0));
        Assert.NotNull(west);
        output.WriteLine($"west bot: own {west!.Value.Own}, enemy {west.Value.Theirs}");
        Assert.InRange(west.Value.Own.X, -63f, -58f);
        Assert.InRange(west.Value.Theirs.X, 68f, 72f);
        var east = BotStartAreas.Derive(spawns, null, null, new Vector3(69, 1, 4))!.Value;
        Assert.True(east.Own.X > 60f && east.Theirs.X < -55f);
        // One side's area given: kept, the other from the farther cluster.
        var half = BotStartAreas.Derive(spawns, new Vector3(-60, 0, 0), null, null)!.Value;
        Assert.Equal(new Vector3(-60, 0, 0), half.Own);
        Assert.True(half.Theirs.X > 60f);
        var other = BotStartAreas.Derive(spawns, null, new Vector3(-60, 0, 0), null)!.Value;
        Assert.True(other.Own.X > 60f);
        // Both given: unchanged; too few spawns: none.
        Assert.Equal((Vector3.One, Vector3.Zero), BotStartAreas.Derive(spawns, Vector3.One, Vector3.Zero, null));
        Assert.Null(BotStartAreas.Derive([new Vector3(1, 1, 0)], null, null, null));
    }

    // ---- the brain ----

    static (ClassicBotBrain Brain, DuelWorld World, SimConfig C) Brain(params string[] args)
    {
        var c = CancelGateTests.Plays(Faithful, CancelData.Shipped);
        var world = DuelWorld.Make(c, Tactical, 20f);
        world.Enemy = world.Enemy with { Alive = false, Health = 0f };
        var brain = new ClassicBotBrain(world, new BotArgs(args), new ClassicBotOptions(), BotLog.None) { BusyOverride = true };
        return (brain, world, c);
    }

    [Fact]
    public void A_still_input_becomes_a_strafe_after_the_grace_with_the_view_held_and_the_switch_restores_the_stand()
    {
        var (brain, world, _) = Brain();
        Assert.True(brain.BusyMovesOn);
        float deg = MathF.PI / 180f;
        int stood = 0, strafed = 0;
        float? held = null;
        for (int k = 0; k < 180; k++)
        {
            world.ConnectedFor = k * Dt;
            // The hold's own view jitters by +-5 degrees (a re-aimed wait): the strafe keeps one facing.
            var still = new PlayerInput((uint)k, 0f, 0f, 1.0f + (k % 2 == 0 ? 5f : -5f) * deg, InputButtons.None, 0f);
            var sent = brain.BotBusyPass(still);
            bool moves = MathF.Abs(sent.MoveX) > 0.05f || MathF.Abs(sent.MoveY) > 0.05f;
            if (!moves) { stood++; continue; }
            strafed++;
            Assert.True(MathF.Abs(sent.MoveX) >= 0.5f, "A/D, not W/S");
            held ??= sent.Yaw;
            Assert.Equal(held.Value, sent.Yaw, 5);
            world.Me = world.Me with { Position = world.Me.Position + new Vector3(sent.MoveX * Walk * Dt, 0, 0) };
        }
        output.WriteLine($"stood {stood} ticks (grace), strafed {strafed}");
        Assert.InRange(stood, 1, (int)(BotBusyRules.Grace / Dt) + 1);
        var (old, oldWorld, _) = Brain("--bot-old-busy");
        Assert.False(old.BusyMovesOn);
        for (int k = 0; k < 60; k++)
        {
            oldWorld.ConnectedFor = k * Dt;
            var sent = old.BotBusyPass(new PlayerInput((uint)k, 0f, 0f, 1f, InputButtons.None, 0f));
            Assert.Equal(0f, sent.MoveX); Assert.Equal(0f, sent.MoveY);
        }
        Assert.False(Brain("--bot-old-busy-moves").Brain.BusyMovesOn);
    }

    [Fact]
    public void Melee_a_roll_and_a_braced_bot_are_never_strafed_and_a_braced_bot_watches_a_threat()
    {
        var (brain, world, _) = Brain();
        for (int k = 0; k < 30; k++)
        {
            world.ConnectedFor = k * Dt;
            world.Me = world.Me with { MeleeStep = 1 };
            var sent = brain.BotBusyPass(new PlayerInput((uint)k, 0f, 0f, 1f, InputButtons.None, 0f));
            Assert.Equal(0f, sent.MoveX);
        }
        world.Me = world.Me with { MeleeStep = 0, EvadeTicks = 5 };
        for (int k = 30; k < 60; k++) { world.ConnectedFor = k * Dt; Assert.Equal(0f, brain.BotBusyPass(new PlayerInput((uint)k, 0f, 0f, 1f, InputButtons.None, 0f)).MoveX); }
        // Braced with nothing in sight: no move (the stance holds it), the view on the chosen facing even when the walk under it wants to go elsewhere.
        world.Me = world.Me with { EvadeTicks = 0, Brace = BracePhase.Braced };
        for (int k = 60; k < 90; k++)
        {
            world.ConnectedFor = k * Dt;
            var sent = brain.BotBusyPass(new PlayerInput((uint)k, 0.4f, 1f, 2f, InputButtons.Sprint, 0f));
            Assert.Equal(0f, sent.MoveX); Assert.Equal(0f, sent.MoveY);
            Assert.Equal(0, (int)(sent.Buttons & InputButtons.Sprint));
        }
    }

    [Fact]
    public void The_turning_circle_no_longer_stands_two_seconds_in_ten()
    {
        // The duel world has no collision: the strategy has nothing and the old circle runs (10 s: run 5 s, sprint 3 s, stand 2 s). The busy pass strafes its stand.
        static int StillTicks(params string[] args)
        {
            var (brain, world, c) = Brain(args);
            int still = 0;
            for (int k = 0; k < 600; k++)
            {
                var sent = Tick(brain, world, c, k);
                if (MathF.Abs(sent.MoveX) < 0.05f && MathF.Abs(sent.MoveY) < 0.05f) still++;
            }
            return still;
        }
        int busy = StillTicks(), old = StillTicks("--bot-old-busy");
        output.WriteLine($"still ticks in 20 s: busy {busy}, --bot-old-busy {old}");
        Assert.InRange(old, 100, 140);                                 // 2 s of every 10
        Assert.True(busy <= 2 * (int)(BotBusyRules.Grace / Dt) + 4);   // only the grace at each stand's start
    }

    /// <summary>A heavy bolter braced from the start of a fight of <paramref name="fightTicks"/> ticks, then its target dies: the ticks from the brace's start to its Reload press that leaves it.</summary>
    static int BraceLasts(int fightTicks, params string[] args)
    {
        var c = CancelGateTests.Plays(Faithful, CancelData.Shipped);
        var world = DuelWorld.Make(c, Devastator, 30f);
        var brain = new ClassicBotBrain(world, new BotArgs(args), new ClassicBotOptions(), BotLog.None)
            { ProfileOverride = BotProfiles.For("anchor", "heavy"), IdleOverride = true, BusyOverride = true };
        int k = 0;
        for (; k < 30; k++) Tick(brain, world, c, k);   // not braced yet
        int braced = k;
        for (; k < braced + 600; k++)
        {
            if (k == braced + fightTicks) world.Enemy = world.Enemy with { Alive = false, Health = 0f };
            world.Me = world.Me with { Brace = BracePhase.Braced, ReloadHeld = false };   // held in the stance (the synthetic kit has no brace weapon of its own)
            var sent = Tick(brain, world, c, k);
            if (k > braced + fightTicks && (sent.Buttons & InputButtons.Reload) != 0) return k - braced;
        }
        return int.MaxValue;
    }

    [Fact]
    public void A_heavy_bolter_that_braces_stays_braced_at_least_5_s()
    {
        int shortFight = BraceLasts(30), longFight = BraceLasts(240), old = BraceLasts(30, "--bot-old-busy"), part = BraceLasts(30, "--bot-old-brace-hold");
        output.WriteLine($"brace lasted {shortFight} ticks after a 1 s fight, {longFight} after an 8 s fight; --bot-old-busy {old}, --bot-old-brace-hold {part}");
        Assert.InRange(shortFight, (int)(BotBusyRules.BraceMin / Dt), (int)(BotBusyRules.BraceMin / Dt) + 3);   // 5 s, not 1 s after the target
        Assert.InRange(longFight, 240 + 27, 240 + 35);                                                       // past 5 s: 1 s after its last target, as before
        Assert.InRange(old, 30 + 27, 30 + 35);
        Assert.InRange(part, 30 + 27, 30 + 35);
    }

    [Fact]
    public void A_capper_strafes_inside_its_point_facing_one_way()
    {
        var (brain, world, _) = Brain();
        var goal = new ControlPointInfo("A", new Vector3(0, 0, 0), 5f, 2f);
        float inside = goal.Radius * 0.6f;
        world.Me = world.Me with { Position = new Vector3(0.5f, 0.3f, 0f) };
        float? face = null;
        float minX = float.MaxValue, maxX = float.MinValue;
        for (int k = 0; k < 450; k++)
        {
            world.ConnectedFor = k * Dt;
            var sent = brain.BotBusyCapperInput(world.Me, (uint)k, 0, goal, new Vector3(0.5f, 0.3f, 0f));
            face ??= sent.Yaw;
            Assert.Equal(face.Value, sent.Yaw, 5);
            Assert.True(MathF.Abs(sent.MoveX) > 0.05f || MathF.Abs(sent.MoveY) > 0.05f, $"tick {k}: stands");
            var ahead = new Vector2(-MathF.Sin(sent.Yaw), MathF.Cos(sent.Yaw));
            var right = new Vector2(ahead.Y, -ahead.X);
            var v = (right * sent.MoveX + ahead * sent.MoveY) * Walk * Dt;
            world.Me = world.Me with { Position = world.Me.Position + new Vector3(v.X, v.Y, 0) };
            var p = world.Me.Position;
            Assert.True(new Vector2(p.X, p.Y).Length() <= inside + 0.2f, $"tick {k}: {p} left the point");
            float lat = Vector2.Dot(new Vector2(p.X, p.Y), right);
            minX = MathF.Min(minX, lat); maxX = MathF.Max(maxX, lat);
        }
        output.WriteLine($"capper strafe across {maxX - minX:F2} m inside {inside:F1} m");
        Assert.True(maxX - minX > 1.5f);
    }

    /// <summary>The duel world with two enemies (players 2 and 3) the test moves.</summary>
    sealed class TwoWorld(SimConfig c) : IBotWorldView
    {
        public PlayerState Me, A, B;
        public int PlayerId => 1;
        public PlayerState Predicted => Me;
        public IReadOnlyList<PlayerState> Others => [A, B];
        public double ConnectedFor { get; set; }
        public SimConfig? Config => c;
        public CollisionWorld? Collision => null;
        public bool BlocksSight { get; set; }
        public bool SightBlocked(Vector3 from, Vector3 to) => BlocksSight;
        public MatchView Match => new(MatchState.Playing, Team.None, 1000, 0, 0);
        public IReadOnlyList<ControlPointView> Points => [];
        public SeizeGroundInfo? SeizeLayout => null;
        public bool SeizeGround => false;
        public string MapName => "";
        public TimeSpan CurrentInterpolationDelay => TimeSpan.Zero;
        public IEnumerable<ProjectileView> NewestProjectiles() => [];
        public IReadOnlyList<ProjectileView> Projectiles() => [];
        public float Yaw { get; set; }
        public float Pitch { get; set; }
        public float GrenadesOutFor => 0f;
        public int OwnShotsFired => 0;
        public ContentExtras MatchExtras => c.Extras;
        public StimSpec? StimOf(PlayerState s) => null;
        public BotWork Work { get; } = new();
    }

    [Fact]
    public void A_flat_ground_bot_loses_and_reacquires_its_enemy_as_smoke_blocks_and_clears_sight()
    {
        var c = Faithful with { Extras = ContentExtras.All };
        var w = new TwoWorld(c)
        {
            Me = Fresh(c, Tactical, WeaponSlot.Ranged) with { Team = Team.SpaceMarines },
            A = Fresh(c, Tactical, WeaponSlot.Ranged) with { PlayerId = 2, Team = Team.Chaos, Position = new Vector3(0f, 500f, 0f) },
            B = Fresh(c, Tactical, WeaponSlot.Ranged) with { PlayerId = 3, Team = Team.SpaceMarines, Position = new Vector3(0f, 5f, 0f) },
        };
        var brain = new ClassicBotBrain(w, new BotArgs([]), new ClassicBotOptions(), BotLog.None) { BusyOverride = true };
        Assert.Null(w.Collision);
        Assert.Equal(2, brain.BotFightTarget(w.Me, out _)?.PlayerId);
        w.BlocksSight = true;
        Assert.Null(brain.BotFightTarget(w.Me, out _));
        w.BlocksSight = false;
        Assert.Equal(2, brain.BotFightTarget(w.Me, out _)?.PlayerId);
    }

    /// <summary>Picks per tick over 300 ticks with two enemies at about the same distance (20 and 20.5 m, swapping each tick) on either side: target changes.</summary>
    static (int Changes, int Last) TargetChanges(Func<int, float>? bClose, params string[] args)
    {
        var c = CancelGateTests.Plays(Faithful, CancelData.Shipped);
        var w = new TwoWorld(c) { Me = Fresh(c, Tactical, WeaponSlot.Ranged) with { Team = Team.SpaceMarines } };
        var brain = new ClassicBotBrain(w, new BotArgs(args), new ClassicBotOptions(), BotLog.None) { BusyOverride = true };
        int changes = 0, last = -1;
        for (int k = 0; k < 300; k++)
        {
            w.ConnectedFor = k * Dt;
            float da = k % 2 == 0 ? 20f : 20.5f, db = bClose?.Invoke(k) ?? (k % 2 == 0 ? 20.5f : 20f);
            w.A = Fresh(c, Tactical, WeaponSlot.Ranged) with { PlayerId = 2, Team = Team.Chaos, Position = new Vector3(-da * 0.7f, da * 0.7f, 0) };
            w.B = Fresh(c, Tactical, WeaponSlot.Ranged) with { PlayerId = 3, Team = Team.Chaos, Position = new Vector3(db * 0.7f, db * 0.7f, 0) };
            var t = brain.BotFightTarget(w.Me, out _);
            Assert.NotNull(t);
            if (last >= 0 && t!.Value.PlayerId != last) changes++;
            last = t!.Value.PlayerId;
        }
        return (changes, last);
    }

    [Fact]
    public void The_fight_keeps_its_target_against_one_at_the_same_distance_and_takes_a_much_nearer_one()
    {
        var busy = TargetChanges(null);
        var old = TargetChanges(null, "--bot-old-busy");
        var part = TargetChanges(null, "--bot-old-target");
        output.WriteLine($"target changes in 10 s: busy {busy.Changes}, --bot-old-busy {old.Changes}, --bot-old-target {part.Changes}");
        Assert.Equal(0, busy.Changes);
        Assert.True(old.Changes > 250);
        Assert.True(part.Changes > 250);
        // The second enemy closes to 10 m (under 0.6 of 20): it takes over once, and is kept.
        var closer = TargetChanges(k => k < 150 ? 25f : 10f);
        Assert.Equal(1, closer.Changes);
        Assert.Equal(3, closer.Last);
    }
}
