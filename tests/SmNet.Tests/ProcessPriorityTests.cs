using System.Diagnostics;
using SmClient;

namespace SmNet.Tests;

/// <summary>
/// perf-1221 P1: the client's process-priority rules (<see cref="ProcessPriority"/>): a player's client AboveNormal in a match and Normal again in the front end,
/// only from and back to a priority it set itself; never for a bot, a headless client or with <c>--no-priority</c>; hosted bots BelowNormal; the hosted server unchanged.
/// </summary>
public class ProcessPriorityTests
{
    const ProcessPriorityClass Normal = ProcessPriorityClass.Normal, Above = ProcessPriorityClass.AboveNormal, Below = ProcessPriorityClass.BelowNormal, High = ProcessPriorityClass.High;

    [Fact]
    public void A_players_client_is_raised_in_a_match_and_lowered_again_in_the_front_end()
    {
        Assert.Equal(Above, ProcessPriority.OwnTarget(inMatch: true, bot: false, headless: false, optedOut: false, current: Normal, raisedHere: false));
        Assert.Equal(Normal, ProcessPriority.OwnTarget(inMatch: false, bot: false, headless: false, optedOut: false, current: Above, raisedHere: true));
        Assert.Null(ProcessPriority.OwnTarget(inMatch: true, bot: false, headless: false, optedOut: false, current: Above, raisedHere: true));   // already raised: nothing
        Assert.Null(ProcessPriority.OwnTarget(inMatch: false, bot: false, headless: false, optedOut: false, current: Normal, raisedHere: false)); // the front end at start: nothing
    }

    [Fact]
    public void A_priority_someone_else_set_is_left_as_it_is()
    {
        Assert.Null(ProcessPriority.OwnTarget(inMatch: true, bot: false, headless: false, optedOut: false, current: High, raisedHere: false));
        Assert.Null(ProcessPriority.OwnTarget(inMatch: true, bot: false, headless: false, optedOut: false, current: Below, raisedHere: false));
        Assert.Null(ProcessPriority.OwnTarget(inMatch: false, bot: false, headless: false, optedOut: false, current: Above, raisedHere: false)); // AboveNormal from elsewhere stays
        Assert.Null(ProcessPriority.OwnTarget(inMatch: false, bot: false, headless: false, optedOut: false, current: High, raisedHere: true));  // changed after we raised it
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void Bots_headless_clients_and_the_opt_out_never_change_the_own_priority(bool bot, bool headless, bool optedOut)
    {
        Assert.Null(ProcessPriority.OwnTarget(true, bot, headless, optedOut, Normal, raisedHere: false));
        Assert.Null(ProcessPriority.OwnTarget(false, bot, headless, optedOut, Above, raisedHere: true));
    }

    [Fact]
    public void Hosted_bots_start_below_normal_and_the_hosted_server_keeps_the_default_unless_opted_out()
    {
        Assert.Equal(Below, ProcessPriority.HostedBotTarget(optedOut: false));
        Assert.Null(ProcessPriority.HostedBotTarget(optedOut: true));
        Assert.Null(ProcessPriority.HostedServerTarget(optedOut: false));
        Assert.Null(ProcessPriority.HostedServerTarget(optedOut: true));
    }

    [Fact]
    public void The_opt_out_flag_is_read_from_the_user_arguments()
    {
        Assert.True(ProcessPriority.OptedOut(["--connect", "127.0.0.1:27015", "--no-priority"]));
        Assert.True(ProcessPriority.OptedOut(["--NO-PRIORITY"]));
        Assert.False(ProcessPriority.OptedOut(["--connect", "127.0.0.1:27015", "--priority"]));
        Assert.Equal("--no-priority", ProcessPriority.OptOutFlag);
    }
}
