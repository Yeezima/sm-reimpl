namespace SmSim;

/// <summary>
/// tuning-panel M3d (plan m3-architect.md section 2 "M3d"): the Damage rules tab. Global rows over fields the config already has: the blind grenade's facing half-angle (the owner's deliberate
/// change of 2026-10-28; 180 restores the original's distance-only rule), the light-melee flinch (sim/light-melee-flinch, ours), and the projectile rules the files do not give (owner grace,
/// restitution, most projectiles; ours). Plus a read-only mirror of the host rule Friendly fire (edited in host rules). Ranges are ours (generous editing bounds, not balance limits).
/// <para>Wire limit: the flinch's ticks left are a u8 in the own record (<see cref="Spread.MaxFlinchTicks"/>), so the flinch's length carries a relation against the tick rate.</para>
/// </summary>
public sealed partial class TuneCatalog
{
    /// <summary>The first id of this family's rows (ids 1200..1299).</summary>
    public const ushort DamageRulesFirstId = 1200;

    static TuneRow Damage(ushort id, string field, string label, string unit, float min, float max, TuneTiming timing, Func<SimConfig, float> get, Func<SimConfig, float, SimConfig> set) =>
        new(id, "damage/" + field, TuneTab.DamageRules, label, unit, min, max, 0f, timing) { Get = (c, _, _) => get(c), Set = (c, _, _, v) => set(c, v) };

    /// <summary>This family's rows (ids 1200..1299).</summary>
    internal static IEnumerable<TuneRow> DamageRuleRows()
    {
        // the blind grenade and the light-melee flinch (ids 1200..1209)
        yield return Damage(1200, "blind_view_half_angle", "Blind grenade: blinds within", "deg of the view", 0f, 180f, TuneTiming.Live, c => c.BlindViewHalfAngle, (c, v) => c with { BlindViewHalfAngle = v }) with
        {
            Note = "the angle between the view and the blast; 180: every direction (the original's distance-only rule)",
        };
        yield return Damage(1201, "flinch_degrees", "Light melee flinch: extra scatter", "deg", 0f, 90f, TuneTiming.Live, c => c.MeleeFlinchDegrees, (c, v) => c with { MeleeFlinchDegrees = v }) with
        {
            Note = "on a shot fired while flinching, falling to 0 over the flinch; 0: no flinch",
        };
        yield return Damage(1202, "flinch_seconds", "Light melee flinch: lasts", "s", 0f, 60f, TuneTiming.Live, c => c.MeleeFlinchSeconds, (c, v) => c with { MeleeFlinchSeconds = v }) with
        {
            Relation = (c, _, _) => !(c.MeleeFlinchSeconds > 0f) || MathF.Ceiling(c.MeleeFlinchSeconds / c.TickSeconds - 1e-3f) <= Spread.MaxFlinchTicks,
            RelationNote = $"at most {Spread.MaxFlinchTicks} ticks (a u8 in the own record)",
        };
        // projectiles (ids 1210..1219)
        yield return Damage(1210, "projectile_owner_grace", "Projectile: cannot hit its owner for", "s after launch", 0f, 10f, TuneTiming.Live, c => c.ProjectileOwnerGrace, (c, v) => c with { ProjectileOwnerGrace = v }) with
        {
            Note = "a projectile with its own collision delay keeps that",
        };
        yield return Damage(1211, "projectile_restitution", "Projectile: bounce keeps", "x the speed", 0f, 1f, TuneTiming.Live, c => c.ProjectileRestitution, (c, v) => c with { ProjectileRestitution = v });
        yield return Damage(1212, "projectile_max", "Projectile: most in the world", "projectiles", 1f, World.MaxProjectilesLimit, TuneTiming.Live, c => c.MaxProjectiles, (c, v) => c with { MaxProjectiles = (int)v }) with
        {
            Whole = true, Note = "launching one more detonates the oldest (from the next launch)",
        };
        // host rules (ids 1220..1229)
        yield return Mirror(1220, "friendly_fire", RuleId.FriendlyFire, "Friendly fire", "0 off, 1 on, 2 reflect", c => c.Rules[RuleId.FriendlyFire]) with
        {
            Key = "damage/friendly_fire", Tab = TuneTab.DamageRules,
        };
    }
}
