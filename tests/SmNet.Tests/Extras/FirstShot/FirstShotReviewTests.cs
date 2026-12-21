using System.Numerics;
using SmSim;
using Xunit.Abstractions;
using static SmNet.Tests.Extras.FirstShot.FirstShotKit;

namespace SmNet.Tests.Extras.FirstShot;

/// <summary>
/// First shot: the tests the independent review of 2026-11-30 asked for (Warfront's profile, the Musou and spam melee branches with the flag, the hash pins, the windows the plan listed and the
/// first suite left out: the bull rush, the jump-pack dive and its recovery, a hit reaction).
/// </summary>
public class FirstShotReviewTests(ITestOutputHelper output)
{
    const InputButtons F = InputButtons.Fire, M = InputButtons.Melee, N = InputButtons.None;

    /// <summary>The kit on Warfront's profile (Musou + Warfront + Executions + FirstShot), and the same without the first-shot bit.</summary>
    static readonly SimConfig Warfront = Flag with { Extras = ContentProfiles.WarfrontProfile };
    static readonly SimConfig WarfrontNoFlag = Flag with { Extras = ContentProfiles.WarfrontProfile & ~ContentExtras.FirstShot };

    // ---------------------------------------------------------------- Warfront's profile

    [Fact]
    public void Warfront_runs_the_pistol_cancel_the_own_cut_and_the_sprint_pull()
    {
        Assert.True(Warfront.InstantFirstShot);
        // pistolPull: a bolt pistol press in a swing ends it and fires on the press tick.
        var s = Fresh(Warfront, PlainPistol);
        Step(ref s, Warfront, M);
        Step(ref s, Warfront, N);
        Assert.True(s.MeleeStep > 0);
        Assert.True(Step(ref s, Warfront, F).Fired);
        Assert.Equal(0, s.MeleeStep);
        // ownCut (R2): a plasma charge below its first firing stage, still held when the own swing starts, fires its tap on that tick.
        var p = Fresh(Warfront, AssaultPlasma);
        for (int k = 0; k < 3; k++) Step(ref p, Warfront, F);
        var e = Step(ref p, Warfront, F | M);
        Assert.True(e.Fired);
        Assert.True(p.MeleeStep > 0);
        Assert.False(p.Charging);
        // The sprint pull: a fresh press in a ground sprint fires on its tick and latches.
        var r = Fresh(Warfront, Tactical);
        for (int k = 0; k < 30; k++) Step(ref r, Warfront, InputButtons.Sprint, 0f, 1f);
        Assert.True(Step(ref r, Warfront, InputButtons.Sprint | F, 0f, 1f).Fired);
        Assert.Equal(SmSim.FirstShot.LatchTicks(Warfront), r.ReadyTicks);
        // Without the bit (the same Musou rules): none of the three.
        var q = Fresh(WarfrontNoFlag, Tactical);
        for (int k = 0; k < 30; k++) Step(ref q, WarfrontNoFlag, InputButtons.Sprint, 0f, 1f);
        Assert.False(Step(ref q, WarfrontNoFlag, InputButtons.Sprint | F, 0f, 1f).Fired);
    }

    [Fact]
    public void The_musou_and_spam_melee_branches_are_untouched_by_the_flag_without_a_trigger()
    {
        // Melee-only scripts (light presses before and after the hit: the spam queue and the Musou swing at Combat.cs's melee block): state for state the same with and without the flag.
        var rng = new Random(77);
        foreach (int cls in new[] { PlainPistol, AssaultBolt, Tactical })
            for (int run = 0; run < 40; run++)
            {
                var a = Fresh(Warfront, cls);
                var b = Fresh(WarfrontNoFlag, cls);
                for (int k = 0; k < 120; k++)
                {
                    var buttons = rng.Next(4) == 0 ? M : rng.Next(12) == 0 ? InputButtons.MeleeHeavy : N;
                    var input = new PlayerInput((uint)k, 0f, rng.Next(3) == 0 ? 1f : 0f, 0f, buttons);
                    a = Combat.StepPlayer(a, input, Warfront, out var ea);
                    b = Combat.StepPlayer(b, input, WarfrontNoFlag, out var eb);
                    Assert.Equal(b, a);
                    Assert.Equal(eb, ea);
                }
            }
    }

    [Fact]
    public void A_pistol_press_on_a_musou_swing_tick_ends_it_before_the_musou_branch()
    {
        // A Musou light press after the hit starts the next swing at once; a pistol press of that same tick under the flag ends the attack and fires first (the melee press is used up).
        var s = Fresh(Warfront, PlainPistol);
        Step(ref s, Warfront, M);
        for (int k = 0; k < 12; k++) Step(ref s, Warfront, N);   // past the hit (0.3 s)
        Assert.True(s.MeleeStep > 0);
        Assert.True(Step(ref s, Warfront, M | F).Fired);
        Assert.Equal(0, s.MeleeStep);
        var t = Fresh(WarfrontNoFlag, PlainPistol);
        Step(ref t, WarfrontNoFlag, M);
        for (int k = 0; k < 12; k++) Step(ref t, WarfrontNoFlag, N);
        Step(ref t, WarfrontNoFlag, M);
        Assert.True(t.MeleeStep > 0);   // without the flag the Musou swing starts
    }

    // ---------------------------------------------------------------- hash pins

    [Fact]
    public void The_extended_set_without_the_first_shot_bit_hashes_as_before_it()
    {
        Assert.Equal(0x22AA7182DFDADE65UL, (new SimConfig() with { Extras = ContentExtras.All & ~ContentExtras.FirstShot & ~ContentExtras.MeleeOverhaul }).Hash());   // melee-1221 M1: without the later MeleeOverhaul bit too; death screen M3b (2026-12-01): the spawn-list timers moved it (0x141DC5B87E297792UL before); barrel-shots-1213 recapture (was 0x7C13AFA5A1FEF101); barrel-shots-1213 measured-table recapture (was 0xAF29D0A06C062F1F)
    }

    [Fact]
    public void The_warfront_profile_hash_is_pinned()
    {
        ulong now = (new SimConfig() with { Extras = ContentProfiles.WarfrontProfile }).Hash();
        output.WriteLine($"warfront default 0x{now:X16}UL, without the bit 0x{(new SimConfig() with { Extras = ContentProfiles.WarfrontProfile & ~ContentExtras.FirstShot }).Hash():X16}UL");
        Assert.Equal(WarfrontPin, now);
    }

    const ulong WarfrontPin = 0xABA8934C75C0EB54UL;   // melee-1221 M1: the MeleeOverhaul flag (was 0x588C488B52AAF8F0);  plasma-vent-1206: the vent-anywhere-1206 line (0x65752D29DC9E381CUL before); recaptured 2026-12-01 (move fire, FirstShot.Version 2); 0x61C06F918B7F81EEUL with version 1 (2026-11-30); without the bit 0x6DCC61496B8E08E7UL; barrel-shots-1213 recapture (was 0x2C5F68C964410184); barrel-shots-1213 measured-table recapture (was 0x86C79B31B5882E3A)

    // ---------------------------------------------------------------- the missing windows

    /// <summary>The first tap tick (1..limit) that ever fires under <paramref name="c"/>, after <paramref name="setup"/>; the shots of a tap there.</summary>
    static int FirstLegal(SimConfig c, Func<SimConfig, (PlayerState S, Func<int, InputButtons> Hold, float My)> setup, int limit, out List<int> shotsThere)
    {
        shotsThere = [];
        for (int t = 1; t < limit; t++)
        {
            var shots = Taps(c, setup, t);
            if (shots.Count > 0) { shotsThere = shots; return t; }
        }
        return -1;
    }

    static List<int> Taps(SimConfig c, Func<SimConfig, (PlayerState S, Func<int, InputButtons> Hold, float My)> setup, int tap, int ticks = 120)
    {
        var (s, hold, my) = setup(c);
        var shots = new List<int>();
        for (int k = 0; k < ticks; k++)
            if (Step(ref s, c, hold(k) | (k == tap ? F : N), 0f, my).Fired) shots.Add(k);
        return shots;
    }

    void Window(string name, SimConfig faithful, SimConfig flag, Func<SimConfig, (PlayerState S, Func<int, InputButtons> Hold, float My)> setup, int limit = 100)
    {
        int first = FirstLegal(faithful, setup, limit, out var faithfulShots);
        Assert.True(first > 0, $"{name}: no legal tick");
        for (int t = 1; t < first; t++) Assert.Empty(Taps(flag, setup, t));
        Assert.Equal(first, Assert.Single(Taps(flag, setup, first)));
        output.WriteLine($"{name}: first legal tick {first}; faithful shot at {faithfulShots[0]}, flag at {first}");
    }

    [Fact]
    public void The_bull_rush_first_legal_tick()
    {
        // RushTests' charge class (a rifle): Shift + W, then F starts the rush on tick 0; every tap inside it fires nothing, the first legal one fires on its tick.
        var faithful = RushTests.Config with { Cancel = CancelLive.Of(CancelData.Baseline) };
        var flag = faithful with { Extras = ContentExtras.FirstShot, OldMoveFire = true };   // item 1's window (--old-move-fire); move fire fires during the charge (MoveFireChargeTests)
        (PlayerState, Func<int, InputButtons>, float) Setup(SimConfig c)
        {
            var s = Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true) { Class = 0 }, c);
            for (int k = 0; k < 30; k++) s = Combat.StepPlayer(s, new PlayerInput(0, 0f, 1f, 0f, InputButtons.Sprint), c, out _);
            return (s, k => k == 0 ? InputButtons.Sprint | InputButtons.MeleeHeavy : N, 1f);
        }
        var probe = Setup(flag).Item1;
        Step(ref probe, flag, InputButtons.Sprint | InputButtons.MeleeHeavy, 0f, 1f);
        Assert.NotEqual(RushPhase.None, probe.Rush);
        Window("bull rush", faithful, flag, Setup);
    }

    [Fact]
    public void The_jump_pack_dive_and_recovery_first_legal_tick()
    {
        // A jump (Space held), the sword slash's dive started below 8 m (a melee press in flight): the dive and its recovery hold the weapon (jumpBusy).
        var pack = JumpPackTests.Pack with { MaxPower = 110f, Slash = JumpPackFeelTests.Snappy };
        var faithful = Faithful with { JumpPacks = [pack] };
        var flag = faithful with { Extras = ContentExtras.FirstShot };
        (PlayerState, Func<int, InputButtons>, float) Setup(SimConfig c) => (Fresh(c, AssaultBolt), k => (k < 13 ? InputButtons.Jump : N) | (k == 14 ? M : N), 0f);
        // The dive really starts (the press tick takes the weapon).
        var probe = Fresh(flag, AssaultBolt);
        bool busy = false;
        var phases = new List<string>();
        for (int k = 0; k < 40; k++) { Step(ref probe, flag, (k < 13 ? InputButtons.Jump : N) | (k == 14 ? M : N)); busy |= probe.JumpSlash || JumpPack.Pounding(probe.Jump); phases.Add($"{k}:{probe.Jump}/{probe.Position.Z:F1}/{probe.MeleeStep}"); }
        Assert.True(busy, "no dive: " + string.Join(" ", phases));
        // Taps from the dive's press on: before the first legal tick nothing fires, on it the shot leaves on its tick.
        // (Taps before the dive's press fire in flight, legally: the sweep starts at the press's tick, 14.)
        int first = -1;
        for (int t = 14; t < 90 && first < 0; t++) if (Taps(faithful, Setup, t).Count > 0) first = t;
        Assert.True(first > 14, $"the dive's press tick fired: first {first}");
        for (int t = 14; t < first; t++) Assert.Empty(Taps(flag, Setup, t));
        Assert.Equal(first, Assert.Single(Taps(flag, Setup, first)));
        output.WriteLine($"dive: first legal tick {first}");
    }

    [Fact]
    public void A_hit_reaction_first_legal_tick()
    {
        (PlayerState, Func<int, InputButtons>, float) Setup(SimConfig c)
        {
            var s = Fresh(c, Tactical) with { Reaction = ReactionKind.Stun, ReactionDirection = ReactionDirection.Front, ReactionTicks = 0 };   // a holding reaction (an interrupt holds nobody: any input ends it)
            return (s, _ => N, 0f);
        }
        var probe = Setup(Flag).Item1;
        Step(ref probe, Flag, N);
        Assert.NotEqual(ReactionKind.None, probe.Reaction);
        // From tick 1 on (tick 0 is the reaction's first): the window rule, with taps that could also end the reaction's tail (the stick is idle).
        int first = FirstLegal(Faithful, Setup, 90, out _);
        Assert.True(first > 1);
        for (int t = 1; t < first; t++) Assert.Empty(Taps(Flag, Setup, t));
        Assert.Equal(first, Assert.Single(Taps(Flag, Setup, first)));
        output.WriteLine($"reaction: first legal tick {first}");
    }
}
