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

    /// <summary>Runs <paramref name="speeds"/> one per frame through the rule with a viewer that starts and stops the settle as told; returns the verdicts.</summary>
    static List<StopSettleVerdict> Run(StopSettleState st, IReadOnlyList<float> speeds, bool own, Func<int, bool> stickHeld, Func<int, bool>? excluded = null, double start = 0.0, bool running = false)
    {
        var verdicts = new List<StopSettleVerdict>();
        for (int i = 0; i < speeds.Count; i++)
        {
            var v = FootPinRules.StopSettle(st, start + i * Frame, speeds[i], own, stickHeld(i), excluded?.Invoke(i) ?? false, running, legacyRunning: false);
            verdicts.Add(v);
            if (v is StopSettleVerdict.Begin or StopSettleVerdict.BeginAtRest) running = true;
            if (v is StopSettleVerdict.Release or StopSettleVerdict.Cancel) running = false;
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
    [InlineData(0.26f, true)]
    [InlineData(1.1f, true)]      // QA: a prediction correction after a hitch
    [InlineData(float.NaN, true)]
    public void APredictionCorrectionReleasesTheSettle(float offset, bool expected) =>
        Assert.Equal(expected, FootPinRules.CorrectionReleases(offset));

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
