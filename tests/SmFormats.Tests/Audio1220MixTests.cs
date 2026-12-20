using SmContent;

namespace SmFormats.Tests;

/// <summary>
/// audio-1220 W2 (owner 2026-12-20 cards "Yes, remove the cap (Recommended)" and "Measured loudness pass (Recommended)"; brief classic-pvp-audio-v1): Classic PvP's voice pool without a cap (the
/// 128 + 32 cap with its replacement behind <c>--classic-sound-cap</c>), the softened direction cues and the loudness pass's engine-free rules. Synthetic values only.
/// </summary>
public class Audio1220MixTests
{
    // ---- the cap removal ----

    [Fact]
    public void Classic_pool_is_uncapped_by_default_for_both_kinds()
    {
        Assert.Equal(ClassicPoolPolicy.Uncapped, SoundPool.PolicyFrom([]));
        Assert.Equal(ClassicPoolPolicy.Uncapped, SoundPool.PolicyFrom(["--connect", "127.0.0.1:1", "--old-sound-direction"]));
        foreach (bool positioned in new[] { true, false })
        {
            int cap = SoundPool.Cap(ClassicPoolPolicy.Uncapped, positioned);
            Assert.Equal(int.MaxValue, cap);
            // a dense fight: 129 / 33 (one past the old cap), 300 and 10,000 voices at once never fill the pool, so no newcomer cuts, demotes or is refused
            foreach (int holding in new[] { 0, 32, 33, 127, 128, 129, 300, 10_000 }) Assert.False(SoundPool.Full(holding, cap));
        }
    }

    [Fact]
    public void Rollback_flag_restores_128_positioned_and_32_flat_with_both_sides_of_each_boundary()
    {
        Assert.Equal(ClassicPoolPolicy.Capped, SoundPool.PolicyFrom([SoundPool.CapFlag]));
        Assert.Equal("--classic-sound-cap", SoundPool.CapFlag);
        int p = SoundPool.Cap(ClassicPoolPolicy.Capped, positioned: true), f = SoundPool.Cap(ClassicPoolPolicy.Capped, positioned: false);
        Assert.Equal((128, 32), (p, f));
        Assert.Equal((SoundPool.Classic3D, SoundPool.Classic2D), (p, f));
        Assert.False(SoundPool.Full(127, p));
        Assert.True(SoundPool.Full(128, p));
        Assert.True(SoundPool.Full(129, p));
        Assert.False(SoundPool.Full(31, f));
        Assert.True(SoundPool.Full(32, f));
        Assert.True(SoundPool.Full(33, f));
    }

    [Fact]
    public void Capped_policy_keeps_the_old_replacement_order()
    {
        // the comparison mode cuts as before: a voice past its fresh time before a fresher one, then the one closer to its end, then the older
        Assert.True(SoundPool.Earlier(0.5f, 0.0, 0.5f, 0.95, now: 1.0));
        Assert.True(SoundPool.Earlier(0.1f, 0.0, 0.9f, 0.0, now: 1.0));
        Assert.True(SoundPool.Earlier(float.PositiveInfinity, 0.0, float.PositiveInfinity, 0.5, now: 1.0));
    }

    [Fact]
    public void Policy_names_say_which_is_in_force()
    {
        Assert.Contains("uncapped", SoundPool.Describe(ClassicPoolPolicy.Uncapped));
        Assert.Contains("128+32", SoundPool.Describe(ClassicPoolPolicy.Capped));
        Assert.Contains(SoundPool.CapFlag, SoundPool.Describe(ClassicPoolPolicy.Capped));
    }

    // ---- the softened direction cues ----

    [Fact]
    public void Soft_cues_are_lighter_than_the_old_but_still_mark_behind_and_hidden()
    {
        var oldRear = SoundDirection.Rear(DirectionMode.Precise, false, -1f, soft: false);
        var softRear = SoundDirection.Rear(DirectionMode.Precise, false, -1f, soft: true);
        Assert.Equal((SoundDirection.RearLpf, SoundDirection.RearDb), oldRear);
        Assert.Equal((SoundDirection.SoftRearLpf, SoundDirection.SoftRearDb), softRear);
        Assert.InRange(softRear.Lpf, 1f, oldRear.Lpf - 1f);
        Assert.InRange(softRear.Db, oldRear.Db + 0.5f, -0.5f);
        Assert.Equal((0f, 0f), SoundDirection.Rear(DirectionMode.Precise, false, 1f, soft: true));     // ahead: none
        Assert.Equal((0f, 0f), SoundDirection.Rear(DirectionMode.Precise, own: true, -1f, soft: true)); // own: none
        Assert.Equal((0f, 0f), SoundDirection.Rear(DirectionMode.Old, false, -1f, soft: true));         // other modes: none

        var softHidden = SoundDirection.Occlusion(1f, soft: true);
        Assert.Equal((SoundDirection.SoftOcclusionLpf, SoundDirection.SoftOcclusionDb), softHidden);
        Assert.Equal(SoundDirection.Occlusion(1f), SoundDirection.Occlusion(1f, soft: false));
        Assert.InRange(softHidden.Lpf, 1f, SoundDirection.OcclusionLpf - 1f);
        Assert.InRange(softHidden.Db, SoundDirection.OcclusionDb + 0.5f, -0.5f);
        Assert.Equal((softHidden.Lpf / 2f, softHidden.Db / 2f), SoundDirection.Occlusion(0.5f, soft: true));
    }

    // ---- g3 (lead 64 decision 2026-12-20): the own player's flat voices on a sibling bus with its own limiter; Classic's -1.5 dB ceilings ----

    [Fact]
    public void Own_flat_unfiltered_voices_take_the_own_bus_only_in_the_Classic_loudness_pass()
    {
        Assert.True(SoundLoudness.OnOwnBus(classicLoudness: true, own: true, positioned: false, lpfLevel: 0, hitFilter: false));
        Assert.False(SoundLoudness.OnOwnBus(classicLoudness: false, own: true, positioned: false, lpfLevel: 0, hitFilter: false));   // --old-classic-loudness, Musou, Warfront, menus
        Assert.False(SoundLoudness.OnOwnBus(true, own: false, positioned: false, lpfLevel: 0, hitFilter: false));   // others' sounds (an enemy's killing fire) stay on SmSfx
        Assert.False(SoundLoudness.OnOwnBus(true, own: true, positioned: true, lpfLevel: 0, hitFilter: false));    // own positioned voices stay
        Assert.False(SoundLoudness.OnOwnBus(true, own: true, positioned: false, lpfLevel: 1, hitFilter: false));   // a low-passed own voice keeps its filter bus
        Assert.False(SoundLoudness.OnOwnBus(true, own: true, positioned: false, lpfLevel: 0, hitFilter: true));    // the hit confirm keeps the hit high-pass bus
    }

    [Fact]
    public void Classic_ceilings_leave_a_true_peak_margin_and_the_rollback_keeps_the_old_ones()
    {
        Assert.Equal(-1.5f, SoundLoudness.ClassicCeilingDb);
        Assert.Equal(-1.5f, SoundLoudness.SfxCeilingDb(classicLoudness: true));
        Assert.Equal(-0.5f, SoundLoudness.SfxCeilingDb(classicLoudness: false));
        // Master: the Classic ceiling in place of the pass's -0.3, still lowered by a positive bus volume (Godot applies the volume after the effects)
        Assert.Equal(-1.5f, SoundLoudness.MasterCeilingDb(-0.3f, busDb: 0f, classicLoudness: true), 3);
        Assert.Equal(-1.5f - 0.83f, SoundLoudness.MasterCeilingDb(-0.3f - 0.83f, busDb: 0.83f, classicLoudness: true), 3);
        Assert.Equal(-1.5f, SoundLoudness.MasterCeilingDb(-0.3f, busDb: -6f, classicLoudness: true), 3);
        Assert.Equal(-0.3f, SoundLoudness.MasterCeilingDb(-0.3f, busDb: 0f, classicLoudness: false), 3);
        Assert.Equal(-2.0f, SoundLoudness.MasterCeilingDb(-2.0f, busDb: 0f, classicLoudness: true), 3);   // a lower ceiling already in force (the clip guard's) is kept
    }
}
