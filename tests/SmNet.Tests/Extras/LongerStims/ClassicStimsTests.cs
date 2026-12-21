using System.Numerics;
using SmContent;
using SmContent.Extras.LongerStims;
using SmNet;
using SmSim;
using Xunit.Abstractions;

namespace SmNet.Tests.Extras.LongerStims;

/// <summary>
/// stims-1213 (owner 2026-12-13): Classic PvP Extended's combat stims last 5 s longer (10 s, Master-Crafted 12 s); the faithful profile keeps the data's 5 s / 7 s; Musou and Warfront keep theirs
/// (Musou's x3 of the data's 5 s: 15 s, 21 s); <c>--old-stim-lifetime</c> restores the data's in Extended. The reconcile's tail grows with the lifetime, and a pickup in the tail no longer blanks the
/// own client's stim time. Synthetic configs (<see cref="StimTests.Config"/>: made-up numbers shaped like the install's), plus an install fact (read-only; skipped without it, never in CI).
/// </summary>
public class ClassicStimsTests(ITestOutputHelper output)
{
    const float Dt = 1f / 30f;
    const int MasterPerk = 1;
    /// <summary>The Extended match config's hash on the install with <c>--old-stim-lifetime</c>: until stims-1213 T2 the pin of before the stims (<c>ConfigHashPinTests.ExtendedHash</c> then); since T2 it also carries the added equipment, which has no restore switch. A later change that moves the Extended hash moves this too: recapture it (the Extended hash with <c>--old-stim-lifetime</c>).</summary>
    const ulong ExtendedBeforeStims = 0x011E3BA407B80FFEUL;   // fog-glow-1218 T6: the 5.85 m smoke cloud (equipment v6), previously 0xC2F63E01975B1B16. Smoke v2, 9 m cloud (equipment v5), previously 0xEA7DCF7BA71093A5. stims-1213 T5: the overshield (added-equipment block v4) (was 0x3B68497BD500824BUL); stims-1213 merge of main 1bdfa854 (sprint ramp): was 0x32E364228E693BC6UL;   // stims-1213 T4: the stealth field's rules (block v3; T3's value before); stims-1213 T3: the smoke grenade's sight rules in the added equipment's hash block (v2; was 0xF0D52C2F1CEADF05UL); the Extended config with --old-stim-lifetime: since stims-1213 T2 that includes the added equipment, so it is no longer the pin of before the stims (0x83D67141AD3C6B05UL, barrel-shots-1213, until T2; 0x0A54E2DDC36028CDUL before barrel shots)

    static SimConfig Faithful => StimTests.Config;
    static SimConfig Extended => GameplayTuning.ForPerkText(StimTests.Config, ContentExtras.All) with { Extras = ContentExtras.All };

    [Fact]
    public void The_server_parses_the_restore_switch_and_keeps_it_off_by_default()
    {
        Assert.True(SmServer.ServerCommandLine.TryParse([GameplayTuning.OldStimLifetimeSwitch], out var on, out var error), error);
        Assert.True(on.OldStimLifetime);
        Assert.True(SmServer.ServerCommandLine.TryParse(["--port", "27999"], out var off, out error), error);
        Assert.False(off.OldStimLifetime);
    }

    [Fact]
    public void The_restore_switch_reaches_hosted_servers_and_their_bots()
    {
        // stims-1213 T6 (the T2 report's open item): as the barrel and bolter switches.
        var host = new SmContent.HostOptions(SmContent.ServerLaunch.ModeAnnihilation, 27999, true, "", OldStimLifetime: true);
        Assert.Contains(GameplayTuning.OldStimLifetimeSwitch, SmContent.ServerLaunch.Arguments(host));
        Assert.DoesNotContain(GameplayTuning.OldStimLifetimeSwitch, SmContent.ServerLaunch.Arguments(host with { OldStimLifetime = false }));
        var slot = new SmContent.BotSlot(SmContent.HostBots.Marines, "tactical");
        Assert.Contains(GameplayTuning.OldStimLifetimeSwitch, SmContent.HostBots.ClientArguments(27999, slot, "extended", oldStimLifetime: true));
        Assert.DoesNotContain(GameplayTuning.OldStimLifetimeSwitch, SmContent.HostBots.ClientArguments(27999, slot, "extended"));
    }

    static World Arena(SimConfig c, int perk = -1)
    {
        var w = new World(c, null, [new SpawnPoint(Vector3.Zero, 0f), new SpawnPoint(new Vector3(0f, 50f, 0f), 0f)]);
        w.Spawn(1, 0, equipmentChoice: 0, perk1Choice: perk);
        w.Spawn(2, 1, equipmentChoice: 0);
        return w;
    }

    /// <summary>Player 1 uses the stim at tick 0 (released at tick 9); the world runs <paramref name="ticks"/> ticks.</summary>
    static World Stimmed(SimConfig c, int ticks, int perk = -1)
    {
        var w = Arena(c, perk);
        for (int k = 0; k < ticks; k++)
        {
            int tick = k;
            uint view = w.Tick;
            w.Step(id => new PlayerInput(0, 0f, 0f, id == 2 ? MathF.PI : 0f, id == 1 && tick == 0 ? InputButtons.Grenade : InputButtons.None) with { ViewTick = view });
        }
        return w;
    }

    static float LifetimeOf(SimConfig c, IReadOnlyList<string> upgrades) => c.Thrown[0].With(new PerkUpgrades(upgrades.ElementAtOrDefault(0), upgrades.ElementAtOrDefault(1))).Stim!.Lifetime;

    [Fact]
    public void Only_the_Extended_profile_gets_the_longer_stims()
    {
        Assert.True(ClassicStims.Applies(ContentExtras.All));
        Assert.True(ClassicStims.Applies(ContentExtras.All & ~ContentExtras.Weather));   // the weather bit either way
        Assert.False(ClassicStims.Applies(ContentExtras.None));
        Assert.False(ClassicStims.Applies(ContentExtras.Orks));
        Assert.False(ClassicStims.Applies(ContentExtras.Musou));
        Assert.False(ClassicStims.Applies(ContentProfiles.WarfrontProfile));
    }

    [Fact]
    public void Extended_stims_last_10_s_and_Master_Crafted_12_s_the_rest_of_the_item_unchanged()
    {
        Assert.Equal(10f, Extended.Thrown[0].Stim!.Lifetime);
        Assert.Equal(12f, LifetimeOf(Extended, ["mp_perk_equipment_effectiveness"]));
        Assert.Equal(10f, LifetimeOf(Extended, ["mp_perk_equipment_double"]));
        Assert.Equal(12f, LifetimeOf(Extended, ["mp_perk_equipment_effectiveness", "mp_perk_equipment_double"]));
        var (data, ours) = (Faithful.Thrown[0], Extended.Thrown[0]);
        Assert.Equal((data.Count, data.InitialCount, data.Cooldown), (ours.Count, ours.InitialCount, ours.Cooldown));
        Assert.Equal(data.Stim! with { Lifetime = 10f }, ours.Stim);
        Assert.Equal(data.Variants.Select(v => v.Spec.Count), ours.Variants.Select(v => v.Spec.Count));
        Assert.Same(Faithful.Thrown[1], Extended.Thrown[1]);   // the frag is not touched
        Assert.Equal(10f, Stims.LifetimeOf(Extended, Extended.Thrown[0].Stim!));   // no Musou boost in Classic
    }

    [Fact]
    public void The_faithful_profile_and_the_restore_switch_keep_the_datas_5_s_and_7_s()
    {
        foreach (var c in new[] { GameplayTuning.ForPerkText(Faithful, ContentExtras.None), GameplayTuning.ForPerkText(Faithful, ContentExtras.All, oldStimLifetime: true) })
        {
            Assert.Equal(5f, c.Thrown[0].Stim!.Lifetime);
            Assert.Equal(7f, LifetimeOf(c, ["mp_perk_equipment_effectiveness"]));
        }
        Assert.Equal(Faithful.Hash(), GameplayTuning.ForPerkText(Faithful, ContentExtras.None).Hash());   // the faithful config hashes byte for byte as before
        var extendedOld = GameplayTuning.ForPerkText(Faithful, ContentExtras.All, oldStimLifetime: true) with { Extras = ContentExtras.All, OldStimLifetime = true };
        Assert.Equal((Faithful with { Extras = ContentExtras.All }).Hash(), extendedOld.Hash());   // the switch itself is not hashed: Extended with it hashes as Extended before the change
        Assert.NotEqual((Faithful with { Extras = ContentExtras.All }).Hash(), Extended.Hash());   // the Extended hash moves
    }

    [Fact]
    public void Musou_and_Warfront_keep_their_stims_unchanged()
    {
        foreach (var profile in new[] { ContentExtras.Musou, ContentProfiles.WarfrontProfile })
        {
            var c = GameplayTuning.ForPerkText(Faithful, profile) with { Extras = profile };
            Assert.Equal(5f, c.Thrown[0].Stim!.Lifetime);
            Assert.Equal(15f, Stims.LifetimeOf(c, c.Thrown[0].Stim!));   // Musou's x3 of the data's 5 s, as before (not 30 s)
            Assert.Equal(21f, Stims.LifetimeOf(c, c.Thrown[0].With(new PerkUpgrades("mp_perk_equipment_effectiveness", null)).Stim!));
            Assert.Equal((Faithful with { Extras = profile }).Hash(), c.Hash());
        }
    }

    [Fact]
    public void In_a_match_the_Extended_stim_works_10_s_and_the_Master_Crafted_one_12_s()
    {
        var w = Stimmed(Extended, 9 + 295);   // 9.83 s after the release
        Assert.True(w.Players[1].StimLeft > 0.1f);
        Assert.NotNull(Stims.Active(Extended, w.Players[1]));
        w = Stimmed(Extended, 9 + 302);
        Assert.Equal(0f, w.Players[1].StimLeft);
        var m = Stimmed(Extended, 9 + 355, MasterPerk);   // 11.83 s
        Assert.True(m.Players[1].StimLeft > 0.1f);
        m = Stimmed(Extended, 9 + 362, MasterPerk);
        Assert.Equal(0f, m.Players[1].StimLeft);
        var f = Stimmed(Faithful, 9 + 152);   // the faithful 5 s
        Assert.Equal(0f, f.Players[1].StimLeft);
    }

    [Fact]
    public void At_a_reconcile_the_stim_time_follows_the_cooldown_then_the_prediction_up_to_the_4_s_and_6_s_tails()
    {
        var plain = Arena(Extended).Players[1] with { Grenades = 0 };
        // While the 6 s cooldown runs: 10 - (6 - left).
        Assert.Equal(6f, Stims.Carry(Extended, plain with { GrenadeCooldown = 2f }, null).StimLeft, 4);
        Assert.Equal(9f, Stims.Carry(Extended, plain with { GrenadeCooldown = 5f }, null).StimLeft, 4);
        // Past it: an agreeing prediction's value, at most the tail (10 - 6 = 4 s; Master-Crafted 12 - 6 = 6 s).
        var done = plain with { GrenadeCooldown = 0f };
        Assert.Equal(3.5f, Stims.Carry(Extended, done, done with { StimLeft = 3.5f }).StimLeft, 4);
        Assert.Equal(4f, Stims.Carry(Extended, done, done with { StimLeft = 7f }).StimLeft, 4);
        Assert.Equal(0f, Stims.Carry(Extended, done, null).StimLeft);
        var master = Arena(Extended, MasterPerk).Players[1] with { Grenades = 0, GrenadeCooldown = 0f };
        Assert.Equal(5.5f, Stims.Carry(Extended, master, master with { StimLeft = 5.5f }).StimLeft, 4);
        Assert.Equal(6f, Stims.Carry(Extended, master, master with { StimLeft = 9f }).StimLeft, 4);
        Assert.Equal(8f, Stims.Carry(Extended, master with { GrenadeCooldown = 2f }, null).StimLeft, 4);
        // The prediction run over a whole use agrees with the server tick for tick, the tail included.
        var w = Arena(Extended);
        var predicted = w.Players[1];
        for (int k = 0; k < 9 + 290; k++)
        {
            var input = new PlayerInput(w.Tick, 0f, 0f, 0f, k == 0 ? InputButtons.Grenade : InputButtons.None) with { ViewTick = w.Tick };
            predicted = Combat.StepSelf(predicted, input, Extended, out _);
            w.Step(id => id == 1 ? input : new PlayerInput(w.Tick, 0f, 0f, MathF.PI, InputButtons.None));
            Assert.Equal(w.Players[1].StimLeft, predicted.StimLeft, 3);
            Assert.Equal(w.Players[1].StimLeft, Stims.Carry(Extended, w.Players[1] with { StimLeft = 0f }, predicted).StimLeft, 3);
        }
        output.WriteLine($"after 9.7 s: {w.Players[1].StimLeft:F3} s left, cooldown {w.Players[1].GrenadeCooldown:F3}");
        Assert.True(w.Players[1].StimLeft > 0f && w.Players[1].GrenadeCooldown == 0f);   // in the tail
    }

    [Fact]
    public void A_stim_pickup_during_the_tail_keeps_the_own_stim_time()
    {
        // The record has one more stim (a pickup the prediction does not run) while the prediction is in the tail: no disagreement.
        var done = Arena(Extended).Players[1] with { Grenades = 0, GrenadeCooldown = 0f };
        Assert.Equal(3f, Stims.Carry(Extended, done with { Grenades = 1 }, done with { StimLeft = 3f }).StimLeft, 4);
        // The faithful Master-Crafted 1 s tail alike.
        var master = Arena(Faithful, MasterPerk).Players[1] with { Grenades = 0, GrenadeCooldown = 0f };
        Assert.Equal(0.8f, Stims.Carry(Faithful, master with { Grenades = 1 }, master with { StimLeft = 0.8f }).StimLeft, 4);
        // A record with fewer than the prediction still disagrees.
        Assert.Equal(0f, Stims.Carry(Extended, done, done with { StimLeft = 3f, Grenades = 1 }).StimLeft);
    }

    [Fact]
    public void An_observed_stim_windup_without_a_server_consume_does_not_release_effects()
    {
        var before = Arena(Extended, MasterPerk).Players[1];
        var windup = before with { Throwing = true, ThrowTime = 0.15f };
        Assert.True(windup.Alive && windup.Grenades == 1);
        // The draw may stall past the effect's usual release time while the own snapshot still has the unspent item.
        Assert.True(windup.ThrowTime + 15 * Dt > Loadouts.Equipment(Extended, windup)!.Stim!.UseRelease);
        Assert.Null(ClassicStimActivation.Observe(Extended, windup, 100, null));
        Assert.Null(ClassicStimActivation.Observe(Extended, windup, 115, null));
        Assert.Null(ClassicStimActivation.Observe(Extended, before, 116, null));
    }

    [Theory]
    [InlineData(true, false, -1, 10f)]
    [InlineData(true, false, MasterPerk, 12f)]
    [InlineData(true, true, -1, 5f)]
    [InlineData(true, true, MasterPerk, 7f)]
    [InlineData(false, false, -1, 5f)]
    [InlineData(false, false, MasterPerk, 7f)]
    public void Confirmed_release_cues_use_the_simulation_tick_and_remaining_time_after_missed_frames(
        bool extended, bool restore, int perk, float expectedLifetime)
    {
        var profile = extended ? ContentExtras.All : ContentExtras.None;
        var config = GameplayTuning.ForPerkText(Faithful, profile, oldStimLifetime: restore) with { Extras = profile, OldStimLifetime = restore };
        var world = Arena(config, perk);
        void Step(InputButtons buttons = InputButtons.None) => world.Step(id => new PlayerInput(world.Tick, 0, 0, 0, id == 1 ? buttons : InputButtons.None));
        Step(InputButtons.Grenade);
        for (int i = 0; i < 20 && world.Players[1].Grenades > 0; i++) Step();
        uint release = world.Tick;
        var consumed = world.Players[1];
        Assert.Equal(0, consumed.Grenades);
        Assert.Equal(expectedLifetime, consumed.StimLeft);

        ClassicStimActivation? Receive(ClassicStimActivation? last = null)
        {
            var real = world.Players[1];
            var payload = Protocol.Write(new Snapshot(world.Tick, 0, 0, [real], Self: real.PlayerId));
            var decoded = Assert.IsType<Snapshot>(Protocol.Read(payload)).Players[0];
            Assert.Equal(0f, decoded.StimLeft);   // the full record carries cooldown rather than StimLeft
            return ClassicStimActivation.Observe(config, Stims.Carry(config, decoded, real), world.Tick, last);
        }

        var atRelease = Assert.IsType<ClassicStimActivation>(Receive());
        Assert.Equal(release, atRelease.Tick);
        Assert.Equal(expectedLifetime, atRelease.RemainingFor(consumed, release, Dt, null));
        Assert.Equal(0f, atRelease.RemainingFor(consumed, release, Dt, release));

        // No animation frame was sampled until the use ended. This snapshot still establishes the same release and a shorter effect.
        for (int i = 0; i < 36; i++) Step();
        Assert.False(world.Players[1].Throwing);
        var late = Assert.IsType<ClassicStimActivation>(Receive());
        Assert.Equal(atRelease, late);
        Assert.Equal(expectedLifetime - 1.2f, late.RemainingFor(world.Players[1], world.Tick, Dt, null), 4);
        Assert.Equal(0f, late.RemainingFor(world.Players[1], world.Tick, Dt, release));

        // Reconciliation after the cooldown can only retain a previously confirmed release, never manufacture one from the prediction.
        while (world.Players[1].GrenadeCooldown > 0f) Step();
        Assert.Null(Receive());
        if (expectedLifetime > 6f)
        {
            var tail = Assert.IsType<ClassicStimActivation>(Receive(late));
            Assert.Equal(late, tail);
            Assert.Equal(expectedLifetime - (world.Tick - release) * Dt, tail.RemainingFor(world.Players[1], world.Tick, Dt, null), 4);
            Assert.Equal(0f, tail.RemainingFor(world.Players[1], world.Tick, Dt, release));
        }
        while (world.Players[1].StimLeft > 0f) Step();
        Assert.Null(Receive(late));
        Assert.Equal(0f, late.RemainingFor(world.Players[1], world.Tick, Dt, null));
        Assert.Equal(0f, late.RemainingAt(world.Tick, Dt));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_client_keeps_the_confirmed_release_through_a_stall_in_its_stim_tail(bool master)
    {
        var h = new Harness(new LinkConditions(TimeSpan.FromMilliseconds(30), TimeSpan.Zero, 0), 7, 0, Extended,
            new SmServer.ServerOptions { PeerTimeout = TimeSpan.FromMinutes(5) });
        var wearer = h.AddClient(options: new ClientOptions { RequestedClass = 0,
            RequestedEquipment = 0, RequestedPerk1 = master ? (byte)MasterPerk : Protocol.DefaultChoice });
        h.AddClient(nonce: 201, options: new ClientOptions { RequestedClass = 1 });
        h.Run(TimeSpan.FromSeconds(1));
        Assert.Null(wearer.ConfirmedClassicStim);
        uint down = wearer.Tick + 10;
        PlayerInput Input(int id, uint tick) => new(tick, 0, 0, 0, id == 0 && tick == down ? InputButtons.Grenade : InputButtons.None);
        h.Run(TimeSpan.FromSeconds(7.5), Input);
        var real = h.Server.World.Players[wearer.PlayerId];
        Assert.True(real.StimLeft > 0f && real.Grenades == 0 && real.GrenadeCooldown == 0f);
        var seen = Assert.IsType<ClassicStimActivation>(wearer.ConfirmedClassicStim);
        Assert.Equal(master ? 12f : 10f, seen.Lifetime);
        float beforeHitch = seen.RemainingFor(wearer.Predicted, wearer.Tick, Dt, null);
        Assert.True(beforeHitch > 1f);

        for (int i = 0; i < 400; i++) { h.Clock.Advance(TimeSpan.FromMilliseconds(1)); h.Server.Update(); }
        h.Run(TimeSpan.FromSeconds(.7), Input);
        Assert.Equal(seen, Assert.IsType<ClassicStimActivation>(wearer.ConfirmedClassicStim));
        float afterHitch = seen.RemainingFor(wearer.Predicted, wearer.Tick, Dt, null);
        Assert.InRange(afterHitch, 0.1f, beforeHitch - 0.4f);
        Assert.Equal(0f, seen.RemainingFor(wearer.Predicted, wearer.Tick, Dt, seen.Tick));
        h.Run(TimeSpan.FromSeconds(6), Input);
        Assert.Null(wearer.ConfirmedClassicStim);
    }

    [Fact]
    public void Overlapping_classic_effects_keep_separate_deadlines_before_drawing_after_a_hitch()
    {
        var config = Extended;
        var world = Arena(config, perk: 0);   // Favor of the Armory, two charges
        void Step(InputButtons buttons = InputButtons.None) => world.Step(id => new PlayerInput(world.Tick, 0, 0, 0, id == 1 ? buttons : InputButtons.None));
        ClassicStimActivation Consume()
        {
            int before = world.Players[1].Grenades;
            Step(InputButtons.Grenade);
            for (int i = 0; i < 20 && world.Players[1].Grenades == before; i++) Step();
            Assert.Equal(before - 1, world.Players[1].Grenades);
            return Assert.IsType<ClassicStimActivation>(ClassicStimActivation.Observe(config, world.Players[1], world.Tick, null));
        }

        Assert.Equal(2, world.Players[1].Grenades);
        var first = Consume();
        while (world.Tick < first.Tick + 185) Step();
        var second = Consume();
        Assert.Equal(195u, second.Tick - first.Tick);   // 6.5 s, still within the first 10 s effect
        while (world.Tick < first.Tick + 225) Step();
        Assert.Equal(2.5f, first.RemainingAt(world.Tick, Dt), 4);
        Assert.Equal(9f, second.RemainingAt(world.Tick, Dt), 4);

        // The simulation advances to 10.5 s, but the effects render just 0.1 s more from their previous ages (7.5 s and 1.0 s).
        double firstDrawAge = 7.6, secondDrawAge = 1.1;
        Assert.True(firstDrawAge <= first.EffectLifeBeforeDraw(first.Tick + 299, Dt, firstDrawAge, first.Lifetime));
        while (world.Tick < first.Tick + 315) Step();
        double wrongSharedLife = second.EffectLifeBeforeDraw(world.Tick, Dt, firstDrawAge, first.Lifetime);
        Assert.True(firstDrawAge <= wrongSharedLife);   // using B's deadline would still draw A on this frame
        Assert.True(firstDrawAge > first.EffectLifeBeforeDraw(world.Tick, Dt, firstDrawAge, first.Lifetime));
        double secondLife = second.EffectLifeBeforeDraw(world.Tick, Dt, secondDrawAge, second.Lifetime);
        Assert.Equal(7.1, secondLife, 4);
        Assert.True(secondDrawAge <= secondLife);
        Assert.True(secondDrawAge > second.EffectLifeBeforeDraw(second.Tick + 300, Dt, secondDrawAge, secondLife));
    }

    [ContentProfileTests.InstallFact]
    public void On_the_install_Extended_stims_last_10_and_12_s_faithful_and_Warfront_as_the_data()
    {
        string dir = GameInstall.TryLocate()!.Dir;
        var faithful = GameplayTuning.LoadForMatch(dir, ContentExtras.None).Config;
        var extended = GameplayTuning.LoadForMatch(dir, ContentExtras.All).Config;
        var old = GameplayTuning.LoadForMatch(dir, ContentExtras.All, oldStimLifetime: true, vengeanceLauncher: true).Config;   // launcher-off (2026-12-21): its restore switch too, so the pin before stims-1213 holds
        var warfront = GameplayTuning.LoadForMatch(dir, ContentProfiles.WarfrontProfile).Config;
        static ThrownSpec Stim(SimConfig c) => c.Thrown.First(t => t.Name == "sm_mp_eq_stimpack");
        static float Master(ThrownSpec t) => t.With(new PerkUpgrades("mp_perk_equipment_effectiveness", null)).Stim!.Lifetime;
        output.WriteLine($"extended 0x{extended.Hash():X16}UL, with --old-stim-lifetime 0x{old.Hash():X16}UL");
        output.WriteLine($"faithful {Stim(faithful).Stim!.Lifetime}/{Master(Stim(faithful))} s, extended {Stim(extended).Stim!.Lifetime}/{Master(Stim(extended))} s, old {Stim(old).Stim!.Lifetime} s, warfront {Stims.LifetimeOf(warfront, Stim(warfront).Stim!)} s");
        Assert.Equal((5f, 7f), (Stim(faithful).Stim!.Lifetime, Master(Stim(faithful))));
        Assert.Equal((10f, 12f), (Stim(extended).Stim!.Lifetime, Master(Stim(extended))));
        Assert.Equal((5f, 7f), (Stim(old).Stim!.Lifetime, Master(Stim(old))));
        Assert.Equal(5f, Stim(warfront).Stim!.Lifetime);
        Assert.Equal(15f, Stims.LifetimeOf(warfront, Stim(warfront).Stim!));
        Assert.True(extended.OldStimLifetime is false && old.OldStimLifetime);
        Assert.Equal(ExtendedBeforeStims, old.Hash());   // the switch on: the Extended config hashes as before stims-1213
        Assert.NotEqual(ExtendedBeforeStims, extended.Hash());
    }
}
