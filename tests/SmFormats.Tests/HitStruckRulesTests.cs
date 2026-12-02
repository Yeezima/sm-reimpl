using SmContent;
using SmSim;

namespace SmFormats.Tests;

/// <summary>hit-signatures part S: what a hit struck, and the posts each class makes (no armour post on a flesh hit, the owner's rule of 2026-11-30).</summary>
public class HitStruckRulesTests
{
    [Fact]
    public void Damage_classes_a_hit_by_what_it_took()
    {
        Assert.Equal(HitStruck.Armour, HitStruckRules.OfDamage(10f, 0f));
        Assert.Equal(HitStruck.Flesh, HitStruckRules.OfDamage(0f, 10f));
        Assert.Equal(HitStruck.Breaking, HitStruckRules.OfDamage(4f, 6f));
        Assert.Equal(HitStruck.Unknown, HitStruckRules.OfDamage(0f, 0f));
        // Values under the epsilon count as none.
        Assert.Equal(HitStruck.Armour, HitStruckRules.OfDamage(10f, HitFeedbackRules.DamageEpsilon / 2f));
        Assert.Equal(HitStruck.Flesh, HitStruckRules.OfDamage(HitFeedbackRules.DamageEpsilon / 2f, 3f));
        Assert.Equal(HitStruck.Unknown, HitStruckRules.OfDamage(HitFeedbackRules.DamageEpsilon / 2f, HitFeedbackRules.DamageEpsilon / 2f));
    }

    [Fact]
    public void A_report_classes_its_last_hit_not_the_frames_summed_damage()
    {
        // Review finding 1 (2026-12-02): one frame's report sums every hit (here an armoured A that kept armour, 30 shield, and a bare B, 20 health) but names only the last victim (B).
        // The sums read as the breaking hit; B's own hit is flesh (his armour bit false), and so is the post.
        float summedShield = 30f, summedHealth = 20f;
        Assert.Equal(HitStruck.Breaking, HitStruckRules.OfDamage(summedShield, summedHealth));   // the old rule: an armour post on a bare victim (the part S hole)
        Assert.Equal(HitStruck.Flesh, HitStruckRules.OfReport(lastArmoured: false, victimShield: 0f, healthDamage: summedHealth));
        // The same two hits the other way round (B first, A last, A keeps 40 shield): armour, though the sums took health.
        Assert.Equal(HitStruck.Armour, HitStruckRules.OfReport(lastArmoured: true, victimShield: 40f, healthDamage: summedHealth));
        // One victim: armour gone after an armoured hit that took health is the breaking hit; with no health taken it stays armour.
        Assert.Equal(HitStruck.Breaking, HitStruckRules.OfReport(true, 0f, 6f));
        Assert.Equal(HitStruck.Armour, HitStruckRules.OfReport(true, 0f, 0f));
        Assert.Equal(HitStruck.Armour, HitStruckRules.OfReport(true, HitFeedbackRules.DamageEpsilon / 2f, HitFeedbackRules.DamageEpsilon / 2f));
        Assert.Equal(HitStruck.Breaking, HitStruckRules.OfReport(true, HitFeedbackRules.DamageEpsilon / 2f, 1f));
        // Never unknown: every report hit has a class.
        foreach (bool armoured in new[] { false, true })
            foreach (float shield in new[] { 0f, 50f })
                foreach (float health in new[] { 0f, 10f })
                    Assert.NotEqual(HitStruck.Unknown, HitStruckRules.OfReport(armoured, shield, health));
    }

    [Fact]
    public void Marks_bits_and_own_states_class_the_same_way()
    {
        Assert.Equal(HitStruck.Armour, HitStruckRules.OfMark(true, false));
        Assert.Equal(HitStruck.Flesh, HitStruckRules.OfMark(false, true));
        Assert.Equal(HitStruck.Breaking, HitStruckRules.OfMark(true, true));
        Assert.Equal(HitStruck.Unknown, HitStruckRules.OfMark(false, false));
        Assert.Equal(HitStruck.Armour, HitStruckRules.OfBit(true));
        Assert.Equal(HitStruck.Flesh, HitStruckRules.OfBit(false));
        // The own player as the victim, one fall in the window (no bit: melee).
        Assert.Equal(HitStruck.Breaking, Own(null, (1.0, 12f, 100f), (1.1, 0f, 93f)));
        Assert.Equal(HitStruck.Armour, Own(null, (1.0, 12f, 100f), (1.1, 2f, 100f)));
        Assert.Equal(HitStruck.Flesh, Own(null, (1.0, 0f, 100f), (1.1, 0f, 80f)));
        // No fall seen yet: the newest shield decides (no bit), the bit when known.
        Assert.Equal(HitStruck.Armour, Own(null, (1.0, 50f, 100f), (1.1, 50f, 100f)));
        Assert.Equal(HitStruck.Flesh, Own(null, (1.0, 0f, 100f), (1.1, 0f, 100f)));
        Assert.Equal(HitStruck.Armour, Own(true, (1.0, 0f, 100f), (1.1, 0f, 100f)));
        Assert.Equal(HitStruck.Flesh, Own(false, (1.0, 50f, 100f), (1.1, 40f, 100f)));   // the server's bit: no armour before the hit
        Assert.Equal(HitStruck.Armour, Own(null));   // no trail at all: the state now (full armour)
    }

    /// <summary>A trail of the own state (time, shield, health), oldest first; the last sample is "now".</summary>
    static (HitStruck Struck, double FallAt) OwnTrail(bool? bit, double brokenFallAt, params (double T, float Shield, float Health)[] samples)
    {
        if (samples.Length == 0) return HitStruckRules.OfOwnTrail(ReadOnlySpan<OwnSample>.Empty, 1.0, 50f, 100f, bit, brokenFallAt: brokenFallAt);
        var trail = samples.Select(s => new OwnSample(s.T, s.Shield, default, s.Health)).ToArray();
        var now = samples[^1];
        return HitStruckRules.OfOwnTrail(trail, now.T, now.Shield, now.Health, bit, brokenFallAt: brokenFallAt);
    }

    static HitStruck Own(bool? bit, params (double T, float Shield, float Health)[] samples) => OwnTrail(bit, double.NaN, samples).Struck;

    [Fact]
    public void A_chainsword_health_hit_just_after_a_bolter_stripped_the_own_armour_plays_flesh_only()
    {
        // Review F1 (2026-12-02): a bolter takes the last armour (shield only) at 1.05 s, a chainsword takes health 0.10 s later. The old rule compared now with 0.25 s ago, saw the
        // armour's fall as well and called the chainsword hit breaking (the armour layer on a health-only hit). Classed from the sample just before the last fall: flesh.
        var struck = Own(null, (0.90, 20f, 100f), (1.00, 20f, 100f), (1.05, 0f, 100f), (1.10, 0f, 100f), (1.15, 0f, 80f));
        Assert.Equal(HitStruck.Flesh, struck);
        Assert.DoesNotContain(HitStruckRules.Posts(struck), p => p.Armour);
        // The same when the bolter's own hit was the breaking one (shield and health).
        Assert.Equal(HitStruck.Flesh, Own(null, (0.90, 20f, 100f), (1.05, 0f, 95f), (1.10, 0f, 95f), (1.20, 0f, 75f)));
        // The bolter's break itself, classed when it happened, is still the breaking hit.
        Assert.Equal(HitStruck.Breaking, Own(null, (0.90, 20f, 100f), (1.00, 20f, 100f), (1.05, 0f, 95f)));
    }

    [Fact]
    public void One_own_fall_breaks_once()
    {
        // Two shots on raised armour whose records arrive in one frame (the bit true for both): only the first read of the breaking fall is the breaking hit.
        (double, float, float)[] trail = [(0.90, 20f, 100f), (1.00, 8f, 100f), (1.05, 0f, 90f)];
        var first = OwnTrail(true, double.NaN, trail);
        Assert.Equal(HitStruck.Breaking, first.Struck);
        Assert.Equal(1.05, first.FallAt);
        Assert.Equal(HitStruck.Armour, OwnTrail(true, first.FallAt, trail).Struck);
        // Without the bit (melee): a second read of the same breaking fall is flesh (the armour is gone after it).
        var melee = OwnTrail(null, double.NaN, trail);
        Assert.Equal(HitStruck.Breaking, melee.Struck);
        Assert.Equal(HitStruck.Flesh, OwnTrail(null, melee.FallAt, trail).Struck);
        // A later fall is a new one.
        Assert.Equal(HitStruck.Breaking, OwnTrail(null, 0.5, trail).Struck);
        // A fall older than the window is not this hit's: the newest shield decides.
        Assert.Equal(HitStruck.Flesh, Own(null, (0.50, 20f, 100f), (0.60, 0f, 90f), (0.90, 0f, 90f), (1.00, 0f, 90f)));
    }

    [Fact]
    public void Only_a_hit_scan_shot_books_an_armour_prediction()
    {
        // Review F2: the projectile and cone shots' effects read the armour book without booking.
        Assert.True(HitStruckRules.OwnShotBooks(DeliveryKind.Raycast));
        Assert.False(HitStruckRules.OwnShotBooks(DeliveryKind.Projectile));
        Assert.False(HitStruckRules.OwnShotBooks(DeliveryKind.Cone));
    }

    [Fact]
    public void The_post_lists_are_built_once()
    {
        // Review F7: no list per hit.
        foreach (var s in new[] { HitStruck.Armour, HitStruck.Breaking, HitStruck.Flesh, HitStruck.Unknown })
            foreach (bool switchedOnly in new[] { false, true })
                Assert.Same(HitStruckRules.Posts(s, switchedOnly), HitStruckRules.Posts(s, switchedOnly));
        Assert.Throws<NotSupportedException>(() => ((IList<StruckPost>)HitStruckRules.Posts(HitStruck.Armour))[0] = new StruckPost(false, false));   // read-only
    }

    [Fact]
    public void Unknown_resolves_by_the_book_and_never_to_both()
    {
        Assert.Equal(HitStruck.Armour, HitStruckRules.Resolve(HitStruck.Unknown, null));
        Assert.Equal(HitStruck.Armour, HitStruckRules.Resolve(HitStruck.Unknown, true));
        Assert.Equal(HitStruck.Flesh, HitStruckRules.Resolve(HitStruck.Unknown, false));
        foreach (var known in new[] { HitStruck.Armour, HitStruck.Breaking, HitStruck.Flesh })
        {
            Assert.Equal(known, HitStruckRules.Resolve(known, true));
            Assert.Equal(known, HitStruckRules.Resolve(known, false));
            Assert.Equal(known, HitStruckRules.Resolve(known, null));
        }
        Assert.Equal(HitStruck.Armour, HitStruckRules.Forced(true));
        Assert.Equal(HitStruck.Flesh, HitStruckRules.Forced(false));
        Assert.Null(HitStruckRules.Forced(null));
    }

    [Fact]
    public void A_flesh_hit_never_posts_the_armour_case_and_the_breaking_hit_posts_both_once()
    {
        // The F1 pin: for every class, the flesh hit has no armour post.
        foreach (bool switchedOnly in new[] { false, true })
        {
            var flesh = HitStruckRules.Posts(HitStruck.Flesh, switchedOnly);
            Assert.DoesNotContain(flesh, p => p.Armour);
            Assert.Equal(switchedOnly, Assert.Single(flesh).SwitchedOnly);
        }
        var armour = Assert.Single(HitStruckRules.Posts(HitStruck.Armour));
        Assert.True(armour.Armour);
        Assert.False(armour.SwitchedOnly);
        var breaking = HitStruckRules.Posts(HitStruck.Breaking);
        Assert.Equal(2, breaking.Count);
        Assert.True(breaking[0].Armour); Assert.False(breaking[0].SwitchedOnly);   // the event's common layers play with the armour post
        Assert.False(breaking[1].Armour); Assert.True(breaking[1].SwitchedOnly);   // ...and not again with the flesh post
        Assert.True(Assert.Single(HitStruckRules.Posts(HitStruck.Unknown)).Armour);   // never seen = armour (Resolve)
        // Path W (Musou, Warfront) keeps the old rule: unknown plays both.
        Assert.Equal(HitLayers.Both, HitSoundRules.Of(null, false));
        Assert.True(HitStruckRules.DefaultOn);
    }

    [Fact]
    public void Armour_look_for_armour_and_the_breaking_hit_only()
    {
        Assert.True(HitStruckRules.ArmourVisual(HitStruck.Armour));
        Assert.True(HitStruckRules.ArmourVisual(HitStruck.Breaking));
        Assert.False(HitStruckRules.ArmourVisual(HitStruck.Flesh));
    }

    [Fact]
    public void The_late_body_impact_plays_only_for_an_unpredicted_ranged_hit_on_a_known_victim()
    {
        Assert.True(LateImpactRules.Plays(feedbackSound: true, melee: false, splash: false, victimKnown: true));
        Assert.False(LateImpactRules.Plays(false, false, false, true));   // predicted: its impact already played
        Assert.False(LateImpactRules.Plays(true, true, false, true));     // melee
        Assert.False(LateImpactRules.Plays(true, false, true, true));     // a blast
        Assert.False(LateImpactRules.Plays(true, false, false, false));   // nobody to put it on
    }
}
