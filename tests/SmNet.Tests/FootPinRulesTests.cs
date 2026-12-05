using SmNet;

namespace SmNet.Tests;

/// <summary>
/// M40-T5 review: the engine-free decisions of the foot pins and the run start (<see cref="FootPinRules"/>, <see cref="RunStartRules"/>): reach and teleport guards,
/// the spine twist past the aim-offset idle's range, and the start's arm / hold / reset / play verdicts. Synthetic numbers.
/// </summary>
public class FootPinRulesTests
{
    const float Deg = MathF.PI / 180f;
    const float RunThreshold = 1f, SprintAbove = 7.375f, EnterSpeed = 3f;

    [Theory]
    [InlineData(0.80f, 0.90f, false)]   // inside the leg
    [InlineData(0.90f, 0.90f, false)]   // at full stretch
    [InlineData(0.92f, 0.90f, false)]   // within the margin
    [InlineData(0.94f, 0.90f, true)]    // beyond it
    [InlineData(3.0f, 0.90f, true)]     // a teleport
    [InlineData(float.NaN, 0.90f, true)]
    public void ReachGuard(float hipToAnkle, float legLength, bool expected) =>
        Assert.Equal(expected, FootPinRules.OutOfReach(hipToAnkle, legLength));

    [Theory]
    [InlineData(0.1f, 0f, 0f, false)]
    [InlineData(0.9f, 0f, 0f, false)]
    [InlineData(0.8f, 0.8f, 0f, true)]    // 1.13 m
    [InlineData(0f, 0f, 5f, true)]
    [InlineData(float.NaN, 0f, 0f, true)]
    public void TeleportGuard(float dx, float dy, float dz, bool expected) =>
        Assert.Equal(expected, FootPinRules.Teleported(dx, dy, dz));

    [Fact]
    public void SpineTwistWithinTheGridRangeAddsNothingForClipFamilies()
    {
        Assert.Equal(0f, FootPinRules.SpineTwist(60f * Deg, false, 90f * Deg, 135f * Deg));
        Assert.Equal(0f, FootPinRules.SpineTwist(-90f * Deg, false, 90f * Deg, 135f * Deg));
    }

    [Fact]
    public void SpineTwistContinuesPastTheRangeToTheCap()
    {
        Assert.Equal(20f * Deg, FootPinRules.SpineTwist(110f * Deg, false, 90f * Deg, 135f * Deg), 4);
        Assert.Equal(-45f * Deg, FootPinRules.SpineTwist(-135f * Deg, false, 90f * Deg, 135f * Deg), 4);
        Assert.Equal(45f * Deg, FootPinRules.SpineTwist(170f * Deg, false, 90f * Deg, 135f * Deg), 4);   // the cap
    }

    [Fact]
    public void ProceduralTwistFamiliesTwistTheWholeAngleUpToTheCap()
    {
        Assert.Equal(60f * Deg, FootPinRules.SpineTwist(60f * Deg, true, 90f * Deg, 135f * Deg), 4);
        Assert.Equal(-135f * Deg, FootPinRules.SpineTwist(-170f * Deg, true, 90f * Deg, 135f * Deg), 4);
    }

    [Fact]
    public void SpineTwistIgnoresNonFiniteInput() => Assert.Equal(0f, FootPinRules.SpineTwist(float.NaN, true, 90f * Deg, 135f * Deg));

    [Fact]
    public void StartArmsOnlyWhenTheMarineLeavesStandingFast()
    {
        Assert.True(RunStartRules.ShouldArm(true, false, 3f, RunThreshold));
        Assert.False(RunStartRules.ShouldArm(false, false, 3f, RunThreshold));   // already moving
        Assert.False(RunStartRules.ShouldArm(true, true, 3f, RunThreshold));     // still standing
        Assert.False(RunStartRules.ShouldArm(true, false, 0.5f, RunThreshold));  // a nudge
    }

    [Fact]
    public void ArmedStartHoldsWhileARunAccelerates() =>
        Assert.Equal(RunStartVerdict.Hold, RunStartRules.Armed(2f, 0.05, 40f, false, SprintAbove, 0f, EnterSpeed, RunThreshold));

    [Fact]
    public void ArmedStartPlaysAtTheClipsSpeed() =>
        Assert.Equal(RunStartVerdict.Play, RunStartRules.Armed(6.5f, 0.15, 43f, false, SprintAbove, 10f, EnterSpeed, RunThreshold));

    [Fact]
    public void ArmedStartDropsAWalkThatLevelsOff() =>
        Assert.Equal(RunStartVerdict.Reset, RunStartRules.Armed(2.6f, 0.2, 5f, false, SprintAbove, 0f, EnterSpeed, RunThreshold));

    [Fact]
    public void ArmedStartGivesAWalkNoVerdictBeforeTheMinimumWait() =>
        Assert.Equal(RunStartVerdict.Hold, RunStartRules.Armed(2.6f, 0.03, 5f, false, SprintAbove, 0f, EnterSpeed, RunThreshold));

    [Theory]
    [InlineData(6.5f, 0.35, false, 0f)]    // waited too long
    [InlineData(0.5f, 0.1, false, 0f)]     // stopped
    [InlineData(6.5f, 0.1, true, 0f)]      // weapon went up or down
    [InlineData(9f, 0.1, false, 0f)]       // sprint
    [InlineData(6.5f, 0.1, false, 60f)]    // strafing
    public void ArmedStartResets(float speed, double elapsed, bool postureChanged, float heading) =>
        Assert.Equal(RunStartVerdict.Reset, RunStartRules.Armed(speed, elapsed, 40f, postureChanged, SprintAbove, heading, EnterSpeed, RunThreshold));

    [Fact]
    public void PlayingStartAbortsOnStopSprintTurnOrPostureChange()
    {
        Assert.False(RunStartRules.Aborted(6.5f, 20f, SprintAbove, false, RunThreshold));
        Assert.False(RunStartRules.Aborted(6.5f, 80f, SprintAbove, false, RunThreshold));   // up to twice the cone
        Assert.True(RunStartRules.Aborted(6.5f, 100f, SprintAbove, false, RunThreshold));
        Assert.True(RunStartRules.Aborted(0.4f, 0f, SprintAbove, false, RunThreshold));
        Assert.True(RunStartRules.Aborted(9f, 0f, SprintAbove, false, RunThreshold));
        Assert.True(RunStartRules.Aborted(6.5f, 0f, SprintAbove, true, RunThreshold));
    }

    // Player feel item 2: the stop settle (F1, F2) and the ready-run reversal (F4).

    [Theory]
    [InlineData(0f)]
    [InlineData(0.02f)]
    [InlineData(0.039f)]
    public void StopStepUnderTheMinimumIsANoLiftNudge(float distance)
    {
        var p = FootPinRules.StopStep(distance, 0.333f);
        Assert.Equal(0f, p.Lift);
        Assert.False(p.IsStep);
        Assert.Equal(FootPinRules.StopNudgeSeconds, p.Seconds, 5);
        Assert.Equal(0.08f, p.Seconds, 5);
    }

    [Fact]
    public void StopStepAtTheMinimumIsTheShortestStep()
    {
        var p = FootPinRules.StopStep(0.04f, 0.333f);
        Assert.Equal(0.09f, p.Seconds, 4);
        Assert.Equal(0.015f, p.Lift, 4);
        Assert.True(p.IsStep);
    }

    [Theory]
    [InlineData(0.333f, 0.20f)]
    [InlineData(0.15f, 0.13f)]
    [InlineData(0.1f, 0.105f)]
    public void StopStepReachesItsMaximumAtSixtyCentimetres(float blend, float maxSeconds)
    {
        Assert.Equal(maxSeconds, FootPinRules.StopStepMaxSeconds(blend), 4);
        foreach (float d in new[] { 0.60f, 2f })
        {
            var p = FootPinRules.StopStep(d, blend);
            Assert.Equal(maxSeconds, p.Seconds, 4);
            Assert.Equal(0.07f, p.Lift, 4);
        }
        var mid = FootPinRules.StopStep(0.32f, blend);   // the midpoint of 0.04 .. 0.60
        Assert.Equal((0.09f + maxSeconds) / 2f, mid.Seconds, 4);
        Assert.Equal((0.015f + 0.07f) / 2f, mid.Lift, 4);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void StopStepOfANonFiniteDistanceIsNoMove(float distance)
    {
        var p = FootPinRules.StopStep(distance, 0.333f);
        Assert.Equal(0f, p.Seconds);
        Assert.Equal(0f, p.Lift);
    }

    [Theory]
    [InlineData(0.333f)]
    [InlineData(0.15f)]
    [InlineData(0.1f)]
    public void TwoLongestStepsFitInsideTheBlendAndTheBudget(float blend) =>
        Assert.True(2f * FootPinRules.StopStepMaxSeconds(blend) <= blend + FootPinRules.StopSettleBudget);

    [Theory]
    [InlineData(true, false, 0.01f, 0.20f, 0.3f, 0.5f, 1)]    // one in the air: that one
    [InlineData(false, true, 0.20f, 0.01f, 0.5f, 0.3f, 0)]
    [InlineData(false, false, 0.10f, 0.30f, 0.5f, 0.3f, 0)]   // both in the air: the lower toe
    [InlineData(false, false, 0.30f, 0.10f, 0.5f, 0.3f, 1)]
    [InlineData(false, false, 0.20f, 0.20f, 0.5f, 0.3f, 0)]   // tie: the left
    [InlineData(true, true, 0.01f, 0.01f, 0.30f, 0.60f, 1)]   // both planted: the farther from its spot
    [InlineData(true, true, 0.01f, 0.01f, 0.60f, 0.30f, 0)]
    [InlineData(true, true, 0.01f, 0.01f, 0.40f, 0.40f, 0)]   // tie: the left
    public void StopFirstFootOrder(bool p0, bool p1, float toe0, float toe1, float d0, float d1, int expected) =>
        Assert.Equal(expected, FootPinRules.StopFirstFoot(p0, p1, toe0, toe1, d0, d1));

    [Fact]
    public void ExpectedRestUsesTheDecelerationFloorAndTheCap()
    {
        Assert.Equal(5.4f / 40f, FootPinRules.ExpectedRestSeconds(5.4f, 40f), 4);
        Assert.Equal(0.25f, FootPinRules.ExpectedRestSeconds(5.4f, 0f), 4);   // 5.4 / 20 = 0.27, capped
        Assert.Equal(0.1f, FootPinRules.ExpectedRestSeconds(2f, float.NaN), 4);
        Assert.Equal(0f, FootPinRules.ExpectedRestSeconds(0f, 40f));
    }

    const double Frame = 1.0 / 60.0;

    /// <summary>The frames a released settle's boots slide onto the pose at 60 fps: the viewer reports the settle as running through them (review B1).</summary>
    static readonly int SlideFrames = (int)MathF.Ceiling(FootPinRules.StopReleaseSeconds * 60f);

    /// <summary>
    /// Runs <paramref name="speeds"/> one per frame through the rule with a viewer that behaves as the real one: a begin starts the settle, a cancel ends it at once, and a release keeps it running
    /// for <see cref="SlideFrames"/> more frames (the slide onto the pose) before it ends. Review B1: the old helper ended the settle on the release, which hid the repeated releases.
    /// </summary>
    static List<StopSettleVerdict> Run(StopSettleState st, IReadOnlyList<float> speeds, bool own, Func<int, bool> stickHeld, Func<int, bool>? excluded = null, double start = 0.0, bool running = false,
        Func<int, bool>? soft = null, Func<int, float>? correction = null)
    {
        var verdicts = new List<StopSettleVerdict>();
        int slide = -1;
        for (int i = 0; i < speeds.Count; i++)
        {
            if (slide == 0) { running = false; slide = -1; }
            var v = FootPinRules.StopSettle(st, start + i * Frame, speeds[i], own, stickHeld(i), excluded?.Invoke(i) ?? false, running, legacyRunning: false, soft?.Invoke(i) ?? false, correction?.Invoke(i) ?? 0f);
            verdicts.Add(v);
            if (v is StopSettleVerdict.Begin or StopSettleVerdict.BeginAtRest) { running = true; slide = -1; }
            if (v is StopSettleVerdict.Cancel) { running = false; slide = -1; }
            if (v is StopSettleVerdict.Release) slide = SlideFrames + 1;
            if (slide > 0) slide--;
        }
        return verdicts;
    }

    static IReadOnlyList<float> Hold(float speed, int frames) => Enumerable.Repeat(speed, frames).ToList();

    [Fact]
    public void OwnReversalWithTheStickHeldNeverBegins()
    {
        // 60 frames: 5.4 m/s falling through zero (the sim brakes at 40 m/s squared, 30 Hz) and rising again the other way, the stick held throughout.
        var speeds = Enumerable.Range(0, 60).Select(i => MathF.Abs(5.4f - (float)(i / 2 * (1 / 30.0) * 40.0))).Select(v => MathF.Min(v, 5.4f)).ToList();
        var st = new StopSettleState();
        var verdicts = Run(st, Hold(5.4f, 10).Concat(speeds).ToList(), own: true, _ => true);
        Assert.DoesNotContain(StopSettleVerdict.Begin, verdicts);
        Assert.DoesNotContain(StopSettleVerdict.BeginAtRest, verdicts);
    }

    [Fact]
    public void OwnReleaseAtRunSpeedBeginsOnThatFrame()
    {
        var st = new StopSettleState();
        var speeds = Hold(5.4f, 10).Concat(new[] { 5.4f, 5.4f, 4.42f, 4.42f, 3.45f }).ToList();
        var verdicts = Run(st, speeds, own: true, i => i < 10);
        Assert.Equal(StopSettleVerdict.Begin, verdicts[10]);
        Assert.Equal(10, verdicts.IndexOf(StopSettleVerdict.Begin));
        Assert.Equal(1, verdicts.Count(v => v == StopSettleVerdict.Begin));
    }

    [Fact]
    public void OwnReleaseWhileStillSpeedingUpWaits()
    {
        var st = new StopSettleState();
        var verdicts = Run(st, new[] { 1f, 2f, 3f, 3f }, own: true, i => i == 0);
        Assert.Equal(StopSettleVerdict.None, verdicts[1]);   // 2 > 1: speeding up
        Assert.Equal(StopSettleVerdict.None, verdicts[2]);
        Assert.Equal(StopSettleVerdict.Begin, verdicts[3]);  // no longer speeding up
    }

    [Fact]
    public void OwnReleaseAtZeroBeginsAtRest()
    {
        var st = new StopSettleState();
        var verdicts = Run(st, new[] { 3f, 3f, 0f, 0f }, own: true, i => i < 2);
        Assert.Equal(StopSettleVerdict.BeginAtRest, verdicts[2]);
    }

    [Fact]
    public void RemoteZeroCrossingOfOneTickNeverBegins()
    {
        var st = new StopSettleState();
        var speeds = Hold(5f, 10).Concat(Hold(0f, 2)).Concat(Hold(1f, 2)).Concat(Hold(5f, 10)).ToList();   // two frames (one tick) at zero
        var verdicts = Run(st, speeds, own: false, _ => true);
        Assert.All(verdicts, v => Assert.Equal(StopSettleVerdict.None, v));
    }

    [Fact]
    public void RemoteAtRestForTheConfirmationBegins()
    {
        var st = new StopSettleState();
        var speeds = Hold(5f, 10).Concat(Hold(0f, 10)).ToList();
        var verdicts = Run(st, speeds, own: false, _ => false);
        int begin = verdicts.IndexOf(StopSettleVerdict.BeginAtRest);
        Assert.True(begin > 10);
        Assert.True((begin - 10) * Frame >= FootPinRules.RemoteRestSeconds - 1e-9);
        Assert.True((begin - 11) * Frame < FootPinRules.RemoteRestSeconds);   // not later than needed
    }

    [Fact]
    public void NotArmedNeverBegins()
    {
        var st = new StopSettleState();
        Assert.All(Run(st, Hold(0.3f, 30), own: true, _ => false), v => Assert.Equal(StopSettleVerdict.None, v));
        Assert.All(Run(new StopSettleState(), Hold(0f, 30), own: false, _ => false), v => Assert.Equal(StopSettleVerdict.None, v));
    }

    [Fact]
    public void BeginDisarmsUntilTheNextRun()
    {
        var st = new StopSettleState();
        var verdicts = Run(st, new[] { 5f, 4f, 0f }, own: true, i => i == 0);
        Assert.Equal(StopSettleVerdict.Begin, verdicts[1]);
        Assert.False(st.Armed);
    }

    static StopSettleState Running(float speed, double beganAt = 0.0) =>
        new() { Armed = false, BeganAt = beganAt, MinSpeedSinceBegin = speed, BeganSpeed = speed, PrevRawSpeed = speed };

    [Fact]
    public void RunningSettleReleasesWhenTheStickIsHeldAgain() =>
        Assert.Equal(StopSettleVerdict.Release, FootPinRules.StopSettle(Running(3f), 0.05, 2.5f, own: true, stickHeld: true, excluded: false, running: true, legacyRunning: false));

    [Fact]
    public void RunningSettleReleasesWhenTheSpeedRises()
    {
        var st = Running(3f);
        Assert.Equal(StopSettleVerdict.None, FootPinRules.StopSettle(st, 0.02, 1f, own: false, false, false, true, false));
        Assert.Equal(StopSettleVerdict.None, FootPinRules.StopSettle(st, 0.04, 1.4f, own: false, false, false, true, false));   // +0.4: not yet
        Assert.Equal(StopSettleVerdict.Release, FootPinRules.StopSettle(st, 0.06, 1.6f, own: false, false, false, true, false));
    }

    [Fact]
    public void RunningSettleReleasesWithoutRestAfterTheTimeout()
    {
        var st = Running(1f);
        Assert.Equal(StopSettleVerdict.None, FootPinRules.StopSettle(st, 0.49, 0.8f, own: true, false, false, true, false));
        Assert.Equal(StopSettleVerdict.Release, FootPinRules.StopSettle(st, 0.51, 0.8f, own: true, false, false, true, false));
    }

    [Fact]
    public void RunningSettleReportsRestOnceAndThenHolds()
    {
        var st = Running(2f);
        Assert.Equal(StopSettleVerdict.Rest, FootPinRules.StopSettle(st, 0.1, 0f, own: true, false, false, true, false));
        Assert.Equal(StopSettleVerdict.None, FootPinRules.StopSettle(st, 0.2, 0f, own: true, false, false, true, false));
        Assert.Equal(StopSettleVerdict.None, FootPinRules.StopSettle(st, 0.9, 0f, own: true, false, false, true, false));   // no timeout once at rest
    }

    [Fact]
    public void AnActionCancelsARunningSettleAndDisarms()
    {
        var st = Running(2f);
        st.Armed = true;
        Assert.Equal(StopSettleVerdict.Cancel, FootPinRules.StopSettle(st, 0.1, 2f, own: true, false, excluded: true, running: true, legacyRunning: false));
        Assert.False(st.Armed);
        Assert.Equal(StopSettleVerdict.None, FootPinRules.StopSettle(st, 0.2, 2f, own: true, false, excluded: true, running: false, legacyRunning: false));
    }

    [Fact]
    public void ALegacySettleIsLeftAlone()
    {
        var st = new StopSettleState { Armed = true, PrevRawSpeed = 5f };
        Assert.Equal(StopSettleVerdict.None, FootPinRules.StopSettle(st, 0.1, 4f, own: true, stickHeld: false, excluded: false, running: false, legacyRunning: true));
        Assert.Equal(StopSettleVerdict.None, FootPinRules.StopSettle(st, 0.2, 0f, own: false, stickHeld: false, excluded: false, running: false, legacyRunning: true));
    }

    [Theory]
    [InlineData(0.80f, 0.90f, false)]   // a standing leg: 89 % of its stretch, 10 cm short
    [InlineData(0.875f, 0.90f, false)]  // 2.5 cm short
    [InlineData(0.885f, 0.90f, true)]   // 1.5 cm short
    [InlineData(float.NaN, 0.90f, false)]
    [InlineData(0.5f, 0f, false)]
    public void NearReachWithinTwoCentimetresOfFullStretch(float hipToAnkle, float legLength, bool expected) =>
        Assert.Equal(expected, FootPinRules.NearReach(hipToAnkle, legLength));

    [Theory]
    [InlineData(0f, false)]
    [InlineData(0.018f, false)]   // the root's ordinary overshoot after a stop
    [InlineData(0.25f, false)]
    [InlineData(0.47f, false)]    // review I1: the drawn root's ordinary lead at a re-press
    [InlineData(0.6f, false)]
    [InlineData(0.61f, true)]
    [InlineData(1.1f, true)]      // QA: a prediction correction after a hitch
    [InlineData(float.NaN, true)]
    public void TheCorrectionReleaseThreshold(float offset, bool expected) =>
        Assert.Equal(expected, FootPinRules.CorrectionReleases(offset));

    [Theory]
    [InlineData(0f, true)]
    [InlineData(0.25f, true)]
    [InlineData(0.26f, true)]     // re-review I-1: the old cut-off zeroed 0.25 to 0.6 m, which the release no longer covers
    [InlineData(0.47f, true)]
    [InlineData(0.6f, true)]
    [InlineData(0.61f, false)]    // released instead
    [InlineData(float.NaN, false)]
    [InlineData(float.PositiveInfinity, false)]
    public void EveryRootOffsetARunningSettleCanSeeIsCompensated(float offset, bool expected)
    {
        Assert.Equal(expected, FootPinRules.RootOffsetCompensated(offset));
        if (float.IsFinite(offset)) Assert.NotEqual(FootPinRules.RootOffsetCompensated(offset), FootPinRules.CorrectionReleases(offset));   // no band that is neither
    }

    // Review B1 (2026-12-01): a released settle stays running in the viewer while its boots slide onto the pose; the rule releases it once.

    [Fact]
    public void AReleasedSettleThatStillRunsIsNotReleasedAgain()
    {
        var st = Running(3f);
        Assert.Equal(StopSettleVerdict.Release, FootPinRules.StopSettle(st, 0.05, 2.5f, own: true, stickHeld: true, excluded: false, running: true, legacyRunning: false));
        for (int i = 1; i <= 20; i++)   // the stick still held, the speed rising, past the brake timeout: the viewer still reports the settle as running
            Assert.Equal(StopSettleVerdict.None, FootPinRules.StopSettle(st, 0.05 + i * Frame * 3, 2.5f + i * 0.2f, own: true, stickHeld: true, excluded: false, running: true, legacyRunning: false));
        Assert.Equal(1, st.Releases);
        Assert.Equal(0, st.CorrectionReleases);
    }

    [Fact]
    public void ARePressInsideTheSettleReleasesOnceAndTheNextStopSettlesAgain()
    {
        // Run 30 frames, let go 6 frames (0.1 s, braking), press again 36 frames (speeding up), let go and brake to rest.
        var speeds = Hold(5.4f, 30).Concat(new[] { 4.7f, 4.7f, 4.0f, 4.0f, 3.4f, 3.4f }).Concat(Enumerable.Range(1, 36).Select(i => MathF.Min(5.4f, 3.4f + i * 0.35f)))
            .Concat(new[] { 5.4f, 4.7f, 4.7f, 4.0f, 4.0f, 3.4f, 3.4f, 2.7f, 2.7f, 2f, 2f, 1.4f, 1.4f, 0.7f, 0.7f }).Concat(Hold(0f, 30)).ToList();
        var st = new StopSettleState();
        var verdicts = Run(st, speeds, own: true, i => i < 30 || (i >= 36 && i < 72));
        Assert.Equal(StopSettleVerdict.Begin, verdicts[30]);
        Assert.Equal(StopSettleVerdict.Release, verdicts[36]);
        Assert.Equal(1, verdicts.Skip(36).Take(36).Count(v => v == StopSettleVerdict.Release));   // the old rule said Release on all 36 frames of the re-press
        Assert.Equal(StopSettleVerdict.Begin, verdicts[72]);   // the slide ended, the run armed it again
        Assert.Contains(StopSettleVerdict.Rest, verdicts.Skip(72));
        Assert.Equal(1, st.Releases);
    }

    // B3-TR-02 fix (2026-12-05): the viewer poses before the view reads the frame's input, so a settle whose end drops its boots at once (residual under the hand-off drop) can end in the pose of
    // the very frame whose input presses the stick again. The rule still releases it on that frame (endedThisFrame); a frame later the ended settle is gone.

    /// <summary>A settle begun from a run, at rest, at clock 0.2 s (as the aim stop-go legs at their end).</summary>
    static StopSettleState AtRestAfterABegin()
    {
        var st = new StopSettleState();
        var verdicts = Run(st, Hold(2.7f, 10).Concat(new[] { 1.7f, 1.7f, 0.75f, 0.75f }).Concat(Hold(0f, 8)).ToList(), own: true, i => i < 10);
        Assert.Equal(StopSettleVerdict.Begin, verdicts[10]);
        Assert.Contains(StopSettleVerdict.Rest, verdicts);
        Assert.True(st.AtRest);
        return st;
    }

    [Fact]
    public void ARePressOnTheFrameTheSettleEndedOutrightStillReleasesIt()
    {
        var st = AtRestAfterABegin();
        // The end dropped every boot in this frame's pose (the viewer no longer runs it); this frame's input holds the stick again.
        Assert.Equal(StopSettleVerdict.Release, FootPinRules.StopSettle(st, 0.40, 0.975f, own: true, stickHeld: true, excluded: false, running: false, legacyRunning: false, endedThisFrame: true));
        Assert.True(st.Released);
        Assert.Equal(1, st.Releases);
        // The viewer slides the boots (running again); no second release while they slide.
        Assert.Equal(StopSettleVerdict.None, FootPinRules.StopSettle(st, 0.40 + Frame, 1.95f, own: true, stickHeld: true, excluded: false, running: true, legacyRunning: false));
        Assert.Equal(1, st.Releases);
    }

    [Fact]
    public void AnEndedSettleWithoutARePressOnItsFrameDoesNothingAndIsNotReleasedLater()
    {
        var st = AtRestAfterABegin();
        // The end's frame with the stick still let go: nothing (no Rest, Cancel or begin for a settle that is over).
        Assert.Equal(StopSettleVerdict.None, FootPinRules.StopSettle(st, 0.40, 0f, own: true, stickHeld: false, excluded: false, running: false, legacyRunning: false, endedThisFrame: true));
        Assert.False(st.Released);
        // The next frame the stick is held: the settle ended a frame ago (the pose's own feet), so there is nothing to release, as before the fix.
        Assert.Equal(StopSettleVerdict.None, FootPinRules.StopSettle(st, 0.40 + Frame, 0.975f, own: true, stickHeld: true, excluded: false, running: false, legacyRunning: false));
        Assert.Equal(0, st.Releases);
    }

    [Fact]
    public void AnEndedSettleIsNotCancelledOrReleasedTwice()
    {
        var st = AtRestAfterABegin();
        // An action on the end's frame: nothing to cancel (the viewer's settle is over).
        Assert.Equal(StopSettleVerdict.None, FootPinRules.StopSettle(st, 0.40, 0f, own: true, stickHeld: false, excluded: true, running: false, legacyRunning: false, endedThisFrame: true));
        // A settle the viewer already released (its hand-off or the rule's release) is not released again on the end's frame.
        var released = AtRestAfterABegin();
        Assert.Equal(StopSettleVerdict.Release, FootPinRules.StopSettle(released, 0.30, 0.975f, own: true, stickHeld: true, excluded: false, running: true, legacyRunning: false));
        Assert.Equal(StopSettleVerdict.None, FootPinRules.StopSettle(released, 0.45, 1.95f, own: true, stickHeld: true, excluded: false, running: false, legacyRunning: false, endedThisFrame: true));
        Assert.Equal(1, released.Releases);
    }

    [Fact]
    public void TheEndedFlagMeansNothingWhileTheSettleStillRuns()
    {
        // running wins: the flag is only read for a settle the viewer no longer runs. A running settle still braking that comes to rest this frame says Rest with or without the flag
        // (a wrongly honoured flag would say None: an ended settle gets no Rest).
        var a = Running(2f);
        var b = Running(2f);
        Assert.Equal(StopSettleVerdict.Rest, FootPinRules.StopSettle(a, 0.20, 0f, own: true, stickHeld: false, excluded: false, running: true, legacyRunning: false));
        Assert.Equal(StopSettleVerdict.Rest, FootPinRules.StopSettle(b, 0.20, 0f, own: true, stickHeld: false, excluded: false, running: true, legacyRunning: false, endedThisFrame: true));
    }

    [Fact]
    public void ASoftExclusionOnTheEndFrameReleasesTheEndedSettle()
    {
        // The sprint, its edges, the brace or the air take over on the end's frame: the boots slide onto them as a running settle's would.
        var st = AtRestAfterABegin();
        Assert.Equal(StopSettleVerdict.Release, FootPinRules.StopSettle(st, 0.40, 0f, own: true, stickHeld: false, excluded: false, running: false, legacyRunning: false, softExcluded: true, endedThisFrame: true));
        Assert.Equal(1, st.Releases);
        Assert.False(st.LastReleaseCorrection);
        // Without the flag (an end a frame earlier) a soft exclusion has nothing to release.
        var earlier = AtRestAfterABegin();
        Assert.Equal(StopSettleVerdict.None, FootPinRules.StopSettle(earlier, 0.40, 0f, own: true, stickHeld: false, excluded: false, running: false, legacyRunning: false, softExcluded: true));
    }

    [Fact]
    public void ACorrectionOnTheEndFrameLeavesTheFeetOnThePose()
    {
        // Review N1: the ended settle's boots are already on the pose; a correction carrying the root must not re-pin them for a slide (the drag the correction release prevents).
        var st = AtRestAfterABegin();
        Assert.Equal(StopSettleVerdict.None, FootPinRules.StopSettle(st, 0.40, 0f, own: true, stickHeld: false, excluded: false, running: false, legacyRunning: false, correctionOffset: 1.1f, endedThisFrame: true));
        Assert.False(st.Released);
        Assert.False(st.LastReleaseCorrection);
        Assert.Equal(0, st.Releases);
        Assert.Equal(0, st.CorrectionReleases);
        // A re-press with the correction on the same frame: still nothing (the correction comes first, as for a running settle).
        var pressed = AtRestAfterABegin();
        Assert.Equal(StopSettleVerdict.None, FootPinRules.StopSettle(pressed, 0.40, 0.975f, own: true, stickHeld: true, excluded: false, running: false, legacyRunning: false, correctionOffset: 1.1f, endedThisFrame: true));
        Assert.Equal(0, pressed.Releases);
        // A running settle still takes the correction release.
        var running = AtRestAfterABegin();
        Assert.Equal(StopSettleVerdict.Release, FootPinRules.StopSettle(running, 0.40, 0f, own: true, stickHeld: false, excluded: false, running: true, legacyRunning: false, correctionOffset: 1.1f));
        Assert.True(running.LastReleaseCorrection);
        Assert.Equal(1, running.CorrectionReleases);
    }

    [Fact]
    public void TheLegacyGuardDoesNotSwallowTheEndFrameRelease()
    {
        // The end-frame branch comes before the M40-T5 settle's guard (legacyRunning: another settle reported as running), so the re-press still releases the ended stop settle.
        var st = AtRestAfterABegin();
        Assert.Equal(StopSettleVerdict.Release, FootPinRules.StopSettle(st, 0.40, 0.975f, own: true, stickHeld: true, excluded: false, running: false, legacyRunning: true, endedThisFrame: true));
        Assert.Equal(1, st.Releases);
    }

    [Fact]
    public void AnOwnRisingSpeedOnTheEndFrameReleasesWithoutTheStick()
    {
        // The own marine pushed off (the speed rises over its lowest since the begin by more than StopCancelRise) with the stick still let go.
        var st = AtRestAfterABegin();
        Assert.Equal(StopSettleVerdict.Release, FootPinRules.StopSettle(st, 0.40, FootPinRules.StopCancelRise + 0.1f, own: true, stickHeld: false, excluded: false, running: false, legacyRunning: false, endedThisFrame: true));
        Assert.Equal(1, st.Releases);
        // Under the rise: nothing.
        var slow = AtRestAfterABegin();
        Assert.Equal(StopSettleVerdict.None, FootPinRules.StopSettle(slow, 0.40, FootPinRules.StopCancelRise - 0.1f, own: true, stickHeld: false, excluded: false, running: false, legacyRunning: false, endedThisFrame: true));
    }

    [Fact]
    public void ARemoteSettleEndedOutrightIsReleasedByARisingSpeedOnThatFrame()
    {
        var st = new StopSettleState();
        var verdicts = Run(st, Hold(5f, 10).Concat(Hold(0f, 20)).ToList(), own: false, _ => false);
        Assert.Contains(StopSettleVerdict.BeginAtRest, verdicts);
        Assert.Equal(StopSettleVerdict.Release, FootPinRules.StopSettle(st, 1.0, 2f, own: false, stickHeld: false, excluded: false, running: false, legacyRunning: false, endedThisFrame: true));
    }

    [Fact]
    public void ARemoteStopAndGoReleasesOnceAndSettlesTheNextStop()
    {
        var speeds = Hold(5f, 10).Concat(Hold(0f, 10)).Concat(Hold(5f, 30)).Concat(Hold(0f, 20)).ToList();
        var st = new StopSettleState();
        var verdicts = Run(st, speeds, own: false, _ => false);
        Assert.Equal(1, verdicts.Count(v => v == StopSettleVerdict.Release));
        Assert.Equal(StopSettleVerdict.Release, verdicts[20]);
        Assert.Equal(2, verdicts.Count(v => v == StopSettleVerdict.BeginAtRest));
        Assert.True(verdicts.LastIndexOf(StopSettleVerdict.BeginAtRest) > 50);
    }

    [Fact]
    public void APredictionCorrectionReleasesTheRunningSettleOnceAndDisarms()
    {
        // Own stop: begins on the let-go; a hitch's correction carries the drawn body 1.1 m off for 12 frames while the body brakes (40 m/s squared); it then comes to rest.
        var speeds = Hold(5.4f, 10).Concat(new[] { 4.7f, 4.0f, 3.4f, 2.7f, 2f, 1.4f, 0.7f }).Concat(Hold(0f, 30)).ToList();
        var st = new StopSettleState();
        var verdicts = Run(st, speeds, own: true, i => i < 10, correction: i => i >= 11 && i < 23 ? 1.1f : 0.01f);
        Assert.Equal(StopSettleVerdict.Begin, verdicts[10]);
        Assert.Equal(StopSettleVerdict.Release, verdicts[11]);
        Assert.Equal(1, verdicts.Count(v => v == StopSettleVerdict.Release));
        Assert.DoesNotContain(StopSettleVerdict.Rest, verdicts);   // released: no rest, no new settle (disarmed until the next run)
        Assert.Equal(1, verdicts.Count(v => v is StopSettleVerdict.Begin or StopSettleVerdict.BeginAtRest));
        Assert.Equal(1, st.Releases);
        Assert.Equal(1, st.CorrectionReleases);
        Assert.True(st.LastReleaseCorrection);
        Assert.False(st.Armed);
    }

    // I1 repair 1 (2026-12-03, QA run t-xtac2 legs 493, 579, 621, 689, 897): a client stall ran 14 to 35 ticks in one frame; the prediction jumped to the stop spot while the drawn root
    // followed 1.8 to 2.3 m behind, the settle began on that frame and the correction released it on the next (drag: first moves of 2.5 to 4 m).

    [Fact]
    public void AStallThatLeavesTheDrawnBodyBehindHoldsTheBeginInsteadOfReleasing()
    {
        // Run 10 frames; the stall frame (10) lands at rest with the drawn body 2.27 m behind; it catches up about 0.3 m a frame (QA leg 493) and is within the bound from frame 17.
        var speeds = Hold(5.85f, 10).Concat(Hold(0f, 30)).ToList();
        float[] lag = { 2.27f, 2.24f, 1.91f, 1.53f, 1.28f, 1.02f, 0.85f, 0.55f, 0.35f, 0.2f, 0.1f };
        var st = new StopSettleState();
        var verdicts = Run(st, speeds, own: true, i => i < 10, correction: i => i >= 10 && i - 10 < lag.Length ? lag[i - 10] : 0.01f);
        Assert.All(verdicts.Take(17), v => Assert.Equal(StopSettleVerdict.None, v));
        Assert.Equal(StopSettleVerdict.BeginAtRest, verdicts[17]);
        Assert.Equal(1, verdicts.Count(v => v is StopSettleVerdict.Begin or StopSettleVerdict.BeginAtRest));
        Assert.DoesNotContain(StopSettleVerdict.Release, verdicts);
        Assert.Equal(0, st.Releases);
        Assert.Equal(0, st.CorrectionReleases);
        Assert.Equal(1, st.HeldBegins);   // one stop, not seven frames
        Assert.False(st.BeginHeld);
    }

    [Fact]
    public void TheOldBeginOnAStallFrameIsWhatTheCorrectionReleased()
    {
        // The divergence itself: a settle already running when the drawn body is 2.27 m off is released by the correction (unchanged for a correction during a settle).
        var st = Running(0f);
        Assert.Equal(StopSettleVerdict.Release, FootPinRules.StopSettle(st, 0.05, 0f, own: true, stickHeld: false, excluded: false, running: true, legacyRunning: false, correctionOffset: 2.27f));
        Assert.Equal(1, st.CorrectionReleases);
    }

    [Fact]
    public void AHeldBeginStillYieldsToTheStickAndToARemoteMarine()
    {
        // The stick pressed again while held: no settle for that stop, armed for the next; a remote marine's begin ignores the offset (it is always 0 for remotes in the viewer).
        var st = new StopSettleState();
        var speeds = Hold(5.4f, 10).Concat(Hold(0f, 3)).Concat(Hold(5.4f, 10)).Concat(Hold(0f, 10)).ToList();
        var verdicts = Run(st, speeds, own: true, i => i < 10 || (i >= 13 && i < 23), correction: i => i >= 10 && i < 13 ? 1.5f : 0.01f);
        Assert.Equal(StopSettleVerdict.BeginAtRest, verdicts[23]);
        Assert.Equal(1, verdicts.Count(v => v is StopSettleVerdict.Begin or StopSettleVerdict.BeginAtRest));
        Assert.Equal(1, st.HeldBegins);
        var remote = Run(new StopSettleState(), Hold(5f, 10).Concat(Hold(0f, 20)).ToList(), own: false, _ => false, correction: _ => 2f);
        Assert.Contains(StopSettleVerdict.BeginAtRest, remote);
    }

    [Fact]
    public void AnOffsetUnderTheThresholdOrOfARemoteMarineReleasesNothing()
    {
        var speeds = Hold(5.4f, 10).Concat(new[] { 4.7f, 4.0f, 3.4f, 2.7f, 2f, 1.4f, 0.7f }).Concat(Hold(0f, 20)).ToList();
        var own = Run(new StopSettleState(), speeds, own: true, i => i < 10, correction: _ => 0.47f);
        Assert.DoesNotContain(StopSettleVerdict.Release, own);
        Assert.Contains(StopSettleVerdict.Rest, own);
        var remote = Run(new StopSettleState(), Hold(5f, 10).Concat(Hold(0f, 20)).ToList(), own: false, _ => false, correction: _ => 2f);
        Assert.DoesNotContain(StopSettleVerdict.Release, remote);
    }

    [Fact]
    public void TheSprintOrTheBraceReleasesARunningSettleWithTheSlideAndAnActionStillCancels()
    {
        var st = Running(2f);
        st.Armed = true;
        Assert.Equal(StopSettleVerdict.Release, FootPinRules.StopSettle(st, 0.1, 2f, own: true, false, excluded: false, running: true, legacyRunning: false, softExcluded: true));
        Assert.False(st.Armed);
        Assert.Equal(StopSettleVerdict.None, FootPinRules.StopSettle(st, 0.12, 3f, own: true, false, excluded: false, running: true, legacyRunning: false, softExcluded: true));
        Assert.Equal(StopSettleVerdict.Cancel, FootPinRules.StopSettle(st, 0.14, 3f, own: true, false, excluded: true, running: true, legacyRunning: false, softExcluded: true));
        Assert.Equal(StopSettleVerdict.None, FootPinRules.StopSettle(new StopSettleState(), 0.1, 2f, own: true, false, excluded: false, running: false, legacyRunning: false, softExcluded: true));
    }

    [Theory]
    [InlineData(0f, false, false)]
    [InlineData(0.0003f, false, false)]   // up to 0.3 mm: handed to the pose at once
    [InlineData(0.0005f, true, false)]    // blended, not an end residual
    [InlineData(0.002f, true, false)]
    [InlineData(0.004f, true, true)]      // QA's 2-4 mm settle-end pop: blended, counted
    [InlineData(0.30f, true, true)]
    [InlineData(float.NaN, true, true)]
    public void TheSettleEndHandOffBlendsAnythingOverAThirdOfAMillimetre(float residual, bool blend, bool counted)
    {
        var plan = FootPinRules.StopHandOff(residual);
        Assert.Equal(blend, plan.Blend);
        Assert.Equal(counted, plan.CountsAsResidual);
        Assert.Equal(blend ? FootPinRules.StopNudgeSeconds : 0f, plan.Seconds);
    }

    [Fact]
    public void TheLandedBootsCreepByTheFrameTimeAndMatchTheOldPerFrameValuesAtSixtyFps()
    {
        Assert.Equal(0.0005f, FootPinRules.StopConvergeStep(1f / 60f), 6);
        Assert.Equal(0.2f, FootPinRules.StopConvergeTurn(1f / 60f), 5);
        Assert.Equal(0.001f, FootPinRules.StopConvergeStep(1f / 30f), 6);
        Assert.Equal(0.36f, FootPinRules.StopConvergeTurn(1f / 30f), 5);   // two 60 fps frames compounded
        Assert.Equal(0f, FootPinRules.StopConvergeStep(0f));
        Assert.Equal(0f, FootPinRules.StopConvergeStep(float.NaN));
        Assert.Equal(0f, FootPinRules.StopConvergeTurn(-1f));
        Assert.Equal(FootPinRules.StopConvergeStep(0.25f), FootPinRules.StopConvergeStep(2f));   // a stall frame is capped
    }

    // QA re-gate (2026-12-02): stored foot turns drifted off unit and Godot's slerp threw on every frame.

    [Theory]
    [InlineData(1.0001f)]
    [InlineData(0.9998f)]
    [InlineData(1.01f)]
    [InlineData(0.97f)]
    public void ASlightlyDenormalisedTurnIsMadeUnit(float scale)
    {
        var q = System.Numerics.Quaternion.Normalize(new System.Numerics.Quaternion(0.1f, -0.3f, 0.2f, 0.9f)) * scale;
        Assert.True(FootPinRules.TryUnitQuaternion(q, out var u));
        Assert.Equal(1f, u.Length(), 6);
        var other = System.Numerics.Quaternion.CreateFromYawPitchRoll(0.4f, 0.1f, -0.2f) * (2f - scale);
        Assert.True(FootPinRules.TrySlerpUnit(q, other, 0.3f, out var r));
        Assert.Equal(1f, r.Length(), 6);
    }

    [Theory]
    [InlineData(float.NaN, 0f)]
    [InlineData(0f, float.PositiveInfinity)]
    [InlineData(0f, 0f)]   // no length
    public void ADegenerateTurnIsRefusedNotThrown(float x, float w)
    {
        var bad = new System.Numerics.Quaternion(x, 0f, 0f, w);
        Assert.False(FootPinRules.TryUnitQuaternion(bad, out var u));
        Assert.Equal(System.Numerics.Quaternion.Identity, u);
        Assert.False(FootPinRules.TrySlerpUnit(System.Numerics.Quaternion.Identity, bad, 0.5f, out _));
        Assert.False(FootPinRules.TrySlerpUnit(bad, System.Numerics.Quaternion.Identity, 0.5f, out _));
        Assert.True(FootPinRules.TrySlerpUnit(System.Numerics.Quaternion.Identity, System.Numerics.Quaternion.Identity, float.NaN, out var r));
        Assert.Equal(System.Numerics.Quaternion.Identity, r);
    }

    [Fact]
    public void AHundredThousandFramesOfTheLandedTurnStayUnit()
    {
        // The landed boot's turn: each frame a slerp of its own last value a fifth of the way toward a target that wobbles (the live footprint), composed with the body's turn and back, as
        // ApplyStopPins does; about 28 minutes at 60 fps. Without the unit step the stored value drifts.
        var held = System.Numerics.Quaternion.CreateFromYawPitchRoll(0.3f, 0.05f, 0f);
        float worst = 0f;
        for (int i = 0; i < 100_000; i++)
        {
            var body = System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitY, 0.001f * (i % 628));
            var target = body * System.Numerics.Quaternion.CreateFromYawPitchRoll(0.3f + 0.01f * MathF.Sin(i * 0.01f), 0.05f, 0f);
            Assert.True(FootPinRules.TrySlerpUnit(held, target, FootPinRules.StopConvergeTurn(1f / 60f), out held));
            worst = MathF.Max(worst, MathF.Abs(held.Length() - 1f));
        }
        Assert.True(worst < 1e-5f, $"drifted {worst}");
    }

    [Fact]
    public void TheViewerBackstopIsLaterThanEveryRuleRelease() =>
        Assert.True(FootPinRules.StopViewerBackstopSeconds > FootPinRules.StopBrakeTimeout + 0.333f + 0.25f);

    [Theory]
    [InlineData(0.03f, false)]
    [InlineData(0.04f, false)]
    [InlineData(0.041f, true)]
    [InlineData(0.2f, true)]
    [InlineData(float.NaN, false)]
    public void AnEarlyLandedBootIsCorrectedOnlyOverFourCentimetres(float offset, bool expected) =>
        Assert.Equal(expected, FootPinRules.EarlyLandCorrects(offset));

    [Theory]
    [InlineData(1.43f, true)]
    [InlineData(0.51f, true)]
    [InlineData(0.5f, false)]
    [InlineData(0.2f, false)]
    [InlineData(float.NaN, false)]
    public void KeepBlendThroughReversalAboveTheWalkSpeed(float raw, bool expected) =>
        Assert.Equal(expected, FootPinRules.KeepBlendThroughReversal(raw, 0.5f));
}
