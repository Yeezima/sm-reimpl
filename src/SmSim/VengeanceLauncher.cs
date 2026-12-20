namespace SmSim;

/// <summary>
/// launcher-off (owner, 2026-12-21: "remove the grenade launcher and associated bot loadout profile for that weapon - form all game modes, temporarily"; **ours**, a temporary
/// removal of an original weapon): the Vengeance Launcher (<c>ranged_grenade_launcher</c>, the Tactical's level-22 primary on both sides) and its weapon perks
/// (<c>mp_perk_weap_gren_launcher_*</c>: Vengeance Projectiles, Vengeance Payload) are taken out of every class's choice lists in every mode (Classic both profiles, Warfront,
/// Musou: <see cref="Apply"/>, called by the match tuning), so no loadout list, customizer row, bot preset or weapon hand-out offers them; a saved or old request for them is
/// not the class's any more and resolves to the class default (the bolter, the default perk). The weapon, its perks and every other table stay in the config (indices stable);
/// nothing is deleted.
/// <para>
/// <b>Restore switch</b>: <see cref="Switch"/> on the server and on every client, or <see cref="EnvironmentVariable"/>=1 in their environment (inherited by a hosted server, its
/// bots and <c>bots.cmd</c>'s clients). Config hash: the classes' choice lists are hashed, so the hash differs between the switch on and off; server and clients must agree,
/// a mismatch is refused at the handshake. With the switch on the config is the data's own (same object, same hash as before launcher-off). The protocol does not change.
/// </para>
/// </summary>
public static class VengeanceLauncher
{
    /// <summary>The restore switch on the server's and the client's command line.</summary>
    public const string Switch = "--vengeance-launcher";

    /// <summary>The restore switch for a whole process tree: <c>SM_VENGEANCE_LAUNCHER=1</c>.</summary>
    public const string EnvironmentVariable = "SM_VENGEANCE_LAUNCHER";

    /// <summary>The weapon's side-free stem (<c>sm_mp_ranged_grenade_launcher</c>, <c>csm_mp_ranged_grenade_launcher</c>; a bot preset's stem).</summary>
    public const string WeaponStem = "ranged_grenade_launcher";

    /// <summary>The prefix of the launcher's weapon perks (docs/customizer-and-perks-data.md section 2.2).</summary>
    public const string PerkPrefix = "mp_perk_weap_gren_launcher";

    /// <summary>Whether <paramref name="wargear"/> (a wargear name or a preset stem) is the Vengeance Launcher.</summary>
    public static bool IsLauncher(string wargear) => wargear.EndsWith(WeaponStem, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether <paramref name="perk"/> is one of the launcher's weapon perks.</summary>
    public static bool IsLauncherPerk(string perk) => perk.StartsWith(PerkPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether <paramref name="args"/> carries <see cref="Switch"/>.</summary>
    public static bool InArgs(IEnumerable<string> args) => args.Any(a => string.Equals(a, Switch, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether this process restores the launcher: <see cref="EnvironmentVariable"/> is 1 (set by <see cref="Restore"/> for the switch).</summary>
    public static bool Restored => Environment.GetEnvironmentVariable(EnvironmentVariable) == "1";

    /// <summary>The switch for this process and the processes it starts (a hosted server, its bots): sets <see cref="EnvironmentVariable"/> to 1.</summary>
    public static void Restore() => Environment.SetEnvironmentVariable(EnvironmentVariable, "1");

    /// <summary><see cref="Restore"/> when <paramref name="args"/> carries <see cref="Switch"/> (the client's and the server's start); returns <see cref="Restored"/>.</summary>
    public static bool ApplyArgs(IEnumerable<string> args)
    {
        if (InArgs(args)) Restore();
        return Restored;
    }

    /// <summary>Whether some class of <paramref name="c"/> offers the launcher as a primary (false with the launcher off).</summary>
    public static bool Offered(SimConfig c) =>
        c.Classes.Any(k => k.PrimaryChoices.Any(i => i >= 0 && i < c.Weapons.Count && IsLauncher(c.Weapons[i].Name))
            || (k.Primary >= 0 && k.Primary < c.Weapons.Count && IsLauncher(c.Weapons[k.Primary].Name)));

    /// <summary>
    /// Whether <paramref name="c"/> is a match config with the launcher off: its weapon table has the launcher and no class offers it. False for a config without the weapon at all
    /// (a config-free listing such as the bot looks' check, a test config), so those keep every preset.
    /// </summary>
    public static bool Hidden(SimConfig c) => c.Weapons.Any(w => IsLauncher(w.Name)) && !Offered(c);

    /// <summary>
    /// The config of a match: <paramref name="c"/> itself when <paramref name="restored"/>, else every class without the launcher in its primary list (the second primary's list is
    /// the same list) and without the launcher's perks in its perk list; a class whose default primary or default perk were the launcher's (none in the data) gets its first remaining
    /// choice, or none. A config with nothing to remove is returned as it is.
    /// </summary>
    public static SimConfig Apply(SimConfig c, bool restored)
    {
        if (restored) return c;
        bool Gun(int i) => i >= 0 && i < c.Weapons.Count && IsLauncher(c.Weapons[i].Name);
        bool Perk(int i) => i >= 0 && i < c.Perks.Count && IsLauncherPerk(c.Perks[i].Name);
        bool changed = false;
        var classes = c.Classes.Select(k =>
        {
            if (!k.PrimaryChoices.Any(Gun) && !Gun(k.Primary) && !k.PerkChoices.Any(Perk) && !Perk(k.DefaultPerk)) return k;
            changed = true;
            var primaries = k.PrimaryChoices.Where(i => !Gun(i)).ToList();
            var perks = k.PerkChoices.Where(i => !Perk(i)).ToList();
            return k with
            {
                Primary = Gun(k.Primary) ? (primaries.Count > 0 ? primaries[0] : -1) : k.Primary,
                PrimaryChoices = primaries,
                PerkChoices = perks,
                DefaultPerk = Perk(k.DefaultPerk) ? (perks.Count > 0 ? perks[0] : -1) : k.DefaultPerk,
            };
        }).ToList();
        return changed ? c with { Classes = classes } : c;
    }
}
