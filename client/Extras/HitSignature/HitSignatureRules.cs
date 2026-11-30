using System;
using SmClient.ImpactRules;
using SmContent;
using SmSim;

namespace SmClient.Extras.HitSignature;

/// <summary>
/// hit-signatures, added content (Classic Extended only; owner 2026-11-30: "Extended only" for the crunch, treatment B built beside A for his pick). Engine-free rules, tested:
/// <list type="bullet">
/// <item><see cref="On"/>: the gate, the Extended profile's blood flag in Classic PvP (the classic-hit-effects precedent; no flag of its own, so no config hash moves).</item>
/// <item><see cref="Crunch"/>: the armour post's crunch (owner: "the armor clang sound actually needs to be more of a crunch"): (a) the original armour impact reshaped (a1 / a2 / a3), (b) an
/// alternative ORIGINAL layer from the install's banks in place of the weapon's armour case (b1 / b2). Every value ours, provisional, for his ear.</item>
/// <item>Treatment B, "readable signature": the contact flash (<see cref="FlashWorldRadius"/>, <see cref="FlashColour"/>, <see cref="FlashAlpha"/>) and the break tick (<see cref="BreakEvent"/>).
/// Not built (lead ruling 2026-11-30): the victim pose hold, the impact duck, the camera micro-kick.</item>
/// </list>
/// </summary>
public static class HitSignatureRules
{
    /// <summary>Classic PvP with the Extended profile's blood (<see cref="ContentExtras.Gore"/>): never Faithful, Musou Mode or Warfront.</summary>
    public static bool On(ContentExtras extras) => PlayerHitFxRules.Classic(extras) && extras.HasFlag(ContentExtras.Gore);

    /// <summary>The crunch until the owner picks (lead ruling 2026-11-30: off, selected by <c>--armour-crunch</c>).</summary>
    public const string DefaultCrunch = "off";
    /// <summary>The visual treatment's default is the core's (<see cref="HitStruckRules.DefaultTreatment"/>).</summary>
    public const string DefaultTreatment = HitStruckRules.DefaultTreatment;

    /// <summary>The crunch variants, in clip order.</summary>
    public static readonly string[] CrunchNames = ["off", "a1", "a2", "a3", "b1", "b2"];

    /// <summary>
    /// One crunch variant: the armour post's shape (added to the impact treatment and the hit mix pass), the alternative original layer (b: posted at the same place) and its level, and
    /// whether the weapon's own armour case still plays (b: false, only its common layers).
    /// </summary>
    public readonly record struct CrunchSet(string Name, VoiceOffset Shape, string? Layer, VoiceOffset LayerOffset, bool OriginalSwitched)
    {
        public bool IsOff => Shape.IsNone && Layer is null && OriginalSwitched;
    }

    /// <summary>
    /// The (b) candidates (T0 audit 2026-11-30, `smtool audio-mix --loudness --surface ceramite_armour` at 10 m: both in In_Game_Default, which every Classic match loads; posted with only their
    /// material case, <c>switched_only</c>): the kick's armour case peaks at -20.2 dB and the bull rush's at -18.6 dB against the bolter's clangs at -23.5 and the chainsword's armour case at
    /// -23.8, so the offsets bring them within 0.5 dB of the case they replace. Ours.
    /// </summary>
    public const string LayerB1 = "play_sm_kick_hit", LayerB2 = "play_sm_bull_rush_smash";
    public const float LayerB1Db = -3.5f, LayerB2Db = -5f;

    /// <summary>A crunch variant by name (<see cref="CrunchNames"/>), null for an unknown name; <paramref name="melee"/>: a melee hit's own pitch for a1.</summary>
    public static CrunchSet? Crunch(string name, bool melee) => name switch
    {
        "off" => new CrunchSet("off", VoiceOffset.None, null, VoiceOffset.None, true),
        "a1" => new CrunchSet("a1", new VoiceOffset(1f, melee ? -200f : -150f, 25f, TailDb: -24f, TailHold: 0.06f, TailFade: 0.10f), null, VoiceOffset.None, true),
        "a2" => new CrunchSet("a2", new VoiceOffset(2f, -350f, 35f, TailDb: -30f, TailHold: 0.04f, TailFade: 0.07f), null, VoiceOffset.None, true),
        "a3" => new CrunchSet("a3", new VoiceOffset(3f, -500f, 30f, TailDb: -24f, TailHold: 0.08f, TailFade: 0.12f), null, VoiceOffset.None, true),
        "b1" => new CrunchSet("b1", VoiceOffset.None, LayerB1, new VoiceOffset(LayerB1Db), false),
        "b2" => new CrunchSet("b2", VoiceOffset.None, LayerB2, new VoiceOffset(LayerB2Db), false),
        _ => null,
    };

    // ---- treatment B: the contact flash ----

    /// <summary>The flash's radius as a fraction of the viewport height (a constant screen size, so it reads at 30 m), and its world clamp (m). Ours.</summary>
    public const float FlashScreenFraction = 0.015f, FlashMinRadius = 0.08f, FlashMaxRadius = 0.6f;
    /// <summary>Full for this long, then a linear fade over as long again (s; 0.10 s in all, so a 30 fps grab holds it; the data's own one-frame flashes last 0.05 s). Ours.</summary>
    public const float FlashFullSeconds = 0.05f, FlashFadeSeconds = 0.05f;
    public static float FlashSeconds => FlashFullSeconds + FlashFadeSeconds;

    /// <summary>The world radius (m) that shows as <see cref="FlashScreenFraction"/> of the viewport's height at <paramref name="distance"/> m with a vertical field of view of <paramref name="fovDegrees"/>.</summary>
    public static float FlashWorldRadius(float distance, float fovDegrees)
    {
        float r = FlashScreenFraction * 2f * MathF.Max(0f, distance) * MathF.Tan(fovDegrees * MathF.PI / 360f);
        return Math.Clamp(r, FlashMinRadius, FlashMaxRadius);
    }

    /// <summary>The flash's opacity at <paramref name="age"/> s: 1 while full, then linear to 0.</summary>
    public static float FlashAlpha(double age)
    {
        float a = (float)age;   // in float, as the constants: the end of the fade is exactly 0
        return a < 0f ? 0f : a <= FlashFullSeconds ? 1f : a >= FlashSeconds ? 0f : 1f - (a - FlashFullSeconds) / FlashFadeSeconds;
    }

    /// <summary>Armour: white-gold (255, 235, 180); flesh: red (255, 40, 24); the breaking hit: white-gold while full, red as it fades.</summary>
    public static (byte R, byte G, byte B) FlashColour(HitStruck struck, double age) => struck switch
    {
        HitStruck.Flesh => (255, 40, 24),
        HitStruck.Breaking when age > FlashFullSeconds => (255, 40, 24),
        _ => (255, 235, 180),
    };

    // ---- treatment B: the break tick ----

    /// <summary>The data's armour-break crack, played to the shooter once per break (original asset loaded; the use and level ours).</summary>
    public const string BreakEvent = "play_armor_break";
    public const float BreakTickDb = -12f;
}
