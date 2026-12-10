using System.Numerics;
using SmBots;
using SmContent;
using SmSim;
using Xunit.Abstractions;
using static SmNet.Tests.BotMeleeComboTests;
using static SmNet.Tests.Extras.FirstShot.MoveFireKit;

namespace SmNet.Tests;

/// <summary>
/// Bot rollback R2c (lead 48 rulings on R2a, 2026-12-06): supply runs to Classic PvP death drops (<see cref="BotSupplyRules"/>, <c>ClassicBotBrain.SupplyRun.cs</c>), overwhelmed from
/// two directions (<see cref="BotProfileRules.Crossfire"/>) and the hammer's hop-swing (<c>ClassicBotBrain.HopSwing.cs</c>). Synthetic configs only; no install data.
/// </summary>
public class BotSupplyRunTests(ITestOutputHelper output)
{
    static readonly SimConfig C = PickupTests.Config;
    const float Dt = 1f / 30f;

    static PlayerState Fresh(int equipment = 0) =>
        Combat.Respawned(Loadouts.Choose(C, new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true) { Class = 0, Team = Team.SpaceMarines }, -1, -1, -1, equipment), C);

    // ---- the rules ----

    [Fact]
    public void A_drop_is_useful_only_for_a_low_weapon_it_refills_or_an_empty_equipment()
    {
        var full = Fresh();
        Assert.False(BotSupplyRules.Useful(C, full, PickupTests.Drops.Types[0]));
        Assert.False(BotSupplyRules.Useful(C, full, PickupTests.Drops.Types[1]));
        var low = full with { Reserve = 100 };   // 100 of 270: under half
        Assert.True(BotSupplyRules.Useful(C, low, PickupTests.Drops.Types[0]));
        Assert.False(BotSupplyRules.Useful(C, low, PickupTests.Drops.Types[1]));   // the grenade drop refills no weapon
        Assert.False(BotSupplyRules.Useful(C, full with { Reserve = 140 }, PickupTests.Drops.Types[0]));   // just over half
        var empty = full with { Grenades = 0 };
        Assert.True(BotSupplyRules.Useful(C, empty, PickupTests.Drops.Types[1]));
        Assert.False(BotSupplyRules.Useful(C, full with { Grenades = 1 }, PickupTests.Drops.Types[1]));   // not out yet
        Assert.False(BotSupplyRules.Useful(C, low with { Health = 0f, Alive = false }, PickupTests.Drops.Types[0]));
    }

    [Fact]
    public void A_drop_is_taken_only_when_the_walk_ends_before_its_lifetime()
    {
        // 25 s drop, 5 m/s: 20 m takes 5.6 s with the detour, plus 3 s to spare.
        Assert.True(BotSupplyRules.InTime(20f, 5f, 0, 25f));
        Assert.True(BotSupplyRules.InTime(20f, 5f, 16, 25f));
        Assert.False(BotSupplyRules.InTime(20f, 5f, 17, 25f));
        Assert.False(BotSupplyRules.InTime(1f, 0f, 0, 25f));
        // The draw is deterministic per bot and drop, and the weights 0 and 1 are never and always.
        Assert.Equal(BotSupplyRules.Takes(3, 17, 0.5f), BotSupplyRules.Takes(3, 17, 0.5f));
        Assert.False(BotSupplyRules.Takes(3, 17, 0f));
        Assert.True(BotSupplyRules.Takes(3, 17, 1f));
        int taken = Enumerable.Range(1, 1000).Count(id => BotSupplyRules.Takes(5, id, 0.6f));
        Assert.InRange(taken, 540, 660);
        // Every preset has a weight, heavies the most.
        Assert.All(BotProfiles.Presets, p => Assert.InRange(p.SupplyRun, 0.1f, 1f));
        Assert.True(BotProfiles.For("anchor", "heavy").SupplyRun > BotProfiles.For("duelist", "assault").SupplyRun);
    }

    [Fact]
    public void Two_seen_enemies_more_than_60_degrees_apart_are_a_crossfire()
    {
        float Deg(float d) => d * MathF.PI / 180f;
        Assert.True(BotProfileRules.Crossfire([Deg(0f), Deg(90f)]));
        Assert.False(BotProfileRules.Crossfire([Deg(0f), Deg(30f)]));
        Assert.False(BotProfileRules.Crossfire([Deg(350f), Deg(20f)]));   // 30 degrees across the wrap
        Assert.True(BotProfileRules.Crossfire([Deg(170f), Deg(-170f), Deg(80f)]));
        Assert.False(BotProfileRules.Crossfire([Deg(10f)]));
        Assert.False(BotProfileRules.Crossfire([]));
    }

    // ---- the brain ----

    /// <summary>A flat world without collision: the bot alone (no enemy in sight) and the drops the test lays.</summary>
    sealed class DropWorld(SimConfig c) : IBotWorldView
    {
        public PlayerState Me;
        public List<SmNet.PickupView> Drops = [];
        public int PlayerId => 1;
        public PlayerState Predicted => Me;
        public IReadOnlyList<PlayerState> Others => [];
        public double ConnectedFor { get; set; }
        public SimConfig? Config => c;
        public CollisionWorld? Collision => null;
        public SmNet.MatchView Match => new(MatchState.Playing, Team.None, 1000, 0, 0);
        public IReadOnlyList<SmNet.ControlPointView> Points => [];
        public SmNet.SeizeGroundInfo? SeizeLayout => null;
        public bool SeizeGround => false;
        public string MapName => "";
        public TimeSpan CurrentInterpolationDelay => TimeSpan.Zero;
        public IEnumerable<SmNet.ProjectileView> NewestProjectiles() => [];
        public IReadOnlyList<SmNet.ProjectileView> Projectiles() => [];
        public float Yaw { get; set; }
        public float Pitch { get; set; }
        public float GrenadesOutFor => 0f;
        public int OwnShotsFired => 0;
        public ContentExtras MatchExtras => c.Extras;
        public StimSpec? StimOf(PlayerState s) => null;
        public BotWork Work { get; } = new();
        public IReadOnlyList<SmNet.PickupView> Pickups => Drops;
    }

    /// <summary>Runs the bot for up to <paramref name="ticks"/> ticks; returns the tick it collected the drop (the drop then goes, as the server would remove it), else -1.</summary>
    static int Run(DropWorld world, ClassicBotBrain brain, int ticks, out int interacts)
    {
        interacts = 0;
        for (int k = 0; k < ticks; k++)
        {
            world.ConnectedFor = k * Dt;
            var sent = brain.Hold(brain.Step((uint)k));
            if ((sent.Buttons & InputButtons.Interact) != 0)
            {
                interacts++;
                if (world.Drops.FirstOrDefault(d => Pickups.InReach(C.Pickups!.Types[d.Type], d.Position, world.Me.Position)) is { Id: > 0 } got)
                {
                    world.Me = Pickups.Collect(C, world.Me, C.Pickups!.Types[got.Type]).State;
                    world.Drops.Remove(got);
                    return k;
                }
            }
            world.Me = Combat.StepPlayer(world.Me, sent, C, out _);
        }
        return -1;
    }

    static ClassicBotBrain Brain(DropWorld w, float chance = 1f, params string[] args) =>
        new(w, new BotArgs(args), new ClassicBotOptions(), BotLog.None) { ProfileOverride = BotProfiles.Tactical with { SupplyRun = chance } };

    [Fact]
    public void A_bot_low_on_ammunition_walks_to_a_nearby_drop_and_collects_it()
    {
        var world = new DropWorld(C) { Me = Fresh() with { Reserve = 60 } };
        world.Drops.Add(new SmNet.PickupView(7, 0, new Vector3(4f, 12f, 0f)));
        var brain = Brain(world);
        int at = Run(world, brain, 300, out int presses);
        output.WriteLine($"collected on tick {at} ({at * Dt:F1} s), reserve now {world.Me.Reserve}, presses {presses}");
        Assert.InRange(at, 1, 299);
        Assert.Equal(120, world.Me.Reserve);
    }

    [Theory]
    [InlineData("full")]
    [InlineData("far")]
    [InlineData("old")]
    [InlineData("chance")]
    [InlineData("switch")]
    [InlineData("profiles")]
    [InlineData("nopickups")]
    public void No_supply_run_when_nothing_is_short_the_drop_is_far_or_old_the_draw_says_no_or_a_switch_is_given(string why)
    {
        var me = Fresh() with { Reserve = why == "full" ? 270 : 60 };
        var world = new DropWorld(C) { Me = me };
        var at = why == "far" ? new Vector3(0f, 45f, 0f) : new Vector3(0f, 10f, 0f);
        world.Drops.Add(new SmNet.PickupView(9, 0, at));
        string[] args = why switch { "switch" => ["--bot-old-supply"], "profiles" => ["--bot-old-profiles"], "nopickups" => ["--no-pickups"], _ => [] };
        var brain = Brain(world, why == "chance" ? 0f : 1f, args);
        if (why == "old")
        {
            // Seen for 21 s already (out of reach, beyond 25 m), then within 10 m: 10 m at the run speed with the detour and the margin no longer fits the 4 s left.
            world.Drops[0] = world.Drops[0] with { Position = new Vector3(0f, 40f, 0f) };
            for (int k = 0; k < 630; k++) { world.ConnectedFor = k * Dt; brain.Step((uint)k); }
            world.Drops[0] = world.Drops[0] with { Position = new Vector3(0f, 10f, 0f) };
            world.Me = me;
            for (int k = 630; k < 700; k++) { world.ConnectedFor = k * Dt; brain.Step((uint)k); }
            Assert.DoesNotContain("supply run", brain.Note);
            return;
        }
        int got = Run(world, brain, 300, out int presses);
        output.WriteLine($"{why}: collected {got}, presses {presses}, note {brain.Note}");
        Assert.Equal(-1, got);
        Assert.Equal(0, presses);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_drop_the_world_does_not_hand_over_is_given_up_after_2_s_instead_of_standing_on_it(bool oldMoves)
    {
        // bot-busy-1210: the drop stays (the server refuses it), so the presses never collect; the bot leaves it after BotBusyRules.PickupGiveUp s (--bot-old-busy-moves: keeps pressing).
        var world = new DropWorld(C) { Me = Fresh() with { Reserve = 60 } };
        world.Drops.Add(new SmNet.PickupView(11, 0, new Vector3(0f, 6f, 0f)));
        var brain = new ClassicBotBrain(world, new BotArgs(oldMoves ? ["--bot-old-busy-moves"] : []), new ClassicBotOptions(), BotLog.None)
            { ProfileOverride = BotProfiles.Tactical with { SupplyRun = 1f }, BusyOverride = true };
        int firstPress = -1, lastPress = -1;
        for (int k = 0; k < 450; k++)
        {
            world.ConnectedFor = k * Dt;
            var sent = brain.Hold(brain.Step((uint)k));
            if ((sent.Buttons & InputButtons.Interact) != 0) { if (firstPress < 0) firstPress = k; lastPress = k; }
            world.Me = Combat.StepPlayer(world.Me, sent, C, out _);
        }
        output.WriteLine($"old moves {oldMoves}: presses from {firstPress * Dt:F1} s to {lastPress * Dt:F1} s, note '{brain.Note}'");
        Assert.True(firstPress > 0, "it reached the drop and pressed");
        if (oldMoves) Assert.True(lastPress >= 440, "the old brain keeps pressing");
        else
        {
            Assert.InRange((lastPress - firstPress) * Dt, BotBusyRules.PickupGiveUp - 0.2, BotBusyRules.PickupGiveUp + 0.2);
            Assert.DoesNotContain("picking up", brain.Note);
        }
    }

    // ---- the hammer's hop-swing ----

    [Fact]
    public void A_hop_swing_weapon_bot_hops_the_last_metres_and_swings_in_the_hop()
    {
        static SimConfig Hammer(bool hopSwing)
        {
            var c = CancelGateTests.Plays(Faithful, CancelData.Shipped);
            var cls = c.Classes[AssaultBolt];
            return c with { Classes = [.. c.Classes.Select((k, i) => i == AssaultBolt ? cls with { Melee = [cls.Melee[0] with { HopSwing = hopSwing }, .. cls.Melee.Skip(1)] } : k)] };
        }
        (int Swings, int HopSwings, bool SwungInHop) Duel(SimConfig c, params string[] args)
        {
            var world = DuelWorld.Make(c, AssaultBolt, 5.5f);
            var brain = new ClassicBotBrain(world, new BotArgs(args), new ClassicBotOptions(), BotLog.None) { ProfileOverride = BotProfiles.For("crusher", "assault") };
            int swings = 0;
            bool inHop = false;
            for (int k = 0; k < 90; k++)
            {
                var before = world.Me;
                Tick(brain, world, c, k);
                world.Enemy = world.Enemy with { Position = new Vector3(0f, 5.5f, 0f) };   // the target stands still
                if (world.Me.MeleeStep == 1 && before.MeleeStep == 0) { swings++; inHop |= Evade.Evading(before); }
            }
            return (swings, brain.HopSwings, inHop);
        }
        var on = Duel(Hammer(true));
        var off = Duel(Hammer(false));
        var old = Duel(Hammer(true), "--bot-old-profiles");
        output.WriteLine($"hop-swing weapon: swings {on.Swings}, hop-swings {on.HopSwings}, swung in a hop {on.SwungInHop}; other weapon: hop-swings {off.HopSwings}; --bot-old-profiles: {old.HopSwings}");
        Assert.True(on.HopSwings >= 1);
        Assert.True(on.SwungInHop, "the first swing should start inside the hop");
        Assert.Equal(0, off.HopSwings);
        Assert.Equal(0, old.HopSwings);
    }
}
