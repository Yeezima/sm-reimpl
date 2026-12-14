using System.Numerics;
using SmNet.Extras.LaserSight;
using SmNet.Extras.Warfront;
using SmNet.Tests.Extras.Musou.Campaign;
using SmServer;
using SmSim;
using SmSim.Extras.LaserSight;
using SmSim.Extras.Musou;
using SmSim.Extras.Musou.Campaign;
using Xunit.Abstractions;

namespace SmNet.Tests.Extras.LaserSight;

/// <summary>
/// The lascannon laser sight on a Warfront server in process (review F4 of barrel-shots-1213 T4): a deployed lascannon holder's end is sent (tag 53), and an Ork on his crosshair ray gives a Body end
/// (the world's aim targets reach the mode's enemies through <c>ExtrasAimTargets</c>). The synthetic test arena (<see cref="TfwTestArena"/>), still Orks. Serial with the other stage tests.
/// </summary>
[Collection("WarfrontStage")]
public class LaserSightWarfrontTests : IDisposable
{
    static readonly WeaponSpec Lascannon = new("sm_mp_exotic_las_cannon", WeaponSlot.Ranged, TriggerKind.SemiAuto, 90f, 1.5f, 8, 64, 1.2f, 250f, 45f, 70f, 0.8f, 2.5f, 1f, 0.5f, 0.5f);
    static readonly WeaponSpec Pistol = new("pistol", WeaponSlot.Pistol, TriggerKind.SemiAuto, 20f, 0.3f, 8, 64, 1.2f, 120f, 30f, 60f, 0.5f, 3f, 1f, 0.6f, 0.6f);
    static readonly MeleeStep Light = new(1f, 0.2f, 0.4f, 0.6f, 0.5f, 0.7f, 25f, 10f, 3.5f);
    static ClassLoadout Class(string name, Team side) => new(name, 0, 1, [Light]) { PrimaryChoices = [0], PistolChoices = [1], Side = side, Role = "heavy" };
    static readonly SimConfig Config = new()
    {
        Weapons = [Lascannon, Pistol], Classes = [Class("sm - devastator", Team.SpaceMarines), Class("csm - havoc", Team.Chaos)], Extras = ContentExtras.Musou | ContentExtras.Warfront,
        MusouRules = MusouRules.Default with { PlayerDamageScale = 0f }, HealthMax = 1e6f,
    };

    readonly string _dir = Path.Combine(Path.GetTempPath(), "sm-wf-laser-" + Guid.NewGuid().ToString("N"));
    readonly ITestOutputHelper output;

    public LaserSightWarfrontTests(ITestOutputHelper output)
    {
        this.output = output;
        Directory.CreateDirectory(_dir);
        WarfrontRunFiles.DirOverride = _dir;
        WarfrontRunFiles.NavCacheOverride = Path.Combine(_dir, "nav");
    }

    public void Dispose()
    {
        WarfrontRunFiles.DirOverride = null;
        WarfrontRunFiles.NavCacheOverride = null;
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void A_deployed_lascannon_holder_is_sent_and_an_Ork_on_his_crosshair_ray_gives_a_body_end()
    {
        Assert.True(LaserSightRules.On(Config));
        var map = GameServer.TfwGameMap(TfwTestArena.Data, "wf_b1");
        var h = new Harness(LinkConditions.Perfect, 5, 1, Config, new ServerOptions { Match = new MatchRules { CountdownTime = 1f, TimeLimit = 0f, ScoreLimit = int.MaxValue / 2 } }, map: map,
            clientOptions: new ClientOptions { LoadMap = _ => new LoadedMap(map.Collision, map.Hash) });
        var sections = new List<LaserSightWireEnd[]>();
        PlayerInput Still(int i, uint t) => new(t, 0f, 0f, 0f, InputButtons.None);
        void Run(double s) => h.Run(TimeSpan.FromSeconds(s), Still, () =>
        {
            foreach (var x in h.Clients[0].TakeExtras()) if (x.Tag == LaserSightCodec.Tag && LaserSightCodec.Read(x.Payload) is { } ends) sections.Add(ends);
        });
        Run(2);
        Assert.True(h.Clients[0].SendExtrasCommand(WarfrontWire.CommandTag, WarfrontWire.Encode(new WarfrontClientCommand(WarfrontClientCommandKind.Identify, Key: 0x1A5E21A5E21A5E21, Name: "Alpha"))));
        Run(1);
        int id = h.Clients[0].PlayerId;
        var world = h.Server.World;
        Assert.True(world.Tfw!.Enqueue(id, new TfwCommandRecord(1, TfwCommand.Deploy, 0)));
        Run(12);
        Assert.Equal(MatchState.Playing, world.State);
        var s = world.Players[id];
        Assert.True(LaserSightRules.Holds(world.Config, s), $"the deployed player holds the lascannon (alive {s.Alive}, switch {s.SwitchLeft})");
        Assert.Contains(sections, ends => ends.Any(e => e.PlayerId == id));

        // An Ork on the crosshair ray, 8 m out: the server's end lies on him (kind Body).
        world.Musou!.Frozen = true;
        var input = new PlayerInput(world.Tick, 0f, 0f, 0f, InputButtons.None);
        var origin = BarrelShots.AimOrigin(s, input with { Yaw = s.Yaw, Pitch = s.Pitch }, world.Config, world.Collision);
        var dir = Combat.ShotDirection(input with { Yaw = s.Yaw, Pitch = s.Pitch }, world.Config);
        var on = origin + dir * 8f;
        var (_, height) = world.Musou.ShotBody(MusouEnemyType.Boy);
        ushort ork = world.Musou.Spawn(MusouEnemyType.Boy, new Vector3(on.X, on.Y, on.Z - height * 0.5f), MathF.PI, 1e6f);
        Assert.NotEqual(0, ork);
        sections.Clear();
        Run(0.5);
        var last = sections.Last(ends => ends.Any(e => e.PlayerId == id)).First(e => e.PlayerId == id);
        var point = world.Players[id].Position + last.Offset;
        output.WriteLine($"holder {world.Players[id].Position}, end {point} {last.Kind}, ork at {on}");
        Assert.Equal(LaserEndKind.Body, last.Kind);
        Assert.True(Vector3.Distance(point, on) < 1.5f, $"the end {point} lies on the Ork at {on}");
    }
}
