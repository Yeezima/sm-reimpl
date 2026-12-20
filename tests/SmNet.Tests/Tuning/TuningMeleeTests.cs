using System.Numerics;
using SmNet;
using SmServer;
using SmSim;
using Xunit.Abstractions;

namespace SmNet.Tests;

/// <summary>
/// tuning-panel M3a (plan m3-architect.md, task M3a; evidence EMPTY, APPLY, PRED): the Melee &amp; actions tab. The six melee constants become config fields whose defaults are the old constants
/// (every hash pin unchanged); each reader takes the config (kick push, stomp release, the hop's cut of the melee wait, the hop cancel's carry, the ledge hop's ease). A strike edit reaches every
/// class's choice of that wargear, the class default fields where that choice is the default, and every perk copy that did not change the field; twins are written together; relations and wire limits
/// refuse; the world plays an edit at the next swing; a client synced to an edit that moves the player needs no prediction correction. Synthetic configs only: every number here is made up.
/// </summary>
public class TuningMeleeTests(ITestOutputHelper output)
{
    const ushort G = TuneEntry.GlobalTarget;
    const byte B = TuneEntry.BaseVariant;
    static TuneRow Row(string key) => TuneCatalog.Default.Find(key) ?? throw new ArgumentException(key);
    static TuneEntry At(string key, float value, ushort target = G, byte variant = B) => new(Row(key).Id, target, variant, value);

    static readonly ReactionEntry Knock = new(0f, ReactionKind.Interrupt, Backward: 1f, Up: 0.5f, Duration: 0.5f);
    static MeleeStep S(float damage) => new(1.0f, 0.3f, 0.5f, 0.8f, 0.6f, 0.7f, damage, damage / 2f, 2f) { PrimaryReaction = Knock, ShieldDamage = 4f, SecondaryShieldDamage = 2f };

    static readonly MeleeStep StompStep = S(0f) with
    {
        InPlace = true,
        Stomp = new SplashSpec(3f, new DamageSpec(50f, 20f, 1f, 1f, 1f, 1f, false), [new(0f, 1f), new(3f, 0.2f)], false, true, "target_all"),
    };

    static readonly MeleeCombo SwordBase = new("sm_mp_melee_testsword", [S(40f), S(50f)]) { Heavy = [StompStep], Rush = RushTests.Spec };
    /// <summary>The sword with two perk copies: one changes only the heal (follows a damage edit), one the damage (keeps its own).</summary>
    static readonly MeleeCombo Sword = SwordBase with
    {
        Variants =
        [
            new(["perk_heal"], SwordBase with { Steps = [S(40f) with { Heal = 5f }, S(50f)] }),
            new(["perk_damage"], SwordBase with { Steps = [S(60f), S(50f)] }),
        ],
    };
    static readonly MeleeCombo ChaosSword = SwordBase with { Wargear = "csm_mp_melee_testsword" };
    static readonly MeleeCombo Knife = new("sm_mp_melee_testknife", [S(20f)]);

    /// <summary>Class 0 has the sword as its default (first choice), class 1 as its second choice; class 2 is Chaos with the twin.</summary>
    static readonly SimConfig Config = StompUninterruptibleTests.Config with
    {
        Classes =
        [
            new ClassLoadout("tac", 0, 1, Sword.Steps) { MeleeChoices = [Sword, Knife], MeleeHeavy = Sword.Heavy, MeleeRush = Sword.Rush, Side = Team.SpaceMarines },
            new ClassLoadout("asl", 0, 1, Knife.Steps) { MeleeChoices = [Knife, Sword], Side = Team.SpaceMarines },
            new ClassLoadout("chaos", 0, 1, ChaosSword.Steps) { MeleeChoices = [ChaosSword], MeleeHeavy = ChaosSword.Heavy, MeleeRush = ChaosSword.Rush, Side = Team.Chaos },
        ],
        ShieldBodyMultiplier = 1f, BodyMultiplier = 1f, StompRelease = true,
    };

    static int Strike(SimConfig c, string name)
    {
        var names = Row("strike/{target}/damage_primary").TargetNames!(c);
        int i = names.ToList().IndexOf(name);
        Assert.True(i >= 0, $"no strike '{name}' in [{string.Join(", ", names)}]");
        return i;
    }

    static int Combo(SimConfig c, string name)
    {
        var names = Row("charge/{target}/damage_primary").TargetNames!(c);
        int i = names.ToList().IndexOf(name);
        Assert.True(i >= 0, $"no combo '{name}'");
        return i;
    }

    // ---- EMPTY: the constants ----

    [Fact]
    public void The_melee_constants_default_to_the_old_values_and_hash_nothing()
    {
        var m = TuneMeleeConstants.Default;
        Assert.Equal(KickTuning.DefaultPushScale, m.KickPushScale);
        Assert.Equal(StompTuning.DefaultReleaseAt, m.StompReleaseAt);
        Assert.Equal(HopTuning.DefaultLockKeep, m.HopLockKeep);
        Assert.Equal(HopTuning.DefaultLockFloor, m.HopLockFloor);
        Assert.Equal(LedgeHop.DefaultEaseSeconds, m.LedgeHopEase);
        Assert.Equal(MeleeCancel.DefaultHopCarry, m.HopCancelCarry);
        Assert.Equal([0.4f, 1.2f, 0.5f, 0.25f, 0.15f, 0.4f], new[] { m.KickPushScale, m.StompReleaseAt, m.HopLockKeep, m.HopLockFloor, m.LedgeHopEase, m.HopCancelCarry });
        Assert.Equal(new SimConfig().Hash(), (new SimConfig() with { Tunables = new TuneConstants { Melee = new TuneMeleeConstants() } }).Hash());
        Assert.Equal(Config.Hash(), (Config with { Tunables = TuneConstants.Default with { Melee = new TuneMeleeConstants() } }).Hash());
    }

    // ---- the readers take the config ----

    static SimConfig Melee(SimConfig c, Func<TuneMeleeConstants, TuneMeleeConstants> f) => c with { Tunables = c.Tunables with { Melee = f(c.Tunables.Melee) } };

    [Fact]
    public void The_kick_push_reads_the_config()
    {
        var r = new ReactionEntry(0f, ReactionKind.Stun, Backward: 2f, Duration: 1f);
        Assert.Equal(0.8f, KickTuning.WithPush(r, Config).Backward, 4);
        Assert.Equal(0.4f, KickTuning.WithPush(r, Melee(Config, m => m with { KickPushScale = 0.2f })).Backward, 4);   // half the default knockback
        Assert.Equal(2f, KickTuning.WithPush(r, Config with { KickPushCut = false }).Backward);
    }

    [Fact]
    public void The_stomp_release_reads_the_config_and_never_comes_before_the_hit()
    {
        var early = Melee(Config, m => m with { StompReleaseAt = 0.9f });
        Assert.False(StompTuning.Released(StompStep, 0.85f, 1e-4f, early));
        Assert.True(StompTuning.Released(StompStep, 0.9f, 1e-4f, early));
        Assert.False(StompTuning.Released(StompStep, 0.9f, 1e-4f, Config));   // the default 1.2 s
        var beforeHit = Melee(Config, m => m with { StompReleaseAt = 0.1f });
        Assert.False(StompTuning.Released(StompStep, 0.2f, 1e-4f, beforeHit));   // the hit at 0.3 s first
        Assert.True(StompTuning.Released(StompStep, 0.3f, 1e-4f, beforeHit));
        Assert.False(StompTuning.Released(S(10f), 5f, 1e-4f, early));            // not an in-place strike
    }

    [Fact]
    public void The_hop_cut_of_the_melee_wait_reads_keep_and_floor_from_the_config()
    {
        Assert.Equal(0.5f, HopTuning.HopLock(1f, Config), 4);
        Assert.Equal(0.25f, HopTuning.HopLock(0.4f, Config), 4);
        var c = Melee(Config, m => m with { HopLockKeep = 0.25f, HopLockFloor = 0.1f });
        Assert.Equal(0.25f, HopTuning.HopLock(1f, c), 4);
        Assert.Equal(0.1f, HopTuning.HopLock(0.3f, c), 4);   // a quarter is 0.075: the edited floor
        Assert.Equal(0.05f, HopTuning.HopLock(0.05f, c), 4); // under the floor: untouched
    }

    [Fact]
    public void The_ledge_hop_ease_reads_the_config()
    {
        float dt = 1f / 30f;
        Assert.Equal(MathF.Exp(-dt / 0.15f), LedgeHop.Decay(dt, Config), 5);
        Assert.Equal(MathF.Exp(-dt / 0.6f), LedgeHop.Decay(dt, Melee(Config, m => m with { LedgeHopEase = 0.6f })), 5);
    }

    [Fact]
    public void A_hop_cancel_carries_the_edited_share_of_the_hop_speed()
    {
        float Carried(SimConfig c)
        {
            var s = MeleeCancelTests.Step(MeleeCancelTests.Fresh(c), c, InputButtons.Jump, my: 1f);
            s = MeleeCancelTests.Step(s, c, InputButtons.None, my: 1f);
            Assert.True(Evade.Evading(s));
            for (int k = 0; k < 2; k++) s = MeleeCancelTests.Step(s, c, InputButtons.None);
            var hop = new Vector2(s.Velocity.X, s.Velocity.Y).Length();
            var cancel = MeleeCancel.Apply(s, c, meleePress: true, jumpPress: false, null);
            Assert.NotNull(cancel);
            return new Vector2(cancel!.Value.State.Velocity.X, cancel.Value.State.Velocity.Y).Length() / hop;
        }
        var pack = MeleeCancelTests.Pack;
        Assert.Equal(0.4f, Carried(pack), 3);
        Assert.Equal(0.8f, Carried(Melee(pack, m => m with { HopCancelCarry = 0.8f })), 3);
    }

    // ---- APPLY: rows ----

    [Fact]
    public void Every_melee_row_is_in_its_id_range_and_the_constants_and_ease_have_rows_at_their_timing()
    {
        var rows = TuneCatalog.Default.Rows.Where(r => r.Id >= TuneCatalog.MeleeFirstId && r.Id < 900).ToList();
        Assert.True(rows.Count >= 40, $"{rows.Count} melee rows");
        Assert.All(rows, r => Assert.Equal(TuneScope.Classic, r.Scope));
        Assert.All(rows.Where(r => r.Key != "melee/ledge_hop_ease"), r => Assert.Equal(TuneTab.MeleeActions, r.Tab));
        Assert.Equal(TuneTab.Movement, Row("melee/ledge_hop_ease").Tab);
        Assert.Equal(TuneTiming.Live, Row("melee/ledge_hop_ease").Timing);
        foreach (var key in new[] { "melee/kick_push", "melee/stomp_release", "melee/hop_wait_keep", "melee/hop_wait_floor", "melee/hop_carry" })
            Assert.Equal(TuneTiming.NextAction, Row(key).Timing);
        foreach (var key in new[] { "strike/{target}/hit_time", "strike/{target}/duration", "charge/{target}/rush_end",
            "jumpattack/{target}/pound_recovery", "jumpattack/{target}/slash_hit_time", "jumpattack/{target}/slash_clip", "jumpattack/{target}/slash_recovery" })
            Assert.True(Row(key).Advanced, key);
        Assert.False(Row("strike/{target}/damage_primary").Advanced);
        // M3 review P1: the ground pound's delay never acts (Loadouts.JumpPack sets PoundDelay to 0 for everyone): not offered, its id retired
        Assert.Null(TuneCatalog.Default.Find("jumpattack/{target}/pound_delay"));
        Assert.Null(TuneCatalog.Default.Row(790));
        Assert.DoesNotContain(rows, r => r.Key.Contains("combo", StringComparison.Ordinal));   // combo windows stay in the F8 cancel matrix
    }

    [Fact]
    public void The_constants_rows_set_the_config_fields()
    {
        var r = TuningApply.Resolve(Config, TuningSet.FromEntries(
        [
            At("melee/kick_push", 0.2f), At("melee/stomp_release", 0.9f), At("melee/hop_wait_keep", 0.3f), At("melee/hop_wait_floor", 0.1f),
            At("melee/hop_carry", 0.7f), At("melee/ledge_hop_ease", 0.3f),
        ]));
        Assert.Empty(r.Refused);
        var m = r.Config.Tunables.Melee;
        Assert.Equal(new TuneMeleeConstants { KickPushScale = 0.2f, StompReleaseAt = 0.9f, HopLockKeep = 0.3f, HopLockFloor = 0.1f, HopCancelCarry = 0.7f, LedgeHopEase = 0.3f }, m);
        Assert.NotEqual(Config.Hash(), r.Config.Hash());
    }

    [Fact]
    public void A_strike_lists_every_wargear_strike_and_reads_the_first_copy()
    {
        var names = Row("strike/{target}/damage_primary").TargetNames!(Config);
        Assert.Equal(new[]
        {
            "sm_mp_melee_testsword#light1", "sm_mp_melee_testsword#light2", "sm_mp_melee_testsword#heavy1", "sm_mp_melee_testknife#light1",
            "csm_mp_melee_testsword#light1", "csm_mp_melee_testsword#light2", "csm_mp_melee_testsword#heavy1",
        }, names);
        var dmg = Row("strike/{target}/damage_primary");
        Assert.Equal(50f, dmg.Get(Config, Strike(Config, "sm_mp_melee_testsword#light2"), B));
        Assert.Equal(60f, dmg.Get(Config, Strike(Config, "sm_mp_melee_testsword#light1"), 1));   // the perk copy that changed it
        var stomp = Row("strike/{target}/stomp_radius");
        Assert.True(stomp.Applies(Config, Strike(Config, "sm_mp_melee_testsword#heavy1")));
        Assert.False(stomp.Applies(Config, Strike(Config, "sm_mp_melee_testsword#light1")));
        Assert.False(Row("strike/{target}/reach_steer").Applies(Config, Strike(Config, "sm_mp_melee_testsword#light1")));
    }

    [Fact]
    public void A_strike_edit_reaches_every_class_copy_the_class_default_and_perk_copies_that_did_not_change_it()
    {
        int t = Strike(Config, "sm_mp_melee_testsword#light1");
        var r = TuningApply.Resolve(Config, TuningSet.FromEntries([At("strike/{target}/damage_primary", 45f, (ushort)t)]));
        Assert.Empty(r.Refused);
        var c = r.Config;
        var tac = c.Classes[0];
        var asl = c.Classes[1];
        Assert.Equal(45f, tac.MeleeChoices[0].Steps[0].Damage);
        Assert.Equal(45f, tac.Melee[0].Damage);                                 // the class default (the sword is its first choice)
        Assert.Equal(45f, asl.MeleeChoices[1].Steps[0].Damage);                 // the second class's choice of the sword
        Assert.Equal(20f, asl.Melee[0].Damage);                                 // its default (the knife) untouched
        Assert.Equal(20f, asl.MeleeChoices[0].Steps[0].Damage);
        foreach (var combo in new[] { tac.MeleeChoices[0], asl.MeleeChoices[1] })
        {
            Assert.Equal(45f, combo.Variants[0].Spec.Steps[0].Damage);         // the heal perk did not change the damage: it follows
            Assert.Equal(5f, combo.Variants[0].Spec.Steps[0].Heal);
            Assert.Equal(60f, combo.Variants[1].Spec.Steps[0].Damage);         // the damage perk keeps its own
        }
        Assert.Equal(50f, tac.MeleeChoices[0].Steps[1].Damage);                 // the other strike untouched
        Assert.Equal(40f, c.Classes[2].MeleeChoices[0].Steps[0].Damage);        // the twin only through a linked edit
        Assert.Same(Config.Classes[0].MeleeChoices[1], tac.MeleeChoices[1]);    // the knife copy untouched

        // a perk copy's own value, under its @upgrade key
        var perk = TuningApply.Resolve(Config, TuningSet.FromEntries([At("strike/{target}/damage_primary", 70f, (ushort)t, 1)])).Config;
        Assert.Equal(70f, perk.Classes[0].MeleeChoices[0].Variants[1].Spec.Steps[0].Damage);
        Assert.Equal(70f, perk.Classes[1].MeleeChoices[1].Variants[1].Spec.Steps[0].Damage);
        Assert.Equal(40f, perk.Classes[0].MeleeChoices[0].Steps[0].Damage);
        Assert.Equal("strike/sm_mp_melee_testsword#light1/damage_primary@perk_damage", TuneCatalog.Default.KeyOf(At("strike/{target}/damage_primary", 70f, (ushort)t, 1), Config));
    }

    [Fact]
    public void A_heavy_strike_and_a_charge_edit_reach_the_class_default_heavy_list_and_charge()
    {
        int h = Strike(Config, "sm_mp_melee_testsword#heavy1");
        int k = Combo(Config, "sm_mp_melee_testsword");
        var c = TuningApply.Resolve(Config, TuningSet.FromEntries(
        [
            At("strike/{target}/stomp_damage", 77f, (ushort)h), At("charge/{target}/damage_primary", 99f, (ushort)k), At("charge/{target}/cooldown", 2f, (ushort)k),
        ])).Config;
        Assert.Equal(77f, c.Classes[0].MeleeHeavy[0].Stomp!.Damage.Damage);
        Assert.Equal(77f, c.Classes[0].MeleeChoices[0].Heavy[0].Stomp!.Damage.Damage);
        Assert.Equal(77f, c.Classes[1].MeleeChoices[1].Heavy[0].Stomp!.Damage.Damage);
        Assert.Equal(99f, c.Classes[0].MeleeRush!.Primary.Damage);
        Assert.Equal(2f, c.Classes[0].MeleeRush!.MinInterval);
        Assert.Equal(99f, c.Classes[1].MeleeChoices[1].Rush!.Primary.Damage);
        Assert.Equal(99f, c.Classes[0].MeleeChoices[0].Variants[0].Spec.Rush!.Primary.Damage);   // a perk copy follows
        Assert.Equal(RushTests.Spec.Primary.Damage, c.Classes[2].MeleeRush!.Primary.Damage);
        Assert.False(Row("charge/{target}/damage_primary").Applies(Config, Combo(Config, "sm_mp_melee_testknife")));   // the knife has no charge
    }

    [Fact]
    public void A_linked_strike_edit_reaches_the_chaos_twin()
    {
        var row = Row("strike/{target}/damage_primary");
        var names = row.TargetNames!(Config);
        int t = Strike(Config, "sm_mp_melee_testsword#light1");
        var linked = TuneTwins.Linked(new TuneEntry(row.Id, (ushort)t, B, 45f), names);
        Assert.Equal(2, linked.Count);
        var c = TuningApply.Apply(Config, TuningSet.FromEntries(linked));
        Assert.Equal(45f, c.Classes[2].MeleeChoices[0].Steps[0].Damage);
        Assert.Equal(45f, c.Classes[2].Melee[0].Damage);
        Assert.Equal(45f, c.Classes[0].Melee[0].Damage);
        Assert.Equal(50f, c.Classes[2].Melee[1].Damage);
    }

    [Fact]
    public void Jump_pack_attack_rows_edit_the_pack_and_its_perk_copies()
    {
        var c0 = MeleeCancelTests.Pack;
        var pack = c0.JumpPacks[0];
        var row = Row("jumpattack/{target}/pound_gravity");
        Assert.Equal(pack.Name, row.TargetNames!(c0)[0]);
        var c = TuningApply.Resolve(c0, TuningSet.FromEntries([At("jumpattack/{target}/pound_gravity", 55f, 0)]));
        Assert.Empty(c.Refused);
        Assert.Equal(55f, c.Config.JumpPacks[0].PoundGravity);
        if (pack.DashAttack is not null)
        {
            var d = TuningApply.Apply(c0, TuningSet.FromEntries([At("jumpattack/{target}/dash_damage", 123f, 0)]));
            Assert.Equal(123f, d.JumpPacks[0].DashAttack!.Charge.Primary.Damage);
        }
    }

    [Fact]
    public void General_melee_rows_edit_reach_cone_lock_and_lunge()
    {
        var c = TuningApply.Apply(Config, TuningSet.FromEntries(
        [
            At("melee/reach_range", 5f), At("melee/reach_cone", 45f), At("melee/reach_vertical", 2f), At("melee/lunge_scale", 1.5f),
            At("melee/lock_range", 9f), At("melee/lock_cone", 30f), At("melee/track_reach", 2f), At("melee/track_cone", 60f),
        ]));
        Assert.Equal((5f, 45f, 2f, 1.5f), (c.MeleeRange, c.MeleeConeDegrees, c.MeleeVerticalReach, c.MeleeLungeScale));
        Assert.Equal((9f, 30f, 2f, 60f), (c.MeleeLock.Range, c.MeleeLock.HalfAngle, c.MeleeLock.TrackReach, c.MeleeLock.TrackCone));
    }

    // ---- refusals ----

    [Fact]
    public void Wire_limits_and_relations_refuse()
    {
        int t = Strike(Config, "sm_mp_melee_testsword#light1");
        int k = Combo(Config, "sm_mp_melee_testsword");
        Assert.Equal(TuneRefusal.WireLimit, TuningApply.Check(Config, At("strike/{target}/reaction_back", 16f, (ushort)t)));   // over 15.94 m: a byte of 1/16 m
        Assert.Equal(TuneRefusal.None, TuningApply.Check(Config, At("strike/{target}/reaction_back", 15.9f, (ushort)t)));
        Assert.Equal(TuneRefusal.WireLimit, TuningApply.Check(Config, At("charge/{target}/reaction_back", 16f, (ushort)k)));

        TuneRefusal Refused(params TuneEntry[] entries)
        {
            var r = TuningApply.Resolve(Config, TuningSet.FromEntries(entries));
            return r.Refused.Count == 0 ? TuneRefusal.None : r.Refused[0].Reason;
        }
        Assert.Equal(TuneRefusal.Relational, Refused(At("strike/{target}/reaction_time", 9f, (ushort)t)));            // 270 ticks: past a byte
        Assert.Equal(TuneRefusal.None, Refused(At("strike/{target}/reaction_time", 8f, (ushort)t)));
        Assert.Equal(TuneRefusal.Relational, Refused(At("strike/{target}/hit_time", 1.5f, (ushort)t)));                // the hit past the strike's end
        Assert.Equal(TuneRefusal.Relational, Refused(At("strike/{target}/duration", 0.6f, (ushort)t)));                // the combo window closes at 0.8 s
        Assert.Equal(TuneRefusal.None, Refused(At("strike/{target}/duration", 0.9f, (ushort)t)));
        Assert.Equal(TuneRefusal.None, Refused(At("strike/{target}/hit_time", 0.4f, (ushort)t)));
        Assert.Equal(TuneRefusal.Relational, Refused(At("charge/{target}/rush_end", 9f, (ushort)k)));                  // the rush ticks: a byte
        Assert.Equal(TuneRefusal.OutOfRange, TuningApply.Check(Config, At("melee/kick_push", 3f)));
        Assert.Equal(TuneRefusal.OutOfRange, TuningApply.Check(Config, At("melee/ledge_hop_ease", 0f)));                     // a time constant above 0
        // the kick's push stays within a byte of 1/16 m: a kick with a 10 m push may not be scaled past 1.59
        var kicker = Config with { Classes = [Config.Classes[0] with { MeleeChoices = [Sword with { Steps = [S(30f) with { Kick = true, PrimaryReaction = Knock with { Backward = 10f } }] }] }] };
        Assert.Equal(TuneRefusal.Relational, TuningApply.Resolve(kicker, TuningSet.FromEntries([At("melee/kick_push", 1.7f)])).Refused.Single().Reason);
        Assert.Empty(TuningApply.Resolve(kicker, TuningSet.FromEntries([At("melee/kick_push", 1.5f)])).Refused);
    }

    [Fact]
    public void Musou_and_Warfront_refuse_melee_rows()
    {
        foreach (var extras in new[] { ContentExtras.Musou, ContentProfiles.WarfrontProfile })
            Assert.Equal(TuneRefusal.NotInThisMode, TuningApply.Check(Config with { Extras = extras }, At("melee/kick_push", 0.2f)));
    }

    // ---- the world plays an edit at the next swing ----

    static float SwingDamage(SimConfig c, TuningSet set)
    {
        var w = new World(c, null, [new SpawnPoint(Vector3.Zero, 0f), new SpawnPoint(new Vector3(0f, 2f, 0f), 0f)]) { Rules = new MatchRules { TimeLimit = 0f } };
        w.DevSetTuning(set);
        w.Spawn(1, 0, team: Team.SpaceMarines);
        w.Spawn(2, 2, team: Team.Chaos);
        float total = 0f;
        for (int k = 0; k < 40; k++)
        {
            int tick = k; uint view = w.Tick;
            w.Step(id => (id == 1 ? new PlayerInput(0, 0f, 0f, 0f, tick == 2 ? InputButtons.Melee : InputButtons.None) : new PlayerInput(0, 0f, 0f, MathF.PI, InputButtons.None)) with { ViewTick = view });
            total += w.LastHits.Where(h => h.Shooter == 1 && h.Target == 2 && h.Melee).Sum(h => h.ShieldDamage + h.HealthDamage);
        }
        return total;
    }

    [Fact]
    public void In_a_world_a_swing_after_the_edit_deals_the_edited_damage()
    {
        int t = Strike(Config, "sm_mp_melee_testsword#light1");
        float before = SwingDamage(Config, TuningSet.Empty);
        float after = SwingDamage(Config, TuningSet.FromEntries([At("strike/{target}/damage_primary", 90f, (ushort)t)]));
        output.WriteLine($"swing damage before {before}, after {after}");
        Assert.True(before > 0f, "the swing lands");
        Assert.Equal(44f, before, 3);   // 40 damage and the strike's 4 armour-only damage
        Assert.Equal(94f, after, 3);    // 90 and the same 4
    }

    // ---- PRED: a synced client needs no correction after the first round trip ----

    static readonly LinkConditions Link = new(TimeSpan.FromMilliseconds(2), TimeSpan.Zero, 0);

    /// <summary>Forward; every 40 ticks a hop (a tap), a melee press four ticks later that cancels it (the cancel carries a share of the hop's speed).</summary>
    static PlayerInput HopScript(int client, uint tick) =>
        new(tick, 0f, 1f, 0f, (tick % 40) switch { 0 => InputButtons.Jump, 5 => InputButtons.Melee, _ => InputButtons.None });

    (Harness H, float Max) HopRun(bool syncClient)
    {
        var options = new ServerOptions { DevTools = new DevToolsSetup(System.Net.IPAddress.Loopback, null) };
        var h = new Harness(Link, seed: 29, 0, MeleeCancelTests.Pack, options);
        var client = h.AddClient(nonce: 741);
        var editor = h.AddClient(nonce: 742);
        h.Run(TimeSpan.FromSeconds(2.0), HopScript);
        var entry = new TuneEntry(Row("melee/hop_carry").Id, G, B, 0.9f);
        if (syncClient) editor.SendTuneEdit(DevTuneOp.Apply, [entry]);
        else h.Server.SetTuning(TuningSet.FromEntries([entry]));
        void HoldOff()
        {
            if (!syncClient && !client.LiveTuning.IsEmpty)
                typeof(GameClient).GetMethod("PlayTuning", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(client, [TuningSet.Empty]);
        }
        h.Run(TimeSpan.FromMilliseconds(300), HopScript, HoldOff);
        Assert.Equal(0.9f, h.Server.World.Config.Tunables.Melee.HopCancelCarry);
        if (syncClient) Assert.True(client.TuneInSync && client.LiveTuning == h.Server.LiveTuning);
        int from = client.CorrectionErrors.Count;
        h.Run(TimeSpan.FromSeconds(4.0), HopScript, HoldOff);
        var after = client.CorrectionErrors.Skip(from).ToList();
        output.WriteLine($"sync {syncClient}: {after.Count} snapshots after the first round trip, max reconcile {after.DefaultIfEmpty().Max():F5} m");
        return (h, after.DefaultIfEmpty().Max());
    }

    [Fact]
    public void After_the_first_round_trip_a_hop_carry_edit_needs_no_prediction_correction()
    {
        var (h, max) = HopRun(syncClient: true);
        Assert.True(h.Clients[0].CorrectionErrors.Count > 100);
        Assert.True(max < 1e-4f, $"max reconcile distance {max} m after the sync");
    }

    [Fact]
    public void The_control_a_client_kept_off_the_hop_carry_edit_is_corrected()
    {
        var (_, max) = HopRun(syncClient: false);
        Assert.True(max > 1e-3f, $"max reconcile distance {max} m: the edit should move the player");
    }
}
