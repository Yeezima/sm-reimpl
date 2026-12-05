using SmSim;

namespace SmContent.Extras.BolterPerks;

/// <summary>
/// The Extended profile's standard bolter (batch 4, lead 47, 2026-12-05; <b>deliberate change</b>, Classic PvP Extended only). The owner, verbatim: "1x like the bolter but make the bolter
/// more accurate with sustained fire and penetrate armor better (basically apply both perks to the bolter by default. Make the muzzle flash the same". Round 2 (2026-12-05): "Pierce + 20% vs
/// armour"; "We are adjusting kraken and targeter to have additional affects - previous questions in this card. Account for that and leave the perks as is. We are not hiding them anymore but
/// changing them"; "True grit should not have the effects of bolter targeter and kraken built in, only the damage bonus we implemented long ago. But stack again yes for the tactical bolters."
/// <list type="bullet">
/// <item><see cref="Applies"/>: the Extended profile (every flag of <see cref="ContentExtrasInfo.All"/>; the weather bit, never hashed nor part of the join check, either way). Faithful, Musou
/// Mode, Warfront and a partial <c>--content</c> list keep the data's bolter. A build without added content compiles none of this.</item>
/// <item>Built in (<see cref="Built"/>), the four standard bolters only (not the True Grit pistol-slot bolters): Bolter Targeter's scatter sets, Kraken Bolts' penetration (its points, costs and
/// exit cone through props) and the armour-shield multipliers x<see cref="ShieldFactor"/>; the damage (the owner's 25.4), cooldown, clip and health multipliers stay.</item>
/// <item>With Bolter Targeter equipped: the scatter tightens by a softened second step (<see cref="StepAgain"/>: each scatter value the Targeter changes is multiplied by its own Targeter / data
/// ratio to the power <see cref="StepShare"/> once more). With Kraken Bolts equipped: one more player pierced (<see cref="Deeper"/>: points + the body cost, 2 -> 3) and the armour-shield
/// multipliers x<see cref="KrakenShieldFactor"/> in all, never below the data's Kraken variant's (round 3: "At least the original (Recommended)"). Both equipped: both. The perks keep the bolter's own cooldown and damage (not the data's Kraken 0.155 s, 23.2 or x0.8). The perks stay in every class's list and their
/// positions are the data's.</item>
/// <item>Kraken's <c>armourshield_breaker</c> stays unread (no simulated meaning in this engine).</item>
/// </list>
/// Restore switch: <see cref="SimConfig.OldBolterPerks"/> (the server's and the client's <c>--old-bolter-perks</c>, given to <c>GameplayTuning.LoadForMatch</c>): the data's bolter and perks.
/// </summary>
public static class ExtendedBolter
{
    /// <summary>The note prefix of the load (the server's and the client's startup log).</summary>
    public const string Who = "extended bolter";

    /// <summary>Bolter Targeter's perk file and upgrade string.</summary>
    public const string Targeter = "mp_perk_weap_bolter_accuracy";

    /// <summary>Kraken Bolts' perk file and upgrade string.</summary>
    public const string Kraken = "mp_perk_weap_bolter_kraken_rounds";

    /// <summary>The built-in bolter's armour-shield damage factor: +20 % (owner 2026-12-05 "Pierce + 20% vs armour"; the value is ours, an estimate).</summary>
    public const float ShieldFactor = 1.2f;

    /// <summary>With Kraken Bolts equipped: +40 % in all (owner 2026-12-05 "another +20% vs armour (+40% total)"; ours, an estimate).</summary>
    public const float KrakenShieldFactor = 1.4f;

    /// <summary>
    /// How much of the second step <see cref="StepAgain"/> takes, as a power of its ratio (owner 2026-12-05, round 3, "Soften it (Recommended)": "The second step goes halfway instead of fully:
    /// about 0.2° average, clearly tighter than the built-in bolter but not a laser"). 0.2, ours: the geometric half (0.5) measures 0.057° average on the install's 4 s hip probe, a laser (the
    /// per-shot climb falls below what decays between rounds, so the bloom never builds); 0.2 measures 0.196° (60 ticks 0.141, 240 ticks 0.175), the card's "about 0.2°".
    /// </summary>
    public const float StepShare = 0.2f;

    /// <summary>The bounds of one step's ratio in <see cref="StepAgain"/> (ours: a value never shrinks below a quarter or grows above four times in the second step).</summary>
    public const float MinRatio = 0.25f, MaxRatio = 4f;

    /// <summary>The standard bolters: both races and the gold (Relic) twins. Not the True Grit pistol-slot bolters (<c>*_mp_pistol_bolter</c>, <c>*_gold</c>).</summary>
    public static readonly IReadOnlyList<string> Bolters = ["sm_mp_ranged_bolter", "sm_mp_ranged_bolter_gold", "csm_mp_ranged_bolter", "csm_mp_ranged_bolter_gold"];

    /// <summary>Whether <paramref name="weapon"/> is one of the <see cref="Bolters"/>.</summary>
    public static bool IsStandardBolter(string weapon) => Bolters.Any(b => b.Equals(weapon, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether perk file (or upgrade string) <paramref name="perk"/> is one of the two bolter perks.</summary>
    public static bool IsBolterPerk(string perk) => perk.Equals(Targeter, StringComparison.OrdinalIgnoreCase) || perk.Equals(Kraken, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a match of <paramref name="extras"/> has the Extended bolter: the Extended profile, the weather bit either way.</summary>
    public static bool Applies(ContentExtras extras) => (extras & ~ContentExtras.Weather) == (ContentExtras.All & ~ContentExtras.Weather);

    /// <summary>The match config with the Extended bolter on every standard bolter (<see cref="Built"/>); the class lists are untouched.</summary>
    public static SimConfig Apply(SimConfig config, List<string> notes)
    {
        bool any = false;
        var weapons = config.Weapons.Select(w =>
        {
            if (!IsStandardBolter(w.Name)) return w;
            any = true;
            return Built(w, notes);
        }).ToList();
        if (!any) { notes.Add($"{Who}: no standard bolter in the config; nothing changed"); return config; }
        notes.Add($"{Who}: the standard bolters carry Bolter Targeter's scatter, Kraken Bolts' penetration and x{ShieldFactor} vs armour; the perks add a softened second step, one more player and x{KrakenShieldFactor} in all (at least the data's Kraken) (Extended, owner 2026-12-05; --old-bolter-perks restores)");
        return config with { Weapons = weapons };
    }

    /// <summary>
    /// One standard bolter as the type's summary says: the default entry with the built-ins; variants for Targeter, Kraken and both (each with the built-ins and the perk's extra, at the default
    /// entry's cooldown and damage), replacing the data's variants that need either string; any other variant with the built-ins too; one perk pierce for Kraken (one more player). A bolter
    /// without a Targeter variant keeps its scatter, one without a Kraken entry its penetration (a note each).
    /// </summary>
    public static WeaponSpec Built(WeaponSpec w, List<string> notes)
    {
        var targeter = w.Variants.FirstOrDefault(v => v.Upgrades.Count == 1 && v.Upgrades[0].Equals(Targeter, StringComparison.OrdinalIgnoreCase));
        var dataKraken = w.Variants.FirstOrDefault(v => v.Upgrades.Count == 1 && v.Upgrades[0].Equals(Kraken, StringComparison.OrdinalIgnoreCase))?.Spec;
        var krakenPierce = w.PerkPierces.FirstOrDefault(p => p.Upgrade.Equals(Kraken, StringComparison.OrdinalIgnoreCase))?.Spec;
        if (targeter is null) notes.Add($"{Who}: {w.Name} has no Bolter Targeter variant; its scatter stays");
        if (krakenPierce is null) notes.Add($"{Who}: {w.Name} has no Kraken Bolts penetration entry; its penetration stays");

        var builtSpread = targeter?.Spec.Spread ?? w.Spread;
        var stepSpread = targeter is null ? w.Spread : StepAgain(w.Spread, targeter.Spec.Spread);
        var builtPierce = krakenPierce ?? w.Pierce;
        var deeper = krakenPierce is null ? null : Deeper(krakenPierce);
        var perkPierces = w.PerkPierces.Where(p => !IsBolterPerk(p.Upgrade)).ToList();
        if (deeper is not null) perkPierces.Insert(0, new UpgradePierce(Kraken, deeper));

        WeaponSpec With(WeaponSpec s, SpreadSpec? spread, float shield) => s with
        {
            Spread = spread, Pierce = builtPierce, PerkPierces = perkPierces, Variants = [],
            ShieldHeadMultiplier = s.ShieldHeadMultiplier * shield, ShieldBodyMultiplier = s.ShieldBodyMultiplier * shield,
        };
        // Kraken equipped: x1.4 in all, never below the data's own Kraken multipliers (owner 2026-12-05, round 3, "At least the original (Recommended)").
        WeaponSpec WithKraken(SpreadSpec? spread)
        {
            var k = With(w, spread, KrakenShieldFactor);
            return dataKraken is null ? k : k with
            {
                ShieldHeadMultiplier = MathF.Max(k.ShieldHeadMultiplier, dataKraken.ShieldHeadMultiplier),
                ShieldBodyMultiplier = MathF.Max(k.ShieldBodyMultiplier, dataKraken.ShieldBodyMultiplier),
            };
        }
        var variants = new List<UpgradeVariant<WeaponSpec>>();
        // A data variant that names a bolter perk together with another perk (none on the install) is dropped with the bolter-perk variants and not rebuilt (review N4, latent):
        // a holder of both gets the bolter-perk variant here, without the other perk's change. Another perk's variant (none on the install): the pierce and armour built-ins on it too; its own spread stays when it has one of its own (review N4), else the built-in's.
        foreach (var v in w.Variants.Where(v => !v.Upgrades.Any(IsBolterPerk)))
            variants.Add(v with { Spec = With(v.Spec, SameSpread(v.Spec.Spread, w.Spread) ? builtSpread : v.Spec.Spread, ShieldFactor) });
        // Kraken's variant whenever the data has Kraken at all (a variant or a pierce entry; review N4: a Kraken variant without a pierce entry keeps its armour rule).
        bool kraken = krakenPierce is not null || dataKraken is not null;
        if (targeter is not null) variants.Add(new([Targeter], With(w, stepSpread, ShieldFactor)));
        if (kraken) variants.Add(new([Kraken], WithKraken(builtSpread)));
        if (targeter is not null && kraken) variants.Add(new([Targeter, Kraken], WithKraken(stepSpread)));
        return With(w, builtSpread, ShieldFactor) with { Variants = variants };
    }

    /// <summary>Whether two spreads hold the same sets (value records): a variant that does not change the scatter carries the base's.</summary>
    static bool SameSpread(SpreadSpec? a, SpreadSpec? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null || a.Stages.Count != b.Stages.Count) return false;
        static bool Same(SpreadStances? x, SpreadStances? y) => ReferenceEquals(x, y) || x is not null && y is not null && x.Sets.SequenceEqual(y.Sets);
        return Same(a.Basic, b.Basic) && a.Stages.Zip(b.Stages).All(p => Same(p.First, p.Second));
    }

    /// <summary>
    /// "Spread tightens by the same step again", softened (round 3): for every set of <paramref name="perk"/> (hip and aim, each movement; the basic shot and each stage), each scatter value that
    /// differs from <paramref name="data"/>'s set at the same place (initial angles, per-shot increase, maxima, decay per second, decay delay) becomes perk x (perk / data)^<see cref="StepShare"/>,
    /// the ratio clamped to [<see cref="MinRatio"/>, <see cref="MaxRatio"/>] first; a value the perk leaves alone, or whose data value is 0, stays. Each maximum is kept at least its initial angle. The handling sets
    /// (view kick) stay the perk's. The step is a ratio, not a difference: the Targeter halves the hip initial angle (0.25 -> 0.125), and a second equal difference would reach 0.
    /// </summary>
    public static SpreadSpec? StepAgain(SpreadSpec? data, SpreadSpec? perk)
    {
        if (data is null || perk is null) return perk;
        return new SpreadSpec(Stances(data.Basic, perk.Basic),
            perk.Stages.Select((s, i) => s is null ? null : i < data.Stages.Count && data.Stages[i] is { } d ? Stances(d, s) : s).ToList());
    }

    static SpreadStances Stances(SpreadStances data, SpreadStances perk) =>
        new(perk.Sets.Select((s, i) => s is null || i >= data.Sets.Count || data.Sets[i] is not { } d ? s : s with { Scatter = Scatter(d.Scatter, s.Scatter) }).ToList());

    static ScatterSet Scatter(ScatterSet d, ScatterSet p)
    {
        static float Again(float data, float perk)
        {
            if (data == perk || data <= 0f || perk < 0f) return perk;
            return perk * MathF.Pow(Math.Clamp(perk / data, MinRatio, MaxRatio), StepShare);
        }
        float ih = Again(d.InitialHorizontal, p.InitialHorizontal), iv = Again(d.InitialVertical, p.InitialVertical);
        return new ScatterSet(ih, iv, Again(d.IncreasePerShot, p.IncreasePerShot), MathF.Max(ih, Again(d.MaxHorizontal, p.MaxHorizontal)),
            MathF.Max(iv, Again(d.MaxVertical, p.MaxVertical)), Again(d.DecreasePerSecond, p.DecreasePerSecond), Again(d.DecreaseDelay, p.DecreaseDelay));
    }

    /// <summary>"Pierces one more enemy": the penetration with the points of one more player body added (Kraken's body cost 1: 2 -> 3 points); the costs and the exit cone stay.</summary>
    public static PierceSpec Deeper(PierceSpec p)
    {
        float body = float.IsFinite(p.BodyCost) && p.BodyCost > 0f ? p.BodyCost : 1f;
        return p with { Points = p.Points + body };
    }
}
