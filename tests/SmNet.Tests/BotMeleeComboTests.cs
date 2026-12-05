using System.Numerics;
using SmBots;
using SmContent;
using SmSim;
using Xunit.Abstractions;
using static SmNet.Tests.Extras.FirstShot.MoveFireKit;

namespace SmNet.Tests;

/// <summary>
/// Bot rollback R1 (owner 2026-12-06: melee "like they did before the bot overhaul" and working "with the latest animation cancel matrix"; he saw "Combos stall or break"): a Classic
/// bot's melee string against a target that hovers at the edge of its melee distance, under the code's baseline table and the shipped 12-05 default
/// (<see cref="ClassicBotBrain"/>'s combo keep and cancel hold, ClassicBotBrain.MeleeCombo.cs). Synthetic classes (<see cref="MoveFireKit"/>: a three-step light string, 1.5 s each,
/// hit 0.3 s, combo window 0.5-0.8 s, RangedAt 0.45 s); no install data.
/// </summary>
public class BotMeleeComboTests(ITestOutputHelper output)
{
    /// <summary>A flat world without collision: the bot (player 1, Space Marines) and one enemy (player 2, Chaos) the test moves.</summary>
    internal sealed class DuelWorld(SimConfig c) : IBotWorldView
    {
        public PlayerState Me;
        public PlayerState Enemy;
        public int PlayerId => 1;
        public PlayerState Predicted => Me;
        public IReadOnlyList<PlayerState> Others => [Enemy];
        public double ConnectedFor { get; set; }
        public SimConfig? Config => c;
        public CollisionWorld? Collision => null;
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
        public float AimHeightOf(PlayerState target) => ClassicBotBrain.BotTargetHeight;
        public BotWork Work { get; } = new();

        public static DuelWorld Make(SimConfig c, int cls, float enemyAt)
        {
            var w = new DuelWorld(c) { Me = Fresh(c, cls, WeaponSlot.Ranged) with { Team = Team.SpaceMarines } };
            w.Enemy = Fresh(c, Tactical, WeaponSlot.Ranged) with { PlayerId = 2, Team = Team.Chaos, Position = new Vector3(0f, enemyAt, 0f) };
            return w;
        }
    }

    /// <summary>One tick of the host loop: the brain's input through its final hold, stepped by the simulation.</summary>
    internal static PlayerInput Tick(ClassicBotBrain brain, DuelWorld world, SimConfig c, int k)
    {
        world.ConnectedFor = k * Dt;
        var sent = brain.Hold(brain.Step((uint)k));
        world.Me = Combat.StepPlayer(world.Me, sent, c, out _);
        return sent;
    }

    sealed record Run(int Strings, int Cuts, int EarlyCuts, int Holds, List<string> Log);

    /// <summary>
    /// 20 s of a Tactical bot against an enemy kept <paramref name="near"/> m ahead, swinging out to <paramref name="near"/> + <paramref name="swing"/> m on a 2 s cycle. Strings: attacks
    /// that reached step 3. Cuts: attacks ended before their clip's end on a tick whose input held Fire, Aim or Switch; early: before the step's RangedAt.
    /// </summary>
    static Run Duel(CancelData table, float near, float swing, params string[] args)
    {
        var c = CancelGateTests.Plays(Faithful, table);
        var world = DuelWorld.Make(c, Tactical, near);
        var brain = new ClassicBotBrain(world, new BotArgs(args), new ClassicBotOptions(), BotLog.None);
        var log = new List<string>();
        int strings = 0, cuts = 0, early = 0;
        for (int k = 0; k < 600; k++)
        {
            var before = world.Me;
            var sent = Tick(brain, world, c, k);
            float off = swing * MathF.Max(0f, MathF.Sin(k * Dt * MathF.PI));
            world.Enemy = world.Enemy with { Position = world.Me.Position + new Vector3(0f, near + off, 0f) };
            var me = world.Me;
            if (me.MeleeStep == 3 && before.MeleeStep != 3) strings++;
            bool gun = (sent.Buttons & (InputButtons.Fire | InputButtons.Aim | InputButtons.Switch)) != 0;
            if (before.MeleeStep > 0 && me.MeleeStep == 0 && Combat.MeleeStepOf(c, before) is { } step && before.MeleeTime + Dt < step.Duration - 1e-4f && gun)
            {
                cuts++;
                if (before.MeleeTime + Dt < step.RangedAt - 1e-4f) early++;
                log.Add($"tick {k}: step {before.MeleeStep} cut at {before.MeleeTime + Dt:F2} s by {sent.Buttons}");
            }
        }
        return new Run(strings, cuts, early, brain.MeleeCancelHolds, log);
    }

    [Fact]
    public void The_shipped_table_lets_Fire_end_a_light_attack_from_0_3_s_where_the_baseline_waits_for_RangedAt()
    {
        // The cause the bots ran into (the table itself is not changed by the fix): Fire held from the press on.
        int EndTick(CancelData table)
        {
            var c = CancelGateTests.Plays(Faithful, table);
            var s = Fresh(c, Tactical, WeaponSlot.Ranged);
            s = Combat.StepPlayer(s, new PlayerInput(0, 0f, 0f, 0f, InputButtons.Melee), c, out _);
            for (int k = 1; k < 60; k++)
            {
                s = Combat.StepPlayer(s, new PlayerInput((uint)k, 0f, 0f, 0f, InputButtons.Fire), c, out _);
                if (s.MeleeStep == 0) return k;
            }
            return -1;
        }
        int shipped = EndTick(CancelData.Shipped), baseline = EndTick(CancelData.Baseline);
        output.WriteLine($"a light attack with Fire held ends on tick {shipped} (shipped) and {baseline} (baseline)");
        Assert.InRange(shipped * Dt, 0.3f - 1e-3f, 0.3f + Dt + 1e-3f);
        Assert.InRange(baseline * Dt, 0.45f - 1e-3f, 0.45f + Dt + 1e-3f);
    }

    public static TheoryData<bool, float> Hover => new() { { true, 1.5f }, { false, 1.5f }, { true, 0f }, { false, 0f } };

    [Theory]
    [MemberData(nameof(Hover))]
    public void A_bot_s_string_runs_to_its_third_step_with_no_cut_when_the_target_hovers_at_the_melee_distance(bool shipped, float swing)
    {
        // Near 2.2 m, swinging out to 3.7 m: past the 3 m melee distance, inside the 4.5 m combo keep.
        var run = Duel(shipped ? CancelData.Shipped : CancelData.Baseline, 2.2f, swing);
        foreach (var l in run.Log) output.WriteLine(l);
        output.WriteLine($"strings {run.Strings}, cuts {run.Cuts} (early {run.EarlyCuts}), cancel holds {run.Holds}");
        Assert.True(run.Strings >= 5, $"only {run.Strings} strings reached step 3 in 20 s");
        Assert.Equal(0, run.Cuts);
        if (!shipped) Assert.Equal(0, run.Holds);   // the hold acts only where the table plays
    }

    [Fact]
    public void The_restore_switch_shows_the_break_the_owner_saw_strings_cut_under_the_shipped_table()
    {
        // --bot-old-combo: the bot's melee input timing before the rollback. Under the shipped table the hovering target sends it to its gun mid-string and the Fire window cuts the attack
        // before its RangedAt; under the baseline table the same bot's cuts come no earlier than RangedAt.
        var shipped = Duel(CancelData.Shipped, 2.2f, 1.5f, "--bot-old-combo");
        var baseline = Duel(CancelData.Baseline, 2.2f, 1.5f, "--bot-old-combo");
        foreach (var l in shipped.Log) output.WriteLine($"shipped: {l}");
        output.WriteLine($"old timing: shipped strings {shipped.Strings}, cuts {shipped.Cuts} (early {shipped.EarlyCuts}); baseline strings {baseline.Strings}, cuts {baseline.Cuts} (early {baseline.EarlyCuts})");
        Assert.True(shipped.EarlyCuts > 0, "the old timing showed no early cut under the shipped table: the repro no longer reproduces");
        Assert.Equal(0, baseline.EarlyCuts);
        Assert.Equal(0, shipped.Holds);
        var fixedRun = Duel(CancelData.Shipped, 2.2f, 1.5f);
        Assert.True(shipped.Cuts > 0);
        Assert.Equal(0, fixedRun.Cuts);   // the same scenario with the rollback's timing: no attack cut at all
    }

    [Fact]
    public void A_target_that_really_leaves_ends_the_string_but_never_before_the_attack_s_RangedAt()
    {
        // Near 2.5 m, swinging out to 7 m: beyond the combo keep for about half of each cycle, so the bot goes back to its gun.
        var run = Duel(CancelData.Shipped, 2.5f, 4.5f);
        foreach (var l in run.Log) output.WriteLine(l);
        output.WriteLine($"strings {run.Strings}, cuts {run.Cuts} (early {run.EarlyCuts}), cancel holds {run.Holds}");
        Assert.Equal(0, run.EarlyCuts);
        Assert.True(run.Holds > 0, "the gunfight never needed the hold: the scenario did not leave the keep distance mid-attack");
    }
}
