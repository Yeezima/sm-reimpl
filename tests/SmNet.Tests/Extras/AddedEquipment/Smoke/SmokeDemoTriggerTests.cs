using System.Numerics;
using SmClient;
using SmSim;

namespace SmNet.Tests.Extras.AddedEquipment.Smoke;

public class SmokeDemoTriggerTests
{
    static readonly PlayerState Marine = new(2, new Vector3(0f, -11f, 0f), Vector3.Zero, 0f, true)
    {
        Alive = true, Team = Team.SpaceMarines, Class = 1, Equipment = 2, Grenades = 1, Slot = WeaponSlot.Ranged,
    };

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public void TakesAnExplicitOptInWithoutAnExistingNumericOption(bool continuous, bool numericSpecified, bool enabled)
    {
        // Presence wins for the numeric switch even when its value is missing or malformed.
        Assert.Equal(enabled, SmokeDemoTrigger.Requested(continuous, numericSpecified));
    }

    [Theory]
    [InlineData(false, null, 3)]   // release-aids-61: the demo press survives one lost input tick by default
    [InlineData(true, "1", 1)]     // the old one-tick press on request
    [InlineData(true, "9", 6)]
    [InlineData(true, null, 1)]    // a missing or malformed value: one tick, as documented
    [InlineData(true, "x", 1)]
    public void TheDemoPressHoldsThreeTicksUnlessTheSwitchSaysOtherwise(bool specified, string? value, int ticks)
    {
        Assert.Equal(ticks, SmokeDemoTrigger.HoldTicks(specified, value, 3));
    }

    [Fact]
    public void KeepsOneEdgeOverSkippedSamplesAndReleasesOnlyOnAuthority()
    {
        var trigger = new SmokeDemoTrigger(2, 1);
        trigger.Observe(Marine, hasSmoke: true, playing: true);
        Assert.False(trigger.Sample(cue: false, playing: true)); // tick 2900, before the scheduled cue
        Assert.True(trigger.Sample(cue: true, playing: true));   // tick 2901, the only rising edge
        trigger.CheckSample(demoSample: true, stillHeld: true);
        // The server's catch-up snapshot skipped intervening input ticks. Predicted spending has no say here.
        trigger.Observe(Marine with { Throwing = true }, hasSmoke: true, playing: true);
        Assert.True(trigger.Sample(cue: false, playing: true));   // tick 2911
        trigger.CheckSample(demoSample: true, stillHeld: true);
        trigger.Observe(Marine with { Grenades = 0 }, hasSmoke: true, playing: true);
        Assert.False(trigger.Sample(cue: false, playing: true));
        trigger.Observe(Marine, hasSmoke: true, playing: true);   // a refill can't re-arm
        Assert.False(trigger.Sample(cue: true, playing: true));
    }

    [Fact]
    public void GroundedHeightRoundingDoesNotBreakTheArchivedHoldOrder()
    {
        var trigger = new SmokeDemoTrigger(2, 1);
        // Raw binary32 heights, in the recorded order of snapshots and input samples.
        ObserveHeight(0x38d1befc); // authoritative tick 2900
        SampleHeld(cue: true);    // sampled tick 2901
        SampleHeld(cue: false);   // tick 2902
        ObserveHeight(0x38d1b613); // authoritative tick 2901
        ObserveHeight(0x38d1bd2a, throwing: true); // tick 2902
        SampleHeld(cue: false);   // tick 2903
        SampleHeld(cue: false);   // tick 2904
        SampleHeld(cue: false);   // tick 2905
        ObserveHeight(0x38d1b441, throwing: true); // authoritative tick 2903
        ObserveHeight(0x38d1bb58, throwing: true); // tick 2904
        ObserveHeight(0x38d1b26f, charges: 0); // tick 2905, spent
        Assert.True(trigger.Stopped);
        Assert.False(trigger.Sample(cue: false, playing: true)); // next sampled tick 2911
        ObserveHeight(0x38d1befc);
        Assert.False(trigger.Sample(cue: true, playing: true));

        void ObserveHeight(int bits, bool throwing = false, int charges = 1)
        {
            var position = Marine.Position with { Z = BitConverter.Int32BitsToSingle(bits) };
            trigger.Observe(Marine with { Position = position, Throwing = throwing, GrenadeHeld = throwing, Grenades = charges },
                hasSmoke: true, playing: true);
        }

        void SampleHeld(bool cue)
        {
            Assert.True(trigger.Sample(cue, playing: true));
            trigger.CheckSample(demoSample: true, stillHeld: true);
        }
    }

    [Theory]
    [InlineData(0.01f, 0, 0, true, 0)]
    [InlineData(0, 0.000001f, 0, true, 0)] // horizontal equality has no allowance
    [InlineData(0, 0, 0.01f, true, 0)]
    [InlineData(0, 0, -0.01f, true, 0)]
    [InlineData(0, 0, 0, false, 0)]
    [InlineData(0, 0, 0, true, 0.01f)]
    public void MotionOrLossOfContactRetiresTheGroundedCue(float x, float y, float z, bool grounded, float velocity)
    {
        var trigger = new SmokeDemoTrigger(2, 1);
        trigger.Observe(Marine, hasSmoke: true, playing: true);
        Assert.True(trigger.Sample(cue: true, playing: true));
        trigger.Observe(Marine with
        {
            Position = Marine.Position + new Vector3(x, y, z),
            Grounded = grounded,
            Velocity = new Vector3(0, 0, velocity),
        }, hasSmoke: true, playing: true);
        Assert.True(trigger.Stopped);
        trigger.Observe(Marine, hasSmoke: true, playing: true);
        Assert.False(trigger.Sample(cue: true, playing: true));
    }

    [Fact]
    public void AdjacentInToleranceChangesCannotMoveTheCueAnchor()
    {
        var trigger = new SmokeDemoTrigger(2, 1);
        trigger.Observe(Marine, hasSmoke: true, playing: true);
        Assert.True(trigger.Sample(cue: true, playing: true));
        trigger.Observe(Marine with { Position = Marine.Position + new Vector3(0, 0, 0.00006f) },
            hasSmoke: true, playing: true);
        Assert.True(trigger.Sample(cue: false, playing: true));
        trigger.Observe(Marine with { Position = Marine.Position + new Vector3(0, 0, 0.00012f) },
            hasSmoke: true, playing: true);
        Assert.True(trigger.Stopped);
        Assert.False(trigger.Sample(cue: false, playing: true));
    }

    [Fact]
    public void CueNeedsGroundContactAtTheFirstSample()
    {
        var trigger = new SmokeDemoTrigger(2, 1);
        trigger.Observe(Marine with { Grounded = false }, hasSmoke: true, playing: true);
        Assert.False(trigger.Sample(cue: true, playing: true));
        trigger.Observe(Marine, hasSmoke: true, playing: true);
        Assert.False(trigger.Sample(cue: true, playing: true));
    }

    [Theory]
    [InlineData("identity")]
    [InlineData("team")]
    [InlineData("class")]
    [InlineData("death")]
    [InlineData("item")]
    [InlineData("slot")]
    [InlineData("position")]
    [InlineData("supply")]
    [InlineData("round")]
    public void ChangedAuthorityStopsTheHoldPermanently(string change)
    {
        var trigger = new SmokeDemoTrigger(2, 1);
        trigger.Observe(Marine, hasSmoke: true, playing: true);
        Assert.True(trigger.Sample(cue: true, playing: true));
        var changed = change switch
        {
            "identity" => Marine with { PlayerId = 3 },
            "team" => Marine with { Team = Team.Chaos },
            "class" => Marine with { Class = 2 },
            "death" => Marine with { Alive = false },
            "slot" => Marine with { Slot = WeaponSlot.Pistol },
            "position" => Marine with { Position = Marine.Position + Vector3.UnitX },
            "supply" => Marine with { Grenades = 2 },
            _ => Marine,
        };
        trigger.Observe(changed, hasSmoke: change != "item", playing: change != "round");
        Assert.True(trigger.Stopped);
        trigger.Observe(Marine, hasSmoke: true, playing: true);
        Assert.False(trigger.Sample(cue: true, playing: true));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AnActualInterruptedSampleCannotResumeTheHold(bool demoSample, bool stillHeld)
    {
        var trigger = new SmokeDemoTrigger(2, 1);
        trigger.Observe(Marine, hasSmoke: true, playing: true);
        Assert.True(trigger.Sample(cue: true, playing: true));
        trigger.CheckSample(demoSample, stillHeld);
        Assert.False(trigger.Sample(cue: false, playing: true));
        Assert.False(trigger.Sample(cue: true, playing: true));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AnInvalidCueIsConsumedWithoutWaitingForABetterTime(bool hasAuthority, bool playing)
    {
        var trigger = new SmokeDemoTrigger(2, 1);
        if (hasAuthority) trigger.Observe(Marine, hasSmoke: true, playing);
        Assert.False(trigger.Sample(cue: true, playing));
        trigger.Observe(Marine, hasSmoke: true, playing: true);
        Assert.False(trigger.Sample(cue: true, playing: true));
    }

    [Fact]
    public void AnAlreadyHeldAuthoritativeButtonCannotSupplyAFreshEdge()
    {
        var trigger = new SmokeDemoTrigger(2, 1);
        trigger.Observe(Marine with { GrenadeHeld = true }, hasSmoke: true, playing: true);
        Assert.False(trigger.Sample(cue: true, playing: true));
        trigger.Observe(Marine, hasSmoke: true, playing: true);
        Assert.False(trigger.Sample(cue: false, playing: true));
    }
}
