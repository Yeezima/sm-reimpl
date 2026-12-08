using System.Numerics;
using SmNet.Extras.Musou.Campaign;
using SmNet.Extras.Warfront;
using SmNet.Extras.Weather;
using SmNet.Tests.Extras.Musou.Campaign;
using SmServer;
using SmSim;
using SmSim.Extras.Musou.Campaign;
using SmSim.Extras.Warfront.Campaign;
using Xunit.Abstractions;

namespace SmNet.Tests.Extras.Warfront.Isolation;

/// <summary>
/// SEC-1 re-review (follow-up 3): the server's added-content command handlers on a Warfront match (the campaign commands of tag 40, the squad's 41, the co-op rules' 42,
/// weather's 43, Musou's tag 7 that Warfront passes on) take valid, truncated, corrupted and random payloads from joined players at about the command rate and never
/// throw: every sender stays joined, no tick stalls, nothing faults. In process (a loopback network, a manual clock, the synthetic arena named as a lane slot); the run
/// folder is a temp folder (never the owner's Warfront save). Serial with the other stage tests: the run folder is a process-wide override. Seeded, so a failure reproduces.
/// </summary>
[Collection("WarfrontStage")]
public class WarfrontCommandFuzzTests : IDisposable
{
    static readonly WeaponSpec Rifle = new("rifle", WeaponSlot.Ranged, TriggerKind.FullAuto, 9f, 0.12f, 30, 270, 1.2f, 250f, 45f, 70f, 0.8f, 2.5f, 1f, 0.5f, 0.5f);
    static readonly WeaponSpec Pistol = new("pistol", WeaponSlot.Pistol, TriggerKind.SemiAuto, 20f, 0.3f, 8, 64, 1.2f, 120f, 30f, 60f, 0.5f, 3f, 1f, 0.6f, 0.6f);
    static readonly MeleeStep Light = new(1f, 0.2f, 0.4f, 0.6f, 0.5f, 0.7f, 25f, 10f, 3.5f);
    static ClassLoadout Class(string name, Team side) => new(name, -1, 1, [Light]) { PrimaryChoices = [0], PistolChoices = [1], Side = side, Role = "tactical" };
    static readonly SimConfig Config = new()
    {
        Weapons = [Rifle, Pistol], Classes = [Class("sm - tactical", Team.SpaceMarines), Class("csm - tactical", Team.Chaos)], Extras = ContentExtras.Musou | ContentExtras.Warfront,
    };

    readonly ITestOutputHelper _output;
    readonly string _dir = Path.Combine(Path.GetTempPath(), "sm-wf-fuzz-" + Guid.NewGuid().ToString("N"));

    public WarfrontCommandFuzzTests(ITestOutputHelper output)
    {
        _output = output;
        Directory.CreateDirectory(_dir);
        WarfrontRunFiles.DirOverride = _dir;
        WarfrontRunFiles.NavCacheOverride = Path.Combine(_dir, "nav");
        GameServer.WarfrontPrebuild = (map, _, progress) => { progress?.Invoke(30, "stub"); progress?.Invoke(100, "ready"); return map + " (stub)"; };
    }

    public void Dispose()
    {
        WarfrontRunFiles.DirOverride = null;
        WarfrontRunFiles.NavCacheOverride = null;
        GameServer.WarfrontPrebuild = SmContent.Extras.Warfront.WarfrontMaps.Prebuild;
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    /// <summary>Valid commands of every handler, as (tag, payload): the seeds the fuzz mutates.</summary>
    static List<(byte Tag, byte[] Payload)> Seeds(Random rng)
    {
        var chunk = WarfrontProgressSaveWire.CommandChunks(WarfrontProgressSaveWire.Encode(null, 0), 1)[0];
        return
        [
            (WarfrontWire.CommandTag, WarfrontWire.Encode(new WarfrontClientCommand(WarfrontClientCommandKind.Identify, Key: 0xF00D, Name: "Fuzz"))),
            (WarfrontWire.CommandTag, WarfrontWire.Encode(new WarfrontClientCommand(WarfrontClientCommandKind.Deploy, Target: new WarfrontTarget(WarfrontTargetKind.Node, 1)))),
            (WarfrontWire.CommandTag, WarfrontWire.Encode(new WarfrontClientCommand(WarfrontClientCommandKind.Deploy, Target: new WarfrontTarget(WarfrontTargetKind.Hq, -1)))),
            (WarfrontWire.CommandTag, WarfrontWire.Encode(new WarfrontClientCommand(WarfrontClientCommandKind.Pick, Slot: 1, Pick: 2))),
            (WarfrontWire.CommandTag, WarfrontWire.Encode(new WarfrontClientCommand(WarfrontClientCommandKind.NewRun))),
            (WarfrontWire.CommandTag, chunk),
            (WarfrontWire.SquadCommandTag, SquadWire.EncodeRename(0, "Brother Fuzz")!),
            (WarfrontWire.SquadCommandTag, SquadWire.EncodeJumpPound(new Vector3(3, 0, 4))),
            (WarfrontWire.SquadCommandTag, SquadWire.EncodeSquadClass(1)),
            (WarfrontWire.CoopCommandTag, WarfrontCoopWire.EncodeCommand(new WarfrontCoopWire.Command(WarfrontCoopWire.CommandKind.ConfirmClass, 0))),
            (WarfrontWire.CoopCommandTag, WarfrontCoopWire.EncodeCommand(new WarfrontCoopWire.Command(WarfrontCoopWire.CommandKind.Watch, -1))),
            (WeatherWire.CommandTag, WeatherWire.Encode(new WeatherCommand(WeatherCommandKind.Follow))),
            (TfwWire.CommandTag, TfwWire.WriteCommand(new TfwCommandRecord((ushort)rng.Next(65536), TfwCommand.Deploy, 0))),
        ];
    }

    static (byte Tag, byte[] Payload) Mutate(Random rng, List<(byte Tag, byte[] Payload)> seeds)
    {
        var (tag, seed) = seeds[rng.Next(seeds.Count)];
        byte[] p = (byte[])seed.Clone();
        switch (rng.Next(6))
        {
            case 0: break;   // valid as it is
            case 1: p = p[..rng.Next(0, p.Length)]; break;   // truncated
            case 2: { var extra = new byte[rng.Next(1, 16)]; rng.NextBytes(extra); p = [.. p, .. extra]; break; }   // trailing bytes
            case 3: for (int f = rng.Next(1, 5); f > 0 && p.Length > 0; f--) p[rng.Next(p.Length)] = (byte)rng.Next(256); break;   // corrupted
            case 4: p = new byte[rng.Next(0, Protocol.MaxExtrasCommandPayload + 1)]; rng.NextBytes(p); break;   // random body under a handler's tag
            default: tag = (byte)rng.Next(1, 256); p = new byte[rng.Next(0, 32)]; rng.NextBytes(p); break;   // random tag
        }
        if (p.Length > Protocol.MaxExtrasCommandPayload) p = p[..Protocol.MaxExtrasCommandPayload];
        return (tag, p);
    }

    [Fact]
    public void Random_and_corrupted_commands_on_a_Warfront_match_never_fault_or_drop_a_player()
    {
        var map = GameServer.TfwGameMap(TfwTestArena.Data, "wf_b1");
        var h = new Harness(LinkConditions.Perfect, 5, 3, Config, new ServerOptions { Match = new MatchRules { CountdownTime = 1f, TimeLimit = 0f, ScoreLimit = int.MaxValue / 2 } }, map: map,
            clientOptions: new ClientOptions { LoadMap = _ => new LoadedMap(map.Collision, map.Hash) });
        h.Run(TimeSpan.FromSeconds(2));
        Assert.All(h.Clients, c => Assert.Equal(ClientStatus.Connected, c.Status));
        for (int i = 0; i < h.Clients.Count; i++)
            Assert.True(h.Clients[i].SendExtrasCommand(WarfrontWire.CommandTag, WarfrontWire.Encode(new WarfrontClientCommand(WarfrontClientCommandKind.Identify, Key: 1000UL + (ulong)i, Name: "P" + i))));
        h.Run(TimeSpan.FromSeconds(1));
        var rng = new Random(1208);
        var seeds = Seeds(rng);
        int faultsBefore = h.Server.Faults;
        long acceptedBefore = h.Server.ExtrasCommandsAccepted;
        uint startTick = h.Server.World.Tick;
        for (int step = 0; step < 300; step++)   // 30 s at 10 commands a second per player (the server takes 8)
        {
            h.Run(TimeSpan.FromMilliseconds(100), after: () => { foreach (var c in h.Clients) c.TakeExtras(); });
            foreach (var c in h.Clients)
            {
                var (tag, payload) = Mutate(rng, seeds);
                Assert.True(c.SendExtrasCommand(tag, payload));
            }
        }
        long accepted = h.Server.ExtrasCommandsAccepted - acceptedBefore;
        _output.WriteLine($"accepted {accepted}, dropped {h.Server.ExtrasCommandsDropped}, Warfront dropped {h.Server.WarfrontCommandsDropped}, faults {h.Server.Faults - faultsBefore}, ticks {h.Server.World.Tick - startTick}");
        Assert.True(accepted > 600, $"only {accepted} commands reached the handlers");
        Assert.Equal(faultsBefore, h.Server.Faults);
        Assert.Null(h.Server.FatalError);
        Assert.InRange(h.Server.World.Tick - startTick, 890u, 910u);
        Assert.All(h.Clients, c => { Assert.Equal(ClientStatus.Connected, c.Status); Assert.True(h.Server.World.Players.ContainsKey(c.PlayerId)); });
    }
}
