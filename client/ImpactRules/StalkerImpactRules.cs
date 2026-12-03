using SmSim;

namespace SmClient.ImpactRules;

/// <summary>
/// stalker-impact (owner, 2026-12-01: "make the stalker on hit flash effect be 1.5x the bolter. its currently far too large."; client presentation only, no wire, sim or config-hash change; every
/// content profile and mode): the Stalker Bolter's own impact (either side's: <c>sm_mp_ranged_sniper_rifle</c>, <c>csm_mp_ranged_sniper_rifle</c>) is drawn so that its bright part is 1.5 times as wide
/// on screen as the bolter's impact for the same hit, at the same distance and camera. Its look is kept: the same effects, every element (sprites, particle offsets, light reach, decals) scaled by one factor
/// on top of the range growth and intensity of <see cref="HitFxScaleRules"/>.
/// <para>What is scaled where (widths from the data: the additive sprites' bounding box at the effect's peak frame, camera on the effect's axis; the widest element is each effect's soft <c>1 frame flash</c> glow card):</para>
/// <list type="bullet">
/// <item><b>The map, every mode</b> (<c>FxImpact</c>): the Stalker plays the bolter's crater for the surface (<c>bolter_dmg_stone</c> / <c>bolter_dmg_metal</c>, <c>SmContent.StalkerCrater</c>) at
/// <c>StalkerCrater.Scale</c> 1.6, where the bolter's own container plays the same effect at 0.3: 5.33 times as wide (stone 32 m against 6 m of glow card, metal 64 against 12).
/// <see cref="StalkerImpactScale"/> = 1.5 x 0.3 / 1.6 = 0.28125, so the crater plays at 0.45. Caveats: on dirt the bolter plays <c>bolter_dmg_husk</c> x0.25 (5.0 m), while the crater plays stone there
/// (9.0 m at 0.45: 1.8 times); the crater draws its grit, the bolter's impacts do not; the render check was on metal, stone stands on the data.</item>
/// <item><b>The broken-ceramite container</b> (<c>bolter_dmg_body_tough_mp</c> at 0.6 against the bolter's 0.3: twice as wide, 4.91 m against 2.45): <see cref="BrokenArmourScale"/> 0.75, on a body and a head alike (neither container has
/// a <c>broken_ceramite</c> head or body entry; both zones fall back to <c>broken_ceramite/default</c>). It draws on Musou Mode's
/// and Warfront's Chaos Marine enemies (<c>OrkBloodHit</c>, <c>MusouFx</c>'s enemy hit, <c>MusouContact</c>'s predicted own hit) and in <c>FxImpact</c> for a body hit with no player victim. A body or head
/// hit on an identified player draws no container at all (owner 2026-11-08, <see cref="HitDecalRules.DrawsContainer"/>), so nothing is scaled there; the model flash, sparks and blood are separate.</item>
/// <item><b>Armour up</b> (<c>ceramite_armour</c>): the Stalker's <c>bolter_dmg_shield</c> x0.6 with <c>bolter_dmg_armor_heavy</c> x0.3 against the bolter's <c>bolter_dmg_armor_heavy</c> x0.4: 6.0 m against
/// 4.0, already 1.5 times; unchanged (1).</item>
/// <item>The Orks' flesh (Musou Mode, Warfront): the Stalker's container is the bolter's size on a body (<c>bolter_dmg_body_tough</c> x0.3 both) and 1.25 times on a head: below 1.5, unchanged (the request is a reduction). This holds only with the original blood on (<c>OrkBloodHit</c>);
/// with it off, every Musou enemy hit, an Ork's too, plays the broken-ceramite container through <c>MusouFx</c> / <c>MusouContact</c> and takes 0.75.</item>
/// </list>
/// A deliberate change from the original's look (docs/changes-from-original.md). <c>--old-stalker-impact</c> restores the sizes before (crater 1.6, the container's own scales).
/// </summary>
public static class StalkerImpactRules
{
    /// <summary>The client flag that restores the Stalker's impact sizes before 2026-12-01.</summary>
    public const string RestoreFlag = "old-stalker-impact";

    /// <summary>Capture aid (the owner's comparison): the alternative reading where the Stalker impact's AREA is 1.5 times the bolter's (linear 1.2247) instead of its width.</summary>
    public const string AreaAidFlag = "stalker-impact-area";

    /// <summary>The owner's ratio of the Stalker's impact to the bolter's (linear: width and height on screen).</summary>
    public const float TargetRatio = 1.5f;

    /// <summary>The scale the bolter's container plays its crater at on the map (<c>bolter_dmg_stone</c>, <c>bolter_dmg_metal</c>: 0.3, every map surface but dirt).</summary>
    public const float BolterCraterScale = 0.3f;

    /// <summary>The Stalker's crater's play scale before (<c>SmContent.StalkerCrater.Scale</c>).</summary>
    public const float OldCraterScale = SmContent.StalkerCrater.Scale;

    /// <summary>The factor on the Stalker's map crater: 1.5 x the bolter's 0.3 over the old 1.6 (0.28125: the crater plays at 0.45).</summary>
    public const float StalkerImpactScale = TargetRatio * BolterCraterScale / OldCraterScale;

    /// <summary>The Stalker's measured width against the bolter's on broken ceramite (the same effect at twice the bolter's scale).</summary>
    public const float BrokenArmourRatio = 2f;

    /// <summary>The factor on the Stalker's broken-ceramite container: 1.5 over its measured 2.0.</summary>
    public const float BrokenArmourScale = TargetRatio / BrokenArmourRatio;

    /// <summary>The Stalker's measured width against the bolter's on a target with armour up (6.0 m against 4.0): already the target, so no factor.</summary>
    public const float ArmourUpRatio = 1.5f;

    /// <summary>The linear ratio of the area reading (1.5 times the area: the square root of 1.5).</summary>
    public static readonly float AreaRatio = System.MathF.Sqrt(TargetRatio);

    /// <summary>Whether a wargear file is the Stalker Bolter of either side.</summary>
    public static bool Is(string? wargear) => SmContent.StalkerCrater.Is(wargear);

    /// <summary>
    /// The factor on the size of an impact effect the shot of <paramref name="wargear"/> plays for <paramref name="hit"/> (<paramref name="armourUp"/>: the target's armour for a body hit; null reads as up,
    /// as the impact path does): 1 for every other weapon, for a miss and with <paramref name="old"/>; <paramref name="area"/> is the capture aid's area reading.
    /// </summary>
    public static float Scale(string? wargear, ShotHit hit, bool? armourUp, bool old, bool area = false)
    {
        if (old || !Is(wargear)) return 1f;
        float ratio = area ? AreaRatio : TargetRatio;
        return hit switch
        {
            ShotHit.World => ratio * BolterCraterScale / OldCraterScale,
            ShotHit.Body or ShotHit.Head when armourUp == false => ratio / BrokenArmourRatio,
            ShotHit.Body or ShotHit.Head => System.MathF.Min(1f, ratio / ArmourUpRatio),
            _ => 1f,
        };
    }
}
