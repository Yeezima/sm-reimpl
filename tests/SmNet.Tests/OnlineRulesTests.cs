using SmClient.Looks;
using SmNet;
using Xunit;

namespace SmNet.Tests;

/// <summary>classic-ui-m4: the CONNECTING page's rules (client/Looks/OnlineRules.cs).</summary>
public class OnlineRulesTests
{
    [Theory]
    [InlineData(true, false, true, false, OnlineRules.Show.Connecting)]    // waiting for the server's first answer
    [InlineData(true, false, true, true, OnlineRules.Show.Nothing)]        // the server answered: the map's loading screen takes over
    [InlineData(true, false, false, true, OnlineRules.Show.Nothing)]       // connected
    [InlineData(true, true, false, false, OnlineRules.Show.Failed)]        // refused or no answer
    [InlineData(true, true, false, true, OnlineRules.Show.Failed)]         // refused after the Challenge (a rules refusal)
    [InlineData(false, false, true, false, OnlineRules.Show.Nothing)]      // no view (dropped: a cancel or a late answer)
    public void PageFollowsTheJoin(bool view, bool failed, bool connecting, bool answered, OnlineRules.Show want) =>
        Assert.Equal(want, OnlineRules.PageFor(view, failed, connecting, answered));

    [Theory]
    [InlineData(ClientStatus.NoAnswer, null, false, "No answer")]
    [InlineData(ClientStatus.Rejected, RejectReason.ServerFull, false, "Server full")]
    [InlineData(ClientStatus.Rejected, RejectReason.ProtocolMismatch, false, "Another version")]
    [InlineData(ClientStatus.Rejected, RejectReason.ContentMismatch, false, "Refused")]
    [InlineData(ClientStatus.Rejected, null, false, "Refused")]
    [InlineData(ClientStatus.Disconnected, null, false, "Connection lost")]
    [InlineData(ClientStatus.Connecting, null, true, "Could not join")]
    [InlineData(null, null, true, "Could not join")]
    public void FailureTitles(ClientStatus? status, RejectReason? reason, bool local, string want) =>
        Assert.Equal(want, OnlineRules.FailureTitle(status, reason, local));

    [Fact]
    public void PreferredLines()
    {
        Assert.Equal("Seize Ground preferred", OnlineRules.PreferredLine("seize"));
        Assert.Equal("Annihilation preferred", OnlineRules.PreferredLine("annihilation"));
        Assert.Equal("", OnlineRules.PreferredLine(null));   // a direct join has no preference
    }

    [Theory]
    [InlineData(0, false, "")]
    [InlineData(1, false, "Side: Space Marines")]
    [InlineData(2, false, "Side: Chaos")]
    [InlineData(2, true, "Spectating")]
    public void ChoicesLine(int side, bool spectate, string want) => Assert.Equal(want, OnlineRules.ChoicesLine(side, spectate));

    /// <summary>Re-review RR2: only the player's own join that never got in returns to its online page; a failed rotation rejoin and a left or lost match go to the main menu.</summary>
    [Theory]
    [InlineData(true, false, true)]     // own join (or RETRY, or a profile follow of it) that never reached the match: back to its online page
    [InlineData(true, true, false)]     // own join that got in, then the match was left or lost: the main menu
    [InlineData(false, false, false)]   // a rotation rejoin that failed before getting in: the main menu
    [InlineData(false, true, false)]    // a rotation rejoin that got in, then the match was left or lost: the main menu
    public void ReturnsToOnlinePage(bool ownJoinRun, bool joinedOnce, bool want) => Assert.Equal(want, OnlineRules.ReturnsToOnlinePage(ownJoinRun, joinedOnce));
}
