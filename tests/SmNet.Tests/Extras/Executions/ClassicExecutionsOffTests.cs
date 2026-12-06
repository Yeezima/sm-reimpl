using System.Numerics;
using SmServer;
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
    [Fact]
    public void The_client_never_sends_execute_while_classic_is_off()
    {
        // repair round 1 (review F1): the bit is stripped on the client, so an older server that still offers cannot start a finisher this client would not draw
        var all = InputButtons.Execute | InputButtons.Melee | InputButtons.Fire;
        Assert.Equal(InputButtons.Melee | InputButtons.Fire, ExecutionRules.SentButtons(new SimConfig { Extras = ContentExtras.All }, all));                          // Classic Extended: stripped
        Assert.Equal(all, ExecutionRules.SentButtons(new SimConfig { Extras = ContentExtras.All, ClassicExecutions = true }, all));                                 // the restore switch: kept
        Assert.Equal(all, ExecutionRules.SentButtons(new SimConfig { Extras = ContentProfiles.WarfrontProfile }, all));                                              // Warfront: kept
        Assert.Equal(InputButtons.Melee | InputButtons.Fire, ExecutionRules.SentButtons(new SimConfig { Extras = ContentExtras.None, ClassicExecutions = true }, all));   // Faithful: stripped (as the core already does)
    }

    [Fact]
    public void The_switch_is_read_from_the_command_line_and_the_server_accepts_it()
    {
        Assert.True(ExecutionRules.ClassicSwitchIn(["SmServer.dll", "--bind", "127.0.0.1", "--classic-executions"]));
        Assert.True(ExecutionRules.ClassicSwitchIn(["godot", "--", "--connect", "127.0.0.1:1", "--classic-executions"]));   // a client's user arguments
        Assert.False(ExecutionRules.ClassicSwitchIn(["SmServer.dll", "--bind", "127.0.0.1", "--classic-executions-x"]));
        Assert.False(ExecutionRules.ClassicSwitchIn([]));
        Assert.True(ServerCommandLine.TryParse(["--bind", "127.0.0.1", ExecutionRules.ClassicSwitch], out var a, out string error), error);
        Assert.True(a.ClassicExecutions);
        Assert.True(ServerCommandLine.TryParse(["--bind", "127.0.0.1"], out var none, out _));
        Assert.False(none.ClassicExecutions);
    }

    [Fact]
    public void A_classic_extended_server_sends_no_tag_50_by_default()
    {
        var h = new Harness(new LinkConditions(TimeSpan.FromMilliseconds(2), TimeSpan.Zero, 0), seed: 5, 2, Config(extras: ContentExtras.All) with { ClassicExecutions = false });
        h.Run(TimeSpan.FromSeconds(1.5));
        foreach (var c in h.Clients) Assert.Equal(ClientStatus.Connected, c.Status);
        h.Run(TimeSpan.FromSeconds(2), (index, t) => new PlayerInput(t, 0, 0, 0, t % 4 == 0 ? InputButtons.Execute | InputButtons.Melee : InputButtons.None));
        foreach (var c in h.Clients) Assert.DoesNotContain(c.TakeExtras(), x => x.Tag == SmNet.Extras.Executions.ExecutionWire.Tag);
        Assert.Equal(0, h.Server.ExecutionMessagesSent);
        Assert.Empty(h.Server.World.ExecutionsLive);
    }
}
