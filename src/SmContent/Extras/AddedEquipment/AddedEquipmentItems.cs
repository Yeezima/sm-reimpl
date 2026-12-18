using SmSim;
using SmSim.Extras.AddedEquipment;

namespace SmContent.Extras.AddedEquipment;

/// <summary>
/// The added equipment's item definitions (stims-1213 T2; docs/added-content.md section 21): synthetic <see cref="ThrownSpec"/>s built at the match load from the install's own items (no
/// original bytes, only the config's values), appended to <see cref="SimConfig.Thrown"/> and to the end of every Space Marine and Chaos class's equipment list (frag, blind grenade, stims,
/// then smoke, stealth, overshield); the Ork Boy's list is unchanged. Reached from <c>GameplayTuning.ExtrasLoad</c> under <see cref="AddedEquipmentRules.On"/> only (after the longer stims,
/// before executions), so the faithful, Musou and Warfront configs are byte for byte as before.
/// <list type="bullet">
/// <item>Smoke grenade (<see cref="AddedEquipmentRules.SmokeName"/>): the Space Marine frag's item (count, starting count, cooldown, its projectile's flight, bounce, fuse and blueprint, so the
/// client draws the frag's model) with no blast and no detonation damage; Favor of the Armory's counts kept, Master-Crafted Wargear's blueprint swap dropped. Drops refill it as the frag.</item>
/// <item>Stealth field (<see cref="AddedEquipmentRules.StealthName"/>): a self-use item, 1 carried, 1 at spawn, cooldown <see cref="AddedEquipmentRules.StealthCooldown"/> s, no drop refill.</item>
/// <item>Overshield (<see cref="AddedEquipmentRules.OvershieldName"/>): a self-use item, 1 carried, 1 at spawn (one per life: only a respawn refills it), cooldown
/// <see cref="AddedEquipmentRules.OvershieldCooldown"/> s, no drop refill.</item>
/// </list>
/// The self-use items borrow the combat stim's use (its release, end and clip); without a stim in the config, <see cref="AddedEquipmentRules.FallbackRelease"/> and
/// <see cref="AddedEquipmentRules.FallbackDuration"/> with no clip. What each item does is its own task's (<c>SmSim/Extras/AddedEquipment/Smoke|Stealth|Overshield</c>).
/// </summary>
public static class AddedEquipmentItems
{
    /// <summary>The note prefix of the load.</summary>
    public const string Who = "added equipment";

    /// <summary>The Space Marine frag the smoke grenade copies.</summary>
    public const string FragFile = "sm_mp_eq_frag_grenade";

    /// <summary>
    /// The config with the three items appended (each only once: a config that has one already keeps it) and offered to every Space Marine and Chaos class; without the frag no smoke grenade
    /// (a note), the other two always.
    /// </summary>
    public static SimConfig Append(SimConfig config, List<string>? notes)
    {
        if (AddedEquipmentRules.Names.Any(n => AddedEquipmentRules.IndexOf(config, n) >= 0)) { notes?.Add($"{Who}: already in the config; nothing appended"); return config; }
        var thrown = config.Thrown.ToList();
        int frag = thrown.FindIndex(t => t.Name.Equals(FragFile, StringComparison.OrdinalIgnoreCase));
        var stim = thrown.FirstOrDefault(t => t.Stim is not null)?.Stim;
        var use = stim is not null
            ? new SelfUseSpec(stim.UseRelease, stim.UseDuration, stim.Animation)
            : new SelfUseSpec(AddedEquipmentRules.FallbackRelease, AddedEquipmentRules.FallbackDuration, "");
        var added = new List<ThrownSpec>();
        if (frag >= 0) added.Add(Smoke(thrown[frag]));
        else notes?.Add($"{Who}: {FragFile} not in the config; no smoke grenade");
        added.Add(Stealth(use));
        added.Add(Overshield(use));
        int first = thrown.Count;
        thrown.AddRange(added);
        int[] indices = [.. Enumerable.Range(first, added.Count)];
        var classes = config.Classes.Select(c => c.Side is Team.SpaceMarines or Team.Chaos && c.EquipmentChoices.Count + indices.Length <= GameplayTuning.MaxIndexed
            ? c with { EquipmentChoices = [.. c.EquipmentChoices, .. indices] }
            : c).ToList();
        var pickups = config.Pickups is { } p ? p with { Types = [.. p.Types.Select(t => t with { ThrownAmounts = Amounts(t, thrown.Count, frag, frag >= 0 ? first : -1) })] } : null;
        notes?.Add($"{Who}: {string.Join(", ", added.Select(t => t.Name))} appended to every Space Marine and Chaos class's equipment (Classic Extended, owner 2026-12-13; behaviour follows in later tasks)");
        return config with { Thrown = thrown, Classes = classes, Pickups = pickups };
    }

    /// <summary>The smoke grenade from <paramref name="frag"/>: its flight, no blast or damage; its count variants (Favor of the Armory) kept, the blueprint swap dropped.</summary>
    public static ThrownSpec Smoke(ThrownSpec frag)
    {
        var projectile = frag.Projectile with { Splash = null, ExtraSplashes = [], DetonateDamage = null };
        var smoke = new ThrownSpec(AddedEquipmentRules.SmokeName, frag.Count, frag.InitialCount, frag.Cooldown, frag.MaxRange, projectile);
        var variants = frag.Variants
            .Where(v => v.Spec.Count != frag.Count || v.Spec.InitialCount != frag.InitialCount)
            .Select(v => v with { Spec = smoke with { Count = v.Spec.Count, InitialCount = v.Spec.InitialCount } })
            .ToList();
        return smoke with { Variants = variants };
    }

    /// <summary>The stealth field: a self-use item, 1 carried and at spawn, cooldown <see cref="AddedEquipmentRules.StealthCooldown"/>.</summary>
    public static ThrownSpec Stealth(SelfUseSpec use) =>
        new(AddedEquipmentRules.StealthName, 1, 1, AddedEquipmentRules.StealthCooldown, 0f, ThrownSpec.NoProjectile) { SelfUse = use };

    /// <summary>The overshield: a self-use item, 1 carried and at spawn, cooldown <see cref="AddedEquipmentRules.OvershieldCooldown"/>.</summary>
    public static ThrownSpec Overshield(SelfUseSpec use) =>
        new(AddedEquipmentRules.OvershieldName, 1, 1, AddedEquipmentRules.OvershieldCooldown, 0f, ThrownSpec.NoProjectile) { SelfUse = use };

    /// <summary>A pickup type's thrown amounts for <paramref name="count"/> items: as before, the smoke grenade at <paramref name="smoke"/> (-1: none) given the frag's, the rest 0.</summary>
    static int[] Amounts(PickupType type, int count, int frag, int smoke)
    {
        var amounts = new int[Math.Max(count, type.ThrownAmounts.Count)];
        for (int i = 0; i < type.ThrownAmounts.Count; i++) amounts[i] = type.ThrownAmounts[i];
        if (smoke >= 0 && frag >= 0) amounts[smoke] = type.ThrownAmount(frag);
        return amounts;
    }
}
