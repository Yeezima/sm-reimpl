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
