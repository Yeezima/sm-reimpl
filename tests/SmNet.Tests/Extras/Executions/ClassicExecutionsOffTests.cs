using System.Numerics;
using SmSim;
using SmSim.Extras.Executions;
using static SmNet.Tests.Extras.Executions.ExecutionTestKit;

namespace SmNet.Tests.Extras.Executions;

/// <summary>
/// Classic executions off for now (owner 2026-12-06, temporary: "temporarily remove gore and executions from classic pvp mode"; card "Classic Extended only"): Classic PvP with the Extended
/// profile's <see cref="ContentExtras.Executions"/> offers nothing and starts nothing; Warfront still runs them; <see cref="ExecutionRules.ClassicSwitch"/> (or <see cref="ExecutionRules.ClassicOn"/>)
/// turns Classic back on; the default Extended config hash is the one of before, the switch moves it (server and clients must agree).
/// </summary>
public class ClassicExecutionsOffTests
{
    [Fact]
    public void The_default_is_off_and_the_switch_is_named()
    {
        Assert.False(ExecutionRules.ClassicOn);
        Assert.Equal("--classic-executions", ExecutionRules.ClassicSwitch);
        Assert.False(new SimConfig().ClassicExecutions);
    }

    [Fact]
    public void Classic_extended_is_off_warfront_on_and_the_restore_switch_on()
    {
        Assert.False(ExecutionRules.Runs(new SimConfig { Extras = ContentExtras.All }));                                // Classic Extended: off
        Assert.False(ExecutionRules.Runs(new SimConfig { Extras = ContentExtras.Executions }));                         // --content executions alone (Classic): off
        Assert.True(ExecutionRules.Runs(new SimConfig { Extras = ContentProfiles.WarfrontProfile }));                   // Warfront: on
        Assert.True(ExecutionRules.Runs(new SimConfig { Extras = ContentProfiles.WarfrontProfile, ClassicExecutions = false }));
        Assert.True(ExecutionRules.Runs(new SimConfig { Extras = ContentExtras.All, ClassicExecutions = true }));      // the restore switch: on
        Assert.False(ExecutionRules.Runs(new SimConfig { Extras = ContentExtras.None, ClassicExecutions = true }));    // Faithful never
        Assert.False(ExecutionRules.Runs(new SimConfig { Extras = ContentExtras.Musou, ClassicExecutions = true }));   // Musou Mode alone never
    }

    [Fact]
    public void A_classic_melee_kill_offers_nothing_and_a_tap_starts_nothing()
    {
        var w = Arena(Config() with { ClassicExecutions = false }, (Tactical, Vector3.Zero), (Chaos, new Vector3(0f, 1.2f, 0f)));
        uint kill = KillByMelee(w);
        Assert.Equal(KillCause.Melee, w.LastKills[0].Cause);
        Assert.Empty(w.ExecutionsOfferedThisTick);
        Assert.Empty(w.ExecutionsOffersOpen);
        Tap(w, 1, kill + 1);
        Assert.Empty(w.ExecutionsStartedThisTick);
        Assert.Empty(w.ExecutionsRefusedThisTick);   // the press never reaches the state machine
        Assert.False(w.ExecutionsLocked(1));
    }

    [Fact]
    public void The_same_kill_offers_with_the_restore_switch()
    {
        var w = Arena(Config() with { ClassicExecutions = true }, (Tactical, Vector3.Zero), (Chaos, new Vector3(0f, 1.2f, 0f)));
        uint kill = KillByMelee(w);
        Assert.Single(w.ExecutionsOfferedThisTick);
        Tap(w, 1, kill + 1);
        Assert.Single(w.ExecutionsStartedThisTick);
    }

    [Fact]
    public void The_default_extended_hash_is_unchanged_and_the_switch_moves_it_but_never_warfronts()
    {
        var extended = new SimConfig { Extras = ContentExtras.All };
        // the token is written only when on, so the default hashes as the explicit off
        Assert.Equal(extended.Hash(), (extended with { ClassicExecutions = false }).Hash());
        Assert.NotEqual(extended.Hash(), (extended with { ClassicExecutions = true }).Hash());
        var warfront = new SimConfig { Extras = ContentProfiles.WarfrontProfile };
        Assert.Equal(warfront.Hash(), (warfront with { ClassicExecutions = true }).Hash());
        var faithful = new SimConfig();
        Assert.Equal(faithful.Hash(), (faithful with { ClassicExecutions = true }).Hash());
    }
}
