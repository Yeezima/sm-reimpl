using System.Numerics;
using SmContent;
using SmNet;
using SmServer;
using SmSim;
using Xunit.Abstractions;

namespace SmNet.Tests;

/// <summary>
/// grenade-reliability-1214 (owner 2026-12-14: grenades always seen and heard): a thrown item's detonation stays on the wire for 0.5 s (kept ahead of the projectiles in flight, each id once per
/// snapshot), so a client on a lossy link still gets every blast, once; the glow's side and colour and the icon's edge placement (<see cref="GrenadeReliability"/>).
/// </summary>
public class GrenadeReliabilityTests(ITestOutputHelper output)
{
    static DetonationEvent Blast(uint tick, int id, bool thrown = true) =>
        new(tick, id, 1, 0, 0, new Vector3(id, 0f, 0f), 10f, 0, 0f, 0f, 0) { Thrown = thrown };

    [Fact]
    public void The_wire_keeps_a_thrown_detonation_half_a_second_and_the_restore_switch_three_ticks()
    {
        Assert.Equal(0.5f, ServerOptions.DefaultThrownDetonationWireSeconds);
        Assert.Equal(0.5f, new ServerOptions().ThrownDetonationWireSeconds);
        Assert.Equal(15, GameServer.ThrownDetonationWireTicks(0.5f, 30));
        Assert.Equal(World.DetonationMemoryTicks, GameServer.ThrownDetonationWireTicks(0f, 30));   // --old-grenade-reliability
        Assert.Equal(World.DetonationMemoryTicks, GameServer.ThrownDetonationWireTicks(0.01f, 30));
    }

    [Fact]
    public void Only_thrown_detonations_are_kept_each_once_until_their_time_is_up()
    {
        var kept = new List<DetonationEvent>();
        GameServer.KeepThrownDetonations(kept, [Blast(10, 1), Blast(10, 2, thrown: false)], 10, 15);
        GameServer.KeepThrownDetonations(kept, [Blast(10, 1), Blast(11, 3)], 11, 15);   // the recent list still holds #1: not added twice
        Assert.Equal([1, 3], kept.Select(d => d.Projectile));
        GameServer.KeepThrownDetonations(kept, [], 24, 15);
        Assert.Equal([1, 3], kept.Select(d => d.Projectile));
        GameServer.KeepThrownDetonations(kept, [], 25, 15);   // 15 ticks old: gone
        Assert.Equal([3], kept.Select(d => d.Projectile));
        GameServer.KeepThrownDetonations(kept, [Blast(30, 4)], 30, World.DetonationMemoryTicks);   // the restore switch keeps nothing of its own
        Assert.Empty(kept);
    }

    [Fact]
    public void A_kept_detonation_is_listed_once_before_every_projectile_in_flight()
    {
        var kept = new List<DetonationEvent> { Blast(5, 7), Blast(12, 9) };
        var recent = new List<DetonationEvent> { Blast(12, 9), Blast(13, 10, thrown: false) };
        var scratch = new List<DetonationEvent>();
        var flying = Enumerable.Range(0, Protocol.MaxSnapshotProjectiles).Select(k => new ProjectileState(100 + k, 1, 0, 0, new Vector3(k, 0f, 0f), Vector3.Zero)).ToList();
        var views = GameServer.ProjectilesFor(flying, GameServer.WireDetonations(kept, recent, scratch), Vector3.Zero);
        Assert.Equal(Protocol.MaxSnapshotProjectiles, views.Length);
        Assert.Equal([10, 9, 7], views.Take(3).Select(v => v.Id));   // newest first, #9 once
        Assert.All(views.Take(3), v => Assert.True(v.Flags.HasFlag(ProjectileFlags.Detonated)));
        Assert.All(views.Skip(3), v => Assert.False(v.Flags.HasFlag(ProjectileFlags.Detonated)));
        Assert.Same(recent, GameServer.WireDetonations([], recent, scratch));   // nothing kept: the simulation's list as before
    }

    /// <summary>A thrower on a link that loses 60 % of its packets throws a harmless frag every second for 40 s; client 1 must get every blast the server made, each once.</summary>
    static (int Server, int Received, int Twice, List<int> Missed) LossyThrows(float wireSeconds, int seed)
    {
        var frag = GrenadeTests.Frag with
        {
            Count = 99, InitialCount = 99, Cooldown = 0.2f,
            Projectile = GrenadeTests.FragBall with { Splash = GrenadeTests.FragBall.Splash! with { Damage = GrenadeTests.FragBall.Splash!.Damage with { Damage = 0f } } },
        };
        var config = GrenadeTests.Config with { Thrown = [frag, GrenadeTests.Krak, GrenadeTests.Bomb] };
        var link = new LinkConditions(TimeSpan.FromMilliseconds(40), TimeSpan.FromMilliseconds(5), 0.6);
        var h = new Harness(link, seed, 2, config, new ServerOptions { PeerTimeout = TimeSpan.FromMinutes(5), ThrownDetonationWireSeconds = wireSeconds });
        var made = new HashSet<int>();
        var got = new Dictionary<int, int>();
        uint lastTick = 0;
        PlayerInput Input(int i, uint t) => new(t, 0, 0, i * 3f, i == 0 && t % 30 < 2 ? InputButtons.Grenade : InputButtons.None, -0.3f);
        h.Run(TimeSpan.FromSeconds(40), Input, () =>
        {
            if (h.Server.World.Tick != lastTick)
            {
                lastTick = h.Server.World.Tick;
                if (h.Server.World.Tick < 30 * 38) foreach (var d in h.Server.World.LastDetonations) made.Add(d.Projectile & 0xFFFF);   // the last 2 s may still be on the way
            }
            if (h.Clients[1].Status == ClientStatus.Connected)
                foreach (var d in h.Clients[1].TakeDetonations()) got[d.Id] = got.GetValueOrDefault(d.Id) + 1;
        });
        return (made.Count, made.Count(got.ContainsKey), got.Values.Count(n => n > 1), made.Where(id => !got.ContainsKey(id)).ToList());
    }

    [Fact]
    public void On_a_lossy_link_every_grenade_blast_reaches_the_client_once()
    {
        var (server, received, twice, missed) = LossyThrows(ServerOptions.DefaultThrownDetonationWireSeconds, 1214);
        output.WriteLine($"0.5 s on the wire: server {server} blasts, client got {received}, twice {twice}, missed {string.Join(",", missed)}");
        Assert.True(server >= 20, $"{server}");
        Assert.Equal(server, received);
        Assert.Equal(0, twice);
    }

    [Fact]
    public void With_the_restore_switch_the_same_lossy_link_misses_blasts()
    {
        var (server, received, twice, _) = LossyThrows(0f, 1214);
        output.WriteLine($"3 ticks on the wire (--old-grenade-reliability): server {server} blasts, client got {received}, twice {twice}");
        Assert.True(server >= 20, $"{server}");
        Assert.True(received < server, $"{received} of {server}");   // the comparison the fix is for (a fixed seed: deterministic)
        Assert.Equal(0, twice);
    }

    [Theory]
    [InlineData("sm_mp_eq_frag_grenade", GrenadeSide.Marine)]
    [InlineData("sm_mp_eq_krak_grenade", GrenadeSide.Marine)]
    [InlineData("csm_mp_eq_frag_grenade", GrenadeSide.Chaos)]
    [InlineData("csm_mp_eq_krak_grenade", GrenadeSide.Chaos)]
    [InlineData("ork_coop_boy_stikkbomb", GrenadeSide.Ork)]
    public void The_glow_side_comes_from_the_item(string wargear, GrenadeSide side)
    {
        Assert.True(GrenadeReliability.IsGrenade(wargear));
        Assert.Equal(side, GrenadeReliability.SideOf(wargear));
    }

    [Fact]
    public void Loyalist_glows_red_Chaos_purple_Orks_green_and_other_thrown_items_get_none()
    {
        var red = GrenadeReliability.GlowColour(GrenadeSide.Marine);
        var purple = GrenadeReliability.GlowColour(GrenadeSide.Chaos);
        var green = GrenadeReliability.GlowColour(GrenadeSide.Ork);
        Assert.True(red.R > 0.9f && red.G < 0.3f && red.B < 0.3f);
        Assert.True(purple.R > 0.5f && purple.B > 0.9f && purple.G < 0.3f);
        Assert.True(green.G > 0.9f && green.R < 0.5f && green.B < 0.3f);
        Assert.False(GrenadeReliability.IsGrenade("sm_mp_eq_melta_bomb"));
        Assert.False(GrenadeReliability.IsGrenade("sm_mp_eq_demolition_charge"));
        Assert.False(GrenadeReliability.IsGrenade("sm_mp_eq_stimpack"));
    }

    [Fact]
    public void The_icon_shows_within_the_blast_radius_plus_five_metres()
    {
        Assert.True(GrenadeReliability.IconNear(15f, 10f));
        Assert.False(GrenadeReliability.IconNear(15.1f, 10f));
        Assert.False(GrenadeReliability.IconNear(1f, 0f));
    }

    [Theory]
    [InlineData(false, false, true, false, GrenadeIconMode.None)]    // far: nothing
    [InlineData(false, true, false, true, GrenadeIconMode.None)]
    [InlineData(true, false, true, false, GrenadeIconMode.None)]     // near and seen: the glow alone
    [InlineData(true, false, true, true, GrenadeIconMode.AtPoint)]   // near, on screen, behind cover: the icon at its place
    [InlineData(true, false, false, false, GrenadeIconMode.Edge)]    // near, off screen: the edge
    [InlineData(true, true, false, false, GrenadeIconMode.Edge)]     // near, behind the camera: the edge
    [InlineData(true, true, true, true, GrenadeIconMode.Edge)]
    public void A_seen_grenade_shows_only_its_glow_a_hidden_one_the_icon_at_its_place_an_off_screen_one_the_edge(bool near, bool behind, bool onScreen, bool occluded, GrenadeIconMode mode) =>
        Assert.Equal(mode, GrenadeReliability.IconMode(near, behind, onScreen, occluded));

    [Fact]
    public void The_edge_icon_stays_in_the_measured_box_in_the_grenade_direction()
    {
        static (float, float) Px((float X, float Y) f) => (MathF.Round(f.X * 1920f, 2), MathF.Round(f.Y * 1080f, 2));
        Assert.Equal((1860f, 540f), Px(GrenadeReliability.EdgeAnchor(1f, 0f)));    // right
        Assert.Equal((60f, 540f), Px(GrenadeReliability.EdgeAnchor(-1f, 0f)));     // left
        Assert.Equal((960f, 200f), Px(GrenadeReliability.EdgeAnchor(0f, -1f)));    // ahead, above the screen: under the objective bar
        Assert.Equal((960f, 790f), Px(GrenadeReliability.EdgeAnchor(0f, 1f)));     // straight behind: the bottom edge
        Assert.Equal((960f, 790f), Px(GrenadeReliability.EdgeAnchor(0f, 0f)));     // no direction: the bottom centre
        var (x, y) = GrenadeReliability.EdgeAnchor(-1f, 1f);                         // behind and left: the bottom edge toward the left
        Assert.Equal(GrenadeReliability.BoxBottom, y, 5);
        Assert.True(x < 0.5f && x >= GrenadeReliability.BoxLeft);
        for (int k = 0; k < 360; k += 7)
        {
            var (ex, ey) = GrenadeReliability.EdgeAnchor(MathF.Cos(k * MathF.PI / 180f), MathF.Sin(k * MathF.PI / 180f));
            Assert.InRange(ex, GrenadeReliability.BoxLeft - 1e-5f, GrenadeReliability.BoxRight + 1e-5f);
            Assert.InRange(ey, GrenadeReliability.BoxTop - 1e-5f, GrenadeReliability.BoxBottom + 1e-5f);
            bool onBorder = MathF.Abs(ex - GrenadeReliability.BoxLeft) < 1e-4f || MathF.Abs(ex - GrenadeReliability.BoxRight) < 1e-4f
                || MathF.Abs(ey - GrenadeReliability.BoxTop) < 1e-4f || MathF.Abs(ey - GrenadeReliability.BoxBottom) < 1e-4f;
            Assert.True(onBorder, $"{k} deg: {ex},{ey}");
            Assert.True(MathF.Sign(ex - 0.5f) == MathF.Sign(MathF.Round(MathF.Cos(k * MathF.PI / 180f), 4)) || MathF.Abs(ex - 0.5f) < 1e-4f, $"{k} deg x");
        }
    }

    [Fact]
    public void A_hidden_icon_is_kept_clear_of_the_hud_and_fades_after_the_blast_and_is_half_size()
    {
        Assert.Equal((0.25f, 0.5f), GrenadeReliability.ClampToBox(0.25f, 0.5f));
        Assert.Equal((GrenadeReliability.BoxLeft, GrenadeReliability.BoxTop), GrenadeReliability.ClampToBox(0f, 0.05f));
        Assert.Equal((GrenadeReliability.BoxRight, GrenadeReliability.BoxBottom), GrenadeReliability.ClampToBox(1f, 0.95f));
        Assert.Equal(1f, GrenadeReliability.GoneFade(0f));
        Assert.Equal(0.5f, GrenadeReliability.GoneFade(GrenadeRules.LandedFade / 2f), 4);
        Assert.Equal(0f, GrenadeReliability.GoneFade(GrenadeRules.LandedFade));
        Assert.Equal(0.95f, GrenadeReliability.IconScale, 4);
    }
}
