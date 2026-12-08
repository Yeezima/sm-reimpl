using System.Net;
using SmContent;
using SmNet;
using SmServer;
using SmSim;
using Xunit;

namespace SmNet.Tests;

/// <summary>
/// flaky-tests-1208 (lead 50 brief item 4): stopping many of the developer tools' bots does not hold the server tick. Each process is told to end at once and the wait for its exit (up to 3 s per
/// bot in the real launcher) runs off the tick thread, so KICK ALL of n bots no longer holds the tick for n x 3 s; the server's exit waits for all of them at once, within one bound. Fake bots whose
/// wait blocks until the test lets go: a stop on the tick thread would hang the kick, so the check does not depend on the machine's speed. No game data.
/// </summary>
public sealed class DevBotStopTests
{
    static readonly LinkConditions Link = new(TimeSpan.FromMilliseconds(2), TimeSpan.Zero, 0);
    static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);   // only a real hang reaches it

    /// <summary>A bot whose stop waits for <see cref="Gate"/> (as a real one waits up to 3 s for its process to exit).</summary>
    sealed class SlowBot(int id, ManualResetEventSlim gate) : IDevBotProcess
    {
        public int Id { get; } = id;
        public volatile bool Signalled, Stopped;
        public int StopsRunning;
        public bool Running => !Signalled;
        public void BeginStop() => Signalled = true;
        public void Stop()
        {
            Interlocked.Increment(ref StopsRunning);
            gate.Wait(TimeSpan.FromSeconds(60));
            Stopped = true;
        }
    }

    sealed class SlowLauncher(ManualResetEventSlim gate) : IDevBotLauncher
    {
        public readonly List<uint> Tokens = new();
        public readonly List<SlowBot> Bots = new();
        public IDevBotProcess? Start(BotSlot slot, uint token, out string error)
        {
            error = "";
            Tokens.Add(token);
            var bot = new SlowBot(2000 + Bots.Count, gate);
            Bots.Add(bot);
            return bot;
        }
    }

    static void Settle(Harness h, double seconds = 0.5) => h.Run(TimeSpan.FromSeconds(seconds));

    [Fact]
    public void Kicking_many_tool_bots_signals_them_all_at_once_and_waits_for_their_exit_off_the_tick()
    {
        using var gate = new ManualResetEventSlim();
        var launcher = new SlowLauncher(gate);
        var options = new ServerOptions
        {
            DevTools = new DevToolsSetup(IPAddress.Loopback, launcher),
            Match = new MatchRules { HonorSideRequests = true, TimeLimit = 0f },
            MaxPlayers = Protocol.MaxMatchPlayers,
        };
        var h = new Harness(Link, seed: 5, 0, null, serverOptions: options);
        var human = h.AddClient(nonce: 12, options: new ClientOptions { RequestedSide = Team.SpaceMarines });
        h.Run(TimeSpan.FromSeconds(2.5));
        foreach (var (side, team) in new[] { (DevSides.Chaos, Team.Chaos), (DevSides.Loyalists, Team.SpaceMarines) })
        {
            int first = launcher.Bots.Count;
            human.SendDevCommand(DevCommandKind.AddBot, side, true, GameServer.MaxStartingToolBots);
            Settle(h);
            for (int i = first; i < launcher.Bots.Count; i++) h.AddClient(nonce: launcher.Tokens[i], options: new ClientOptions { Bot = true, RequestedSide = team });
            Settle(h, 1.5);
        }
        int n = launcher.Bots.Count;
        Assert.Equal(2 * GameServer.MaxStartingToolBots, n);
        Assert.Equal(n, h.Server.ToolBotCount);

        // KICK ALL with every bot's exit still pending: a stop that waited on the tick thread would hold this call until the gate opens (never, here).
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var kick = Task.Factory.StartNew(() => { human.SendDevCommand(DevCommandKind.KickBots, DevSides.Both, true); Settle(h); },
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        bool returned = kick.Wait(Bound);
        double heldMs = watch.Elapsed.TotalMilliseconds;
        Assert.True(returned, $"the kick held the tick past {Bound.TotalSeconds:0} s with {n} bot exits pending");
        Assert.All(launcher.Bots, b => Assert.True(b.Signalled));   // every one told to end at once
        Assert.All(launcher.Bots, b => Assert.False(b.Stopped));    // none of their waits finished on the tick
        Assert.Equal(0, h.Server.ToolBotCount);
        Assert.Contains($"Kicked {n} bots", human.Dev!.Text);
        Assert.False(h.Server.WaitForToolBotStops(TimeSpan.Zero));   // the waits are still out ...

        gate.Set();
        Assert.True(h.Server.WaitForToolBotStops(Bound));             // ... and all end once the processes do
        Assert.All(launcher.Bots, b => Assert.True(b.Stopped));
        Assert.All(launcher.Bots, b => Assert.Equal(1, b.StopsRunning));
        Assert.True(heldMs < Bound.TotalMilliseconds, $"{heldMs:F0} ms");
    }

    [Fact]
    public void The_servers_exit_waits_for_every_tool_bot_at_once_within_one_bound()
    {
        using var gate = new ManualResetEventSlim();
        var launcher = new SlowLauncher(gate);
        var options = new ServerOptions { DevTools = new DevToolsSetup(IPAddress.Loopback, launcher), Match = new MatchRules { HonorSideRequests = true, TimeLimit = 0f } };
        var h = new Harness(Link, seed: 5, 0, null, serverOptions: options);
        var human = h.AddClient(nonce: 12, options: new ClientOptions { RequestedSide = Team.SpaceMarines });
        h.Run(TimeSpan.FromSeconds(2.5));
        human.SendDevCommand(DevCommandKind.AddBot, DevSides.Chaos, true, GameServer.MaxStartingToolBots);
        Settle(h);
        int n = launcher.Bots.Count;
        Assert.Equal(GameServer.MaxStartingToolBots, n);

        // Every process told to end first, then all waited for together: with every exit held (each wait would take 60 s here) the call still returns after one bound
        // (GameServer.ToolBotStopWait), not after n waits one after the other.
        var exit = Task.Factory.StartNew(h.Server.StopToolBots, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        Assert.True(exit.Wait(Bound), $"the exit held past {Bound.TotalSeconds:0} s with {n} bot exits pending");
        Assert.All(launcher.Bots, b => Assert.True(b.Signalled));
        Assert.All(launcher.Bots, b => Assert.False(b.Stopped));
        gate.Set();
        Assert.True(h.Server.WaitForToolBotStops(Bound));
        Assert.All(launcher.Bots, b => Assert.True(b.Stopped));
        Assert.Equal(0, h.Server.ToolBotCount);
    }
}
