using System.Numerics;
using SmNet;
using SmServer;
using SmSim;
using SmSim.Extras.MeleeOverhaul;
using Xunit.Abstractions;

namespace SmNet.Tests.Extras.MeleeOverhaul;

/// <summary>
/// Melee overhaul M1 (brief melee-1221 v1; <see cref="ContentExtras.MeleeOverhaul"/>): the faithful game and Musou Mode alone are untouched (config hash, clock and knockback), the extended and
/// Warfront profiles carry the flag, the melee clock runs 1.5x for the whole strike, every melee hit class pushes within the owner's range, the restore switch <c>--old-melee</c> plays tick for tick
/// as the faithful rules, and the own client predicts the pushes exactly at 150 ms RTT and 5 % loss. Synthetic timings (ReactionTests' shapes), no install data.
/// </summary>
public class MeleeOverhaulTests(ITestOutputHelper output)
{
    const float Dt = 1f / 30f;
    static float T(float ticks) => ticks / 30f;

    static readonly ReactionEntry Interrupt = new(0f, ReactionKind.Interrupt);
    static readonly ReactionEntry Stun = new(0f, ReactionKind.Stun, Backward: 2f, Duration: 0.2f);       // the data's 2 m (below the overhaul's heavy 3 m)
    static readonly ReactionEntry Stagger = new(0f, ReactionKind.Stagger, Backward: 4f, Duration: 0.3f); // the data's 4 m (beyond the overhaul's heavy 3 m: kept)

    /// <summary>Light attack: hit at 6.5 ticks of clip, combo window 12.5..18.5, fire from 15.5, moves from 21.5, over at 30.5; the third ends the string.</summary>
    static readonly MeleeStep Light = new MeleeStep(T(30.5f), T(6.5f), T(12.5f), T(18.5f), T(15.5f), T(21.5f), 10f, 5f, 3.5f)
        { PrimaryReaction = Interrupt, SecondaryReaction = Interrupt, NoReactFrom = T(5.5f), NoReactTo = T(8.5f) };

    static MeleeStep HeavyStep(ReactionEntry primary, SplashSpec? stomp = null) =>
        new(T(40.5f), T(9.5f), 0f, 0f, T(25.5f), T(29.5f), stomp is null ? 15f : 0f, stomp is null ? 5f : 0f, 3.5f)
        { PrimaryReaction = primary, SecondaryReaction = Interrupt, Stomp = stomp };

    static readonly DamageSpec Plain = new(0f, 0f, 1f, 1f, 1f, 1f, false);

    /// <summary>The stomp's shape (ReactionTests): radius 7, full to 4.5 m; stagger from 0.8, stun from 0.61, else interrupt; the data's push 0 m.</summary>
    static readonly SplashSpec StompBlast = new(7f, Plain with { Damage = 5f }, [new(0f, 1f), new(4.5f, 1f), new(6f, 0.5f), new(7f, 0.15f)], true, true, "target_all")
    {
        Reactions = [new(0.8f, ReactionKind.Stagger), new(0.61f, ReactionKind.Stun), new(0f, ReactionKind.Interrupt)],
    };

    static readonly WeaponSpec Pistol = new("pistol", WeaponSlot.Pistol, TriggerKind.SemiAuto, 20f, 0.2f, 10, 50, 1.3f, 100f, 100f, 100f, 1f, 2.5f, 1f, 0.5f, 0.5f);

    const int Tactical = 0, StunHeavy = 1, StaggerHeavy = 2, Stomper = 3, Hopper = 4, Charger = 5;

    static readonly IReadOnlyList<MeleeStep> Lights = [Light, Light, Light with { StringEnd = true }];

    static readonly SimConfig Faithful = new()
    {
        Cancel = CancelLive.Of(CancelData.Baseline),
        Weapons = [Pistol],
        Classes =
        [
            new ClassLoadout("tactical", 0, 0, Lights) { MeleeHeavy = [HeavyStep(Stun)], Side = Team.SpaceMarines },
            new ClassLoadout("stun_heavy", 0, 0, Lights) { MeleeHeavy = [HeavyStep(Stun)], Side = Team.Chaos },
            new ClassLoadout("stagger_heavy", 0, 0, Lights) { MeleeHeavy = [HeavyStep(Stagger)], Side = Team.SpaceMarines },
            new ClassLoadout("stomper", 0, 0, [Light]) { MeleeHeavy = [HeavyStep(default, StompBlast)], Side = Team.SpaceMarines },
            new ClassLoadout("hopper", -1, 0, Lights) { MeleeHeavy = [HeavyStep(Stun)], JumpPack = 0, Side = Team.Chaos },
            new ClassLoadout("charger", 0, -1, Lights) { MeleeHeavy = [HeavyStep(Stun)], MeleeRush = RushTests.Spec, Side = Team.Chaos },
        ],
        JumpPacks = [JumpPackTests.Pack],
        Reactions = Reaction.Placeholders,
        MeleeRange = 4f, MeleeConeDegrees = 60f, MeleeVerticalReach = 1.5f,
        HealthMax = 1000f, ShieldMax = 0f, HealthRegenDelay = 1e6f,
    };

    static readonly SimConfig Overhaul = Faithful with { Extras = ContentExtras.MeleeOverhaul };
    static readonly SimConfig Restored = Overhaul with { OldMelee = true };

    // ---------------------------------------------------------------- the flag, the hash, the switch

    [Fact]
    public void The_faithful_and_musou_configs_do_not_move()
    {
        var d = new SimConfig();
        Assert.Equal(0x08270266E990517BUL, d.Hash());   // ConfigHashPins' faithful default (FirstShotIsolationTests): unchanged by the overhaul
        Assert.Equal(0x4F982DFE8D7DFB35UL, (d with { Extras = ContentExtras.Musou }).Hash());
        Assert.Equal(d.Hash(), (d with { OldMelee = true }).Hash());
        Assert.Equal(d.Hash(), (d with { MeleeOverhaulTuning = new MeleeOverhaulTuning { Speed = 3f } }).Hash());   // its tunables are hashed only under its flag
        Assert.Equal(1f, d.MeleeClockScale);
        Assert.Equal(1f, (d with { Extras = ContentExtras.Musou }).MeleeClockScale);
        Assert.False(ContentProfiles.WarfrontProfile.HasFlag(ContentExtras.Musou) && !ContentProfiles.WarfrontProfile.HasFlag(ContentExtras.MeleeOverhaul));
        Assert.Equal(ContentExtras.Musou, ContentExtras.Musou & ~ContentExtras.MeleeOverhaul);   // Musou Mode alone never carries it
    }

    [Fact]
    public void The_extended_and_warfront_profiles_carry_the_flag_and_their_hashes_move()
    {
        var d = new SimConfig();
        Assert.True(ContentExtras.All.HasFlag(ContentExtras.MeleeOverhaul));
        Assert.True(ContentProfiles.WarfrontProfile.HasFlag(ContentExtras.MeleeOverhaul));
        Assert.NotEqual((d with { Extras = ContentExtras.All & ~ContentExtras.MeleeOverhaul }).Hash(), (d with { Extras = ContentExtras.All }).Hash());
        Assert.NotEqual((d with { Extras = ContentProfiles.WarfrontProfile & ~ContentExtras.MeleeOverhaul }).Hash(), (d with { Extras = ContentProfiles.WarfrontProfile }).Hash());
        Assert.Equal(1.5f, (d with { Extras = ContentExtras.All }).MeleeClockScale);
        Assert.Equal(1.5f, (d with { Extras = ContentProfiles.WarfrontProfile }).MeleeClockScale);
        Assert.False(ContentProfiles.TryParse("melee", out _, out _));   // no list name: the server's refusal of extended stays within 200 characters
        Assert.StartsWith("gameplay tuning differs from the server's (content profile extended (", SmServer.GameServer.ConfigMismatchDetail(ContentExtras.All));
        Assert.True(ContentProfiles.TryParse("extended", out var extended, out _));
        Assert.Equal("extended", ContentProfiles.Name(extended));
    }

    [Fact]
    public void The_switch_and_the_tunables_are_hashed_under_the_flag()
    {
        Assert.NotEqual(Overhaul.Hash(), Restored.Hash());
        Assert.NotEqual(Overhaul.Hash(), (Overhaul with { MeleeOverhaulTuning = MeleeOverhaulTuning.Default with { LightPush = 1f } }).Hash());
        Assert.Equal(1f, Restored.MeleeClockScale);
        Assert.Equal(Faithful.Hash(), (Faithful with { OldMelee = true }).Hash());
    }

    // ---------------------------------------------------------------- speed

    /// <summary>Ticks of one press of the light attack from rest until the attack is over (no other input), and the tick the clock passes the hit.</summary>
    static (int HitTick, int OverTick) LightAction(SimConfig c)
    {
        var s = Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true) { Class = Tactical }, c);
        int hit = -1;
        for (int k = 0; k < 120; k++)
        {
            var input = new PlayerInput((uint)k, 0f, 0f, 0f, k == 0 ? InputButtons.Melee : InputButtons.None);
            s = Combat.StepPlayer(s, input, c, out _);
            if (k == 0) Assert.Equal(1, s.MeleeStep);
            if (hit < 0 && s.MeleeTime + 1e-5f >= Light.HitTime) hit = k;
            if (s.MeleeStep == 0) return (hit, k);
        }
        throw new Xunit.Sdk.XunitException("the light attack never ended");
    }

    [Fact]
    public void The_whole_light_action_runs_one_and_a_half_times_as_fast_and_faithful_stays_on_the_clip()
    {
        var faithful = LightAction(Faithful);
        var overhaul = LightAction(Overhaul);
        var restored = LightAction(Restored);
        output.WriteLine($"faithful hit {faithful.HitTick} over {faithful.OverTick}; overhaul hit {overhaul.HitTick} over {overhaul.OverTick}");
        Assert.Equal((7, 31), faithful);                                     // the clip's own times: hit at 6.5 ticks, over at 30.5 (pinned)
        Assert.Equal(faithful, restored);
        Assert.Equal(((int)MathF.Ceiling(6.5f / 1.5f), (int)MathF.Ceiling(30.5f / 1.5f)), overhaul);   // 5 and 21: both at 1/1.5 of the faithful times
        // The clock itself: 1.5 ticks of clip a tick.
        var s = Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true) { Class = Tactical }, Overhaul);
        s = Combat.StepPlayer(s, new PlayerInput(0, 0f, 0f, 0f, InputButtons.Melee), Overhaul, out _);
        float t0 = s.MeleeTime;
        s = Combat.StepPlayer(s, new PlayerInput(1, 0f, 0f, 0f, InputButtons.None), Overhaul, out _);
        Assert.Equal(1.5f * Dt, s.MeleeTime - t0, 5);
    }

    [Fact]
    public void A_combo_still_chains_in_its_window_on_the_faster_clock()
    {
        // The second press in the (scaled) combo window starts strike 2; the window is 12.5..18.5 ticks of clip, 8.3..12.3 real ticks.
        var s = Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true) { Class = Tactical }, Overhaul);
        int chainedAt = -1;
        for (int k = 0; k < 40 && chainedAt < 0; k++)
        {
            var input = new PlayerInput((uint)k, 0f, 0f, 0f, k is 0 or 9 ? InputButtons.Melee : InputButtons.None);
            s = Combat.StepPlayer(s, input, Overhaul, out _);
            if (s.MeleeStep == 2) chainedAt = k;
        }
        Assert.InRange(chainedAt, 9, 10);   // at once (the faithful clock opens the window at tick 12-13: the press would wait)
    }

    // ---------------------------------------------------------------- knockback

    static World Arena(SimConfig c, int attackerClass, int victimClass = Tactical)
    {
        var world = new World(c, null, [new SpawnPoint(Vector3.Zero, 0f), new SpawnPoint(new Vector3(0, 2, 0), 0f)]);
        world.Spawn(1, attackerClass);
        world.Spawn(2, victimClass == Tactical ? StunHeavy : victimClass);   // the other side
        return world;
    }

    static (List<ReactionEvent> Reactions, List<FlinchEvent> Flinches, float Moved) Strike(SimConfig c, int attackerClass, InputButtons press, int ticks = 40)
    {
        var w = Arena(c, attackerClass);
        var start = w.Players[2].Position;
        var reactions = new List<ReactionEvent>();
        var flinches = new List<FlinchEvent>();
        for (int k = 0; k < ticks; k++)
        {
            int tick = k;
            w.Step(id => new PlayerInput(0, 0f, 0f, id == 1 ? 0f : MathF.PI, id == 1 && tick == 0 ? press : InputButtons.None));
            reactions.AddRange(w.LastReactions);
            flinches.AddRange(w.LastFlinches);
        }
        return (reactions, flinches, w.Players[2].Position.Y - start.Y);
    }

    [Fact]
    public void A_light_hit_pushes_its_target_about_three_quarters_of_a_metre_and_only_flinches_it()
    {
        var faithful = Strike(Faithful, Tactical, InputButtons.Melee);
        Assert.Empty(faithful.Reactions);                      // sim/light-melee-flinch: no reaction, no push
        Assert.Single(faithful.Flinches);
        Assert.Equal(0f, faithful.Moved, 4);
        var restored = Strike(Restored, Tactical, InputButtons.Melee);
        Assert.Empty(restored.Reactions);
        Assert.Equal(0f, restored.Moved, 4);

        var overhaul = Strike(Overhaul, Tactical, InputButtons.Melee);
        Assert.Single(overhaul.Flinches);
        Assert.Empty(overhaul.Reactions);                      // lead 65, 2026-12-21: the owner's 2026-11-01 rule stands: no interrupt, no stun, no stagger
        Assert.InRange(overhaul.Moved, 0.5f, 1f);
        Assert.Equal(0.75f, overhaul.Moved, 2);
        Assert.True(faithful.Flinches[0].Tick > overhaul.Flinches[0].Tick);  // and it lands sooner (the faster clock)
        var none = Strike(Overhaul with { MeleeOverhaulTuning = MeleeOverhaulTuning.Default with { LightPush = 0f } }, Tactical, InputButtons.Melee);
        Assert.Empty(none.Reactions);
        Assert.Equal(0f, none.Moved, 4);                       // light_push 0: the flinch alone
    }

    /// <summary>
    /// The victim (player 2, class <paramref name="victimClass"/>, its input <paramref name="victim"/> per tick) at <paramref name="at"/> while player 1 (Tactical at the origin, facing +Y)
    /// presses the light attack at tick <paramref name="attackAt"/>: the victim's state after each tick and the tick index of the light hit's flinch (-1: none).
    /// </summary>
    static (List<PlayerState> States, int HitAt) LightHitOn(SimConfig c, int victimClass, Vector3 at, Func<int, PlayerInput> victim, int attackAt, int ticks = 40)
    {
        var w = new World(c, null, [new SpawnPoint(Vector3.Zero, 0f), new SpawnPoint(at, 0f)]);
        w.Spawn(1, Tactical);
        w.Spawn(2, victimClass);
        var states = new List<PlayerState>();
        int hitAt = -1;
        for (int k = 0; k < ticks; k++)
        {
            int tick = k;
            w.Step(id => id == 1 ? new PlayerInput((uint)tick, 0f, 0f, 0f, tick == attackAt ? InputButtons.Melee : InputButtons.None) : victim(tick) with { Tick = (uint)tick });
            if (hitAt < 0 && w.LastFlinches.Any(f => f.Source == 1 && f.Target == 2)) hitAt = k;
            Assert.DoesNotContain(w.LastReactions, r => r.Target == 2);   // a light hit starts no reaction
            states.Add(w.Players[2]);
        }
        return (states, hitAt);
    }

    /// <summary>
    /// A light hit on a victim in the middle of an action (lead 65's ruling, 2026-12-21): the action runs on exactly as it does with no push (light_push 0, the same clock), the victim is
    /// pushed 0.5..1 m, and no reaction starts. <paramref name="action"/> is the action's state; <paramref name="running"/> holds at the hit tick.
    /// </summary>
    void LightHitKeepsAction(string what, int victimClass, Vector3 at, Func<int, PlayerInput> victim, int attackAt, Func<PlayerState, object> action, Func<PlayerState, bool> running,
        bool pushes = true)
    {
        var still = Overhaul with { MeleeOverhaulTuning = MeleeOverhaulTuning.Default with { LightPush = 0f } };
        var pushed = LightHitOn(Overhaul, victimClass, at, victim, attackAt);
        var control = LightHitOn(still, victimClass, at, victim, attackAt);
        Assert.True(pushed.HitAt >= 0, $"{what}: the light strike never hit");
        Assert.Equal(control.HitAt, pushed.HitAt);
        Assert.True(running(pushed.States[pushed.HitAt]), $"{what}: the action was not running at the hit");
        int end = Math.Min(pushed.States.Count - 1, pushed.HitAt + 10);
        for (int k = 0; k <= end; k++)
            Assert.True(Equals(action(control.States[k]), action(pushed.States[k])), $"{what}: tick {k}: {action(pushed.States[k])} with the push, {action(control.States[k])} without");
        var a = pushed.States[end].Position;
        var b = control.States[end].Position;
        float moved = new Vector2(a.X - b.X, a.Y - b.Y).Length();
        output.WriteLine($"{what}: hit at tick {pushed.HitAt}, pushed {moved:F3} m");
        if (pushes) Assert.InRange(moved, 0.5f, 1f);
        else Assert.Equal(0f, moved, 4);   // owner's card 2026-12-21: a protected state (jump-pack flight, hyper armour) refuses the light push
    }

    static PlayerInput Facing(float yaw, InputButtons buttons, float moveY = 0f) => new(0, 0f, moveY, yaw, buttons);

    [Fact]
    public void A_light_hit_on_a_victim_mid_combo_leaves_the_combo_running_and_pushes_it()
    {
        LightHitKeepsAction("combo", StunHeavy, new Vector3(0, 2, 0), t => Facing(MathF.PI, t is 0 or 9 or 18 ? InputButtons.Melee : InputButtons.None), 6,
            s => (s.MeleeStep, s.MeleeTime, s.MeleeQueued), s => s.MeleeStep > 0);
    }

    [Fact]
    public void A_light_hit_on_a_victim_in_jump_pack_flight_leaves_the_jump_running_and_does_not_push_it()
    {
        LightHitKeepsAction("hop", Hopper, new Vector3(0, 2, 0), t => Facing(MathF.PI, t < 3 ? InputButtons.Jump : InputButtons.None), 2,
            s => (s.Jump, s.JumpTicks, s.Position.Z, s.Velocity.Z), s => s.Jump is JumpPhase.Ascent or JumpPhase.Hang or JumpPhase.Fall or JumpPhase.Dive, pushes: false);
    }

    [Fact]
    public void A_light_hit_on_a_victim_in_its_charges_hyper_armour_leaves_the_charge_running_and_does_not_push_it()
    {
        LightHitKeepsAction("charge", Charger, new Vector3(0, 1.5f, 0), t => Facing(0f, t <= 2 ? InputButtons.Sprint | (t == 2 ? InputButtons.MeleeHeavy : InputButtons.None) : InputButtons.None, t <= 2 ? 1f : 0f), 0,
            s => (s.Rush, s.RushTicks), s => s.Rush is not RushPhase.None && Rush.HyperArmour(s, Overhaul), pushes: false);
    }

    [Fact]
    public void A_light_hit_on_a_shooting_victim_leaves_it_shooting_and_pushes_it()
    {
        LightHitKeepsAction("shooting", StunHeavy, new Vector3(0, 2, 0), t => Facing(MathF.PI, t % 7 == 0 ? InputButtons.Fire : InputButtons.None), 0,
            s => (s.Clip, s.Cooldown, s.ReadyTicks), s => s.Clip < 10);
    }

    [Fact]
    public void A_heavy_strike_pushes_two_to_four_metres_and_a_farther_data_push_is_kept()
    {
        var faithful = Strike(Faithful, StunHeavy, InputButtons.MeleeHeavy);
        Assert.Equal((ReactionKind.Stun, 32), (Assert.Single(faithful.Reactions).Kind, faithful.Reactions[0].PushDistance));   // the data's 2 m
        var overhaul = Strike(Overhaul, StunHeavy, InputButtons.MeleeHeavy);
        Assert.Equal((ReactionKind.Stun, 48), (Assert.Single(overhaul.Reactions).Kind, overhaul.Reactions[0].PushDistance));   // the overhaul's 3 m, the data's kind
        Assert.InRange(overhaul.Moved, 2f, 4f);
        Assert.Equal(3f, overhaul.Moved, 2);
        var stagger = Strike(Overhaul, StaggerHeavy, InputButtons.MeleeHeavy);
        Assert.Equal(64, Assert.Single(stagger.Reactions).PushDistance);   // the data's 4 m stays (beyond 3 m)
        Assert.Equal(Strike(Faithful, StaggerHeavy, InputButtons.MeleeHeavy).Moved, stagger.Moved, 4);
    }

    [Fact]
    public void The_stomp_blast_pushes_farther_than_any_strike()
    {
        var faithful = Strike(Faithful, Stomper, InputButtons.MeleeHeavy, 60);
        Assert.Equal(0, Assert.Single(faithful.Reactions).PushDistance);   // the data's stomp pushes nothing
        var overhaul = Strike(Overhaul, Stomper, InputButtons.MeleeHeavy, 60);
        var e = Assert.Single(overhaul.Reactions);
        Assert.Equal((ReactionKind.Stagger, 96), (e.Kind, e.PushDistance));   // 6 m at full intensity, the data's kind
        Assert.Equal(6f, overhaul.Moved, 2);
    }

    [Fact]
    public void Each_hit_class_pushes_within_its_range()
    {
        var t = MeleeOverhaulTuning.Default;
        float Push(MeleeHitClass hit, float intensity = 1f, ReactionEntry entry = default) => MeleeOverhaulRules.Push(t, hit, intensity, entry).Backward;
        Assert.InRange(Push(MeleeHitClass.Light), 0.5f, 1f);
        Assert.InRange(Push(MeleeHitClass.Heavy), 2f, 4f);
        Assert.InRange(Push(MeleeHitClass.Charge), 2f, 4f);
        Assert.True(Push(MeleeHitClass.Finisher) > Push(MeleeHitClass.Heavy));
        Assert.Equal(2f, Push(MeleeHitClass.LightFinisher));   // the owner's card 2026-12-21
        Assert.Equal(ReactionKind.None, MeleeOverhaulRules.Push(t, MeleeHitClass.LightFinisher, 1f, default).Kind);   // no reaction, as every light strike
        Assert.True(Push(MeleeHitClass.Blast) > Push(MeleeHitClass.Finisher));
        Assert.Equal(Push(MeleeHitClass.Blast) * 0.5f, Push(MeleeHitClass.Blast, 0.5f), 4);   // a blast's push falls off with its intensity
        Assert.Equal(ReactionKind.None, MeleeOverhaulRules.Push(t, MeleeHitClass.Light, 1f, default).Kind);   // a light strike's push starts no reaction (the owner's 2026-11-01 rule)
        Assert.Equal(ReactionKind.Stagger, MeleeOverhaulRules.Push(t, MeleeHitClass.Heavy, 1f, Stagger with { Backward = 0f }).Kind);
        Assert.Equal(Stagger with { Backward = 9f }, MeleeOverhaulRules.Push(t, MeleeHitClass.Heavy, 1f, Stagger with { Backward = 9f }));   // the data's farther push untouched
        Assert.Equal(default, MeleeOverhaulRules.Push(t with { LightPush = 0f }, MeleeHitClass.Light, 1f, default));                       // 0: the light strike only flinches
        Assert.True(MeleeOverhaulRules.Push(t with { BlastPush = 100f }, MeleeHitClass.Blast, 1f, default).Backward <= Reaction.MaxPushDistance);
    }

    [Fact]
    public void The_restore_switch_plays_tick_for_tick_as_the_faithful_rules()
    {
        var a = Arena(Faithful, Tactical);
        var b = Arena(Restored, Tactical);
        for (int k = 0; k < 90; k++)
        {
            int tick = k;
            PlayerInput Input(int id) => new((uint)tick, id == 2 && tick % 11 == 0 ? 0.5f : 0f, 0f, id == 1 ? 0f : MathF.PI,
                id == 1 ? (tick % 13 == 0 ? InputButtons.Melee : tick == 40 ? InputButtons.MeleeHeavy : InputButtons.None) : InputButtons.None);
            a.Step(Input);
            b.Step(Input);
            foreach (int id in new[] { 1, 2 }) Assert.Equal(a.Players[id], b.Players[id]);
        }
    }

    // ---------------------------------------------------------------- tuning rows

    [Fact]
    public void Its_tuning_rows_are_loaded_only_under_the_flag_and_edit_the_hashed_values()
    {
        var rows = TuneCatalog.Default.Rows.Where(r => r.Key.StartsWith("melee_overhaul/", StringComparison.Ordinal)).ToList();
        Assert.Equal(13, rows.Count);   // repair g2: the light finisher's push and time appended (ids 0x806B, 0x806C)
        Assert.Equal((ushort)(TuneCatalog.ExtrasFirstId + 0x6B), rows.Single(r => r.Key == "melee_overhaul/light_finisher_push").Id);
        Assert.Equal(2f, rows.Single(r => r.Key == "melee_overhaul/light_finisher_push").Get!(Overhaul, 0, TuneEntry.BaseVariant));
        Assert.All(rows, r => Assert.Equal(TuneScope.Extras, r.Scope));
        Assert.All(rows, r => Assert.Equal(TuneTab.MeleeActions, r.Tab));
        Assert.All(rows, r => Assert.InRange(r.Id, (ushort)(TuneCatalog.ExtrasFirstId + 0x60), (ushort)(TuneCatalog.ExtrasFirstId + 0x7F)));
        Assert.All(rows, r => Assert.False(r.Loaded!(Faithful)));
        Assert.All(rows, r => Assert.True(r.Loaded!(Overhaul)));
        var speed = rows.Single(r => r.Key == "melee_overhaul/speed");
        Assert.Equal(1.5f, speed.Get!(Overhaul, 0, TuneEntry.BaseVariant));
        var faster = speed.Set!(Overhaul, 0, TuneEntry.BaseVariant, 2f);
        Assert.Equal(2f, faster.MeleeClockScale);
        Assert.NotEqual(Overhaul.Hash(), faster.Hash());
    }

    // ---------------------------------------------------------------- prediction

    /// <summary>ReactionTests' network config with the overhaul: no damage, long reaction clips, so the pushes run while the client learns of them.</summary>
    static SimConfig NetConfig()
    {
        static ReactionClip Slow(string name) => new(name, 2f, 1.6f, 1.6f, 1.2f, 1.4f, 0.9f);
        var specs = new[]
        {
            new ReactionSpec(ReactionKind.Interrupt, false, Slow("i"), Slow("i"), Slow("i"), Slow("i")),
            new ReactionSpec(ReactionKind.Stun, true, Slow("sf"), Slow("sr"), Slow("sb"), Slow("sl")),
            new ReactionSpec(ReactionKind.Stagger, false, Slow("g"), Slow("g"), Slow("g"), Slow("g")),
        };
        var light = Light with { Damage = 0f, SecondaryDamage = 0f };
        IReadOnlyList<MeleeStep> heavy = [HeavyStep(Stun with { Duration = 1.1f }) with { Damage = 0f, SecondaryDamage = 0f }];
        return Overhaul with
        {
            Reactions = specs,
            MeleeRange = 40f, MeleeConeDegrees = 180f, MeleeVerticalReach = 60f,
            Weapons = [Pistol with { Damage = 0f, ReserveSize = 5000 }],
            Classes = Faithful.Classes.Select(k => k with { Melee = [light, light, light with { StringEnd = true }], MeleeHeavy = heavy, Side = Team.None }).ToArray(),
            RunSpeed = 6.5f, StrafeSpeed = 6f, BackSpeed = 4.5f, SprintSpeed = 10f, GroundTimeToMaxSpeed = 0.2f, MaxAcceleration = 100f,
        };
    }

    [Theory]
    [InlineData(281)]
    [InlineData(282)]
    public void Prediction_matches_the_server_through_the_overhauls_pushes_under_150ms_rtt_and_5pct_loss(int seed)
    {
        var config = NetConfig();
        var link = new LinkConditions(TimeSpan.FromMilliseconds(75), TimeSpan.FromMilliseconds(10), 0.05);
        var h = new Harness(link, seed, 0, config, new ServerOptions { PeerTimeout = TimeSpan.FromMinutes(5) });
        for (int i = 0; i < 3; i++) h.AddClient(nonce: (uint)(100 + i), options: new ClientOptions { RequestedClass = Tactical });
        int n = h.Clients.Count;
        var truth = new SortedDictionary<uint, Dictionary<int, PlayerState>>();
        var predicted = Enumerable.Range(0, n).Select(_ => new Dictionary<uint, PlayerState>()).ToArray();
        var reactedAt = new HashSet<(uint Tick, int Target)>();
        PlayerInput Input(int i, uint t)
        {
            var move = Harness.Scripted(i, t);
            var buttons = move.Buttons & ~(InputButtons.Jump | InputButtons.Melee);
            uint phase = (t + (uint)i * 37) % 150;
            if (phase is 0 or 1) buttons |= InputButtons.MeleeHeavy;                    // heavy: 3 m
            if (phase is 60 or 61 or 70 or 71 or 80 or 81) buttons |= InputButtons.Melee;   // a light string: 0.75 m pushes, the finisher 5 m
            if (phase is 100 or 101 or 115 or 116) buttons |= InputButtons.Jump;
            return move with { Buttons = buttons, Pitch = -0.2f };
        }
        h.Run(TimeSpan.FromSeconds(30), Input, () =>
        {
            truth[h.Server.World.Tick] = new Dictionary<int, PlayerState>(h.Server.World.Players);
            foreach (var r in h.Server.World.LastReactions) reactedAt.Add((r.Tick, r.Target));
            foreach (var f in h.Server.World.LastFlinches) reactedAt.Add((f.Tick, f.Target));
            for (int i = 0; i < n; i++)
                if (h.Clients[i].Status == ClientStatus.Connected) predicted[i][h.Clients[i].Tick] = h.Clients[i].Predicted;
        });
        const uint Window = 16;
        int pushingCompared = 0;
        for (int i = 0; i < n; i++)
        {
            var c = h.Clients[i];
            int id = c.PlayerId, compared = 0, touching = 0;
            var mismatches = new List<string>();
            uint from = truth.Keys.First() + 90;
            var starts = reactedAt.Where(r => r.Target == id).Select(r => r.Tick).ToList();
            foreach (var (tick, pred) in predicted[i])
            {
                if (tick < from || !truth.TryGetValue(tick, out var world) || !world.TryGetValue(id, out var real)) continue;
                if (starts.Any(s => s <= tick && tick < s + Window)) continue;
                // Repair g2: a tick where the body touches another player's is not compared: the client meets the others' bodies where their last snapshot put them (sim/player-collision's own
                // approximation, as in every mode), not the push's. With the light string's last push at 2 m (before 5 m) seed 282 brings two bodies together at tick 138.
                if (world.Any(o => o.Key != id && o.Value.Alive && Vector3.Distance(o.Value.Position, real.Position) < 2f * config.CapsuleRadius + 0.25f)) { touching++; continue; }
                compared++;
                if (real.Reaction != ReactionKind.None && real.ReactionTicks <= real.PushTicks) pushingCompared++;
                if (pred != real)
                {
                    float nearest = world.Where(o => o.Key != id && o.Value.Alive).Select(o => Vector3.Distance(o.Value.Position, real.Position)).DefaultIfEmpty(float.PositiveInfinity).Min();
                    mismatches.Add($"tick {tick}: nearest other player {nearest:0.00} m; predicted {pred}; server {real}");
                }
            }
            output.WriteLine($"client {i}: compared {compared} ticks, {mismatches.Count} mismatches; reactions on it {starts.Count}; ticks touching another body (not compared) {touching}");
            Assert.True(touching < 60, $"client {i}: {touching} ticks touching another body");
            foreach (var m in mismatches.Take(3)) output.WriteLine("  " + m);
            Assert.True(compared > 300, $"client {i}: only {compared} ticks compared");
            Assert.Empty(mismatches);
        }
        output.WriteLine($"knockback ticks compared {pushingCompared}; reactions {reactedAt.Count}");
        Assert.True(reactedAt.Count >= 10, $"only {reactedAt.Count} reactions");
    }
}
