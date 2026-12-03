using SmSim;

namespace SmNet.Tests;

/// <summary>
/// The owner's fixed bot loadouts (2026-11-07 and 2026-12-01; <see cref="BotLoadouts"/>, ours). A synthetic config with the install's class shapes and wargear names (names only, no
/// data): both sides' Tactical, Assault/Raptor and Devastator/Havoc, their choice lists and perk lists, and (Extended) the autocannon appended to both heavy lists.
/// </summary>
public class BotLoadoutsTests
{
    static WeaponSpec Gun(string name, WeaponSlot slot) => new(name, slot, TriggerKind.SemiAuto, 20f, 0.1f, 30, 90, 1f, 250f, 250f, 250f, 1f, 1f, 1f, 1f, 1f);
    static ThrownSpec Thrown(string name) => new(name, 1, 1, 1f, 1f, new ProjectileSpec("p", 1, 1, "raycast", 0, [], false, false, false, 0, 0, 0, 0, null, null));
    static PerkSpec Perk(string name) => new(name, name, PerkKind.Class, 1);

    static readonly string[] TacticalPerks = ["mp_perk_friendly_spawn_target", "mp_perk_secondary_weapon", "mp_perk_shield_recharge", "mp_perk_weap_bolter_accuracy", "mp_perk_weap_storm_bolter_hip_fire",
        "mp_perk_weap_storm_bolter_reload", "mp_perk_weap_melta_gun_range_increase", "mp_perk_weap_stalker_zoom_modes", "mp_perk_weap_stalker_larger_mag", "mp_perk_equipment_effectiveness",
        "mp_perk_equipment_double", "mp_perk_weap_gren_launcher_more_ammo"];
    static readonly string[] AssaultPerks = ["mp_perk_improved_bullrush", "mp_perk_jump_pack_reduced_cooldown", "mp_perk_ranged_damage_resistance", "mp_perk_weap_chainsword_heal_on_hit",
        "mp_perk_weap_power_axe_slow_on_hit", "mp_perk_jump_pack_ground_pound_damage", "mp_perk_bolter_in_place_of_pistol", "mp_perk_weap_thunder_hammer_aoe_strike"];
    static readonly string[] HeavyPerks = ["mp_perk_melee_damage_resistance", "mp_perk_iron_halo", "mp_perk_shield_regen_delay", "mp_perk_weap_heavy_bolter_heat",
        "mp_perk_weap_heavy_bolter_braced_fire_time", "mp_perk_weap_las_cannon_recharge", "mp_perk_starting_ammo"];

    /// <summary>
    /// Classes: 0 sm tactical, 1 sm assault, 2 sm devastator, 3 csm tactical, 4 csm raptor, 5 csm havoc. <paramref name="autocannon"/>: Classic's Extended config (the one autocannon,
    /// <c>sm_mp_exotic_auto_cannon</c>, appended to both heavy lists, and the autocannon flag).
    /// </summary>
    internal static SimConfig Make(bool withMelta = true, bool autocannon = false)
    {
        var weapons = new List<WeaponSpec>();
        var perks = TacticalPerks.Concat(AssaultPerks).Concat(HeavyPerks).Select(Perk).ToList();
        int P(string name) => perks.FindIndex(p => p.Name == name);
        var thrown = new List<ThrownSpec> { Thrown("sm_mp_eq_frag_grenade"), Thrown("sm_mp_eq_krak_grenade"), Thrown("sm_mp_eq_stimpack"), Thrown("csm_mp_eq_frag_grenade"), Thrown("csm_mp_eq_krak_grenade") };
        int W(string name, WeaponSlot slot) { weapons.Add(Gun(name, slot)); return weapons.Count - 1; }
        var classes = new List<ClassLoadout>();
        var heavyLists = new List<List<int>>();
        foreach (var (side, team) in new[] { ("sm", Team.SpaceMarines), ("csm", Team.Chaos) })
        {
            int frag = thrown.FindIndex(t => t.Name == $"{side}_mp_eq_frag_grenade"), krak = thrown.FindIndex(t => t.Name == $"{side}_mp_eq_krak_grenade"), stim = 2;
            int boltPistol = W($"{side}_mp_pistol_bolt_pistol", WeaponSlot.Pistol), plasmaPistol = W($"{side}_mp_pistol_plasma_pistol", WeaponSlot.Pistol), pistolBolter = W($"{side}_mp_pistol_bolter", WeaponSlot.Pistol);
            var primaries = new List<int> { W($"{side}_mp_ranged_bolter", WeaponSlot.Ranged), W($"{side}_mp_ranged_sniper_rifle", WeaponSlot.Ranged), W($"{side}_mp_ranged_plasma_gun", WeaponSlot.Ranged) };
            if (withMelta) primaries.Add(W($"{side}_mp_ranged_melta", WeaponSlot.Ranged));
            primaries.Add(W($"{side}_mp_ranged_storm_bolter", WeaponSlot.Ranged));
            primaries.Add(W($"{side}_mp_ranged_grenade_launcher", WeaponSlot.Ranged));
            classes.Add(new ClassLoadout($"{side} - tactical", primaries[0], boltPistol, SimConfig.PlaceholderMeleeSteps)
            {
                PrimaryChoices = primaries, PistolChoices = [boltPistol], EquipmentChoices = [frag, krak, stim], Side = team, Role = "tactical",
                PerkChoices = TacticalPerks.Select(P).ToList(), DefaultPerk = P("mp_perk_friendly_spawn_target"),
            });
            var melees = new List<MeleeCombo> { new($"{side}_mp_melee_chainsword", SimConfig.PlaceholderMeleeSteps), new($"{side}_mp_melee_chainsword_gold", SimConfig.PlaceholderMeleeSteps),
                new($"{side}_mp_melee_powersword", SimConfig.PlaceholderMeleeSteps),
                new(side == "sm" ? "sm_mp_melee_power_axe" : "csm_mp_melee_chain_axe", SimConfig.PlaceholderMeleeSteps),
                new(side == "sm" ? "sm_mp_melee_2hand_thunder_hammer" : "csm_mp_melee_2hand_power_mace", SimConfig.PlaceholderMeleeSteps) };
            classes.Add(new ClassLoadout(side == "sm" ? "sm - assault marine" : "csm - raptor", -1, boltPistol, SimConfig.PlaceholderMeleeSteps)
            {
                PistolChoices = [boltPistol, plasmaPistol, pistolBolter], MeleeChoices = melees, EquipmentChoices = [frag, krak, stim], Side = team, Role = "assault",
                PerkChoices = AssaultPerks.Select(P).ToList(), DefaultPerk = P("mp_perk_improved_bullrush"),
            });
            int devPistol = W($"{side}_mp_pistol_bolt_pistol_devastator", WeaponSlot.Pistol);
            var heavies = new List<int> { W($"{side}_mp_exotic_heavy_bolter", WeaponSlot.Ranged), W($"{side}_mp_exotic_las_cannon", WeaponSlot.Ranged), W($"{side}_mp_exotic_plasma_cannon", WeaponSlot.Ranged) };
            heavyLists.Add(heavies);
            classes.Add(new ClassLoadout(side == "sm" ? "sm - devastator" : "csm - havoc", heavies[0], devPistol, SimConfig.PlaceholderMeleeSteps)
            {
                PrimaryChoices = heavies, PistolChoices = [devPistol], EquipmentChoices = [frag, krak, stim], Side = team, Role = "heavy",
                PerkChoices = HeavyPerks.Select(P).ToList(), DefaultPerk = P("mp_perk_melee_damage_resistance"),
            });
        }
        if (autocannon)
        {
            int ac = W("sm_mp_exotic_auto_cannon", WeaponSlot.Ranged);   // one weapon at the end of both heavy lists, as ClassicAutocannon appends it
            foreach (var list in heavyLists) list.Add(ac);
        }
        return new SimConfig { Weapons = weapons, Thrown = thrown, Classes = classes, Perks = perks, Extras = autocannon ? ContentExtras.Autocannon : ContentExtras.None };
    }

    [Fact]
    public void The_original_eight_stay_and_classic_adds_the_owners_eleven()
    {
        // The original eight (Warfront's retainers' list): unchanged in order, items and perks; their old letters still answer.
        Assert.Equal(["sniper", "gunner", "raider", "duelist", "berserker", "crusher", "lancer", "bombard"], BotLoadouts.OriginalPresets.Select(p => p.Key));
        Assert.Equal(["a", "b", "c", "a", "b", "c", "a", "b"], BotLoadouts.OriginalPresets.Select(p => p.Alias!));
        Assert.Equal(3, BotLoadouts.Original("tactical").Count);
        Assert.Equal(3, BotLoadouts.Original("assault").Count);
        Assert.Equal(2, BotLoadouts.Original("heavy").Count);
        Assert.Empty(BotLoadouts.Original("ork"));
        Assert.All(BotLoadouts.Original("tactical"), p => Assert.True(p.Second is not null && (p.Perk1 == Loadouts.SecondWeaponPerk || p.Perk2 == Loadouts.SecondWeaponPerk)));

        // Classic: 7 Tactical, 6 Assault, 5 heavy in Faithful; the Outrider only with the autocannon flag.
        var faithful = Make();
        Assert.Equal(7, BotLoadouts.Classic(faithful, "tactical").Count);
        Assert.Equal(6, BotLoadouts.Classic(faithful, "assault").Count);
        Assert.Equal(5, BotLoadouts.Classic(faithful, "heavy").Count);
        Assert.DoesNotContain(BotLoadouts.ClassicAll(faithful), p => p.Key == "outrider");
        var extended = Make(autocannon: true);
        Assert.Equal(ContentExtras.Compiled ? 19 : 18, BotLoadouts.ClassicAll(extended).Count);   // Fable review L8: the Outrider exists only in a build with the Extras folders
        Assert.Equal(ContentExtras.Compiled ? 6 : 5, BotLoadouts.Classic(extended, "heavy").Count);

        // Two different perks each (the original's two slots); unique lowercase keys.
        var all = BotLoadouts.ClassicAll(extended);
        Assert.All(all, p => Assert.NotEqual(p.Perk1, p.Perk2));
        Assert.All(all, p => Assert.Matches("^[a-z]+$", p.Key));
        Assert.Equal(all.Count, all.Select(p => p.Key).Distinct().Count());
    }

    [Fact]
    public void Names_are_the_loadouts_and_chaos_has_the_owners_twins()
    {
        var all = BotLoadouts.ClassicAll(Make(autocannon: true));
        Assert.Equal(["Sniper", "Gunner", "Raider", "Duelist", "Berserker", "Crusher", "Lancer", "Bombard", "Shocktrooper", "Breacher", "Marksman", "Grenadier", "Axeman", "Gunslinger", "Hammerfall",
            "Suppressor", "Anchor", "Tankhunter", .. (ContentExtras.Compiled ? new[] { "Outrider" } : [])], all.Select(p => p.NameFor(Team.SpaceMarines)));   // Fable review L8
        Assert.Equal(["Deathmark", "Warpfire", "Reaver", "Bladesworn", "Bloodletter", "Skullsplitter", "Obliterator", "Plaguecannon", "Butcher", "Scorcher", "Daemon Eye", "Ruinbringer", "Headtaker",
            "Renegade", "Doomfall", "Havoc", "Ironclad", "Warbane", .. (ContentExtras.Compiled ? new[] { "Hellfire" } : [])], all.Select(p => p.NameFor(Team.Chaos)));
        // Every name travels as is (the scoreboard's sanitising keeps it) and leaves room for a numeral.
        Assert.All(all.SelectMany(p => new[] { p.NameFor(Team.SpaceMarines), p.NameFor(Team.Chaos) }), n => { Assert.Equal(n, PlayerNames.Sanitise(n)); Assert.True(n.Length + 5 <= PlayerNames.MaxLength); });
        // The two sides' names never collide (numbering per side is then the same as numbering over the match).
        Assert.Empty(all.Select(p => p.NameFor(Team.SpaceMarines)).Intersect(all.Select(p => p.NameFor(Team.Chaos)), StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void The_owners_perk_swaps()
    {
        var c = Make();
        BotPreset Of(string key) => BotLoadouts.ClassicAll(c).Single(p => p.Key == key);
        Assert.Equal(("mp_perk_weap_stalker_zoom_modes", "mp_perk_weap_stalker_larger_mag", "eq_frag_grenade"), (Of("marksman").Perk1, Of("marksman").Perk2, Of("marksman").Equipment));   // Burst Fire, Stalker Ammo Reserves
        Assert.Equal(("ranged_grenade_launcher", "mp_perk_equipment_effectiveness", "mp_perk_equipment_double", "eq_frag_grenade"),
            (Of("grenadier").Primary, Of("grenadier").Perk1, Of("grenadier").Perk2, Of("grenadier").Equipment));   // Master-Crafted Wargear, Favor of the Armory
        Assert.DoesNotContain(BotLoadouts.ClassicAll(c), p => p.Perk1.StartsWith("mp_perk_weap_gren_launcher") || p.Perk2.StartsWith("mp_perk_weap_gren_launcher"));
        Assert.Contains("mp_perk_weap_heavy_bolter_braced_fire_time", new[] { Of("anchor").Perk1, Of("anchor").Perk2 });   // the braced gunner keeps Heavy Bolter Expertise
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
    public void Every_classic_preset_is_legal_for_both_sides_classes_in_extended(int playerClass)
    {
        var c = Make(autocannon: true);
        var presets = BotLoadouts.Classic(c, c.Classes[playerClass].Role);
        Assert.NotEmpty(presets);
        foreach (var preset in presets)
        {
            var pick = BotLoadouts.Resolve(c, playerClass, preset);
            Assert.True(pick.Legal, BotLoadouts.Describe(c, pick));
            // What the server makes of it at the spawn is what was asked for.
            var s = Loadouts.Choose(c, new PlayerState(1, default, default, 0f, true) { Class = playerClass }, pick.Primary, pick.Pistol, pick.Melee, pick.Equipment, pick.Perk1, pick.Perk2, pick.Second);
            string side = c.Classes[playerClass].Side == Team.Chaos ? "csm_mp_" : "sm_mp_";
            if (preset.Primary is { } primary)
                Assert.True(BotLoadouts.Matches(c.Weapons[s.Primary].Name, primary) && (c.Weapons[s.Primary].Name.StartsWith(side) || preset.Key == "outrider"));   // the one autocannon is sm_ for both
            if (preset.Second is { } second) Assert.True(Loadouts.SecondIndex(c, s) is var k and >= 0 && BotLoadouts.Matches(c.Weapons[k].Name, second));
            if (preset.Pistol is { } pistol) Assert.True(BotLoadouts.Matches(c.Weapons[s.Pistol].Name, pistol));
            if (preset.Melee is { } melee) Assert.True(BotLoadouts.Matches(c.Classes[playerClass].MeleeChoices[s.MeleeChoice].Wargear, melee));
            Assert.True(BotLoadouts.Matches(c.Thrown[s.Equipment].Name, preset.Equipment));
            Assert.Equal(new[] { preset.Perk1, preset.Perk2 }.Order(), new[] { c.Perks[s.Perk1].Name, c.Perks[s.Perk2].Name }.Order());
        }
        Assert.Equal(presets.Count, BotLoadouts.LegalFor(c, playerClass).Count);
        // Both sides' classes of a role take the same indices for each preset (a bot the server balances onto the other side carries them over by position).
        int twin = (playerClass + 3) % 6;
        foreach (var preset in presets) Assert.Equal(BotLoadouts.Resolve(c, playerClass, preset).Choice(-1), BotLoadouts.Resolve(c, twin, preset).Choice(-1));
    }

    [Fact]
    public void Faithful_never_draws_the_outrider()
    {
        // No flag: not registered at all. The flag without the weapon (a config that could not append it): registered, but not legal, so never drawn.
        Assert.DoesNotContain(BotLoadouts.LegalFor(Make(), 2), p => p.Preset.Key == "outrider");
        var flagOnly = Make() with { Extras = ContentExtras.Autocannon };
        Assert.DoesNotContain(BotLoadouts.LegalFor(flagOnly, 5), p => p.Preset.Key == "outrider");
        if (ContentExtras.Compiled)   // Fable review L8: the Outrider is registered only by the Extras build
        {
            Assert.Contains(BotLoadouts.ClassicAll(flagOnly), p => p.Key == "outrider");
            Assert.False(BotLoadouts.Resolve(flagOnly, 5, BotLoadouts.ClassicAll(flagOnly).Single(p => p.Key == "outrider")).Legal);
        }
        // A thousand Faithful draws for both heavy classes: never the Outrider; Extended draws it.
        var random = new Random(3);
        for (int i = 0; i < 1000; i++) Assert.NotEqual("outrider", BotLoadouts.Pick(Make(), i % 2 == 0 ? 2 : 5, random)!.Preset.Key);
        var extended = Make(autocannon: true);
        if (ContentExtras.Compiled) Assert.Contains(Enumerable.Range(0, 300).Select(_ => BotLoadouts.Pick(extended, 5, random)!.Preset.Key), k => k == "outrider");
    }

    [Fact]
    public void The_raptor_thunder_hammer_is_the_daemon_maul_and_the_chaos_stims_are_the_shared_item()
    {
        var c = Make();
        var hammer = BotLoadouts.Resolve(c, 4, BotLoadouts.Find(c, 4, "c")!);
        Assert.Equal("csm_mp_melee_2hand_power_mace", c.Classes[4].MeleeChoices[hammer.Melee].Wargear);
        Assert.Equal("crusher", hammer.Preset.Key);
        var axe = BotLoadouts.Resolve(c, 4, BotLoadouts.Find(c, 4, "axeman")!);
        Assert.Equal("csm_mp_melee_chain_axe", c.Classes[4].MeleeChoices[axe.Melee].Wargear);
        var stims = BotLoadouts.Resolve(c, 3, BotLoadouts.Find(c, 3, "a")!);
        Assert.Equal("sm_mp_eq_stimpack", c.Thrown[c.Classes[3].EquipmentChoices[stims.Equipment]].Name);
        // The chainsword is not the relic chainsword.
        var chain = BotLoadouts.Resolve(c, 1, BotLoadouts.Find(c, 1, "berserker")!);
        Assert.Equal("sm_mp_melee_chainsword", c.Classes[1].MeleeChoices[chain.Melee].Wargear);
        // The Gunslinger's pistol-slot bolter is kept by True Grit.
        var gun = BotLoadouts.Resolve(c, 1, BotLoadouts.Find(c, 1, "gunslinger")!);
        Assert.True(gun.Legal, BotLoadouts.Describe(c, gun));
    }

    [Fact]
    public void A_missing_item_is_reported_not_replaced_and_never_drawn()
    {
        var c = Make(withMelta: false);
        var pick = BotLoadouts.Resolve(c, 0, BotLoadouts.Find(c, 0, "sniper")!);
        Assert.False(pick.Legal);
        Assert.Contains(pick.Problems, p => p.Contains("ranged_melta"));
        Assert.Equal(-1, pick.Second);
        // A preset for another role is refused.
        Assert.False(BotLoadouts.Resolve(c, 2, BotLoadouts.Original("tactical")[0]).Legal);
        // The legal-only draw leaves out every preset that needs the melta (sniper, raider, breacher).
        Assert.Equal(["gunner", "shocktrooper", "marksman", "grenadier"], BotLoadouts.LegalFor(c, 0).Select(p => p.Preset.Key));
    }

    [Fact]
    public void The_random_pick_covers_every_legal_preset_and_repeats_for_a_seed()
    {
        var c = Make();
        var seen = new HashSet<string>();
        var random = new Random(5);
        for (int i = 0; i < 400; i++) seen.Add(BotLoadouts.Pick(c, 1, random)!.Preset.Key);
        Assert.Equal(new[] { "axeman", "berserker", "crusher", "duelist", "gunslinger", "hammerfall" }, seen.Order());
        Assert.Equal(BotLoadouts.Pick(c, 5, new Random(9))!.Preset, BotLoadouts.Pick(c, 5, new Random(9))!.Preset);
        // A keep-rule draw never repeats the current preset.
        for (int i = 0; i < 200; i++) Assert.NotEqual("duelist", BotLoadouts.Pick(c, 1, random, except: "duelist")!.Preset.Key);
        Assert.InRange(BotLoadouts.PickIndex(int.MinValue, 3), 0, 2);
        Assert.Equal(-1, BotLoadouts.PickIndex(4, 0));
    }

    [Fact]
    public void A_bot_without_a_class_takes_its_roles_class_for_its_side()
    {
        var c = Make();
        Assert.Equal(0, BotLoadouts.ClassForRole(c, "tactical", Team.None));
        Assert.Equal(4, BotLoadouts.ClassForRole(c, "assault", Team.Chaos));
        Assert.Equal(2, BotLoadouts.ClassForRole(c, "heavy", Team.SpaceMarines));
        Assert.Equal(-1, BotLoadouts.ClassForRole(c, "ork", Team.None));
        Assert.Equal(["tactical", "assault", "heavy"], BotLoadouts.Roles);
    }
}
