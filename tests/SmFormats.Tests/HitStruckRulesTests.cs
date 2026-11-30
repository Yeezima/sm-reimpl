using SmContent;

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
    public void Marks_bits_and_own_states_class_the_same_way()
    {
        Assert.Equal(HitStruck.Armour, HitStruckRules.OfMark(true, false));
        Assert.Equal(HitStruck.Flesh, HitStruckRules.OfMark(false, true));
        Assert.Equal(HitStruck.Breaking, HitStruckRules.OfMark(true, true));
        Assert.Equal(HitStruck.Unknown, HitStruckRules.OfMark(false, false));
        Assert.Equal(HitStruck.Armour, HitStruckRules.OfBit(true));
        Assert.Equal(HitStruck.Flesh, HitStruckRules.OfBit(false));
        Assert.Equal(HitStruck.Breaking, HitStruckRules.OfOwn(12f, 0f, 100f, 93f));
        Assert.Equal(HitStruck.Armour, HitStruckRules.OfOwn(12f, 2f, 100f, 100f));
        Assert.Equal(HitStruck.Flesh, HitStruckRules.OfOwn(0f, 0f, 100f, 80f));
        // No fall seen yet: the shield before decides.
        Assert.Equal(HitStruck.Armour, HitStruckRules.OfOwn(50f, 50f, 100f, 100f));
        Assert.Equal(HitStruck.Flesh, HitStruckRules.OfOwn(0f, 0f, 100f, 100f));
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
