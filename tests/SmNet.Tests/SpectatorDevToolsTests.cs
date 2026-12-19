using System.Net;
using System.Reflection;
using SmContent;
using SmNet;
using SmServer;
using SmSim;

namespace SmNet.Tests;

/// <summary>
/// spectator-devtools-1214 (owner 2026-12-14; ours): a spectator (observer mode, protocol 46) on a loopback <c>--dev-tools</c> server uses the developer tools that need no body (bots, match, map,
/// mode, the toggles that act on everyone, time, the bots' difficulty, NEW MATCH, weather); the tools that act on the own body (god mode, kill me, teleport) and the cancel editor's sync stay a
/// player's, refused by the client and again by the server. The loopback gate holds for spectators too, and a bot (a bot spectator included) never commands the tools. Synthetic data only.
/// </summary>
public class SpectatorDevToolsTests
{
    static readonly LinkConditions Link = new(TimeSpan.FromMilliseconds(2), TimeSpan.Zero, 0);

    sealed class FakeBot(int id) : IDevBotProcess
    {
        public int Id { get; } = id;
        public bool Stopped;
        public bool Running => !Stopped;
        public void Stop() => Stopped = true;
    }

    sealed class FakeLauncher : IDevBotLauncher
    {
        public readonly List<BotSlot> Started = new();
        public IDevBotProcess? Start(BotSlot slot, uint token, out string error)
        {
            error = "";
            Started.Add(slot);
            return new FakeBot(2000 + Started.Count);
        }
    }

    sealed class AddressedTransport(IServerTransport inner, IPEndPoint remote) : IServerTransport
    {
        public void Send(int connection, byte[] packet) => inner.Send(connection, packet);
        public bool TryReceive(out int connection, out byte[] packet) => inner.TryReceive(out connection, out packet);
        public void Disconnect(int connection) => inner.Disconnect(connection);
        public void Pin(int connection) => inner.Pin(connection);
        public IPEndPoint? EndPointOf(int connection) => remote;
    }

    static (Harness H, List<string> Log, GameClient Spectator, FakeLauncher Launcher) Make(IPEndPoint? remote = null, ClientOptions? spectatorOptions = null, int players = 1)
    {
        var launcher = new FakeLauncher();
        var options = new ServerOptions { DevTools = new DevToolsSetup(IPAddress.Loopback, launcher) };
        var h = new Harness(Link, seed: 5, players, serverOptions: options, wrapServer: remote is null ? null : t => new AddressedTransport(t, remote));
        var log = new List<string>();
        h.Server.Log += log.Add;
        var spectator = h.AddClient(nonce: 4100, options: spectatorOptions ?? new ClientOptions { Observer = true });
        h.Run(TimeSpan.FromSeconds(2.5));
        return (h, log, spectator, launcher);
    }

    static void Settle(Harness h, double seconds = 0.3) => h.Run(TimeSpan.FromSeconds(seconds));

    /// <summary>Sends <paramref name="message"/> through <paramref name="from"/>'s own transport, as a modified client would (the real client refuses to send it).</summary>
    static void InjectFrom(GameClient from, Message message)
    {
        var transport = (IClientTransport)typeof(GameClient).GetField("_transport", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(from)!;
        transport.Send(Protocol.Write(message));
    }

    static uint SessionOf(GameClient c) => (uint)typeof(GameClient).GetField("_session", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(c)!;

    [Fact]
    public void Every_command_kind_is_classified_and_only_god_kill_me_teleport_and_the_cancel_sync_stay_a_players()
    {
        var ownBody = new[] { DevCommandKind.SetGod, DevCommandKind.KillMe, DevCommandKind.Teleport };
        foreach (var kind in Enum.GetValues<DevCommandKind>())
        {
            bool own = ownBody.Contains(kind);
            Assert.Equal(own, DevSpectatorRules.OwnBody(kind));
            Assert.Equal(!own && kind != DevCommandKind.CancelSync && kind != DevCommandKind.TuneSync, DevSpectatorRules.SpectatorMay(kind));   // tuning-panel (protocol 101): a spectator is sent no tuning set either
        }
        Assert.False(DevSpectatorRules.SpectatorMay((DevCommandKind)250));   // an unknown (later) kind stays a player's
    }

    [Fact]
    public void A_loopback_spectator_is_sent_the_state_and_its_body_free_requests_are_obeyed()
    {
        var (h, log, spectator, launcher) = Make();
        Assert.Equal(ClientStatus.Connected, spectator.Status);
        Assert.Contains(spectator.PlayerId, h.Server.Spectators);
        Assert.True(spectator.DevActive);   // the panel is built from this state

        Assert.True(spectator.SendDevCommand(DevCommandKind.SetFlag, (byte)DevToolsFlags.Invincible, true));
        Assert.True(spectator.SendDevCommand(DevCommandKind.SetFlag, (byte)DevToolsFlags.FreezeBots, true));
        Settle(h);
        Assert.Equal(DevToolsFlags.Invincible | DevToolsFlags.FreezeBots, h.Server.World.DevFlags);
        Assert.Equal(DevToolsFlags.Invincible | DevToolsFlags.FreezeBots, spectator.Dev!.Flags);
        Assert.Contains(log, l => l == $"dev tools: invincible ON (player {spectator.PlayerId})");

        Assert.True(spectator.SendDevCommand(DevCommandKind.AddBot, DevSides.Chaos, true, 2));
        Settle(h);
        Assert.Equal(2, launcher.Started.Count);
        Assert.All(launcher.Started, s => Assert.Equal(HostBots.Chaos, s.Side));

        Assert.True(spectator.SendDevCommand(DevCommandKind.SetBotDamage, 0, true, 500));
        Settle(h);
        Assert.Equal(500, spectator.Dev!.BotDamage);

        Assert.True(spectator.SendDevCommand(DevCommandKind.PickMap, 0, true));   // passes the gate; this test server has no supervisor, so the pick itself is answered "cannot change its map"
        Settle(h);
        Assert.Equal(DevNote.NoMapChange, spectator.Dev!.Note);

        Assert.True(spectator.SendDevNewMatch(GameMode.Annihilation, DevMatchMap.Current, "", 0, 0, ContentExtras.None, RuleSet.Default));   // NEW MATCH needs no body either
        Settle(h);
        Assert.Contains(log, l => l.StartsWith("dev tools: new match refused: this server cannot change its map"));
        Assert.Equal(0, h.Server.DevSpectatorRefusals);
    }

    [Fact]
    public void A_spectators_own_body_requests_are_not_sent_and_the_server_refuses_them_when_forced()
    {
        var (h, log, spectator, _) = Make();
        foreach (var kind in new[] { DevCommandKind.SetGod, DevCommandKind.KillMe, DevCommandKind.Teleport, DevCommandKind.CancelSync })
            Assert.False(spectator.SendDevCommand(kind, 0, true));   // the client sends nothing
        Assert.False(spectator.SendCancelEdit(DevCancelOp.ResetAll, []));   // the cancel editor stays a player's

        uint session = SessionOf(spectator);
        InjectFrom(spectator, new DevCommand(session, DevCommandKind.SetGod, 0, true));
        InjectFrom(spectator, new DevCommand(session, DevCommandKind.KillMe, 0, true));
        InjectFrom(spectator, new DevCommand(session, DevCommandKind.Teleport, (byte)DevTeleportKind.SpawnRoom, true, 0));
        Settle(h);
        Assert.Equal(3, h.Server.DevSpectatorRefusals);
        Assert.False(h.Server.World.IsDevGod(spectator.PlayerId));
        Assert.False(spectator.Dev!.God);
        Assert.DoesNotContain(log, l => l.StartsWith("dev tools: kill me") || l.StartsWith("dev tools: god mode"));
        Assert.Contains(log, l => l.Contains("a spectator's SetGod request"));

        // a player on the same server still has them
        var player = h.Clients[0];
        Assert.True(player.SendDevCommand(DevCommandKind.SetGod, 0, true));
        Settle(h);
        Assert.True(h.Server.World.IsDevGod(player.PlayerId));
        Assert.Equal(3, h.Server.DevSpectatorRefusals);
    }

    [Fact]
    public void A_spectator_on_a_non_loopback_address_is_refused_and_sent_no_state()
    {
        var (h, log, spectator, launcher) = Make(remote: new IPEndPoint(IPAddress.Parse("203.0.113.9"), 40000), players: 0);   // one address for every connection: the spectator alone
        Assert.Equal(ClientStatus.Connected, spectator.Status);
        Assert.Null(spectator.Dev);
        spectator.SendDevCommand(DevCommandKind.SetFlag, (byte)DevToolsFlags.Invincible, true);
        spectator.SendDevCommand(DevCommandKind.AddBot, DevSides.Loyalists, true);
        Settle(h, 1.5);
        Assert.Equal(DevToolsFlags.None, h.Server.World.DevFlags);
        Assert.Empty(launcher.Started);
        Assert.Null(spectator.Dev);
        Assert.Contains(log, l => l.Contains("not a loopback address"));
    }

    [Fact]
    public void A_bot_and_a_bot_spectator_never_command_the_tools()
    {
        var (h, _, botSpectator, launcher) = Make(spectatorOptions: new ClientOptions { Bot = true, Observer = true });
        var bot = h.AddClient(nonce: 4200, options: new ClientOptions { Bot = true });
        h.Run(TimeSpan.FromSeconds(2));
        foreach (var c in new[] { botSpectator, bot })
        {
            InjectFrom(c, new DevCommand(SessionOf(c), DevCommandKind.SetFlag, (byte)DevToolsFlags.Invincible, true));
            InjectFrom(c, new DevCommand(SessionOf(c), DevCommandKind.AddBot, DevSides.Chaos, true, 1));
        }
        Settle(h, 1);
        Assert.Equal(DevToolsFlags.None, h.Server.World.DevFlags);
        Assert.Empty(launcher.Started);
        Assert.Equal(0, h.Server.DevSpectatorRefusals);   // refused as bots, before the spectator check
    }
}
