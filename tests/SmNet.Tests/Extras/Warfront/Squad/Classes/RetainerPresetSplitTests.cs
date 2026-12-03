using SmSim;
using SmSim.Extras.Warfront.Squad;

namespace SmNet.Tests.Extras.Warfront.Squad.Classes;

/// <summary>
/// The Classic bot overhaul M0 (the owner, 2026-12-01: "Warfront keeps the original eight presets. The new eleven are Classic only"): a retainer's seeded roll draws from the original eight only,
/// so a Warfront seed gives the same loadout as before the eleven were added. Pinned against a frozen copy of the 2026-11-07 list (stems and perks as they were) and the roll's rule as it was
/// (the seed's preset, then the next legal one), on a config that offers every Classic item (the Extended shape, autocannon included).
/// </summary>
public class RetainerPresetSplitTests
{
    /// <summary>The 2026-11-07 list as it stood before the split: (role, primary, second, pistol, melee, perk 1, perk 2, equipment).</summary>
    static readonly (string Role, string? Primary, string? Second, string? Pistol, string? Melee, string Perk1, string Perk2, string Equipment)[] Frozen =
    [
        ("tactical", "ranged_sniper_rifle", "ranged_melta", null, null, "mp_perk_secondary_weapon", "mp_perk_shield_recharge", "eq_stimpack"),
        ("tactical", "ranged_plasma_gun", "ranged_bolter", null, null, "mp_perk_secondary_weapon", "mp_perk_weap_bolter_accuracy", "eq_frag_grenade"),
        ("tactical", "ranged_storm_bolter", "ranged_melta", null, null, "mp_perk_weap_storm_bolter_hip_fire", "mp_perk_secondary_weapon", "eq_frag_grenade"),
        ("assault", null, null, "pistol_bolt_pistol", "melee_powersword", "mp_perk_jump_pack_reduced_cooldown", "mp_perk_ranged_damage_resistance", "eq_frag_grenade"),
        ("assault", null, null, "pistol_plasma_pistol", "melee_chainsword", "mp_perk_weap_chainsword_heal_on_hit", "mp_perk_ranged_damage_resistance", "eq_stimpack"),
        ("assault", null, null, "pistol_plasma_pistol", "melee_2hand_thunder_hammer|melee_2hand_power_mace", "mp_perk_jump_pack_reduced_cooldown", "mp_perk_ranged_damage_resistance", "eq_frag_grenade"),
        ("heavy", "exotic_las_cannon", null, null, null, "mp_perk_iron_halo", "mp_perk_shield_regen_delay", "eq_frag_grenade"),
        ("heavy", "exotic_plasma_cannon", null, null, null, "mp_perk_iron_halo", "mp_perk_shield_regen_delay", "eq_frag_grenade"),
    ];

    [Fact]
    public void The_original_eight_are_the_frozen_list()
    {
        Assert.Equal(Frozen, BotLoadouts.OriginalPresets.Select(p => (p.Role, p.Primary, p.Second, p.Pistol, p.Melee, p.Perk1, p.Perk2, p.Equipment)));
    }

    [Fact]
    public void A_warfront_seed_rolls_the_same_retainer_loadout_as_before_the_eleven()
    {
        var c = BotLoadoutsTests.Make(autocannon: true);
        var look = AppearanceCode.Default;
        int checkedRolls = 0;
        for (ulong run = 1; run <= 8; run++)
            for (ulong key = 1; key <= 4; key++)
                for (int slot = 0; slot < 2; slot++)
                    for (int cls = 0; cls < c.Classes.Count; cls++)
                    {
                        var rolled = SquadLoadoutBuilder.RollClass(c, cls, run, key, slot, 0, look, ownPieces: false)!;
                        // The roll as it was: the frozen list of the class's role from the seed's pick on, the first legal one.
                        var frozen = Frozen.Where(p => p.Role == c.Classes[cls].Role)
                            .Select(p => new BotPreset(p.Role, "frozen", "", p.Primary, p.Second, p.Pistol, p.Melee, p.Perk1, p.Perk2, p.Equipment)).ToList();
                        int start = BotLoadouts.PickIndex((int)(SquadLoadoutBuilder.RollSeed(run, key, slot, 0) >> 33), frozen.Count);
                        SquadLoadout? expected = null;
                        for (int t = 0; t < frozen.Count && expected is null; t++)
                            if (BotLoadouts.Resolve(c, cls, frozen[(start + t) % frozen.Count]) is { Legal: true } pick)
                                expected = SquadLoadoutBuilder.FromChoice(c, pick.Choice(cls), look, ownPieces: false);
                        expected ??= SquadLoadoutBuilder.FromChoice(c, new LoadoutChoice(cls), look, ownPieces: false);
                        Assert.Equal((expected!.Primary, expected.Secondary, expected.Melee), (rolled.Primary, rolled.Secondary, rolled.Melee));
                        Assert.Equal(expected.Perks, rolled.Perks);
                        checkedRolls++;
                    }
        Assert.Equal(8 * 4 * 2 * 6, checkedRolls);
    }
}
