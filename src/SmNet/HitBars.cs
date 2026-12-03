using System.Runtime.CompilerServices;
using SmSim;

namespace SmNet;

/// <summary>
/// The maxima a victim's health and shield fractions are scaled by (Ork O5 / O7a): the victim's class body (<see cref="SimConfig.For"/>), never a perk's
/// (others' perks are not on the wire, so the hit report's fractions are against the class body, and a bar must use the same maxima or it reads wrong:
/// <c>Loadouts.Body</c> would apply a remote player's default perk, e.g. Iron Halo's 150 shield). One rule for the hit report and the aimed-enemy bar.
/// </summary>
public static class HitBars
{
    /// <summary>
    /// The body for a victim of <paramref name="playerClass"/> (null: the victim is not known; the config's own), under the match's host rules
    /// (<see cref="RuleSet.ApplyBody"/>: max armour, armour regeneration off), as the simulation's <c>Loadouts.Body</c> applies them, so the bars, the
    /// hit report's fractions and the hit signature's armour book read the armour the server plays (item 5 review M1, 2026-12-03). Perks are still not applied.
    /// The ruled copy is for reading the maxima and regeneration only: never pass it on to <see cref="BodyOf"/> or <c>Loadouts.Body</c> (they would apply the rules a second time).
    /// </summary>
    public static SimConfig BodyOf(SimConfig config, int? playerClass)
    {
        var body = playerClass is { } k ? config.For(k) : config;
        return body.Rules.TouchesBody ? RuledBodies.GetValue(body, Ruled) : body;
    }

    /// <summary>The ruled copy of each class body (one per body copy, so a per-frame read allocates nothing).</summary>
    static readonly ConditionalWeakTable<SimConfig, SimConfig> RuledBodies = new();

    static SimConfig Ruled(SimConfig c)
    {
        var b = c.Rules.ApplyBody(new BodyStats(c.HealthMax, c.HealthRegenDelay, c.HealthRegenRate, c.ShieldMax, c.ShieldRegenDelay, c.ShieldRegenRate, 1f, 1f, 1f));
        return c with { ShieldMax = b.ShieldMax, ShieldRegenRate = b.ShieldRegenRate };
    }

    /// <summary>The health and shield maxima of a victim of <paramref name="playerClass"/>.</summary>
    public static (float Health, float Shield) Maxima(SimConfig config, int? playerClass)
    {
        var body = BodyOf(config, playerClass);
        return (body.HealthMax, body.ShieldMax);
    }
}
