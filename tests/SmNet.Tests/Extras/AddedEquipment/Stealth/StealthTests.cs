using System.Numerics;
using SmContent.Extras.AddedEquipment;
using SmNet.Extras.AddedEquipment;
using SmSim;
using SmSim.Extras.AddedEquipment;

namespace SmNet.Tests.Extras.AddedEquipment.Stealth;

/// <summary>
/// stims-1213 T4: the stealth field (Classic Extended; docs/added-content.md section 21). Activation at the release for 8 s; each attack kind ends it and no non-attack does; the 30 s cooldown and
/// the charge back; the kill reset in and out of the window; the server leaves the stealthed player out of an enemy's snapshot and sends the list only to himself (and allies); outside Classic
/// Extended nothing. Synthetic configs only.
/// </summary>
public class StealthTests
{
    static readonly ThrownSpec Frag = GrenadeTests.Frag with { Name = AddedEquipmentItems.FragFile };

    /// <summary>Stim 0, frag 1, smoke 2, stealth 3, overshield 4; one-hit kills (health 1) when <paramref name="fragile"/>.</summary>
    static SimConfig Extended(bool fragile = false)
    {
        var c = AddedEquipmentItems.Append(StimTests.Config with { Thrown = [StimTests.Config.Thrown[0], Frag] }, null) with { Extras = ContentExtras.All };
        return fragile ? c with { HealthMax = 1f } : c;
    }

    const int StealthItem = 3;

    static World Arena(SimConfig c, float gap = 10f)
    {
        var w = new World(c, null, [new SpawnPoint(Vector3.Zero, 0f), new SpawnPoint(new Vector3(0f, gap, 0f), 0f)]);
        w.Spawn(1, 0, equipmentChoice: StealthItem);
        w.Spawn(2, 1, equipmentChoice: 0);
        return w;
    }

    static void Step(World w, InputButtons one = InputButtons.None) =>
        w.Step(id => new PlayerInput(0, 0f, 0f, id == 2 ? MathF.PI : 0f, id == 1 ? one : InputButtons.None) with { ViewTick = w.Tick });

    /// <summary>Presses the item and steps past its release (0.3 s): the field is on.</summary>
    static StealthField Activate(World w)
    {
        Step(w, InputButtons.Grenade);
        for (int k = 0; k < 15 && !w.Stealthed(1); k++) Step(w);
        Assert.True(w.Stealthed(1));
        return w.StealthFields[1];
    }

    [Fact]
    public void The_field_starts_at_the_release_lasts_8_s_and_spends_the_item_for_30_s()
    {
        var c = Extended();
        var w = Arena(c);
        var f = Activate(w);
        Assert.Equal(f.StartTick + 8u * (uint)c.TickRate, f.EndTick);
        Assert.Equal(f, Assert.Single(w.StealthStartedThisTick));
        Assert.Equal(0, w.Players[1].Grenades);
        Assert.InRange(w.Players[1].GrenadeCooldown, 29.5f, 30f);
        while (w.Tick < f.EndTick - 1) Step(w);
        Assert.True(w.Stealthed(1));
        Step(w);
        Assert.False(w.Stealthed(1));
        Assert.Equal(StealthEnd.Expired, Assert.Single(w.StealthEndedThisTick).Why);
        // Charge back: spent until the cooldown runs out, then ready again.
        while (w.Players[1].GrenadeCooldown > 0f) { Assert.Equal(0, w.Players[1].Grenades); Step(w); }
        Step(w);
        Assert.Equal(1, w.Players[1].Grenades);
        Assert.True(w.Tick - f.StartTick <= 30u * (uint)c.TickRate + 2);
    }

    [Fact]
    public void A_shot_ends_it_on_the_tick_it_leaves_the_barrel()
    {
        var w = Arena(Extended());
        Activate(w);
        for (int k = 0; k < 40 && w.Stealthed(1); k++) Step(w, k % 2 == 0 ? InputButtons.Fire : InputButtons.None);   // the use blocks the weapon to 0.9 s, then the trigger
        Assert.False(w.Stealthed(1));
        Assert.Contains(w.LastShots, s => s.Shooter == 1);
        var ended = Assert.Single(w.StealthEndedThisTick);
        Assert.Equal((StealthEnd.Attack, "shot"), (ended.Why, ended.Attack));
    }

    [Fact]
    public void Each_attack_start_ends_it_and_no_other_change_does()
    {
        var idle = new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true) { Alive = true, Health = 100f };
        Assert.Equal("charge", StealthRules.AttackStarted(idle, idle with { Charging = true }));
        Assert.Equal("melee", StealthRules.AttackStarted(idle, idle with { MeleeStep = 1 }));
        Assert.Equal("melee", StealthRules.AttackStarted(idle with { MeleeStep = 1, MeleeTime = 0.4f }, idle with { MeleeStep = 2, MeleeTime = 0f }));   // the next combo step
        Assert.Equal("melee", StealthRules.AttackStarted(idle with { MeleeStep = 1, MeleeTime = 0.4f }, idle with { MeleeStep = 1, MeleeTime = 0.03f }));   // the same step again
        Assert.Equal("melee", StealthRules.AttackStarted(idle, idle with { MeleeStep = 1, MeleeHeavy = true }));   // a heavy strike
        Assert.Equal("rush", StealthRules.AttackStarted(idle, idle with { Rush = RushPhase.Rush }));
        Assert.Equal("rush", StealthRules.AttackStarted(idle, idle with { Rush = RushPhase.DashAttack }));
        Assert.Equal("ground pound", StealthRules.AttackStarted(idle with { Jump = JumpPhase.Hang }, idle with { Jump = JumpPhase.Dive }));
        Assert.Equal("slash", StealthRules.AttackStarted(idle with { Jump = JumpPhase.Hang }, idle with { Jump = JumpPhase.Dive, JumpSlash = true }));
        Assert.Equal("remote detonation", StealthRules.AttackStarted(idle, idle with { DetonateHeld = true }));
        // No attack: a melee step running on, a charge held, reloading, switching, aiming, sprinting, jumping, using equipment, picking up, damage taken, dying.
        Assert.Null(StealthRules.AttackStarted(idle with { MeleeStep = 1, MeleeTime = 0.1f }, idle with { MeleeStep = 1, MeleeTime = 0.13f }));
        Assert.Null(StealthRules.AttackStarted(idle with { Charging = true }, idle with { Charging = true }));
        Assert.Null(StealthRules.AttackStarted(idle with { Rush = RushPhase.Rush }, idle with { Rush = RushPhase.Collision }));
        Assert.Null(StealthRules.AttackStarted(idle, idle with { ReloadHeld = true }));
        Assert.Null(StealthRules.AttackStarted(idle, idle with { Aiming = true }));
        Assert.Null(StealthRules.AttackStarted(idle, idle with { Jump = JumpPhase.TakeOff }));
        Assert.Null(StealthRules.AttackStarted(idle with { Jump = JumpPhase.TakeOff }, idle with { Jump = JumpPhase.Ascent }));
        Assert.Null(StealthRules.AttackStarted(idle, idle with { Throwing = true, Grenades = 0 }));
        Assert.Null(StealthRules.AttackStarted(idle, idle with { Health = 20f, Shield = 0f }));
        Assert.Null(StealthRules.AttackStarted(idle, idle with { Alive = false, MeleeStep = 1 }));   // death is its own end
    }

    [Fact]
    public void Walking_and_pressing_the_spent_item_again_do_not_end_it()
    {
        var w = Arena(Extended());
        Activate(w);
        for (int k = 0; k < 30; k++)
            w.Step(id => new PlayerInput(0, id == 1 ? 1f : 0f, 0f, id == 2 ? MathF.PI : 0f, id == 1 && k % 10 == 0 ? InputButtons.Grenade : InputButtons.None) with { ViewTick = w.Tick });
        Assert.True(w.Stealthed(1));
        Assert.Empty(w.StealthEndedThisTick);
    }

    /// <summary>Fires until player 2 dies (one hit kills); returns the kill's tick.</summary>
    static uint ShootUntilKill(World w)
    {
        for (int k = 0; k < 60; k++)
        {
            Step(w, k % 2 == 0 ? InputButtons.Fire : InputButtons.None);
            if (w.LastKills.Count > 0) return w.LastKills[0].Tick;
        }
        throw new Xunit.Sdk.XunitException("no kill in 60 ticks");
    }

    [Fact]
    public void An_enemy_kill_within_8_s_makes_the_item_ready_at_once()
    {
        var w = Arena(Extended(fragile: true));
        var f = Activate(w);
        uint kill = ShootUntilKill(w);
        Assert.True(kill - f.StartTick < 8u * 30u);
        Step(w);
        var reset = Assert.Single(w.StealthResetsThisTick);
        Assert.Equal((1, 2, kill), reset);
        Assert.Equal((1, 0f), (w.Players[1].Grenades, w.Players[1].GrenadeCooldown));
    }

    [Fact]
    public void A_kill_after_the_window_does_not()
    {
        var w = Arena(Extended(fragile: true));
        var f = Activate(w);
        while (w.Tick < f.StartTick + 8u * 30u + 5) Step(w);
        ShootUntilKill(w);
        Step(w);
        Assert.Empty(w.StealthResetsThisTick);
        Assert.Equal(0, w.Players[1].Grenades);
        Assert.True(w.Players[1].GrenadeCooldown > 20f);
    }

    [Fact]
    public void A_kill_while_the_field_runs_ends_it_and_makes_the_item_ready()
    {
        // A slow round fired before the activation kills the enemy while the field runs (the owner, 2026-12-14: "Reset ends the field"); the first gap where that happens is checked.
        var gaps = new List<float>();
        for (float gap = 8f; gap <= 40f; gap += 2f) if (KillWhileStealthed(gap)) gaps.Add(gap);
        Assert.NotEmpty(gaps);
    }

    static bool KillWhileStealthed(float gap)
    {
        var c0 = Extended(fragile: true);
        var c = c0 with { Weapons = [c0.Weapons[0] with { Delivery = DeliveryKind.Projectile, Projectile = GrenadeTests.FragBall }] };
        var w = Arena(c, gap);
        for (int k = 0; k < 6 && w.Projectiles.Count == 0; k++) Step(w, k % 2 == 0 ? InputButtons.Fire : InputButtons.None);
        if (w.Projectiles.Count == 0) return false;
        for (int k = 0; k < 20 && !w.Stealthed(1) && w.Players[2].Alive; k++) Step(w, k % 2 == 0 ? InputButtons.Grenade : InputButtons.None);
        if (!w.Stealthed(1) || !w.Players[2].Alive) return false;
        for (int k = 0; k < 150 && w.LastKills.Count == 0 && w.Stealthed(1); k++) Step(w);
        if (w.LastKills.Count == 0 || !w.Stealthed(1) || w.LastKills[0].Killer != 1) return false;
        Step(w);
        Assert.Single(w.StealthResetsThisTick);
        Assert.False(w.Stealthed(1));
        Assert.Equal(StealthEnd.Kill, Assert.Single(w.StealthEndedThisTick).Why);
        Assert.Equal((1, 0f), (w.Players[1].Grenades, w.Players[1].GrenadeCooldown));
        return true;
    }


    [Fact]
    public void Outside_Classic_Extended_no_field()
    {
        foreach (var extras in new[] { ContentExtras.None, ContentExtras.All & ~ContentExtras.FirstShot })
        {
            var w = Arena(Extended() with { Extras = extras });
            Step(w, InputButtons.Grenade);
            for (int k = 0; k < 20; k++) Step(w);
            Assert.False(w.Stealthed(1));
            Assert.Empty(w.StealthFields);
        }
    }

    static SimConfig NetConfig => Extended() with { Classes = [.. Extended().Classes.Select(k => k with { EquipmentChoices = [StealthItem] })] };

    [Fact]
    public void The_server_leaves_him_out_of_an_enemys_snapshot_and_tells_only_him()
    {
        var c = NetConfig;
        var h = new Harness(LinkConditions.Perfect, 7, 0, c);
        var hider = h.AddClient(nonce: 501, options: new ClientOptions { RequestedClass = 0 });
        var seeker = h.AddClient(nonce: 502, options: new ClientOptions { RequestedClass = 1 });
        h.Run(TimeSpan.FromSeconds(1));
        Assert.All(h.Clients, x => Assert.Equal(ClientStatus.Connected, x.Status));
        int hid = hider.PlayerId, sid = seeker.PlayerId;
        Assert.True(World.Hostile(h.Server.World.Players[hid].Team, h.Server.World.Players[sid].Team));
        Assert.True(seeker.ViewAt(seeker.LatestSnapshotTick)!.ContainsKey(hid));   // seen before
        h.Run(TimeSpan.FromMilliseconds(70), (i, t) => new PlayerInput(t, 0, 0, 0, i == 0 ? InputButtons.Grenade : InputButtons.None));
        h.Run(TimeSpan.FromMilliseconds(600));
        Assert.True(h.Server.World.Stealthed(hid));
        h.Run(TimeSpan.FromMilliseconds(100));
        Assert.False(seeker.ViewAt(seeker.LatestSnapshotTick)!.ContainsKey(hid));   // gone from the enemy's snapshots
        Assert.True(hider.ViewAt(hider.LatestSnapshotTick) is not null);
        Assert.True(h.Server.StealthRecordsHidden > 0);
        // The list (kind 1) reached the hider only; the flash (kind 4) both.
        var hiderKinds = hider.TakeExtras().Where(s => s.Tag == AddedEquipmentWire.Tag).Select(s => AddedEquipmentWire.KindOf(s.Payload)).ToList();
        var seekerKinds = seeker.TakeExtras().Where(s => s.Tag == AddedEquipmentWire.Tag).Select(s => AddedEquipmentWire.KindOf(s.Payload)).ToList();
        Assert.Contains(AddedEquipmentWire.StealthKind, hiderKinds);
        Assert.DoesNotContain(AddedEquipmentWire.StealthKind, seekerKinds);
        Assert.Contains(AddedEquipmentWire.FlashKind, hiderKinds);
        Assert.Contains(AddedEquipmentWire.FlashKind, seekerKinds);
        // Back in the snapshot once it ends (8 s).
        h.Run(TimeSpan.FromSeconds(8));
        Assert.False(h.Server.World.Stealthed(hid));
        Assert.True(seeker.ViewAt(seeker.LatestSnapshotTick)!.ContainsKey(hid));
    }
}
