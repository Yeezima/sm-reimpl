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

    // ---- review repairs (Fable review of 1f0ac870) ----

    [Fact]
    public void A_kept_loop_is_never_stolen_never_limited_and_waits_longer_for_its_decode()
    {
        Assert.True(KeptLoopRules.Unstealable(shielded: false, keep: true));
        Assert.True(KeptLoopRules.Unstealable(shielded: true, keep: false));
        Assert.False(KeptLoopRules.Unstealable(shielded: false, keep: false));
        Assert.False(KeptLoopRules.Limited(hasLimits: true, shielded: false, keep: true));    // as a newcomer: no limits
        Assert.True(KeptLoopRules.Limited(hasLimits: true, shielded: false, keep: false));
        Assert.False(KeptLoopRules.Limited(hasLimits: false, shielded: false, keep: false));
        Assert.False(KeptLoopRules.OnLimitList(keep: true));                                    // as a victim of another sound's limit: never
        Assert.True(KeptLoopRules.OnLimitList(keep: false));
        Assert.Equal(3.0, KeptLoopRules.LateLimit(true, 0.35));
        Assert.Equal(0.35, KeptLoopRules.LateLimit(false, 0.35));
    }

    [Fact]
    public void A_kept_loop_voice_started_beyond_the_listeners_range_is_out_of_range_not_failed()
    {
        // review N2: the not-audible branch of SoundSystem.Start
        Assert.Equal(KeptVoiceFate.OutOfRange, KeptLoopRules.Unstarted(infiniteLoop: false, audible: false));
        Assert.Equal(KeptVoiceFate.Virtual, KeptLoopRules.Unstarted(infiniteLoop: true, audible: false));
        // the no-player branch (audible, nothing to take)
        Assert.Equal(KeptVoiceFate.Failed, KeptLoopRules.Unstarted(infiniteLoop: false, audible: true));
        Assert.Equal(KeptVoiceFate.Virtual, KeptLoopRules.Unstarted(infiniteLoop: true, audible: true));
    }

    [Fact]
    public void A_stopped_loop_whose_voices_all_started_out_of_range_is_not_counted_silent()
    {
        //                                                  started virtual revived late outOfRange failed
        Assert.Equal(KeptLoopOutcome.OutOfRange, KeptLoopRules.Outcome(0, 0, 0, 0, 3, 0));   // a far grenade
        Assert.Equal(KeptLoopOutcome.Audible, KeptLoopRules.Outcome(1, 0, 0, 0, 4, 0));      // flew into range and a later pick started
        Assert.Equal(KeptLoopOutcome.Audible, KeptLoopRules.Outcome(0, 1, 1, 0, 0, 0));
        Assert.Equal(KeptLoopOutcome.Silent, KeptLoopRules.Outcome(0, 0, 0, 0, 2, 1));       // a voice failed in range: the hold still sees it
        Assert.Equal(KeptLoopOutcome.Silent, KeptLoopRules.Outcome(0, 0, 0, 1, 0, 0));       // late decode
        Assert.Equal(KeptLoopOutcome.Silent, KeptLoopRules.Outcome(0, 0, 0, 0, 0, 0));       // no voice reported at all
        Assert.Equal(KeptLoopOutcome.VirtualOnly, KeptLoopRules.Outcome(0, 2, 0, 0, 1, 0));
    }

    [Fact]
    public void At_a_full_always_start_pool_a_kept_loop_is_never_the_voice_cut()
    {
        static int Pick(params (bool Keep, bool Shielded, float Left, double Started)[] voices)
        {
            var pick = new EndingPick();
            for (int i = 0; i < voices.Length; i++) pick.Offer(i, voices[i].Keep, voices[i].Shielded, voices[i].Left, voices[i].Started, 10.0);
            return pick.Best;
        }
        // a kept loop is passed over even though it would be the oldest loop
        Assert.Equal(1, Pick((true, false, float.PositiveInfinity, 1.0), (false, false, float.PositiveInfinity, 5.0)));
        // a one-shot closest to its end goes first, then a loop; a shielded voice only when nothing else is left
        Assert.Equal(2, Pick((true, false, 0.01f, 1.0), (false, false, 1.0f, 1.0), (false, false, 0.2f, 1.0), (false, true, 0.05f, 1.0)));
        Assert.Equal(1, Pick((true, false, 0.01f, 1.0), (false, true, 2.0f, 1.0)));
        // only kept loops: nothing is taken (the newcomer fails rather than cut a grenade loop)
        Assert.Equal(-1, Pick((true, false, float.PositiveInfinity, 1.0), (true, true, 0.1f, 2.0)));
    }

    [Fact]
    public void A_hidden_reading_must_hold_a_moment_before_the_icon_follows_it()
    {
        double? since = null;
        bool shown = false;
        shown = GrenadeReliability.HoldHidden(shown, true, ref since, 1.00);
        Assert.False(shown);
        shown = GrenadeReliability.HoldHidden(shown, false, ref since, 1.05);   // the reading flickers back: the timer restarts
        Assert.False(shown); Assert.Null(since);
        shown = GrenadeReliability.HoldHidden(shown, true, ref since, 1.10);
        shown = GrenadeReliability.HoldHidden(shown, true, ref since, 1.20);
        Assert.False(shown);
        shown = GrenadeReliability.HoldHidden(shown, true, ref since, 1.30);
        Assert.True(shown);
        shown = GrenadeReliability.HoldHidden(shown, false, ref since, 1.40);   // and the same on the way back
        Assert.True(shown);
        shown = GrenadeReliability.HoldHidden(shown, false, ref since, 1.60);
        Assert.False(shown);
    }

    [Fact]
    public void The_icon_box_keeps_clear_of_the_panels_as_the_hud_scale_grows()
    {
        Assert.Equal((GrenadeReliability.BoxLeft, GrenadeReliability.BoxRight, GrenadeReliability.BoxTop, GrenadeReliability.BoxBottom), GrenadeReliability.Box(1f));
        var big = GrenadeReliability.Box(1.25f);
        Assert.Equal(1080f - 290f * 1.25f, big.Bottom * 1080f, 2);
        Assert.Equal(200f * 1.25f, big.Top * 1080f, 2);
        Assert.Equal(60f * 1.25f, big.Left * 1920f, 2);
        Assert.Equal(1920f - 60f * 1.25f, big.Right * 1920f, 2);
        var small = GrenadeReliability.Box(0.75f);
        Assert.Equal(1080f - 290f * 0.75f, small.Bottom * 1080f, 2);
        Assert.Equal((0.5f, big.Bottom), GrenadeReliability.EdgeAnchor(0f, 1f, 1.25f));
        Assert.Equal(big.Bottom, GrenadeReliability.ClampToBox(0.5f, 0.99f, 1.25f).Y);
    }

    [Fact]
    public void A_kept_detonation_does_not_push_a_nearby_live_grenade_out_of_the_snapshot()
    {
        const uint Now = 100;
        var kept = Enumerable.Range(0, Protocol.MaxSnapshotProjectiles).Select(k => Blast(Now - 10, 500 + k)).ToList();   // 10 ticks old: kept, past the 3-tick memory
        var fresh = new List<DetonationEvent> { Blast(Now - 1, 900) };
        var near = new ProjectileState(7, 1, 0, 0, new Vector3(3f, 0f, 0f), Vector3.Zero) { Thrown = true };
        var far = new ProjectileState(8, 1, 0, 0, new Vector3(40f, 0f, 0f), Vector3.Zero) { Thrown = true };
        var all = GameServer.WireDetonations(kept, fresh, new List<DetonationEvent>());
        float Reach(ProjectileState q) => 15f;
        var views = GameServer.ProjectilesFor([near, far], all, Vector3.Zero, Now, Reach);
        Assert.Equal(Protocol.MaxSnapshotProjectiles, views.Length);
        Assert.Equal(900, views[0].Id);                 // the fresh blast first
        Assert.Equal(7, views[1].Id);                   // then the grenade within its reach of the recipient
        Assert.DoesNotContain(views, v => v.Id == 8);   // a far one waits behind the kept blasts
        // without the reach rule (the order of before) the near grenade is left out
        var before = GameServer.ProjectilesFor([near, far], all, Vector3.Zero);
        Assert.DoesNotContain(before, v => v.Id == 7);
    }
}
