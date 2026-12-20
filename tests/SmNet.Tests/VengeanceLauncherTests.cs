using SmContent;
using SmSim;

namespace SmNet.Tests;

/// <summary>
/// launcher-off (owner, 2026-12-21; temporary): the Vengeance Launcher (<c>ranged_grenade_launcher</c>) and its weapon perks are off in every mode, and the Grenadier bot
/// preset with them; one switch (<see cref="VengeanceLauncher.Switch"/> on the server and the client, or <see cref="VengeanceLauncher.EnvironmentVariable"/>=1) restores all of it.
/// The config hash moves with the switch (the classes' choice lists are hashed); the protocol does not change. Synthetic config: <see cref="BotLoadoutsTests.Make"/>.
/// </summary>
public class VengeanceLauncherTests
{
    static int Tactical(SimConfig c) => 0;
    static IEnumerable<string> Primaries(SimConfig c, int k) => Loadouts.Choices(c, k, WeaponSlot.Ranged).Select(i => c.Weapons[i].Name);
    static IEnumerable<string> PerkNames(SimConfig c, int k) => Loadouts.PerkChoices(c, k).Select(i => c.Perks[i].Name);

    [Fact]
    public void Off_no_class_offers_the_launcher_or_its_perks_as_a_primary_second_primary_or_perk()
    {
        var c = BotLoadoutsTests.Make();
        Assert.Contains("sm_mp_ranged_grenade_launcher", Primaries(c, 0));   // the data's lists have it
        var off = VengeanceLauncher.Apply(c, restored: false);
        for (int k = 0; k < off.Classes.Count; k++)
        {
            Assert.DoesNotContain(Primaries(off, k), VengeanceLauncher.IsLauncher);
            Assert.DoesNotContain(Loadouts.Choices(off, k, WeaponSlot.Second).Select(i => off.Weapons[i].Name), VengeanceLauncher.IsLauncher);
            Assert.DoesNotContain(PerkNames(off, k), VengeanceLauncher.IsLauncherPerk);
            Assert.DoesNotContain(LoadoutIndices.Names(off, k, "primary"), VengeanceLauncher.IsLauncher);
        }
        // Every other choice stays, in order; the weapon and perk tables are untouched (indices stable).
        Assert.Equal(Primaries(c, 0).Where(n => !VengeanceLauncher.IsLauncher(n)), Primaries(off, 0));
        Assert.Equal(PerkNames(c, 0).Where(n => !VengeanceLauncher.IsLauncherPerk(n)), PerkNames(off, 0));
        Assert.Same(c.Weapons, off.Weapons);
        Assert.Same(c.Perks, off.Perks);
        Assert.False(VengeanceLauncher.Offered(off));
        Assert.True(VengeanceLauncher.Hidden(off));
        Assert.True(VengeanceLauncher.Offered(c));
        Assert.False(VengeanceLauncher.Hidden(c));
    }

    [Fact]
    public void Off_a_saved_launcher_loadout_spawns_with_the_class_default_bolter_and_default_perk()
    {
        var off = VengeanceLauncher.Apply(BotLoadoutsTests.Make(), restored: false);
        // A saved loadout sends names (ProfileWire.ToLoadout -> LoadoutIndices.Choice): the launcher and its perk are no longer the class's, so the wire carries the default.
        var choice = LoadoutIndices.ToChoice(off, "sm - tactical", "sm_mp_ranged_grenade_launcher", null, null, null, "mp_perk_weap_gren_launcher_more_ammo", null);
        Assert.Equal(-1, choice.Primary);
        Assert.Equal(-1, choice.Perk1);
        var s = Loadouts.Choose(off, new PlayerState(0, default, default, 0f, true) { Class = Tactical(off) }, choice.Primary, choice.Pistol, choice.Melee, choice.Equipment, choice.Perk1, choice.Perk2);
        Assert.Equal("sm_mp_ranged_bolter", off.Weapons[s.Primary].Name);
        Assert.Equal(Loadouts.DefaultPerk(off, 0), s.Perk1);
        // An old client's raw launcher weapon index (or a state carried over) is not valid for the class: the class default is what spawns.
        int launcher = off.Weapons.ToList().FindIndex(w => w.Name == "sm_mp_ranged_grenade_launcher");
        int launcherPerk = off.Perks.ToList().FindIndex(p => p.Name == "mp_perk_weap_gren_launcher_more_ammo");
        Assert.False(Loadouts.ValidWeapon(off, 0, WeaponSlot.Ranged, launcher));
        Assert.False(Loadouts.ValidPerk(off, 0, launcherPerk));
        var resolved = Loadouts.Resolved(off, new PlayerState(0, default, default, 0f, true) { Class = 0, Primary = launcher, Perk1 = launcherPerk });
        Assert.Equal("sm_mp_ranged_bolter", off.Weapons[resolved.Primary].Name);
        Assert.Equal(Loadouts.DefaultPerk(off, 0), resolved.Perk1);
    }

    [Fact]
    public void Off_the_grenadier_leaves_the_bot_pool_and_every_other_preset_stays()
    {
        var c = BotLoadoutsTests.Make();
        var off = VengeanceLauncher.Apply(c, restored: false);
        Assert.Contains(BotLoadouts.ClassicAll(c), p => p.Key == "grenadier");
        Assert.DoesNotContain(BotLoadouts.ClassicAll(off), p => p.Key == "grenadier");
        Assert.Equal(BotLoadouts.ClassicAll(c).Select(p => p.Key).Where(k => k != "grenadier"), BotLoadouts.ClassicAll(off).Select(p => p.Key));
        Assert.Null(BotLoadouts.FindAny(off, "grenadier"));
        Assert.Null(BotLoadouts.Find(off, 0, "grenadier"));
        // A config-free listing (no launcher in its weapon table: the bot looks' check) keeps every preset.
        Assert.Contains(BotLoadouts.ClassicAll(new SimConfig { Extras = ContentExtras.Autocannon }), p => p.Key == "grenadier");
        for (int k = 0; k < off.Classes.Count; k++)
            Assert.DoesNotContain(BotLoadouts.LegalFor(off, k), p => p.Preset.Key == "grenadier" || VengeanceLauncher.IsLauncher(p.Preset.Primary ?? "") || VengeanceLauncher.IsLauncher(p.Preset.Second ?? ""));
        Assert.Equal(BotLoadouts.LegalFor(c, 0).Select(p => p.Preset.Key).Where(k => k != "grenadier"), BotLoadouts.LegalFor(off, 0).Select(p => p.Preset.Key));
        Assert.Contains(BotLoadouts.LegalFor(c, 0), p => p.Preset.Key == "grenadier");
        // A thousand draws for both Tacticals: never the Grenadier.
        var random = new Random(1221);
        foreach (int k in new[] { 0, 3 })
            for (int i = 0; i < 1000; i++) Assert.NotEqual("grenadier", BotLoadouts.Pick(off, k, random)!.Preset.Key);
    }

    [Fact]
    public void Restored_the_config_is_the_datas_own_and_its_hash_unchanged()
    {
        var c = BotLoadoutsTests.Make();
        Assert.Same(c, VengeanceLauncher.Apply(c, restored: true));
        Assert.Contains(BotLoadouts.LegalFor(VengeanceLauncher.Apply(c, restored: true), 0), p => p.Preset.Key == "grenadier");
        Assert.Contains(BotLoadouts.ClassicAll(VengeanceLauncher.Apply(c, restored: true)), p => p.Key == "grenadier");
    }

    [Fact]
    public void The_config_hash_moves_with_the_switch_and_a_config_without_the_launcher_is_untouched()
    {
        // Pinned: with the launcher off the classes' choice lists change, so the config hash differs from the restored one (server and clients must use the same switch;
        // a mismatch is refused at the handshake as every hashed rule is). The protocol (wire layout, version) does not change.
        var c = BotLoadoutsTests.Make();
        var off = VengeanceLauncher.Apply(c, restored: false);
        Assert.NotEqual(c.Hash(), off.Hash());
        Assert.Equal(off.Hash(), VengeanceLauncher.Apply(off, restored: false).Hash());
        // A config with no launcher (the Ork-only or Musou-only class lists, a test config) is returned as it is: its hash cannot move.
        var none = BotLoadoutsTests.Make() with { Classes = [BotLoadoutsTests.Make().Classes[1]] };
        Assert.Same(none, VengeanceLauncher.Apply(none, restored: false));
        // Classic Extended (the autocannon) hides the launcher the same way and keeps its autocannon.
        var extended = VengeanceLauncher.Apply(BotLoadoutsTests.Make(autocannon: true), restored: false);
        Assert.False(VengeanceLauncher.Offered(extended));
        Assert.Contains(BotLoadouts.ClassicAll(extended), p => p.Key == "shocktrooper");
    }

    [Fact]
    public void The_switch_reads_the_argument_or_the_environment()
    {
        Assert.Equal("--vengeance-launcher", VengeanceLauncher.Switch);
        Assert.Equal("SM_VENGEANCE_LAUNCHER", VengeanceLauncher.EnvironmentVariable);
        Assert.True(VengeanceLauncher.IsLauncher("sm_mp_ranged_grenade_launcher"));
        Assert.True(VengeanceLauncher.IsLauncher("csm_mp_ranged_grenade_launcher"));
        Assert.True(VengeanceLauncher.IsLauncher("ranged_grenade_launcher"));   // a preset stem
        Assert.False(VengeanceLauncher.IsLauncher("sm_mp_eq_frag_grenade"));
        Assert.True(VengeanceLauncher.IsLauncherPerk("mp_perk_weap_gren_launcher_automatic"));
        Assert.True(VengeanceLauncher.IsLauncherPerk("mp_perk_weap_gren_launcher_more_ammo"));
        Assert.False(VengeanceLauncher.IsLauncherPerk("mp_perk_equipment_double"));
        Assert.True(VengeanceLauncher.InArgs(["--connect", "127.0.0.1:1", "--vengeance-launcher"]));
        Assert.False(VengeanceLauncher.InArgs(["--connect", "127.0.0.1:1"]));
        // The server's switch (SmServer: sets SM_VENGEANCE_LAUNCHER=1 for itself and its bots before the match tuning loads).
        Assert.True(SmServer.ServerCommandLine.TryParse(["--bind", "127.0.0.1", "--vengeance-launcher"], out var on, out _));
        Assert.True(on.VengeanceLauncher);
        Assert.True(SmServer.ServerCommandLine.TryParse(["--bind", "127.0.0.1"], out var off, out _));
        Assert.False(off.VengeanceLauncher);
        Assert.Contains("--vengeance-launcher", SmServer.ServerCommandLine.Usage);
    }
}
