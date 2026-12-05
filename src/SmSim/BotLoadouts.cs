namespace SmSim;

/// <summary>
/// One of the owner's fixed Classic PvP bot loadouts (2026-11-07 and 2026-12-01; **ours**: test bots are not the original's AI). Items are side-free wargear stems: a weapon,
/// melee combo or thrown item matches when its wargear name ends with <c>_mp_</c> + the stem (<c>sm_mp_ranged_sniper_rifle</c>, <c>csm_mp_ranged_sniper_rifle</c>),
/// so the same preset names the Chaos side's own item. A stem may list alternatives with <c>|</c> (the Space Marine name first, the Chaos one after:
/// the Thunder Hammer is the Raptor's Daemon Maul). Perks are perk file names (the same on both sides). Null: the class's fixed item (Tactical's and
/// Devastator's bolt pistol, which they do not choose).
/// </summary>
/// <param name="Role">The class role the preset is for (<see cref="ClassLoadout.Role"/>: tactical, assault, heavy).</param>
/// <param name="Key">The preset's key (2026-12-01: the lowercase loadout name, <c>sniper</c>, <c>breacher</c>; <c>--bot-preset</c> takes it).</param>
/// <param name="Text">The owner's words for it (logs and docs).</param>
public sealed record BotPreset(string Role, string Key, string Text, string? Primary, string? Second, string? Pistol, string? Melee, string Perk1, string Perk2, string Equipment)
{
    /// <summary>The Space Marine bot's player name (the owner, 2026-12-01: "a bot is named after its loadout"); default: the key with a capital first letter.</summary>
    public string Name { get; init; } = Key.Length == 0 ? "" : char.ToUpperInvariant(Key[0]) + Key[1..];
    /// <summary>The Chaos bot's player name (the owner's twin names, 2026-12-01); null: <see cref="Name"/>.</summary>
    public string? ChaosName { get; init; }
    /// <summary>The preset's old letter (a, b, c) for the original eight, still taken by <c>--bot-preset</c>; null for the 2026-12-01 presets.</summary>
    public string? Alias { get; init; }
    /// <summary>The preset's Space Marine and Chaos looks when it carries its own (added content's presets); null: <see cref="BotLooks"/>' table by key.</summary>
    public BotLook? Look { get; init; }
    public BotLook? ChaosLook { get; init; }

    /// <summary>The player name of a bot of side <paramref name="side"/> with this preset (Chaos: <see cref="ChaosName"/>; anything else: <see cref="Name"/>).</summary>
    public string NameFor(Team side) => side == Team.Chaos ? ChaosName ?? Name : Name;

    /// <summary>Whether <paramref name="key"/> names this preset: its key or its old letter (without case).</summary>
    public bool Answers(string key) => string.Equals(Key, key, StringComparison.OrdinalIgnoreCase) || (Alias is { } a && string.Equals(a, key, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A preset resolved against a class: choice-list indices as <c>ClientOptions</c> sends them (-1: the class default) and what could not be matched.</summary>
public sealed record BotLoadoutPick(BotPreset Preset, int PlayerClass, int Primary, int Second, int Pistol, int Melee, int Equipment, int Perk1, int Perk2, IReadOnlyList<string> Problems)
{
    /// <summary>Every item matched and the result is legal for the class (<see cref="BotLoadouts.Check"/>).</summary>
    public bool Legal => Problems.Count == 0;

    /// <summary>The pick as a <see cref="LoadoutChoice"/> of class <paramref name="cls"/> (-1: keep the current class, as a Setup asks).</summary>
    public LoadoutChoice Choice(int cls) => new(cls, Primary, Pistol, Melee, Equipment, Perk1, Perk2, Second);
}

/// <summary>
/// The owner's fixed bot loadouts (ours, a test aid). <see cref="Original"/>: the eight of 2026-11-07 (verbatim in <c>docs/changes-from-original.md</c>), which Warfront's
/// retainers keep (the owner, 2026-12-01: "Warfront keeps the original eight presets"). <see cref="Classic"/>: those eight and the eleven of 2026-12-01 (the autocannon's
/// Outrider registered by added content, <see cref="ExtrasPresets"/>), which every Classic PvP bot draws from: only the ones that resolve legally for its class and the
/// match's content (<see cref="LegalFor"/>). A bot keeps its preset until it has died three times in a row without a kill (<c>SmBots.BotLoadoutMemory</c>).
/// </summary>
public static partial class BotLoadouts
{
    /// <summary>The owner's list of 2026-11-07. "Twin Link" (owner: "twink link") is Improved Twin-Link (<c>mp_perk_weap_storm_bolter_hip_fire</c>); combat stimulants are equipment.</summary>
    public static readonly IReadOnlyList<BotPreset> OriginalPresets =
    [
        new("tactical", "sniper", "stalker bolter, melta gun, Weapon Versatility, Larraman's Blessing, combat stimulants",
            "ranged_sniper_rifle", "ranged_melta", null, null, "mp_perk_secondary_weapon", "mp_perk_shield_recharge", "eq_stimpack") { Alias = "a", ChaosName = "Deathmark" },
        new("tactical", "gunner", "plasma gun, bolter, Weapon Versatility, Bolter Targeter, frag grenades",
            "ranged_plasma_gun", "ranged_bolter", null, null, "mp_perk_secondary_weapon", "mp_perk_weap_bolter_accuracy", "eq_frag_grenade") { Alias = "b", ChaosName = "Warpfire" },
        new("tactical", "raider", "storm bolter, Twin Link, Weapon Versatility, melta gun, frag grenades",
            "ranged_storm_bolter", "ranged_melta", null, null, "mp_perk_weap_storm_bolter_hip_fire", "mp_perk_secondary_weapon", "eq_frag_grenade") { Alias = "c", ChaosName = "Reaver" },
        new("assault", "duelist", "power sword, bolt pistol, Air Cooled Thrusters, Impenetrable, frag grenades",
            null, null, "pistol_bolt_pistol", "melee_powersword", "mp_perk_jump_pack_reduced_cooldown", "mp_perk_ranged_damage_resistance", "eq_frag_grenade") { Alias = "a", ChaosName = "Bladesworn" },
        new("assault", "berserker", "chainsword, plasma pistol, Swordsman's Zeal, Impenetrable, combat stimulants",
            null, null, "pistol_plasma_pistol", "melee_chainsword", "mp_perk_weap_chainsword_heal_on_hit", "mp_perk_ranged_damage_resistance", "eq_stimpack") { Alias = "b", ChaosName = "Bloodletter" },
        new("assault", "crusher", "thunder hammer, plasma pistol, Air Cooled Thrusters, Impenetrable, frag grenades",
            null, null, "pistol_plasma_pistol", "melee_2hand_thunder_hammer|melee_2hand_power_mace", "mp_perk_jump_pack_reduced_cooldown", "mp_perk_ranged_damage_resistance", "eq_frag_grenade") { Alias = "c", ChaosName = "Skullsplitter" },
        new("heavy", "lancer", "lascannon, bolt pistol, Iron Halo, Artificer Armour, frag grenades",
            "exotic_las_cannon", null, null, null, "mp_perk_iron_halo", "mp_perk_shield_regen_delay", "eq_frag_grenade") { Alias = "a", ChaosName = "Obliterator" },
        new("heavy", "bombard", "plasma cannon, bolt pistol, Iron Halo, Artificer Armour, frag grenades",
            "exotic_plasma_cannon", null, null, null, "mp_perk_iron_halo", "mp_perk_shield_regen_delay", "eq_frag_grenade") { Alias = "b", ChaosName = "Plaguecannon" },
    ];

    /// <summary>
    /// The owner's approved presets of 2026-12-01 (decision 2026-12-01-hud-crosshair-zoom-bots, "Bot loadouts"; Classic only), with the owner's later swaps: Marksman takes Stalker Ammo
    /// Reserves; Grenadier takes Master-Crafted Wargear and Favor of the Armory; the Braced gunner (Anchor) keeps Heavy Bolter Expertise. The blind grenade is the
    /// <c>eq_krak_grenade</c> file. The autocannon's Outrider is added content's (<see cref="ExtrasPresets"/>).
    /// </summary>
    public static readonly IReadOnlyList<BotPreset> AddedPresets =
    [
        new("tactical", "shocktrooper", "storm bolter, Rapid-Fire Reload, Improved Twin-Link, blind grenades",
            "ranged_storm_bolter", null, null, null, "mp_perk_weap_storm_bolter_reload", "mp_perk_weap_storm_bolter_hip_fire", "eq_krak_grenade") { ChaosName = "Butcher" },
        new("tactical", "breacher", "melta gun, Improved Melta Charge, Larraman's Blessing, combat stimulants",
            "ranged_melta", null, null, null, "mp_perk_weap_melta_gun_range_increase", "mp_perk_shield_recharge", "eq_stimpack") { ChaosName = "Scorcher" },
        new("tactical", "marksman", "stalker bolter, Burst Fire, Stalker Ammo Reserves, frag grenades",
            "ranged_sniper_rifle", null, null, null, "mp_perk_weap_stalker_zoom_modes", "mp_perk_weap_stalker_larger_mag", "eq_frag_grenade") { ChaosName = "Daemon Eye" },
        new("tactical", "grenadier", "vengeance launcher, Master-Crafted Wargear, Favor of the Armory, frag grenades",
            "ranged_grenade_launcher", null, null, null, "mp_perk_equipment_effectiveness", "mp_perk_equipment_double", "eq_frag_grenade") { ChaosName = "Ruinbringer" },
        new("assault", "axeman", "power axe, bolt pistol, Axeman's Zeal, Death From Above, frag grenades",
            null, null, "pistol_bolt_pistol", "melee_power_axe|melee_chain_axe", "mp_perk_weap_power_axe_slow_on_hit", "mp_perk_jump_pack_ground_pound_damage", "eq_frag_grenade") { ChaosName = "Headtaker" },
        new("assault", "gunslinger", "bolter in the pistol slot, chainsword, True Grit, Impenetrable, frag grenades",
            null, null, "pistol_bolter", "melee_chainsword", "mp_perk_bolter_in_place_of_pistol", "mp_perk_ranged_damage_resistance", "eq_frag_grenade") { ChaosName = "Renegade" },
        new("assault", "hammerfall", "thunder hammer, bolt pistol, Killing Blow, Death From Above, blind grenades",
            null, null, "pistol_bolt_pistol", "melee_2hand_thunder_hammer|melee_2hand_power_mace", "mp_perk_weap_thunder_hammer_aoe_strike", "mp_perk_jump_pack_ground_pound_damage", "eq_krak_grenade") { ChaosName = "Doomfall" },
        new("heavy", "suppressor", "heavy bolter, Heavy Bolter Coolant, Iron Halo, frag grenades",
            "exotic_heavy_bolter", null, null, null, "mp_perk_weap_heavy_bolter_heat", "mp_perk_iron_halo", "eq_frag_grenade") { ChaosName = "Havoc" },
        new("heavy", "anchor", "heavy bolter, Heavy Bolter Expertise, Artificer Armour, blind grenades",
            "exotic_heavy_bolter", null, null, null, "mp_perk_weap_heavy_bolter_braced_fire_time", "mp_perk_shield_regen_delay", "eq_krak_grenade") { ChaosName = "Ironclad" },
        new("heavy", "tankhunter", "lascannon, Lascannon Capacitors, Ammunition Stores, frag grenades",
            "exotic_las_cannon", null, null, null, "mp_perk_weap_las_cannon_recharge", "mp_perk_starting_ammo", "eq_frag_grenade") { ChaosName = "Warbane" },
    ];

    /// <summary>The original eight's presets of a role (empty for an unknown one, e.g. the Ork Boy's): Warfront's retainer list, unchanged since 2026-11-07.</summary>
    public static IReadOnlyList<BotPreset> Original(string role) => OriginalPresets.Where(p => string.Equals(p.Role, role, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>
    /// Every Classic PvP preset for a match of config <paramref name="c"/>: the original eight, the 2026-12-01 ones and what added content registers under its flag (<see cref="ExtrasPresets"/>:
    /// the autocannon's Outrider). Not filtered by legality (<see cref="LegalFor"/> is).
    /// </summary>
    public static IReadOnlyList<BotPreset> ClassicAll(SimConfig c)
    {
        var list = new List<BotPreset>(OriginalPresets.Count + AddedPresets.Count + 1);
        list.AddRange(OriginalPresets);
        list.AddRange(AddedPresets);
        if (c.Extras != ContentExtras.None) ExtrasPresets(c, list);   // EXTRAS-HOOK: added content's presets (the autocannon's Outrider, under ContentExtras.Autocannon)
        return list;
    }

    /// <summary>Hook for added content: may append presets for a match of config <paramref name="c"/>. Implemented in an <c>Extras/</c> folder; each part returns at once unless its flag is set.</summary>
    static partial void ExtrasPresets(SimConfig c, List<BotPreset> presets);

    /// <summary>The Classic PvP presets of a role (<see cref="ClassicAll"/>), legal or not.</summary>
    public static IReadOnlyList<BotPreset> Classic(SimConfig c, string role) => ClassicAll(c).Where(p => string.Equals(p.Role, role, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>The Classic preset with key (or old letter) <paramref name="key"/> for class <paramref name="playerClass"/>'s role; null when it has none.</summary>
    public static BotPreset? Find(SimConfig c, int playerClass, string key) =>
        Loadouts.ClassOf(c, playerClass) is { } loadout ? Classic(c, loadout.Role).FirstOrDefault(p => p.Answers(key)) : null;

    /// <summary>The Classic preset with key <paramref name="key"/> of any role (the server's check of a bot's reported key); null when the match has none.</summary>
    public static BotPreset? FindAny(SimConfig c, string key) => ClassicAll(c).FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The Classic presets of class <paramref name="playerClass"/>'s role that resolve legally for it in config <paramref name="c"/> (the class offers every item, the result keeps every choice),
    /// resolved; a preset whose key is <paramref name="except"/> left out. The only presets a bot draws from (so Faithful, whose Havoc has no autocannon, never draws the Outrider).
    /// </summary>
    public static IReadOnlyList<BotLoadoutPick> LegalFor(SimConfig c, int playerClass, string? except = null)
    {
        if (Loadouts.ClassOf(c, playerClass) is not { } loadout) return [];
        return Classic(c, loadout.Role).Where(p => except is null || !string.Equals(p.Key, except, StringComparison.OrdinalIgnoreCase))
            .Select(p => Resolve(c, playerClass, p)).Where(p => p.Legal).ToList();
    }

    /// <summary>The roles a bot without <c>--class</c> draws evenly (the owner, 2026-12-01: a third each).</summary>
    public static readonly IReadOnlyList<string> Roles = ["tactical", "assault", "heavy"];

    /// <summary>The class a bot without <c>--class</c> takes for role <paramref name="role"/>: the first class of that role on <paramref name="side"/> (no side: the Space Marines), else any of the role; -1 none.</summary>
    public static int ClassForRole(SimConfig c, string role, Team side)
    {
        var want = side is Team.SpaceMarines or Team.Chaos ? side : Team.SpaceMarines;
        for (int k = 0; k < c.Classes.Count; k++)
            if (string.Equals(c.Classes[k].Role, role, StringComparison.OrdinalIgnoreCase) && c.Classes[k].Side == want) return k;
        for (int k = 0; k < c.Classes.Count; k++)
            if (string.Equals(c.Classes[k].Role, role, StringComparison.OrdinalIgnoreCase)) return k;
        return -1;
    }

    /// <summary>Whether wargear <paramref name="name"/> is the item <paramref name="stem"/> names (one of its <c>|</c> alternatives, after <c>_mp_</c>).</summary>
    public static bool Matches(string name, string stem) =>
        stem.Split('|').Any(s => name.EndsWith("_mp_" + s, StringComparison.OrdinalIgnoreCase));

    /// <summary>The preset index for a draw <paramref name="draw"/> (any integer, e.g. from <see cref="Random.Next()"/>) over <paramref name="count"/> presets.</summary>
    public static int PickIndex(int draw, int count) => count <= 0 ? -1 : (int)((uint)draw % (uint)count);

    /// <summary>
    /// Batch 4 round 3 (owner card 2026-12-05, "Yes, it counts (Recommended)": a Tactical with the class default perk carries Teleport Homer, so bots get a random perk 1 instead of the default,
    /// so that bot teams do not all become homers; <b>ours</b>, a test-bot rule): a random index into the class's perk list (<see cref="Loadouts.PerkChoices"/>, the one list the front end, the
    /// server's check and <c>--perks</c> use), <paramref name="except"/> (an index into the same list: perk 2's) left out; -1 when the class has no other perk. Teleport Homer stays in the pool.
    /// </summary>
    public static int RandomPerk1(SimConfig c, int playerClass, int draw, int except = -1)
    {
        var perks = Loadouts.PerkChoices(c, playerClass);
        var pool = new List<int>(perks.Count);
        for (int i = 0; i < perks.Count; i++) if (i != except && Loadouts.ValidPerk(c, playerClass, perks[i])) pool.Add(i);
        return pool.Count == 0 ? -1 : pool[PickIndex(draw, pool.Count)];
    }

    /// <summary>A random legal Classic preset of the class's role (<see cref="LegalFor"/>; <paramref name="except"/> left out); null when the role has none.</summary>
    public static BotLoadoutPick? Pick(SimConfig c, int playerClass, Random random, string? except = null) => PickFrom(LegalFor(c, playerClass, except), random.Next());

    /// <summary>The pick of draw <paramref name="draw"/> (any integer) over <paramref name="legal"/>; null when it is empty.</summary>
    public static BotLoadoutPick? PickFrom(IReadOnlyList<BotLoadoutPick> legal, int draw) => legal.Count == 0 ? null : legal[PickIndex(draw, legal.Count)];

    /// <summary>
    /// <paramref name="preset"/> as choice indices of class <paramref name="playerClass"/>: each named item looked up in the class's own lists, and the
    /// result checked (<see cref="Check"/>). An item the class does not offer is a problem (never replaced by another one silently).
    /// </summary>
    public static BotLoadoutPick Resolve(SimConfig c, int playerClass, BotPreset preset)
    {
        var problems = new List<string>();
        var loadout = Loadouts.ClassOf(c, playerClass);
        if (loadout is null) problems.Add($"no class {playerClass}");
        else if (!string.Equals(loadout.Role, preset.Role, StringComparison.OrdinalIgnoreCase)) problems.Add($"class {loadout.Name} is role '{loadout.Role}', the preset is for '{preset.Role}'");
        int Weapon(WeaponSlot slot, string? stem, string what)
        {
            if (stem is null) return -1;
            var list = Loadouts.Choices(c, playerClass, slot);
            for (int i = 0; i < list.Count; i++) if (Matches(c.Weapons[list[i]].Name, stem)) return i;
            problems.Add($"{what} '{stem}' is not among the class's {slot} choices ({string.Join(", ", list.Select(k => c.Weapons[k].Name))})");
            return -1;
        }
        int primary = Weapon(WeaponSlot.Ranged, preset.Primary, "primary");
        int second = Weapon(WeaponSlot.Second, preset.Second, "second primary");
        int pistol = Weapon(WeaponSlot.Pistol, preset.Pistol, "pistol");
        int melee = -1;
        if (preset.Melee is { } m)
        {
            var list = loadout?.MeleeChoices ?? [];
            for (int i = 0; i < list.Count && melee < 0; i++) if (Matches(list[i].Wargear, m)) melee = i;
            if (melee < 0) problems.Add($"melee '{m}' is not among the class's melee choices ({string.Join(", ", list.Select(x => x.Wargear))})");
        }
        int equipment = -1;
        var items = Loadouts.EquipmentChoices(c, playerClass);
        for (int i = 0; i < items.Count && equipment < 0; i++) if (items[i] >= 0 && items[i] < c.Thrown.Count && Matches(c.Thrown[items[i]].Name, preset.Equipment)) equipment = i;
        if (equipment < 0) problems.Add($"equipment '{preset.Equipment}' is not among the class's equipment ({string.Join(", ", items.Select(k => k >= 0 && k < c.Thrown.Count ? c.Thrown[k].Name : "?"))})");
        int Perk(string name)
        {
            var list = Loadouts.PerkChoices(c, playerClass);
            for (int i = 0; i < list.Count; i++) if (string.Equals(c.Perks[list[i]].Name, name, StringComparison.OrdinalIgnoreCase)) return i;
            problems.Add($"perk '{name}' is not among the class's perks");
            return -1;
        }
        int perk1 = Perk(preset.Perk1), perk2 = Perk(preset.Perk2);
        var pick = new BotLoadoutPick(preset, playerClass, primary, second, pistol, melee, equipment, perk1, perk2, problems);
        if (problems.Count == 0) problems.AddRange(Check(c, pick));
        return pick;
    }

    /// <summary>
    /// What the server would change about <paramref name="pick"/> (<see cref="Loadouts.Choose"/>, the rule applied at every spawn): a perk dropped (two the
    /// same), the second primary refused (not a Tactical, no Weapon Versatility, the same as the primary), a pistol the perks forbid, or a fixed pistol that is
    /// not a bolt pistol. Empty: legal as asked.
    /// </summary>
    public static IReadOnlyList<string> Check(SimConfig c, BotLoadoutPick pick)
    {
        var problems = new List<string>();
        var s = Loadouts.Choose(c, new PlayerState(0, System.Numerics.Vector3.Zero, System.Numerics.Vector3.Zero, 0f, true) { Class = pick.PlayerClass }, pick.Primary, pick.Pistol, pick.Melee, pick.Equipment,
            pick.Perk1, pick.Perk2, pick.Second);
        var perks = Loadouts.PerkChoices(c, pick.PlayerClass);
        if (pick.Perk1 >= 0 && s.Perk1 != perks[pick.Perk1]) problems.Add($"perk 1 {c.Perks[perks[pick.Perk1]].Name} not kept");
        if (pick.Perk2 >= 0 && s.Perk2 != perks[pick.Perk2]) problems.Add($"perk 2 {c.Perks[perks[pick.Perk2]].Name} not kept");
        if (pick.Second >= 0)
        {
            int wanted = Loadouts.Choices(c, pick.PlayerClass, WeaponSlot.Second)[pick.Second];
            if (s.Second != wanted) problems.Add($"second primary {c.Weapons[wanted].Name} refused (Weapon Versatility, Tactical only)");
            else if (s.Second == s.Primary) problems.Add($"second primary {c.Weapons[wanted].Name} is the primary");
        }
        if (pick.Pistol >= 0 && s.Pistol != Loadouts.Choices(c, pick.PlayerClass, WeaponSlot.Pistol)[pick.Pistol]) problems.Add("pistol refused by the perks");
        if (pick.Preset.Pistol is null && pick.Preset.Text.Contains("bolt pistol", StringComparison.OrdinalIgnoreCase)
            && !(s.Pistol >= 0 && s.Pistol < c.Weapons.Count && c.Weapons[s.Pistol].Name.Contains("bolt_pistol", StringComparison.OrdinalIgnoreCase)))
            problems.Add("the class's fixed pistol is not a bolt pistol");
        return problems;
    }

    /// <summary>One line naming what a pick asks for, by wargear name (logs, <c>smtool bot-loadouts</c>).</summary>
    public static string Describe(SimConfig c, BotLoadoutPick pick)
    {
        string W(WeaponSlot slot, int i) => i < 0 ? "-" : c.Weapons[Loadouts.Choices(c, pick.PlayerClass, slot)[i]].Name;
        var loadout = Loadouts.ClassOf(c, pick.PlayerClass);
        var perks = Loadouts.PerkChoices(c, pick.PlayerClass);
        var items = Loadouts.EquipmentChoices(c, pick.PlayerClass);
        string fixedPistol = Loadouts.Weapon(c, pick.PlayerClass, WeaponSlot.Pistol)?.Name ?? "-";
        return $"{loadout?.Name ?? "?"} preset {pick.Preset.Key}{(pick.Preset.Alias is { } alias ? " (" + alias + ")" : "")}: primary {W(WeaponSlot.Ranged, pick.Primary)}, second {W(WeaponSlot.Second, pick.Second)}, "
            + $"pistol {(pick.Pistol < 0 ? fixedPistol + " (fixed)" : W(WeaponSlot.Pistol, pick.Pistol))}, melee {(pick.Melee < 0 || loadout is null ? "default" : loadout.MeleeChoices[pick.Melee].Wargear)}, "
            + $"perks {(pick.Perk1 < 0 ? "-" : c.Perks[perks[pick.Perk1]].Name)} + {(pick.Perk2 < 0 ? "-" : c.Perks[perks[pick.Perk2]].Name)}, "
            + $"equipment {(pick.Equipment < 0 ? "-" : c.Thrown[items[pick.Equipment]].Name)}{(pick.Legal ? "" : "; PROBLEMS: " + string.Join("; ", pick.Problems))}";
    }
}
