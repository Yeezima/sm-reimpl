using System.Net;
using SmNet;
using SmServer;
using SmSim;

namespace SmNet.Tests;

/// <summary>
/// tuning-panel M1 F8 fixes (owner 2026-12-19, "Fix them in M1"): the server takes <c>--cancel-table FILE</c> on its command line, and a loopback bot whose cancel table differs from the
/// server's (a late join, a lost datagram) asks for it again and is answered, as a player is. Spectators and non-loopback requesters stay refused.
/// </summary>
public class CancelEditorF8FixTests
{
    static readonly LinkConditions Link = new(TimeSpan.FromMilliseconds(2), TimeSpan.Zero, 0);
    static SimConfig Own() => MeleeCancelTests.Pack with { Cancel = new CancelLive() };
    static CancelData Edited() => CancelData.Shipped.With(CancelScope.Any, CancelLayout.RowIndex("jp_hop"), CancelLayout.ColIndex("light"), new CancelCell(CancelState.No));

    [Fact]
    public void The_server_command_line_takes_cancel_table_with_its_file()
    {
        Assert.True(ServerCommandLine.TryParse(["--bind", "127.0.0.1", "--dev-tools", "--cancel-table", "cancel-table-20261219-120000.json"], out var cli, out string error), error);
        Assert.Equal("cancel-table-20261219-120000.json", cli.CancelTableFile);
        Assert.False(ServerCommandLine.TryParse(["--cancel-table"], out _, out error));   // still needs its value
        Assert.Contains("needs a value", error);
    }

    [Fact]
    public void A_late_loopback_bot_is_given_the_edited_cancel_table()
    {
        var h = new Harness(Link, seed: 21, 0, Own(), new ServerOptions { DevTools = new DevToolsSetup(IPAddress.Loopback, null) });
        h.Server.SetCancelTable(Edited());   // edited before the bot joins: only its own request after a beacon brings the table
        var bot = h.AddClient(Own(), nonce: 611, options: new ClientOptions { Bot = true });
        h.Run(TimeSpan.FromSeconds(3.5));
        Assert.Equal(ClientStatus.Connected, bot.Status);
        Assert.Equal(h.Server.CancelTable.Hash, bot.CancelTable.Hash);
        Assert.True(bot.CancelInSync);
        Assert.True(bot.CancelSyncs > 0);
    }

    [Fact]
    public void A_bot_still_cannot_edit_the_table_and_a_spectator_is_sent_none()
    {
        var h = new Harness(Link, seed: 22, 0, Own(), new ServerOptions { DevTools = new DevToolsSetup(IPAddress.Loopback, null) });
        h.Server.SetCancelTable(Edited());
        var bot = h.AddClient(Own(), nonce: 612, options: new ClientOptions { Bot = true });
        var watcher = h.AddClient(Own(), nonce: 613, options: new ClientOptions { Observer = true });
        h.Run(TimeSpan.FromSeconds(3.0));
        uint hash = h.Server.CancelTable.Hash;
        bot.SendCancelEdit(DevCancelOp.ResetAll, []);
        h.Run(TimeSpan.FromSeconds(1.0));
        Assert.Equal(hash, h.Server.CancelTable.Hash);   // the bot's edit is ignored
        Assert.Equal(0, watcher.CancelSyncs);            // a spectator predicts nothing and is sent no table
    }

    [Fact]
    public void A_bot_on_a_non_loopback_server_gets_no_table()
    {
        var h = new Harness(Link, seed: 23, 0, Own(), new ServerOptions { DevTools = new DevToolsSetup(IPAddress.Parse("192.168.1.20"), null) });
        h.Server.SetCancelTable(Edited());
        var bot = h.AddClient(Own(), nonce: 614, options: new ClientOptions { Bot = true });
        h.Run(TimeSpan.FromSeconds(3.0));
        Assert.Equal(0, bot.CancelSyncs);
        Assert.False(bot.CancelInSync);
    }
}
