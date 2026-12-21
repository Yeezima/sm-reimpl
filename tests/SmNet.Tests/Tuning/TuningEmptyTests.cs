using System.Diagnostics;
using System.Numerics;
using SmSim;
using Xunit.Abstractions;

namespace SmNet.Tests;

/// <summary>
/// tuning-panel M1-T1 (brief tuning-panel v1, evidence EMPTY): an empty tuning set changes nothing. <see cref="TuningApply.Apply"/> returns the very config it was given, no config hash
/// moves, a world swapped to an empty set (or back to it) plays every tick exactly as a world never touched, and Musou Mode and Warfront never take a set. Synthetic configs only.
/// The install pins (<c>ConfigHashPinTests</c>), the synthetic pins (<c>MusouIsolationTests</c>, <c>ContentProfileTests</c>, <c>HostRulesTests</c>, <c>OrkSimTests</c>) and the Musou golden replay
/// (<c>MusouIsolationTests</c>) run in the same filter and must hold unchanged.
/// </summary>
public class TuningEmptyTests(ITestOutputHelper output)
{
    internal static readonly WeaponSpec Rifle = new("test_rifle", WeaponSlot.Ranged, TriggerKind.FullAuto, 12f, 0.1f, 30, 300, 1f, 250f, 250f, 250f, 1f, 1f, 1f, 1f, 1f);

    /// <summary>Two riflemen with a knife combo, low armour and quick regeneration, so a random play hits, breaks armour, regenerates and dies.</summary>
    internal static readonly SimConfig Duel = new()
    {
        Weapons = [Rifle], Classes = [new ClassLoadout("test", 0, -1, SimConfig.PlaceholderMeleeSteps) { PrimaryChoices = [0] }],
        HealthMax = 100f, ShieldMax = 40f, HealthRegenDelay = 2f, HealthRegenRate = 20f, ShieldRegenDelay = 1.5f, ShieldRegenRate = 30f, RespawnTime = 1f,
    };

    static IEnumerable<SimConfig> Configs() =>
    [
        new SimConfig(), Duel, MeleeCancelTests.Pack, MeleeCancelTests.Heavy,
        Duel with { Extras = ContentExtras.All }, Duel with { Extras = ContentExtras.Musou }, Duel with { Extras = ContentProfiles.WarfrontProfile },
        RuleSet.Apply(Duel, RuleSet.Default.With(RuleId.RespawnTime, 100).With(RuleId.ArmourMax, 50)),
    ];

    [Fact]
    public void An_empty_set_returns_the_same_config_instance()
    {
        foreach (var c in Configs())
        {
            Assert.Same(c, TuningApply.Apply(c, TuningSet.Empty));
            Assert.Same(c, TuningApply.ApplyDefault(c, TuningSet.Empty));
            var r = TuningApply.Resolve(c, TuningSet.Empty);
            Assert.Same(c, r.Config);
            Assert.True(r.Applied.IsEmpty);
            Assert.Empty(r.Refused);
        }
    }

    [Fact]
    public void A_set_whose_every_entry_equals_the_config_applies_nothing_and_returns_the_same_instance()
    {
        var row = TuneCatalog.Default.Find("body/marine/health_max")!;
        var same = TuningSet.Empty.With(new TuneEntry(row.Id, TuneEntry.GlobalTarget, TuneEntry.BaseVariant, Duel.HealthMax));
        var r = TuningApply.Resolve(Duel, same);
        Assert.Same(Duel, r.Config);
        Assert.True(r.Applied.IsEmpty);   // dropped: equal to the build default
        Assert.Empty(r.Refused);
    }

    [Fact]
    public void No_config_hash_moves_with_the_tuning_scaffold()
    {
        // the same pins MusouIsolationTests and OrkSimTests hold (synthetic, no install)
        Assert.Equal(0x08270266E990517BUL, new SimConfig().Hash());
        Assert.Equal(0x3223121D2CF06FAEUL, (new SimConfig() with { Extras = ContentExtras.All }).Hash());   // melee-1221 M1: the MeleeOverhaul flag (was 0x9162B9EEB4423AA4)
        Assert.True(new SimConfig().TuningDefault.IsEmpty);
        Assert.Equal(TuneConstants.Default, new SimConfig().Tunables);
        // an explicitly empty default and fresh constants are the same config
        var c = new SimConfig() with { TuningDefault = TuningSet.Empty, Tunables = new TuneConstants() };
        Assert.Equal(new SimConfig(), c);
        Assert.Equal(0x08270266E990517BUL, c.Hash());
    }

    [Fact]
    public void A_non_empty_default_moves_the_hash_and_a_live_set_is_not_recorded()
    {
        var row = TuneCatalog.Default.Find("body/marine/armour_regen_delay")!;
        var set = TuningSet.Empty.With(new TuneEntry(row.Id, TuneEntry.GlobalTarget, TuneEntry.BaseVariant, 3f));
        var live = TuningApply.Apply(Duel, set);
        Assert.True(live.TuningDefault.IsEmpty);              // a live edit is not a default
        var promoted = TuningApply.ApplyDefault(Duel, set);
        Assert.Equal(set, promoted.TuningDefault);
        Assert.Equal(3f, promoted.ShieldRegenDelay);
        Assert.NotEqual(live.Hash(), promoted.Hash());        // the "tuning" line: a build with a promoted default meets only builds with the same one
        Assert.NotEqual(Duel.Hash(), live.Hash());
    }

    [Fact]
    public void Musou_Mode_and_Warfront_never_take_a_set()
    {
        var row = TuneCatalog.Default.Find("body/marine/health_max")!;
        var set = TuningSet.Empty.With(new TuneEntry(row.Id, TuneEntry.GlobalTarget, TuneEntry.BaseVariant, 250f));
        foreach (var c in new[] { Duel with { Extras = ContentExtras.Musou }, Duel with { Extras = ContentProfiles.WarfrontProfile } })
        {
            Assert.False(TuningApply.Allowed(c));
            var r = TuningApply.Resolve(c, set);
            Assert.Same(c, r.Config);
            Assert.True(r.Applied.IsEmpty);
            Assert.Equal(TuneRefusal.NotInThisMode, Assert.Single(r.Refused).Reason);
            Assert.Same(c, TuningApply.ApplyDefault(c, set));
        }
        Assert.True(TuningApply.Allowed(Duel));
        Assert.True(TuningApply.Allowed(Duel with { Extras = ContentExtras.All }));
    }

    // ---- the world swap ----

    static World NewWorld(SimConfig c)
    {
        var w = new World(c, null, [new SpawnPoint(Vector3.Zero, 0f), new SpawnPoint(new Vector3(0, 3, 0), MathF.PI)]);
        w.Spawn(1);
        w.Spawn(2);
        return w;
    }

    /// <summary>A seeded random play of two players facing each other: shots, melee, movement, deaths and respawns.</summary>
    static List<PlayerState[]> Play(World w, int seed, int ticks, Action<World, int>? between = null)
    {
        var rng = new Random(seed);
        var frames = new List<PlayerState[]>(ticks);
        var held = new Dictionary<int, (InputButtons B, float X, float Y)>();
        for (int t = 0; t < ticks; t++)
        {
            between?.Invoke(w, t);
            foreach (int id in new[] { 1, 2 })
                if (!held.ContainsKey(id) || rng.Next(4) == 0)
                {
                    var b = InputButtons.None;
                    foreach (var k in new[] { InputButtons.Fire, InputButtons.Melee, InputButtons.Sprint, InputButtons.Reload, InputButtons.Aim })
                        if (rng.Next(3) == 0) b |= k;
                    held[id] = (b, rng.Next(3) - 1, rng.Next(3) - 1);
                }
            w.Step(id =>
            {
                var (b, x, y) = held[id];
                var p = w.Players[id];
                var other = w.Players[id == 1 ? 2 : 1];
                var d = other.Position - p.Position;
                float yaw = d.LengthSquared() > 1e-6f ? MathF.Atan2(-d.X, d.Y) : p.Yaw;
                return new PlayerInput(w.Tick, x, y, yaw, b);
            });
            frames.Add([w.Players[1], w.Players[2]]);
        }
        return frames;
    }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)]
    public void A_world_swapped_to_empty_and_default_equal_sets_plays_exactly_as_an_untouched_world(int seed)
    {
        const int Ticks = 1200;
        var plain = Play(NewWorld(Duel), seed, Ticks);
        Assert.Contains(plain, f => f.Any(p => p.Shield < Duel.ShieldMax));   // the play exercises the armour
        var row = TuneCatalog.Default.Find("body/marine/health_regen_rate")!;
        var defaultEqual = TuningSet.Empty.With(new TuneEntry(row.Id, TuneEntry.GlobalTarget, TuneEntry.BaseVariant, Duel.HealthRegenRate));
        var swapped = NewWorld(Duel);
        var again = Play(swapped, seed, Ticks, (w, t) =>
        {
            if (t % 37 == 0) w.DevSetTuning(TuningSet.Empty);
            if (t % 53 == 0) w.DevSetTuning(defaultEqual);
            Assert.Same(Duel, w.Config);
        });
        Assert.Same(Duel, swapped.JoinConfig);
        Assert.True(swapped.LiveTuning.IsEmpty);
        Assert.Equal(plain.Count, again.Count);
        for (int i = 0; i < plain.Count; i++) Assert.Equal(plain[i], again[i]);
    }

    [Fact]
    public void A_reset_after_an_edit_gives_the_join_config_back_by_reference()
    {
        var w = NewWorld(Duel);
        var row = TuneCatalog.Default.Find("body/marine/health_max")!;
        var r = w.DevSetTuning(TuningSet.Empty.With(new TuneEntry(row.Id, TuneEntry.GlobalTarget, TuneEntry.BaseVariant, 180f)));
        Assert.NotSame(Duel, w.Config);
        Assert.Equal(180f, w.Config.HealthMax);
        Assert.Same(Duel, w.JoinConfig);
        Assert.Equal(Duel.Hash(), w.JoinConfig.Hash());      // the handshake hash stays the join config's
        Assert.Single(r.Applied.Entries);
        w.DevSetTuning(w.LiveTuning.ResetAll());
        Assert.Same(Duel, w.Config);
    }

    [Fact]
    public void One_tick_after_a_swap_costs_about_what_a_normal_tick_does()
    {
        // the per-instance caches (hash, class bodies, flight volumes) rebuild for the new instance on first use; measured, not asserted (timing is machine-dependent)
        var w = NewWorld(MeleeCancelTests.Pack with { Weapons = [Rifle], Classes = [MeleeCancelTests.Pack.Classes[0] with { Primary = 0, PrimaryChoices = [0] }] });
        var row = TuneCatalog.Default.Find("body/marine/armour_max")!;
        var input = (Func<int, PlayerInput>)(id => new PlayerInput(w.Tick, 0f, 1f, 0f, InputButtons.None));
        for (int i = 0; i < 300; i++) w.Step(input);
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 300; i++) w.Step(input);
        double normal = sw.Elapsed.TotalMilliseconds / 300;
        double worst = 0;
        for (int k = 0; k < 20; k++)
        {
            w.DevSetTuning(TuningSet.Empty.With(new TuneEntry(row.Id, TuneEntry.GlobalTarget, TuneEntry.BaseVariant, 50f + k)));
            sw.Restart();
            w.Step(input);
            worst = Math.Max(worst, sw.Elapsed.TotalMilliseconds);
        }
        output.WriteLine($"normal tick {normal:0.000} ms; worst first tick after a swap {worst:0.000} ms (20 swaps, 2 players)");
        Assert.True(worst < 1000, "a tick after a swap took longer than a second");
    }
}
