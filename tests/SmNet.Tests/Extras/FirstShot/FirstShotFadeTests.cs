using SmClient;

namespace SmNet.Tests.Extras.FirstShot;

/// <summary>First shot, client: the ready posture's entry fade on a first-shot frame (<see cref="FirstShotFade"/>, engine-free).</summary>
public class FirstShotFadeTests
{
    [Fact]
    public void Entering_on_a_shot_frame_with_the_flag_snaps_over_any_blend()
    {
        Assert.Equal(FirstShotFade.Seconds, FirstShotFade.Override(instantFirstShot: true, oldBlend: false, entering: true, fromAim: false, shotThisFrame: true));
        Assert.InRange(FirstShotFade.Seconds, 0f, 1f / 60f);   // at most one frame
    }

    [Theory]
    [InlineData(false, false, true, false, true)]    // no flag: the old blend
    [InlineData(true, true, true, false, true)]      // --old-first-shot-blend
    [InlineData(true, false, false, false, true)]    // already in the posture
    [InlineData(true, false, true, false, false)]    // no shot this frame (a relaxed-to-ready entry keeps the graph's blend)
    [InlineData(true, false, true, true, true)]      // review 2026-11-30: from aim (ADS let go with a plasma charge held: a "shot" every frame): the weapon is already up, the hand-over keeps its blend
    public void Otherwise_the_old_blend_stays(bool flag, bool oldBlend, bool entering, bool fromAim, bool shot)
    {
        Assert.Null(FirstShotFade.Override(flag, oldBlend, entering, fromAim, shot));
    }
}
