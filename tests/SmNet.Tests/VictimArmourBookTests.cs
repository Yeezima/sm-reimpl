using SmClient.ImpactRules;
using SmContent;

namespace SmNet.Tests;

/// <summary>hit-signatures part S: the client's book of other players' armour (engine-free; synthetic values).</summary>
public class VictimArmourBookTests
{
    const float Max = 100f, Regen = 4f;
    const int Bolter = 0;

    static VictimArmourBook Fresh(int id = 7, double now = 0)
    {
        var b = new VictimArmourBook();
        b.Seen(id, true, now, Max, Regen);
        return b;
    }

    [Fact]
    public void Never_seen_is_unknown_and_predicts_armour_first_sight_is_up()
    {
        var b = new VictimArmourBook();
        Assert.Null(b.Up(7, 0));
        Assert.Equal(HitStruck.Armour, b.Predict(7, 0, Bolter));
        b.Seen(7, true, 0, Max, Regen);
        Assert.True(b.Up(7, 0));
    }

    [Fact]
    public void A_health_mark_puts_him_down_and_the_next_hit_is_flesh()
    {
        // The F1 case: a chainsword health hit, a bolter hit on a bare target.
        var b = Fresh();
        b.Mark(7, 1.0, shield: false, health: true, Regen);
        Assert.False(b.Up(7, 1.1));
        Assert.Equal(HitStruck.Flesh, b.Predict(7, 1.1, Bolter));
        Assert.Equal(HitStruck.Flesh, b.Predict(7, 1.2, VictimArmourBook.LightMeleeKey));
    }

    [Fact]
    public void A_breaking_mark_by_a_third_player_puts_him_down()
    {
        var b = Fresh();
        b.Mark(7, 1.0, shield: true, health: true, Regen);
        Assert.False(b.Up(7, 1.0));
        Assert.Equal(HitStruck.Flesh, b.Predict(7, 1.05, Bolter));
    }

    [Fact]
    public void Shield_marks_keep_him_up_and_move_the_regeneration()
    {
        var b = Fresh();
        b.Mark(7, 1.0, shield: true, health: false, Regen);
        Assert.True(b.Up(7, 1.0));
        b.Mark(7, 2.0, shield: false, health: true, Regen);   // down at 2.0, back at 6.0
        Assert.False(b.Up(7, 5.9));
        b.Mark(7, 5.0, shield: false, health: true, Regen);   // another health hit moves it to 9.0
        Assert.False(b.Up(7, 8.9));
        Assert.True(b.Up(7, 9.0));
        Assert.Equal(HitStruck.Armour, b.Predict(7, 9.1, Bolter));   // regenerated: armour, the amount unknown (no break estimate)
    }

    [Fact]
    public void A_stale_shield_mark_after_a_down_does_not_raise_him()
    {
        // The report broke the armour; the earlier armour hit's mark is shown an interpolation delay later.
        var b = Fresh();
        b.Report(7, 1.0, 1, 5f, 10f, 0f, Regen, Bolter);
        b.Mark(7, 1.1, shield: true, health: false, Regen);
        Assert.False(b.Up(7, 1.2));
        Assert.Equal(HitStruck.Flesh, b.Predict(7, 1.2, Bolter));
    }

    [Fact]
    public void Reports_teach_the_per_hit_damage_and_a_lagged_burst_predicts_armour_breaking_flesh()
    {
        var b = Fresh();
        // Three armour hits of 10 from 100: per hit 10.
        b.Report(7, 1.0, 3, 30f, 0f, 70f, Regen, Bolter);
        b.Report(7, 1.5, 1, 55f, 0f, 15f, Regen, VictimArmourBook.HeavyMeleeKey);   // a heavy strike's damage does not change the bolter's
        Assert.Equal(HitStruck.Armour, b.Predict(7, 1.6, Bolter));     // est 15
        Assert.Equal(HitStruck.Breaking, b.Predict(7, 1.7, Bolter));   // est 5: within one hit
        Assert.Equal(HitStruck.Flesh, b.Predict(7, 1.8, Bolter));      // no report in between
    }

    [Fact]
    public void A_report_drops_the_predictions_it_answers()
    {
        var b = Fresh();
        b.Report(7, 1.0, 1, 10f, 0f, 40f, Regen, Bolter);
        Assert.Equal(HitStruck.Armour, b.Predict(7, 1.1, Bolter));   // est 40
        Assert.Equal(HitStruck.Armour, b.Predict(7, 1.2, Bolter));   // est 30
        Assert.Equal(HitStruck.Armour, b.Predict(7, 1.3, Bolter));   // est 20
        b.Report(7, 1.35, 2, 20f, 0f, 20f, Regen, Bolter);           // answers the first two; one (10) still queued
        Assert.Equal(HitStruck.Breaking, b.Predict(7, 1.4, Bolter)); // est 20 - 10 = 10
    }

    [Fact]
    public void An_unconfirmed_predicted_break_goes_up_again_after_the_window()
    {
        var b = Fresh();
        b.Report(7, 1.0, 1, 10f, 0f, 8f, Regen, Bolter);
        Assert.Equal(HitStruck.Breaking, b.Predict(7, 1.1, Bolter));
        Assert.False(b.Up(7, 1.1 + VictimArmourBook.PredictedExpiry - 0.01));
        Assert.True(b.Up(7, 1.1 + VictimArmourBook.PredictedExpiry));
        Assert.Equal(1, b.Ghosts);
        // A health mark confirms the break: no ghost.
        var c = Fresh();
        c.Report(7, 1.0, 1, 10f, 0f, 8f, Regen, Bolter);
        Assert.Equal(HitStruck.Breaking, c.Predict(7, 1.1, Bolter));
        c.Mark(7, 1.3, shield: true, health: true, Regen);
        Assert.False(c.Up(7, 2.5));
        Assert.Equal(0, c.Ghosts);
    }

    [Fact]
    public void A_death_forgets_him_a_respawn_is_up_with_the_maximum_and_prune_drops_the_gone()
    {
        var b = Fresh();
        b.Mark(7, 1.0, false, true, Regen);
        b.Seen(7, false, 2.0, Max, Regen);
        Assert.Null(b.Up(7, 2.0));
        b.Seen(7, true, 5.0, Max, Regen);
        Assert.True(b.Up(7, 5.0));
        b.Seen(8, true, 5.0, Max, Regen);
        b.Prune(id => id == 8);
        Assert.Null(b.Up(7, 5.0));
        Assert.True(b.Up(8, 5.0));
        Assert.Equal(1, b.Count);
    }

    [Fact]
    public void Light_and_heavy_melee_learn_apart_and_the_spawn_value_estimates_a_break()
    {
        var b = Fresh();
        b.Report(7, 1.0, 1, 20f, 0f, 80f, Regen, VictimArmourBook.LightMeleeKey);
        b.Report(7, 1.2, 1, 60f, 0f, 20f, Regen, VictimArmourBook.HeavyMeleeKey);
        Assert.Equal(HitStruck.Breaking, b.Predict(7, 1.3, VictimArmourBook.LightMeleeKey));   // 20 <= 20 + 0.5
        var c = Fresh();
        c.Report(7, 1.0, 1, 20f, 0f, 80f, Regen, VictimArmourBook.LightMeleeKey);
        Assert.Equal(HitStruck.Armour, c.Predict(7, 1.1, VictimArmourBook.HeavyMeleeKey));     // heavy not learned: armour
        // A stale report (over 2 s): no estimate, armour.
        var d = Fresh();
        d.Report(7, 1.0, 1, 10f, 0f, 5f, Regen, Bolter);
        Assert.Equal(HitStruck.Armour, d.Predict(7, 1.0 + VictimArmourBook.ReportFresh + 0.1, Bolter));
    }

    [Fact]
    public void A_shield_mark_by_someone_else_makes_the_amount_unknown()
    {
        var b = Fresh();
        b.Report(7, 1.0, 1, 10f, 0f, 15f, Regen, Bolter);
        b.Mark(7, 4.0, shield: true, health: false, Regen);   // 3 s later: the report is stale, someone else hit him
        Assert.Equal(HitStruck.Armour, b.Predict(7, 4.1, Bolter));
        Assert.Equal(HitStruck.Armour, b.Predict(7, 4.2, Bolter));   // no estimate, so no break predicted
    }

    [Fact]
    public void A_class_with_no_armour_starts_down_and_stays_down()
    {
        // Review F9: a ShieldMax of 0 starts down (flesh), and the regeneration never lifts him; a report of shield left still does.
        var b = new VictimArmourBook();
        b.Seen(7, true, 0, 0f, Regen);
        Assert.False(b.Up(7, 0));
        Assert.Equal(HitStruck.Flesh, b.Predict(7, 0.1, Bolter));
        Assert.False(b.Up(7, 100));
        b.Report(7, 101, 1, 5f, 0f, 10f, Regen, Bolter);
        Assert.True(b.Up(7, 101));
    }

    [Fact]
    public void The_book_reads_the_host_rules_body_armour_max_0_and_200_and_regeneration_off()
    {
        // Item 5 review M1 (2026-12-03): the book is fed from HitBars.BodyOf, which now applies the host rules as Loadouts.Body does (bars and report scale agree).
        var plain = new SmSim.SimConfig();
        float baseMax = HitBars.BodyOf(plain, null).ShieldMax, delay = HitBars.BodyOf(plain, null).ShieldRegenDelay;
        Assert.True(baseMax > 0f && delay > 0f);
        static VictimArmourBook Fed(SmSim.SimConfig c, double now)
        {
            var body = HitBars.BodyOf(c, null);
            var b = new VictimArmourBook();
            b.Seen(7, true, now, body.ShieldMax, VictimArmourBook.RegenDelayOf(body.ShieldRegenDelay, body.ShieldRegenRate));
            return b;
        }
        // Max armour 0 %: no armour at spawn, so the first hit is flesh and nothing lifts him.
        var none = SmSim.RuleSet.Apply(plain, SmSim.RuleSet.Default.With(SmSim.RuleId.ArmourMax, 0));
        Assert.Equal(0f, HitBars.BodyOf(none, null).ShieldMax);
        var b0 = Fed(none, 0);
        Assert.False(b0.Up(7, 0));
        Assert.Equal(HitStruck.Flesh, b0.Predict(7, 0.1, Bolter));
        Assert.False(b0.Up(7, 1000));
        // Max armour 200 %: the spawn estimate is twice the class's, so a hit that would break 100 % armour is armour here.
        var doubled = SmSim.RuleSet.Apply(plain, SmSim.RuleSet.Default.With(SmSim.RuleId.ArmourMax, 200));
        Assert.Equal(2f * baseMax, HitBars.BodyOf(doubled, null).ShieldMax);
        var b2 = Fed(doubled, 0);
        b2.Report(7, 1.0, 1, baseMax * 0.6f, 0f, baseMax * 1.4f, delay, Bolter);   // one hit took 60 % of a plain armour: 140 % left
        Assert.Equal(HitStruck.Armour, b2.Predict(7, 1.1, Bolter));                 // 140 - 60 = 80 left after it: armour
        Assert.Equal(HitStruck.Armour, b2.Predict(7, 1.2, Bolter));                 // 20 left after it: still armour
        Assert.Equal(HitStruck.Breaking, b2.Predict(7, 1.3, Bolter));               // the third breaks
        // Armour regeneration off: down once is down for the life, however long; a report of shield left still lifts him.
        var noRegen = SmSim.RuleSet.Apply(plain, SmSim.RuleSet.Default.With(SmSim.RuleId.ArmourRegen, 0));
        var nb = HitBars.BodyOf(noRegen, null);
        Assert.Equal(0f, nb.ShieldRegenRate);
        Assert.Equal(float.PositiveInfinity, VictimArmourBook.RegenDelayOf(nb.ShieldRegenDelay, nb.ShieldRegenRate));
        var br = Fed(noRegen, 0);
        br.Mark(7, 1.0, shield: false, health: true, VictimArmourBook.RegenDelayOf(nb.ShieldRegenDelay, nb.ShieldRegenRate));
        Assert.False(br.Up(7, 1.0 + delay + 1));
        Assert.Equal(HitStruck.Flesh, br.Predict(7, 1000, Bolter));
        br.Report(7, 1001, 1, 5f, 0f, 10f, VictimArmourBook.RegenDelayOf(nb.ShieldRegenDelay, nb.ShieldRegenRate), Bolter);
        Assert.True(br.Up(7, 1001));
        // With regeneration on, the same mark comes up again after the class delay (as before).
        var on = Fed(plain, 0);
        var pb = HitBars.BodyOf(plain, null);
        on.Mark(7, 1.0, shield: false, health: true, VictimArmourBook.RegenDelayOf(pb.ShieldRegenDelay, pb.ShieldRegenRate));
        Assert.True(on.Up(7, 1.0 + delay + 0.01));
    }

    [Fact]
    public void A_projectile_shot_reads_the_book_without_booking()
    {
        // Review F2: an own projectile or cone shot's effects only read Up (HitStruckRules.OwnShotBooks); booking it as well put its shield into the next hit-scan estimate early.
        const int Launcher = 1;
        static VictimArmourBook Learned()
        {
            var b = Fresh();
            b.Report(7, 0.9, 1, 10f, 0f, 25f, Regen, Launcher);
            b.Report(7, 1.0, 1, 10f, 0f, 15f, Regen, Bolter);   // 15 left, 10 a hit for both
            return b;
        }
        var read = Learned();
        Assert.True(read.Up(7, 1.1));                                       // the projectile shot's look
        Assert.Equal(HitStruck.Armour, read.Predict(7, 1.15, Bolter));       // 15 > 10 + 0.5: the bolter shot still strikes armour
        var booked = Learned();
        Assert.Equal(HitStruck.Armour, booked.Predict(7, 1.1, Launcher));   // what booking the projectile shot did
        Assert.Equal(HitStruck.Breaking, booked.Predict(7, 1.15, Bolter));  // ...the next bolter shot predicted a break before the projectile even landed
    }
}
