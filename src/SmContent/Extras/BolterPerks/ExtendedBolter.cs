using SmSim;

namespace SmContent.Extras.BolterPerks;

/// <summary>
/// The Extended profile's standard bolter (batch 4, lead 47, 2026-12-05; <b>deliberate change</b>, Classic PvP Extended only). The owner, verbatim: "1x like the bolter but make the bolter
/// more accurate with sustained fire and penetrate armor better (basically apply both perks to the bolter by default. Make the muzzle flash the same". His card answers: standard bolters only (the
/// two-handed bolter and its gold twin, both races; the True Grit pistol-slot bolter keeps its rules), Kraken Bolts' "armour + pierce only", both perks hidden, Extended only.
/// <list type="bullet">
/// <item><see cref="Applies"/>: the Extended profile (every flag of <see cref="ContentExtrasInfo.All"/>; the weather bit, which is never hashed nor part of the join check, may be on or off), as the
/// extended-only presentation changes gate. Faithful, Musou Mode, Warfront and a partial <c>--content</c> list keep the data's bolter and both perks. A build without added content compiles none of this.</item>
/// <item><see cref="WithBolter"/>: each standard bolter's default entry takes Bolter Targeter's scatter sets (its <c>mp_perk_weap_bolter_accuracy</c> variant's <see cref="WeaponSpec.Spread"/>, in full)
/// and Kraken Bolts' penetration (its <c>mp_perk_weap_bolter_kraken_rounds</c> entry of <see cref="WeaponSpec.PerkPierces"/>: 2 points), and keeps its own damage (the owner's 25.4, applied before),
/// cooldown, clip, shield multipliers and everything else; the Kraken variant's 0.155 s cooldown and x0.8 armour multipliers are not taken. Every perk variant and perk pierce that needs either
/// upgrade string is dropped (nobody can hold the perks here). Kraken's <c>armourshield_breaker</c> has no simulated meaning in this engine (a hit-scan shot carries no breaker field;
/// <c>DamageSpec.ShieldBreaker</c> is "meaning not established"), so the penetration is what "penetrate armor better" changes in play.</item>
/// <item>Both perks leave every class's perk list (<see cref="ClassLoadout.PerkChoices"/>; <see cref="SimConfig.Perks"/> keeps them, so indices stay): the server's loadout check then gives a saved
/// pick of one the class default (slot 1) or none (slot 2), a Join resolving by name finds neither, and no bot preset that names one resolves legally (<c>BotLoadouts.LegalFor</c>).
/// The customizer's lists: <see cref="Catalog"/>.</item>
/// </list>
/// Restore switch: <see cref="GameplayTuning.OldBolterPerksVariable"/> = 1 (the server's and the client's <c>--old-bolter-perks</c> set it before the match tuning loads; both sides need it, the
/// weapons and class lists are in the config hash).
/// </summary>
public static class ExtendedBolter
{
    /// <summary>The note prefix of the load (the server's and the client's startup log).</summary>
    public const string Who = "extended bolter";

    /// <summary>Bolter Targeter's perk file and upgrade string.</summary>
    public const string Targeter = "mp_perk_weap_bolter_accuracy";

    /// <summary>Kraken Bolts' perk file and upgrade string.</summary>
    public const string Kraken = "mp_perk_weap_bolter_kraken_rounds";

    /// <summary>The standard bolters: both races and the gold (Relic) twins. Not the True Grit pistol-slot bolters (<c>*_mp_pistol_bolter</c>, <c>*_gold</c>).</summary>
    public static readonly IReadOnlyList<string> Bolters = ["sm_mp_ranged_bolter", "sm_mp_ranged_bolter_gold", "csm_mp_ranged_bolter", "csm_mp_ranged_bolter_gold"];

    /// <summary>Whether <paramref name="weapon"/> is one of the <see cref="Bolters"/>.</summary>
    public static bool IsStandardBolter(string weapon) => Bolters.Any(b => b.Equals(weapon, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether perk file (or upgrade string) <paramref name="perk"/> is one of the two built-in perks.</summary>
    public static bool IsBuiltIn(string perk) => perk.Equals(Targeter, StringComparison.OrdinalIgnoreCase) || perk.Equals(Kraken, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a match or a customizer page of <paramref name="extras"/> has the Extended bolter: the Extended profile, the weather bit either way.</summary>
    public static bool Applies(ContentExtras extras) => (extras & ~ContentExtras.Weather) == (ContentExtras.All & ~ContentExtras.Weather);

    /// <summary>The match config with the Extended bolter (<see cref="WithBolter"/>) and without the two perks in any class's list (<see cref="WithoutPerks"/>).</summary>
    public static SimConfig Apply(SimConfig config, List<string> notes)
    {
        var result = WithoutPerks(WithBolter(config, notes));
        notes.Add($"{Who}: the standard bolters carry Bolter Targeter's scatter and Kraken Bolts' penetration; both perks hidden (Extended, owner 2026-12-05; --old-bolter-perks restores)");
        return result;
    }

    /// <summary>
    /// The weapons with each standard bolter changed as the type's summary says; a bolter without a Targeter variant keeps its scatter, one without a Kraken entry its penetration (a note each).
    /// The other weapons (the True Grit bolters included) are the same objects.
    /// </summary>
    public static SimConfig WithBolter(SimConfig config, List<string> notes)
    {
        bool any = false;
        var weapons = config.Weapons.Select(w =>
        {
            if (!IsStandardBolter(w.Name)) return w;
            any = true;
            return Built(w, notes);
        }).ToList();
        if (!any) { notes.Add($"{Who}: no standard bolter in the config; nothing changed"); return config; }
        return config with { Weapons = weapons };
    }

    /// <summary>One standard bolter with both perks built in (see <see cref="WithBolter"/>).</summary>
    public static WeaponSpec Built(WeaponSpec w, List<string> notes)
    {
        var targeter = w.Variants.FirstOrDefault(v => v.Upgrades.Count == 1 && v.Upgrades[0].Equals(Targeter, StringComparison.OrdinalIgnoreCase));
        var kraken = w.PerkPierces.FirstOrDefault(p => p.Upgrade.Equals(Kraken, StringComparison.OrdinalIgnoreCase));
        if (targeter is null) notes.Add($"{Who}: {w.Name} has no Bolter Targeter variant; its scatter stays");
        if (kraken is null) notes.Add($"{Who}: {w.Name} has no Kraken Bolts penetration entry; its penetration stays");
        return w with
        {
            Spread = targeter?.Spec.Spread ?? w.Spread,
            Pierce = kraken?.Spec ?? w.Pierce,
            PerkPierces = w.PerkPierces.Where(p => !IsBuiltIn(p.Upgrade)).ToList(),
            Variants = w.Variants.Where(v => !v.Upgrades.Any(IsBuiltIn)).ToList(),
        };
    }

    /// <summary>The config with the two perks out of every class's perk list (the perks themselves stay in <see cref="SimConfig.Perks"/>, so every index is unchanged).</summary>
    public static SimConfig WithoutPerks(SimConfig config)
    {
        var hidden = new HashSet<int>();
        for (int i = 0; i < config.Perks.Count; i++) if (IsBuiltIn(config.Perks[i].Name)) hidden.Add(i);
        if (hidden.Count == 0) return config;
        return config with
        {
            Classes = config.Classes.Select(c => c.PerkChoices.Any(hidden.Contains) ? c with { PerkChoices = c.PerkChoices.Where(i => !hidden.Contains(i)).ToArray() } : c).ToList(),
        };
    }

    /// <summary>The customizer's catalogue for the Extended profile: both perks gone from every class's list (<see cref="PerkCatalog.WithoutPerks"/>).</summary>
    public static PerkCatalog Catalog(PerkCatalog catalog) => catalog.WithoutPerks(IsBuiltIn);
}
