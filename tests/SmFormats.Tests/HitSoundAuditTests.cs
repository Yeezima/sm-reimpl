using SmContent;

namespace SmFormats.Tests;

/// <summary>sound-reliability-1209: the on-hit sound audit's counting (<see cref="HitSoundAudit"/>): played, out of range, missed by reason, doubles and repeats. Synthetic calls only.</summary>
public class HitSoundAuditTests
{
    static long Call(HitSoundAudit a, HitCallClass cls, string source, string subject, double at, params VoiceFate[] fates)
    {
        long id = a.BeginCall(cls, source, subject, at);
        foreach (var _ in fates) a.Queued(id);
        a.EndCall(id, at);
        foreach (var f in fates) a.Resolve(id, f, at + 0.2, "evt");
        return id;
    }

    [Fact]
    public void A_call_is_played_when_any_voice_was_heard()
    {
        var a = new HitSoundAudit();
        Call(a, HitCallClass.BodyImpact, "other shot", "P2", 1.0, VoiceFate.CutYoung, VoiceFate.Heard);
        Assert.Equal((1, 1, 0, 0, 0, 0), a.Counts(HitCallClass.BodyImpact));
    }

    [Fact]
    public void A_call_silent_only_by_distance_is_out_of_range_not_missed()
    {
        var a = new HitSoundAudit();
        Call(a, HitCallClass.BodyImpact, "other shot", "P2", 1.0, VoiceFate.OutOfRange, VoiceFate.OutOfRange);
        Assert.Equal((1, 0, 1, 0, 0, 0), a.Counts(HitCallClass.BodyImpact));
    }

    [Fact]
    public void A_miss_counts_by_its_first_audible_reason()
    {
        var a = new HitSoundAudit();
        Call(a, HitCallClass.Melee, "own hit report", "P3", 1.0, VoiceFate.OutOfRange, VoiceFate.SameFrameStolen, VoiceFate.Late);
        Assert.Equal(1, a.Counts(HitCallClass.Melee).Missed);
        Assert.Equal(1, a.MissedBy(HitCallClass.Melee, VoiceFate.SameFrameStolen));
        Assert.Equal(0, a.MissedBy(HitCallClass.Melee, VoiceFate.Late));
    }

    [Fact]
    public void A_call_stays_open_until_its_voices_resolve_and_the_sweep_drops_the_rest()
    {
        var a = new HitSoundAudit();
        long id = a.BeginCall(HitCallClass.Confirm, "report", "P1", 0.0);
        a.Queued(id);
        a.EndCall(id, 0.0);
        Assert.Equal(0, a.Counts(HitCallClass.Confirm).Missed);
        a.Sweep(HitSoundAudit.CloseAfter + 1);
        Assert.Equal(1, a.MissedBy(HitCallClass.Confirm, VoiceFate.Dropped));
    }

    [Fact]
    public void A_call_with_no_voice_is_empty()
    {
        var a = new HitSoundAudit();
        Call(a, HitCallClass.Confirm, "report", "P1", 0.0);
        Assert.Equal(1, a.Counts(HitCallClass.Confirm).Empty);
    }

    [Fact]
    public void Two_played_calls_of_one_hit_from_two_sources_are_a_double_and_from_one_source_a_repeat()
    {
        var a = new HitSoundAudit();
        Call(a, HitCallClass.Confirm, "predicted", "P4", 1.00, VoiceFate.Heard);
        Call(a, HitCallClass.Confirm, "report", "P4", 1.20, VoiceFate.Heard);   // within the cross-source window
        Call(a, HitCallClass.BodyImpact, "other shot", "P4", 2.00, VoiceFate.Heard);
        Call(a, HitCallClass.BodyImpact, "other shot", "P4", 2.10, VoiceFate.Heard);   // within the same-source window
        Call(a, HitCallClass.BodyImpact, "other shot", "P4", 2.50, VoiceFate.Heard);   // too late for either
        Assert.Equal(1, a.Counts(HitCallClass.Confirm).Doubled);
        Assert.Equal(0, a.Counts(HitCallClass.BodyImpact).Doubled);
        Assert.Equal(1, a.Repeats(HitCallClass.BodyImpact));
    }

    /// <summary>
    /// audio-1220 review S1: in a duel the own player is smacked by P5's shot (the victim smack, subject the shooter) and confirms an own hit on P5 inside the cross-source window. Two
    /// different hits, both heard once: no double of either class.
    /// </summary>
    [Fact]
    public void A_duels_victim_smack_and_own_confirm_on_the_same_player_are_not_a_double()
    {
        var a = new HitSoundAudit();
        Call(a, HitCallClass.VictimSmack, "victim smack", "P5", 1.00, VoiceFate.Heard);   // P5 hit the own player
        Call(a, HitCallClass.Confirm, "report", "P5", 1.10, VoiceFate.Heard);              // the own player hit P5
        Call(a, HitCallClass.VictimSmack, "victim smack", "P5", 1.30, VoiceFate.Heard);   // P5 again
        Call(a, HitCallClass.Confirm, "report", "P5", 1.50, VoiceFate.Heard);              // the own player again (past the same-source window: no repeat)
        Assert.Equal((2, 2, 0, 0, 0, 0), a.Counts(HitCallClass.Confirm));
        Assert.Equal((2, 2, 0, 0, 0, 0), a.Counts(HitCallClass.VictimSmack));
        Assert.Equal(0, a.Repeats(HitCallClass.Confirm) + a.Repeats(HitCallClass.VictimSmack));
        Assert.DoesNotContain(a.Lines(2.0), l => l.Contains("doubles:", StringComparison.Ordinal));
        Assert.Contains(a.Lines(2.0), l => l.Contains("VictimSmack: calls 2 played 2", StringComparison.Ordinal));
    }

    [Fact]
    public void Other_posts_voices_are_tallied_by_fate()
    {
        var a = new HitSoundAudit();
        a.Resolve(0, VoiceFate.Heard, 0);
        a.Resolve(0, VoiceFate.StealFail, 0);
        Assert.Equal(1, a.OtherFate(VoiceFate.Heard));
        Assert.Equal(1, a.OtherFate(VoiceFate.StealFail));
    }
}

/// <summary>sound-reliability-1209: the on-hit voices' steal rules (<see cref="HitVoiceRules"/>), and the switch that restores the old steal.</summary>
public class HitVoiceRulesTests
{
    [Fact]
    public void The_bounds_are_a_third_of_the_unchanged_caps()
    {
        Assert.Equal(16, HitVoiceRules.Cap3D);
        Assert.Equal(6, HitVoiceRules.Cap2D);
        Assert.Equal(16, HitVoiceRules.CapOf(true));
        Assert.Equal(6, HitVoiceRules.CapOf(false));
    }

    [Theory]
    [InlineData(true, true, false, 16, true, true)]     // a hit within the bound is kept from a plain voice
    [InlineData(true, true, false, 17, true, false)]    // beyond the bound it is stolen as any other
    [InlineData(true, true, true, 3, true, false)]      // a hit thief may take a hit
    [InlineData(true, false, false, 0, true, false)]    // a plain voice is not protected
    [InlineData(false, true, false, 0, true, false)]    // --old-hit-steal: nothing protected
    [InlineData(true, true, false, 6, false, true)]     // flat: bound 6
    [InlineData(true, true, false, 7, false, false)]
    public void A_playing_hit_is_protected_from_plain_voices_within_the_bound(bool on, bool victimIsHit, bool thiefIsHit, int held, bool positioned, bool expected) =>
        Assert.Equal(expected, HitVoiceRules.Protects(on, victimIsHit, thiefIsHit, held, positioned));

    [Theory]
    [InlineData(true, true, 16, true, true)]
    [InlineData(true, true, 17, true, false)]
    [InlineData(true, false, 0, true, false)]
    [InlineData(false, true, 0, true, false)]
    public void A_hit_takes_a_player_whatever_the_priority_within_the_bound(bool on, bool thiefIsHit, int held, bool positioned, bool expected) =>
        Assert.Equal(expected, HitVoiceRules.Overrides(on, thiefIsHit, held, positioned));

    [Theory]
    [InlineData(true, true, false, true)]    // a hit thief passes over a start of the same frame
    [InlineData(true, true, true, false)]
    [InlineData(true, false, false, false)]  // a plain thief does not (the old pick)
    [InlineData(false, true, false, false)]
    public void A_hit_thief_passes_over_voices_not_sounded_yet(bool on, bool thiefIsHit, bool sounded, bool expected) =>
        Assert.Equal(expected, HitVoiceRules.PassOver(on, thiefIsHit, sounded));

    [Theory]
    [InlineData(true, true, true, true)]     // a hit thief takes another hit only in the second round
    [InlineData(true, false, true, false)]   // a plain thief: no first round
    [InlineData(false, true, true, false)]   // --old-hit-steal
    public void A_hit_thief_passes_over_other_hits_first(bool on, bool thiefIsHit, bool candidateIsHit, bool expected) =>
        Assert.Equal(expected, HitVoiceRules.PassOver(on, thiefIsHit, candidateSounded: true, candidateIsHit));

    [Theory]
    [InlineData(true, true, true)]      // sounds-bubble-1213 round 3 / Fable recheck F1: a hit, near or far, steals even from a louder voice
    [InlineData(true, false, false)]    // a plain voice keeps the quieter-newcomer rule
    [InlineData(false, true, false)]    // --old-hit-steal
    public void A_hit_steals_whatever_the_level(bool on, bool thiefIsHit, bool expected) =>
        Assert.Equal(expected, HitVoiceRules.StealsWhateverLevel(on, thiefIsHit));
}
