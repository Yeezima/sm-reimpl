using SmClient;

namespace SmNet.Tests.Extras.FirstShot;

/// <summary>First shot, client: the ready posture's entry fade on a first-shot frame (<see cref="FirstShotFade"/>, engine-free).</summary>
public class FirstShotFadeTests
{
    [Fact]
    public void Entering_on_a_shot_frame_with_the_flag_snaps_over_any_blend()
    {
        Assert.Equal(FirstShotFade.Seconds, FirstShotFade.Override(instantFirstShot: true, oldBlend: false, entering: true, shotThisFrame: true));
        Assert.InRange(FirstShotFade.Seconds, 0f, 1f / 60f);   // at most one frame
    }

    [Theory]
    [InlineData(false, false, true, true)]    // no flag: the old blend
    [InlineData(true, true, true, true)]      // --old-first-shot-blend
    [InlineData(true, false, false, true)]    // already in the posture
    [InlineData(true, false, true, false)]    // no shot this frame (a relaxed-to-ready entry keeps the graph's blend)
    public void Otherwise_the_old_blend_stays(bool flag, bool oldBlend, bool entering, bool shot)
    {
        Assert.Null(FirstShotFade.Override(flag, oldBlend, entering, shot));
    }
}
