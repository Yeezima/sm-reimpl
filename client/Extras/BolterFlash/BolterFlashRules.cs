using System;
using SmSim;

namespace SmClient.Extras.BolterFlash;

/// <summary>
/// b4-bolter-flash (owner, 2026-12-05: "remove the blue light reflection from stalker bolter shots and make it a yellow muzzle flash with yellow reflective light. apply this to the bolt pistol,
/// bolter, and heavy bolter as well. the stalker muzzle flash should be 1.15x and the heavy bolter 1.5x"; card answers: Extended + Warfront, scale of the bolter's flash, loyalist only). Client
/// presentation only: nothing simulated, nothing on the wire, no config-hash change. Engine-free so the rules have unit tests (<c>BolterFlashRulesTests</c>).
/// <list type="bullet">
/// <item>Which shots: a loyalist (<c>sm_</c>) wargear whose fire effect is one of the four loyalist bolt muzzle flashes of the data (<see cref="Factor"/>): <c>bolter_muzzle</c> (the bolter, the Relic
/// Bolter, True Grit's pistol-slot bolters), <c>bolt_pistol_muzzle</c> (the bolt pistols), <c>stalker_pattern_bolter_muzzle</c> (the Stalker Bolter, whose data light is the cyan (192, 255, 251) the owner
/// calls the blue reflection) and <c>heavy_bolter_muzzle</c> (the heavy bolter). The Chaos files play their own <c>chaos_*</c> flashes and a <c>csm_</c> wargear is never changed; the storm bolter is not named
/// and keeps its own.</item>
/// <item>What: one flash for all four, the bolter's own data effect <c>bolter_muzzle</c> (<see cref="Effect"/>; its light is already warm), at <see cref="Factor"/> times the bolter's play scale (the data's
/// x0.8): bolter and bolt pistol 1, Stalker 1.15, heavy bolter 1.5. Its sprites and its light are recoloured to <see cref="Colour"/> (the Warfront duel's hot bolter yellow) through the effect player's tint.
/// The light's reach is the effect's (6 m) times the play scale, so it grows with the flash (bolter and pistol 4.8 m, Stalker 5.52 m, heavy bolter 7.2 m); its brightness is the data's, unchanged.</item>
/// <item>Where: <see cref="On"/>: Classic PvP Extended (exactly <see cref="ContentExtrasInfo.All"/>, the weather bit either way) and Warfront; not the faithful game, Musou Mode or a hand-made flag list.
/// <c>--old-bolter-flash</c> (<see cref="RestoreFlag"/>) restores the data's flashes everywhere.</item>
/// </list>
/// </summary>
public static class BolterFlashRules
{
    /// <summary>The client flag that restores the data's four flashes (look aid).</summary>
    public const string RestoreFlag = "old-bolter-flash";

    /// <summary>The one flash all four play: the bolter's own data effect.</summary>
    public const string Effect = "bolter_muzzle";

    /// <summary>The wargear whose play of <see cref="Effect"/> sets the base size (the bolter).</summary>
    public const string BaseWargear = "sm_mp_ranged_bolter";

    /// <summary>The bolter's play scale of <see cref="Effect"/> in the data (<c>sm_mp_ranged_bolter</c>, x0.8), used when the catalogue's own cannot be read.</summary>
    public const float BaseScale = 0.8f;

    /// <summary>The flash's and its light's colour (0..1 RGB; ours, the hot bolter yellow of <c>ChaosDuelLook.MuzzleColour</c>).</summary>
    public static readonly (float R, float G, float B) Colour = (1.0f, 0.78f, 0.32f);

    /// <summary>The owner's sizes against the bolter's flash.</summary>
    public const float BolterFactor = 1f, BoltPistolFactor = 1f, StalkerFactor = 1.15f, HeavyBolterFactor = 1.5f;

    /// <summary>The reach of <see cref="Effect"/>'s light at play scale 1 (its data <c>AttenEnd</c>, 6 m).</summary>
    public const float EffectLightReach = 6f;

    /// <summary>
    /// Whether the yellow flash is on for a match's content flags: Classic PvP Extended (exactly every flag of <see cref="ContentExtrasInfo.All"/>; the weather bit, which is not part of the join check,
    /// either way) or Warfront.
    /// </summary>
    public static bool On(ContentExtras extras) =>
        (extras & ~ContentExtras.Weather) == (ContentExtras.All & ~ContentExtras.Weather) || extras.HasFlag(ContentExtras.Warfront);

    /// <summary>
    /// The factor against the bolter's flash for a fire effect <paramref name="effect"/> of <paramref name="wargear"/>, or null: the play is left as the data names it (a Chaos file, another
    /// weapon, another effect of the shot such as the shell casing).
    /// </summary>
    public static float? Factor(string? wargear, string? effect)
    {
        if (wargear is null || effect is null || !wargear.StartsWith("sm_", StringComparison.OrdinalIgnoreCase)) return null;
        return effect.ToLowerInvariant() switch
        {
            "bolter_muzzle" => BolterFactor,
            "bolt_pistol_muzzle" => BoltPistolFactor,
            "stalker_pattern_bolter_muzzle" => StalkerFactor,
            "heavy_bolter_muzzle" => HeavyBolterFactor,
            _ => null,
        };
    }

    /// <summary>The play scale of <see cref="Effect"/> for a factor: the bolter's play scale (<paramref name="baseScale"/>, finite and above 0, else <see cref="BaseScale"/>) times it.</summary>
    public static float Scale(float factor, float baseScale) => (float.IsFinite(baseScale) && baseScale > 0f ? baseScale : BaseScale) * factor;
}
