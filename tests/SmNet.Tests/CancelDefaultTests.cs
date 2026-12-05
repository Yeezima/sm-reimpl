using System.Numerics;
using SmSim;
using Xunit.Abstractions;

namespace SmNet.Tests;

/// <summary>
/// The owner's 12-05 export as the Classic PvP default (spec "Cancel table"; owner 2026-12-05: "make this the default cancel animation matrix for the coming shipped release"): what it differs from the
/// baseline in (37 cells: the export minus 1.1, 1.2 and 3.1, which stay queued, owner card "Combos chain"; the aim cells 3.7, 7.7, 9.7 and 38.7 window 0.3 s-end, owner card "Aim ends after 0.3 s";
/// the 11-23 default's own 1.3, 6.1 and 9.1 kept), and what the cells do in play with the shipped table.
/// Cells are (action in progress) x (input); the seconds are into the action in progress. Synthetic clips only.
/// </summary>
public class CancelDefaultTests(ITestOutputHelper output)
{
    /// <summary>The cells the shipped default differs from the baseline in: (row id, column id, the shipped cell). A window with no times is open for the whole action (the gate's reading).</summary>
    internal static readonly (string Row, string Col, CancelCell Cell)[] ExportCells =
    [
        ("melee_light", "charge", new(CancelState.Window, 500)),
        ("melee_light", "fire", new(CancelState.Window, 300)),
        ("melee_light", "aim", new(CancelState.Window, 300)),
        ("melee_light", "switch", new(CancelState.Window, 300)),
        ("melee_light", "stab", new(CancelState.Window)),
        ("melee_light_last", "fire", new(CancelState.Window, 300)),
        ("melee_light_last", "aim", new(CancelState.Window, 300)),
        ("melee_light_last", "switch", new(CancelState.Window, 300)),
        ("melee_light_last", "stab", new(CancelState.Window)),
        ("melee_heavy", "charge", new(CancelState.Window, 300)),
        ("melee_heavy", "fire", new(CancelState.Window, 300)),
        ("melee_heavy", "aim", new(CancelState.Window, 300)),
        ("melee_heavy", "switch", new(CancelState.Window, 300)),
        ("melee_heavy", "stab", new(CancelState.Window)),
        ("charge", "light", new(CancelState.Window, 300)),
        ("charge", "heavy", new(CancelState.Window)),
        ("charge", "fire", new(CancelState.Window, 300)),
        ("charge", "aim", new(CancelState.Window, 300)),
        ("charge", "switch", new(CancelState.Window, 300)),
        ("charge", "stab", new(CancelState.Window)),
        ("charge_sprint", "light", new(CancelState.Window, 1000)),
        ("charge_sprint", "heavy", new(CancelState.Window)),
        ("charge_sprint", "fire", new(CancelState.Window, 300)),
        ("charge_sprint", "aim", new(CancelState.Window, 300)),
        ("charge_sprint", "switch", new(CancelState.Window, 300)),
        ("charge_sprint", "stab", new(CancelState.Window)),
        ("charge_air", "aim", new(CancelState.Window, 300)),
        ("charge_air", "switch", new(CancelState.Window, 300)),
        ("dash_attack", "light", new(CancelState.Yes)),
        ("dash_attack", "heavy", new(CancelState.Window, 300)),
        ("dash_attack", "fire", new(CancelState.Window, 300)),
        ("dash_attack", "aim", new(CancelState.Window, 300)),
        ("dash_attack", "switch", new(CancelState.Window, 300)),
        ("dash_attack", "stab", new(CancelState.Window)),
        ("evade_roll", "switch", new(CancelState.Window, 300)),
        ("evade_hop", "switch", new(CancelState.Window)),
        ("melee_stab", "aim", new(CancelState.Window, 300)),
    ];

    internal static bool IsExportCell(int r, int c) => ExportCells.Any(e => CancelLayout.RowIndex(e.Row) == r && CancelLayout.ColIndex(e.Col) == c);

    const float Dt = 1f / 30f;
    internal const InputButtons F = InputButtons.Sprint | InputButtons.MeleeHeavy, Rmb = InputButtons.Sprint | InputButtons.Melee;

    /// <summary>A charge that lasts 3 s (the synthetic clip of RushTests ends the rush at 1 s, so a window opening at 1 s could never be seen in it).</summary>
    static readonly RushSpec LongRush = RushTests.Spec with
    {
        Rush = new("SM_BUL_Hit_M_long", [.. Enumerable.Range(0, 31).Select(k => new Vector2(0f, 30f * k / 30))], 3f, 3f, 0.6f, 0.5f, 1.0f),
    };

    static SimConfig Long(CancelData? table)
    {
        var c = RushTests.Config;
        return CancelGateTests.Plays(c with { Classes = [.. c.Classes.Select(k => k with { MeleeRush = LongRush })] }, table);
    }

    static PlayerState Fresh(SimConfig c, int cls = 0) => MeleeCancelTests.Fresh(c, cls);
    static PlayerState Step(PlayerState s, SimConfig c, InputButtons b = InputButtons.None, float my = 0f) => Combat.StepPlayer(s, new PlayerInput(0, 0f, my, 0f, b), c, out _);
    static PlayerState Idle(PlayerState s, SimConfig c, int ticks) { for (int i = 0; i < ticks; i++) s = Step(s, c); return s; }

    [Fact]
    public void The_shipped_default_is_the_baseline_plus_exactly_the_exported_cells()
    {
        Assert.Null(CancelData.ShippedError);
        Assert.True(CancelData.Shipped.DiffersFromBaseline);
        Assert.NotEqual(CancelData.Baseline.Hash, CancelData.Shipped.Hash);
        var diff = CancelData.Shipped.DiffAgainst(CancelData.Baseline);
        Assert.Equal(ExportCells.Length, diff.Count);
        foreach (var (row, col, cell) in ExportCells)
        {
            int r = CancelLayout.RowIndex(row), c = CancelLayout.ColIndex(col);
            Assert.True(r >= 0 && c >= 0, $"{row} x {col}");
            Assert.Equal(cell, CancelData.Shipped.Base(r, c));
            Assert.Contains(diff, d => d.Scope.IsBase && d.Row == r && d.Col == c && d.Cell == cell);
            Assert.NotEqual(CancelData.Baseline.Base(r, c), CancelData.Shipped.Base(r, c));
        }
        Assert.Equal("1.3 1.6 1.7 1.9 1.17 2.6 2.7 2.9 2.17 3.3 3.6 3.7 3.9 3.17 5.1 5.2 5.6 5.7 5.9 5.17 6.1 6.2 6.6 6.7 6.9 6.17 7.7 7.9 9.1 9.2 9.6 9.7 9.9 9.17 10.9 11.9 38.7",
            string.Join(" ", ExportCells.Select(e => CancelLayout.Number(CancelLayout.RowIndex(e.Row), CancelLayout.ColIndex(e.Col)))));
        // The evades' fire cells stay the baseline's (roll: no; heavy hop and jump-pack hop: window at RangedAt): move fire's code decides those for Extended (MoveFireNoEvadeShotTests).
        foreach (var row in new[] { "evade_roll", "evade_hop", "jp_hop" })
            Assert.Equal(CancelData.Baseline.Base(CancelLayout.RowIndex(row), CancelLayout.ColIndex("fire")), CancelData.Shipped.Base(CancelLayout.RowIndex(row), CancelLayout.ColIndex("fire")));
        Assert.True(CancelGate.Active(new SimConfig()));                                          // a default config plays the table
        Assert.False(CancelGate.Active(new SimConfig() with { Extras = ContentExtras.Musou }));   // never Musou Mode
    }

    // ---- 1.1, 1.2, 3.1: kept as the 11-23 default (queued), owner 2026-12-05 "Combos chain" ----

    [Fact]
    public void Light_presses_chain_X1_X2_X3_as_on_the_baseline()
    {
        // The 12-05 upload had these three cells as a window with no times (a light press restarted the swing at X1); the owner kept them queued: the string chains.
        Assert.Equal(CancelData.Baseline.Base(CancelLayout.RowIndex("melee_light"), CancelLayout.ColIndex("light")), CancelData.Shipped.Base(CancelLayout.RowIndex("melee_light"), CancelLayout.ColIndex("light")));
        Assert.Equal(CancelData.Baseline.Base(CancelLayout.RowIndex("melee_light"), CancelLayout.ColIndex("heavy")), CancelData.Shipped.Base(CancelLayout.RowIndex("melee_light"), CancelLayout.ColIndex("heavy")));
        Assert.Equal(CancelData.Baseline.Base(CancelLayout.RowIndex("melee_heavy"), CancelLayout.ColIndex("light")), CancelData.Shipped.Base(CancelLayout.RowIndex("melee_heavy"), CancelLayout.ColIndex("light")));
        // A three-step light string (the thunder hammer of Hammer180Tests, no stick): a press in each step's combo window chains it, and a press early in the swing is queued and chains at the window, as on the baseline.
        var def = Hammer180Tests.Hammer() with { Cancel = CancelLive.Of(CancelData.Shipped) };
        var old = Hammer180Tests.Hammer();
        foreach (var c in new[] { def, old })
        {
            var s = Hammer180Tests.Step(Hammer180Tests.Fresh(c), c, InputButtons.Melee);
            Assert.Equal(1, s.MeleeStep);
            s = Hammer180Tests.Chain(s, c);
            Assert.Equal(2, s.MeleeStep);
            s = Hammer180Tests.Chain(s, c);
            Assert.Equal(3, s.MeleeStep);
            var q = Hammer180Tests.Step(Hammer180Tests.Fresh(c), c, InputButtons.Melee);
            q = Hammer180Tests.Step(q, c, InputButtons.None);
            q = Hammer180Tests.Step(q, c, InputButtons.Melee);   // early in X1: queued, not a restart
            Assert.Equal(1, q.MeleeStep);
            Assert.True(q.MeleeTime > 0f, "an early light press restarted the swing");
            int k = 0;
            for (; k < 120 && q.MeleeStep == 1; k++) q = Hammer180Tests.Step(q, c, InputButtons.None);
            output.WriteLine($"{(ReferenceEquals(c, def) ? "shipped" : "baseline")}: X1 -> X2 -> X3 by window presses; an early press reached step {q.MeleeStep} after {k} ticks");
            Assert.Equal(2, q.MeleeStep);
        }
    }

    // ---- 1.3: a charge press during a light swing ----

    [Fact]
    public void A_charge_press_in_a_swing_is_refused_before_half_a_second_and_allowed_after()
    {
        var def = CancelGateTests.Plays(RushTests.Config, CancelData.Shipped);
        var old = CancelGateTests.Plays(RushTests.Config, null);
        int refused = 0, allowed = 0, oldAllowedEarly = 0;
        for (int k = 0; k < 24; k++)
        {
            PlayerState Run(SimConfig c, out PlayerState before) { var s = Idle(Step(Fresh(c), c, InputButtons.Melee), c, k); before = s; return Step(s, c, F, 1f); }
            var after = Run(def, out var b);
            var oldAfter = Run(old, out _);
            if (b.MeleeStep == 0) break;
            float t = b.MeleeTime;
            if (t < 0.5f - 1e-3f) { refused++; Assert.NotEqual(RushPhase.Rush, after.Rush); if (oldAfter.Rush == RushPhase.Rush) oldAllowedEarly++; }
            else { allowed++; Assert.Equal(RushPhase.Rush, after.Rush); Assert.Equal(0, after.MeleeStep); }
        }
        Assert.True(refused >= 10 && allowed >= 3, $"refused {refused}, allowed {allowed}");
        Assert.True(oldAllowedEarly >= 5, "the baseline lets the charge in as soon as the hit has landed (0.2 s)");
    }

    // ---- 5.1 (and 6.1, a row the gate does not read: the sprint-RMB charge plays row 5): a light press during a charge, window 0.3 s-end ----

    [Theory]
    [InlineData(false)]   // started with F (heavy) + Shift + W
    [InlineData(true)]    // started with the sprint-RMB charge (cell 6.1's row is "charge_sprint")
    public void A_light_press_in_a_charge_is_refused_before_0_3_s_and_ends_it_into_a_swing_after(bool rmbStart)
    {
        var def = Long(CancelData.Shipped);
        var old = Long(null);
        int refused = 0, allowed = 0, oldAllowedEarly = 0;
        for (int k = 0; k < 60; k += 2)
        {
            PlayerState Run(SimConfig c, out PlayerState before) { var s = Idle(Step(Fresh(c), c, rmbStart ? Rmb : F, 1f), c, k); before = s; return Step(s, c, InputButtons.Melee); }
            var after = Run(def, out var b);
            var oldAfter = Run(old, out _);
            Assert.Equal(RushPhase.Rush, b.Rush);
            float t = b.RushTicks * Dt;
            if (t < 0.3f - 1e-3f)
            {
                refused++;
                Assert.Equal(RushPhase.Rush, after.Rush);          // the charge runs on
                Assert.Equal(0, after.MeleeStep);                  // no swing
                Assert.False(after.MeleeQueued);
                if (oldAfter.Rush != RushPhase.Rush && oldAfter.MeleeStep == 1) oldAllowedEarly++;
            }
            else
            {
                allowed++;
                Assert.NotEqual(RushPhase.Rush, after.Rush);       // the charge ends...
                Assert.Equal(1, after.MeleeStep);                  // ...and the swing starts on the same tick
            }
        }
        output.WriteLine($"{(rmbStart ? "RMB" : "F")} start: refused {refused}, allowed {allowed}, baseline allowed early {oldAllowedEarly}");
        Assert.True(refused >= 4 && allowed >= 20, $"refused {refused}, allowed {allowed}");
        Assert.True(oldAllowedEarly >= 3, "the baseline ends a charge for a light press at any tick");
    }

    // ---- 9.1: a light press during an aerial tackle ----

    static (PlayerState InTackle, PlayerState After) TackleThenLight(SimConfig c, int idle)
    {
        var s = Step(Fresh(c), c, InputButtons.Jump, 1f);
        s = Step(s, c, InputButtons.None, 1f);
        while (s.EvadeTicks < 10) s = Step(s, c, InputButtons.None);
        s = Step(s, c, InputButtons.Melee, 1f);
        Assert.Equal(RushPhase.DashAttack, s.Rush);
        s = Step(s, c);                                            // release: the next press is a fresh one
        for (int i = 0; i < idle; i++) s = Step(s, c);
        var inTackle = s;
        return (inTackle, Step(s, c, InputButtons.Melee));
    }

    [Fact]
    public void A_light_press_in_an_aerial_tackle_ends_it_into_a_swing_at_once()
    {
        var def = CancelGateTests.Plays(JumpPackAttackTests.Config, CancelData.Shipped);
        var old = CancelGateTests.Plays(JumpPackAttackTests.Config, null);
        int cut = 0, oldHeld = 0;
        for (int idle = 0; idle < 6; idle++)
        {
            var (inTackle, after) = TackleThenLight(def, idle);
            if (inTackle.Rush != RushPhase.DashAttack) break;      // the tackle is over
            cut++;
            Assert.NotEqual(RushPhase.DashAttack, after.Rush);
            Assert.Equal(1, after.MeleeStep);
            var (_, oldAfter) = TackleThenLight(old, idle);
            if (oldAfter.Rush == RushPhase.DashAttack && oldAfter.MeleeStep == 0) oldHeld++;
        }
        Assert.True(cut >= 2, $"only {cut} ticks of the tackle probed");
        output.WriteLine($"cut {cut} ticks; the baseline held the press for {oldHeld} of them");
    }

    // ---- 5.6, 5.7, 9.6: fire and aim during a charge and an aerial tackle, window 0.3 s-end ("Nothing until 0.3 s") ----

    internal static PlayerState StepE(PlayerState s, SimConfig c, InputButtons b, float my, out SelfEvents e) => Combat.StepPlayer(s, new PlayerInput(0, 0f, my, 0f, b), c, out e);

    /// <summary>A charge started by F with Shift + W, <paramref name="idle"/> ticks of it, then one tick with <paramref name="press"/>: the state before that tick and after it, and whether it fired.</summary>
    internal static (PlayerState Before, PlayerState After, bool Fired) ChargeThen(SimConfig c, int cls, int idle, InputButtons press, WeaponSlot? slot = null)
    {
        var s = Fresh(c, cls);
        if (slot is { } sl) s = s with { Slot = sl };
        s = StepE(s, c, F, 1f, out _);
        Assert.Equal(RushPhase.Rush, s.Rush);
        for (int i = 0; i < idle; i++) s = StepE(s, c, InputButtons.None, 0f, out _);
        var before = s;
        s = StepE(s, c, press, 0f, out var e);
        return (before, s, e.Fired);
    }

    /// <summary>The faithful rules (no move fire); Extended's move fire: <c>MoveFireCancelDefaultTests</c> (added content).</summary>
    [Fact]
    public void A_fire_press_in_a_charge_does_nothing_before_0_3_s_and_ends_it_and_fires_after()
    {
        const bool moveFire = false;
        var c = Long(CancelData.Shipped);
        int cls = 0;
        WeaponSlot? slot = null;
        int refused = 0, ended = 0;
        for (int idle = 1; idle < 25; idle++)
        {
            var (before, after, fired) = ChargeThen(c, cls, idle, InputButtons.Fire, slot);
            if (before.Rush != RushPhase.Rush) break;
            float t = before.RushTicks * Dt;
            if (t < 0.3f - 1e-3f)
            {
                refused++;
                Assert.False(fired, $"t {t:F3}: a shot before 0.3 s");
                Assert.Equal(RushPhase.Rush, after.Rush);
                Assert.True(after.FireHeld, "the dropped press stays held (no shot on a later tick without a new press)");
            }
            else
            {
                ended++;
                Assert.NotEqual(RushPhase.Rush, after.Rush);
                // Move fire (first shot): the shot leaves on that tick. The faithful rules keep the raise wait after the charge lowered the weapon: the held trigger fires once it is up.
                if (moveFire) Assert.True(fired, $"t {t:F3}: no shot on the tick the charge ended");
                else
                {
                    var s = after; bool any = fired;
                    for (int k = 0; k < 15 && !any; k++) { s = StepE(s, c, InputButtons.Fire, 0f, out var e); any = e.Fired; Assert.Equal(RushPhase.None, s.Rush); }
                    Assert.True(any, $"t {t:F3}: no shot after the charge ended");
                }
            }
            output.WriteLine($"move fire {moveFire}: fire at {t:F3} s -> rush {after.Rush}, fired {fired}");
        }
        Assert.True(refused >= 7 && ended >= 3, $"refused {refused}, ended {ended}");
    }

    // ---- prediction ----

    [Fact]
    public void Prediction_parity_the_self_step_and_the_server_step_agree_through_swing_then_charge_with_the_shipped_table()
    {
        // The same sequence through the server's step (StepPlayer) and the client's prediction (StepSelf) must give identical states every tick:
        // a swing, a charge press at 0.2 s (refused) and at 0.57 s (starts; since the 11-23 export no light press in the swing, which would queue the next step as the baseline does), then a light press 0.27 s into the charge (refused) and 1.07 s in (ends it and swings).
        var c = Long(CancelData.Shipped);
        PlayerInput In(int t) => t switch
        {
            0 => new(0, 0f, 0f, 0f, InputButtons.Melee),
            6 => new(0, 0f, 1f, 0f, F),
            17 => new(0, 0f, 1f, 0f, F),
            25 => new(0, 0f, 0f, 0f, InputButtons.Melee),
            55 => new(0, 0f, 0f, 0f, InputButtons.Melee),
            _ => new(0, 0f, 0f, 0f, InputButtons.None),
        };
        var a = Fresh(c); var b = Fresh(c);
        bool charged = false, swungAfter = false;
        for (int t = 0; t < 110; t++)
        {
            var input = In(t) with { Tick = (uint)t };
            a = Combat.StepPlayer(a, input, c, out _);
            b = Combat.StepSelf(b, input, c, out _, out _);
            Assert.Equal(a, b);
            if (t is >= 6 and <= 16) Assert.NotEqual(RushPhase.Rush, a.Rush);
            if (t is >= 18 and < 55) charged |= a.Rush == RushPhase.Rush;
            if (t == 25) Assert.Equal(RushPhase.Rush, a.Rush);
            if (t == 55) swungAfter = a.MeleeStep == 1 && a.Rush != RushPhase.Rush;
        }
        Assert.True(charged);
        Assert.True(swungAfter);
    }
}
