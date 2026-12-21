using System.Numerics;
using SmSim;
using SmSim.Extras.MeleeOverhaul;
using Xunit.Abstractions;

namespace SmNet.Tests.Extras.MeleeOverhaul;

/// <summary>
/// melee-1221 repair g2 (review-1 R1, R7, R8; the owner's cards of 2026-12-21): the faster melee clock turns a steered strike and moves a lunge exactly as far as the faithful clock, the last hit of a
/// light string pushes 2 m without a reaction, a light push never moves a player who is bracing, in the in-place stomp, in hyper armour or in jump-pack flight, and the own record carries a running
/// light push so the client steps it exactly as the server. Synthetic timings, no install data.
/// </summary>
public class MeleeOverhaulRepairTests(ITestOutputHelper output)
{
    const float Dt = 1f / 30f;
    static float T(float ticks) => ticks / 30f;
    static float Deg(float r) => r * 180f / MathF.PI;

    // ---------------------------------------------------------------- R1: the steered strike and the lunge on the faster clock

    /// <summary>A steered strike (the hammer slam's shape, shorter): steering window 0.3..0.6 s of clip at 300 degrees a second (90 degrees in all), hit at 1 s, moves again at 1.4 s.</summary>
    static readonly MeleeStep Steered = new(1.5f, 1.0f, 0f, 0f, 1.4f, 1.4f, 0f, 0f, 3.5f) { SteerFrom = 0.3f, SteerTo = 0.6f, SteerRate = 300f };

    static SimConfig SteerConfig(ContentExtras extras) => new()
    {
        Classes = [new ClassLoadout("steer", -1, -1, [Steered])],
        MeleeRange = 4f, MeleeConeDegrees = 60f, MeleeVerticalReach = 1.5f,
        RunSpeed = 6.5f, StrafeSpeed = 6f, BackSpeed = 4.5f, SprintSpeed = 10f, GroundTimeToMaxSpeed = 0.2f, MaxAcceleration = 100f, HealthMax = 1e6f,
        Extras = extras,
    };

    /// <summary>The body's turn (degrees) once the strike's clock is past its steering window, the view held at 150 degrees from the tick after the press.</summary>
    static float SteeredTurn(SimConfig c)
    {
        var s = Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true), c);
        s = Combat.StepPlayer(s, new PlayerInput(0, 0f, 0f, 0f, InputButtons.Melee), c, out _);
        Assert.Equal(1, s.MeleeStep);
        float view = 150f * MathF.PI / 180f;
        for (int k = 1; k < 60 && s.MeleeTime < 0.9f; k++) s = Combat.StepPlayer(s, new PlayerInput((uint)k, 0f, 0f, view, InputButtons.None), c, out _);
        Assert.Equal(1, s.MeleeStep);
        Assert.InRange(s.MeleeTime, 0.9f, 1.0f);
        return Deg(MeleeLock.Delta(0f, s.Yaw));
    }

    [Fact]
    public void A_steered_strike_turns_its_full_angle_on_the_faster_clock()
    {
        float faithful = SteeredTurn(SteerConfig(ContentExtras.None));
        float overhaul = SteeredTurn(SteerConfig(ContentExtras.MeleeOverhaul));
        output.WriteLine($"steered: faithful {faithful:0.00} degrees, overhaul {overhaul:0.00} degrees");
        Assert.Equal(90f, faithful, 1);   // 300 degrees a second x 0.3 s of window
        Assert.Equal(faithful, overhaul, 1);   // review R1: before the repair about two thirds (60)
    }

    /// <summary>A swing with one clip variant (HammerSwingTests' shape): 5 m of root motion, 4 m of it by the hit at 6.5 ticks of clip.</summary>
    static MeleeStep Lunge()
    {
        float duration = T(30.5f), hit = T(6.5f);
        var variant = new MeleeVariant(0f, Enumerable.Range(0, 61).Select(i =>
        {
            float t = duration * i / 60f;
            return 4f * Math.Clamp(t / hit, 0f, 1f) + 1f * Math.Clamp((t - hit) / (duration - hit), 0f, 1f);
        }).ToArray());
        return new MeleeStep(duration, hit, T(12.5f), T(18.5f), T(15.5f), T(21.5f), 0f, 0f, 3.5f) { Reach = new MeleeReach(0f, T(3f), 0f, hit, 3.5f, 0f, [variant]), LungeFactor = 1f };
    }

    static float LungeDistance(SimConfig c)
    {
        var s = Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true), c);
        s = Combat.StepPlayer(s, new PlayerInput(0, 0f, 0f, 0f, InputButtons.Melee), c, out _);
        for (int k = 1; k < 60 && s.MeleeStep > 0; k++) s = Combat.StepPlayer(s, new PlayerInput((uint)k, 0f, 0f, 0f, InputButtons.None), c, out _);
        Assert.Equal(0, s.MeleeStep);
        return new Vector2(s.Position.X, s.Position.Y).Length();
    }

    [Fact]
    public void A_lunge_covers_its_whole_distance_on_the_faster_clock()
    {
        var faithful = new SimConfig
        {
            MeleeSteps = [Lunge()], MeleeRange = 4f, MeleeConeDegrees = 60f, MeleeVerticalReach = 1.5f, MeleeLungeScale = 1f,
            RunSpeed = 6.5f, StrafeSpeed = 6f, BackSpeed = 4.5f, SprintSpeed = 10f, GroundTimeToMaxSpeed = 0.2f, MaxAcceleration = 100f,
        };
        float a = LungeDistance(faithful), b = LungeDistance(faithful with { Extras = ContentExtras.MeleeOverhaul });
        output.WriteLine($"lunge: faithful {a:0.000} m, overhaul {b:0.000} m");
        Assert.True(a > 1f, $"the faithful lunge moved only {a} m");
        Assert.Equal(a, b, 2);   // review R1: before the repair the slice (dt, 1.5 dt] of the clip was skipped
    }

    // ---------------------------------------------------------------- R8: the light string's last hit

    static readonly ReactionEntry Interrupt = new(0f, ReactionKind.Interrupt);
    static readonly MeleeStep Light = new MeleeStep(T(30.5f), T(6.5f), T(12.5f), T(18.5f), T(15.5f), T(21.5f), 10f, 5f, 3.5f)
        { PrimaryReaction = Interrupt, SecondaryReaction = Interrupt, NoReactFrom = T(5.5f), NoReactTo = T(8.5f) };
    static readonly MeleeStep Stomp = new MeleeStep(T(40.5f), T(9.5f), 0f, 0f, T(25.5f), T(29.5f), 0f, 0f, 3.5f) { InPlace = true };

    static readonly SimConfig Overhaul = new()
    {
        Cancel = CancelLive.Of(CancelData.Baseline),
        Classes =
        [
            new ClassLoadout("tactical", -1, -1, [Light, Light, Light with { StringEnd = true }]) { Side = Team.SpaceMarines },
            new ClassLoadout("victim", -1, -1, [Light]) { Side = Team.Chaos },
            new ClassLoadout("stomper", -1, -1, [Stomp]) { Side = Team.Chaos },
            new ClassLoadout("roller", -1, -1, [Light]) { Side = Team.Chaos, Evade = 0 },
            new ClassLoadout("charger", -1, -1, [Light]) { Side = Team.Chaos, MeleeRush = RushTests.Spec },
            new ClassLoadout("hopper", -1, -1, [Light]) { Side = Team.Chaos, JumpPack = 0 },
        ],
        Evades = [EvadeTests.Roll with { TargetableModeTime = 0.3f, CollisionModeTime = 0.2f }],
        JumpPacks = [JumpPackTests.Pack],
        Reactions = Reaction.Placeholders,
        MeleeRange = 6f, MeleeConeDegrees = 60f, MeleeVerticalReach = 1.5f,
        HealthMax = 1000f, ShieldMax = 0f, HealthRegenDelay = 1e6f,
        Extras = ContentExtras.MeleeOverhaul,
    };

    const int Victim = 1, Stomper = 2, Roller = 3, Charger = 4, Hopper = 5;

    [Fact]
    public void The_last_hit_of_a_light_string_pushes_two_metres_without_a_reaction()
    {
        var w = new World(Overhaul, null, [new SpawnPoint(Vector3.Zero, 0f), new SpawnPoint(new Vector3(0, 1.5f, 0), 0f)]);
        w.Spawn(1, 0);
        w.Spawn(2, Victim);
        var flinches = new List<(int Tick, float Y)>();
        float before = w.Players[2].Position.Y;
        for (int k = 0; k < 60; k++)
        {
            int tick = k;
            w.Step(id => new PlayerInput((uint)tick, 0f, 0f, id == 1 ? 0f : MathF.PI, id == 1 && tick is 0 or 9 or 18 ? InputButtons.Melee : InputButtons.None));
            Assert.DoesNotContain(w.LastReactions, r => r.Target == 2);   // the owner's 2026-11-01 rule: a light hit, the last one too, starts no reaction
            if (w.LastFlinches.Any(f => f.Source == 1 && f.Target == 2)) flinches.Add((k, w.Players[2].Position.Y));
        }
        Assert.Equal(3, flinches.Count);
        float total = w.Players[2].Position.Y - before;
        output.WriteLine($"string pushes: hits at ticks {string.Join(", ", flinches.Select(f => f.Tick))}; moved {total:0.000} m in all");
        Assert.Equal(0.75f + 0.75f + 2f, total, 2);   // owner's card 2026-12-21: the light finisher 2 m (before: 5 m)
    }

    // ---------------------------------------------------------------- R8: protected states refuse the light push

    static PlayerState Fresh(int cls) => Combat.Respawned(new PlayerState(2, new Vector3(0, 2, 0), Vector3.Zero, MathF.PI, true) { Class = cls, Team = Team.Chaos }, Overhaul);

    static readonly ReactionEntry LightPushEntry = new(0f, ReactionKind.None, Backward: 0.75f, Duration: 0.15f);

    public static readonly TheoryData<string> Protected = new() { "brace", "stomp", "evade", "charge", "flight" };

    static PlayerState ProtectedState(string what)
    {
        var s = what switch
        {
            "brace" => Fresh(Victim) with { Brace = BracePhase.Braced },
            "stomp" => Fresh(Stomper) with { MeleeStep = 1, MeleeTime = T(3f) },
            "evade" => Fresh(Roller) with { EvadeTicks = 1 },
            "charge" => Fresh(Charger) with { Rush = RushPhase.Rush, RushTicks = 1 },
            "flight" => Fresh(Hopper) with { Jump = JumpPhase.Ascent, JumpTicks = 3, Grounded = false },
            _ => throw new ArgumentException(what),
        };
        if (what == "evade") Assert.True(Evade.HyperArmour(s, Overhaul), "the roll's hyper armour");
        if (what == "charge") Assert.True(Rush.HyperArmour(s, Overhaul), "the charge's hyper armour");
        if (what == "stomp") Assert.True(Combat.MeleeStepOf(Overhaul, s) is { InPlace: true }, "the in-place stomp");
        return s;
    }

    [Theory]
    [MemberData(nameof(Protected))]
    public void A_light_push_is_refused_on_a_protected_player(string what)
    {
        var s = ProtectedState(what);
        var after = LightPush.Start(s, Overhaul, LightPushEntry, new Vector2(0, 1));
        Assert.Equal(s, after);   // owner's card 2026-12-21: no push on them
        Assert.False(LightPush.Active(after));
        // An unprotected player takes it.
        Assert.True(LightPush.Active(LightPush.Start(Fresh(Victim), Overhaul, LightPushEntry, new Vector2(0, 1))));
    }

    [Theory]
    [MemberData(nameof(Protected))]
    public void A_light_push_under_way_stops_when_the_player_becomes_protected(string what)
    {
        var pushed = LightPush.Start(Fresh(Victim), Overhaul, LightPushEntry, new Vector2(0, 1));
        Assert.True(LightPush.Active(pushed));
        var s = ProtectedState(what) with { PushYaw = pushed.PushYaw, PushDistance = pushed.PushDistance, PushTicks = pushed.PushTicks };
        var moved = LightPush.Move(s, Overhaul, null);
        Assert.Equal(s.Position, moved.Position);   // not moved
        Assert.Equal((0, 0, 0), (moved.PushYaw, moved.PushDistance, moved.PushTicks));   // and the push is dropped
    }

    // ---------------------------------------------------------------- R7: a running light push round-trips the own record and steps alike

    [Fact]
    public void A_running_light_push_round_trips_the_own_record_and_the_client_steps_it_as_the_server()
    {
        // review R7: the prediction test skips 16 ticks after each hit, so a light push (5 ticks; the string's last, 8) was never compared while it ran. Here the server's state mid-push (the
        // string's last hit, after which nothing else hits the victim) goes through the own record and the client steps it with the victim's inputs, tick for tick against the world.
        var w = new World(Overhaul, null, [new SpawnPoint(Vector3.Zero, 0f), new SpawnPoint(new Vector3(0, 1.5f, 0), 0f)]);
        w.Spawn(1, 0);
        w.Spawn(2, Victim);
        static PlayerInput VictimInput(uint tick) => new(tick, 0.3f, 0f, MathF.PI, InputButtons.None);   // strafing while pushed
        int hits = 0, compared = 0;
        PlayerState? predicted = null;
        for (int k = 0; k < 60; k++)
        {
            int tick = k;
            w.Step(id => id == 1 ? new PlayerInput((uint)tick, 0f, 0f, 0f, tick is 0 or 9 or 18 ? InputButtons.Melee : InputButtons.None) : VictimInput((uint)tick));
            if (w.LastFlinches.Any(f => f.Source == 1 && f.Target == 2)) hits++;
            var real = w.Players[2];
            if (predicted is { } p)
            {
                predicted = Combat.StepPlayer(p, VictimInput((uint)k), Overhaul, out _);
                Assert.Equal(real, predicted);
                compared++;
                if (!LightPush.Active(real) && compared > 3) break;
            }
            else if (hits == 3 && LightPush.Active(real) && real.PushTicks >= 2)
            {
                var back = Assert.IsType<Snapshot>(Protocol.Read(Protocol.Write(new Snapshot((uint)k, (uint)k, 1, [real], Self: 2)))).Players[0];
                Assert.Equal(real, back);
                predicted = back;
                output.WriteLine($"round trip at tick {k}: push {real.PushDistance}/16 m over {real.PushTicks} ticks left");
            }
        }
        output.WriteLine($"ticks compared after the round trip: {compared}");
        Assert.True(compared >= 5, $"only {compared} ticks compared");
    }
}
