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
/// <item>Treatment B, "readable signature": the contact flash (<see cref="FlashWorldRadius"/>, <see cref="FlashColour"/>, <see cref="FlashAlpha"/>, the pool <see cref="FlashPoolSize"/>) and the break tick (<see cref="BreakEvent"/>).
/// Not built (lead ruling 2026-11-30): the victim pose hold, the impact duck, the camera micro-kick.</item>
/// </list>
/// </summary>
public static class HitSignatureRules
{
    /// <summary>Classic PvP with the Extended profile's blood (<see cref="ContentExtras.Gore"/>): never Faithful, Musou Mode or Warfront.</summary>
    public static bool On(ContentExtras extras) => PlayerHitFxRules.Classic(extras) && extras.HasFlag(ContentExtras.Gore);

    /// <summary>The crunch in Classic Extended (the owner's pick from the clips, 2026-12-02: a2; <c>--armour-crunch</c> selects another, <c>--old-armour-crunch</c> = off as before the pick).</summary>
    public const string DefaultCrunch = "a2";
    /// <summary>The visual treatment in Classic Extended (off since the owner's 2026-12-06 "old look default"; the 2026-12-02 pick was B, which is A plus the own hit's contact flash); elsewhere the core's (<see cref="HitStruckRules.DefaultTreatment"/>, off).</summary>
    /// Owner 2026-12-06: the old look (off) is Classic Extended's default too; the armour crunch keeps a2 (owner card "Keep crunch a2").
    public const string DefaultTreatment = "off";

    /// <summary>The crunch variants, in clip order.</summary>
    public static readonly string[] CrunchNames = ["off", "a1", "a2", "a3", "b1", "b2"];

    /// <summary>
    /// The crunch a match plays (review finding 4, 2026-12-02): <c>--old-armour-crunch</c> (<paramref name="old"/>) is off; no <c>--armour-crunch</c> (<paramref name="asked"/> null or blank)
    /// is <see cref="DefaultCrunch"/>; a known name (any case, trimmed) is that one; an unknown name is off, as the start line says (it played the default before).
    /// </summary>
    public static string CrunchFor(string? asked, bool old)
    {
        if (old) return "off";
        if (string.IsNullOrWhiteSpace(asked)) return DefaultCrunch;
        string name = asked.Trim().ToLowerInvariant();
        return Array.IndexOf(CrunchNames, name) >= 0 ? name : "off";
    }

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

    /// <summary>
    /// sounds-bubble-1213 A2 (Extended only, ours; <c>--old-crunch-whole-hit</c> restores the whole post reshaped): an (a) variant crunches the armour clang only. The weapon's hit event then plays
    /// its common (unswitched) layers unshaped and at full length, and the same event's armour case alone (<c>switched_only</c>) is posted again as the layer with the variant's shape, so a bolter hit
    /// on armour keeps its body and only the clang is cut short and darkened. (b) variants and off are returned as they are.
    /// </summary>
    public static CrunchSet ClangOnly(CrunchSet set, string hitEvent, bool old)
    {
        if (old || set.IsOff || set.Layer is not null || set.Shape.IsNone || string.IsNullOrEmpty(hitEvent)) return set;
        return new CrunchSet(set.Name, VoiceOffset.None, hitEvent, set.Shape, OriginalSwitched: false);
    }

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

    /// <summary>The flash's opacity at <paramref name="age"/> s: 1 while full, then linear to 0 (the pooled flash's fade, review F3).</summary>
    public static float FlashAlpha(double age)
    {
        float a = (float)age;   // in float, as the constants: the end of the fade is exactly 0
        return a < 0f ? 0f : a <= FlashFullSeconds ? 1f : a >= FlashSeconds ? 0f : 1f - (a - FlashFullSeconds) / FlashFadeSeconds;
    }

    /// <summary>
    /// Review F3 (2026-12-02, B a default): the flashes come from a pool of this many nodes sharing one sphere mesh (scaled to the radius), each with its own material made once at load;
    /// a hit takes the next one in turn (a ninth flash within 0.10 s reuses the oldest). Ours.
    /// </summary>
    public const int FlashPoolSize = 8;

    /// <summary>The flash's colour at <paramref name="age"/> s, blended over the fade from its start colour to its end colour (as the tween before the pool did).</summary>
    public static (byte R, byte G, byte B) FlashColourBlend(HitStruck struck, double age)
    {
        var (r0, g0, b0) = FlashColour(struck, 0);
        var (r1, g1, b1) = FlashColour(struck, FlashSeconds);
        float t = age <= FlashFullSeconds ? 0f : 1f - FlashAlpha(age);
        static byte Lerp(byte a, byte b, float t) => (byte)MathF.Round(a + (b - a) * t);
        return (Lerp(r0, r1, t), Lerp(g0, g1, t), Lerp(b0, b1, t));
    }

    // ---- added content: borrowed sparks ----

    /// <summary>How many later combo steps a strike with no armour contact effect looks through for one to borrow (owner 2026-12-02, Classic Extended; ours).</summary>
    public const int BorrowSteps = 4;

    /// <summary>
    /// Borrowed sparks (Classic Extended, owner 2026-12-02; a deliberate change): a strike whose own hit container has no armour contact effect (the chainsword's first combo step) takes
    /// the next combo step's of the same weapon that has one (<paramref name="stepSystem"/>: the contact of one (heavy, step), null when none); a heavy strike with none in its own chain
    /// then looks through the light chain. <paramref name="step"/> as <c>PlayerState.MeleeStep</c>: 1-based (1: the first light strike; 0: unknown, read as the first, as
    /// <c>SoundTriggers.MeleeHitAbility</c> does). Null when no step has one.
    /// </summary>
    public static string? BorrowContact(bool heavy, int step, Func<bool, int, string?> stepSystem)
    {
        int from = Math.Max(step, 1);
        for (int s = from + 1; s <= from + BorrowSteps; s++)
            if (stepSystem(heavy, s) is { } next) return next;
        if (heavy)
            for (int s = 1; s <= BorrowSteps; s++)
                if (stepSystem(false, s) is { } light) return light;
        return null;
    }

    /// <summary>
    /// The borrowed contacts, one per (wargear, heavy, step). Fix 6 (QA 2026-12-02: the chainsword's first strike logged "none" for the whole match): a lookup made before the melee
    /// contact effects are built finds no step's contact, so a <c>none</c> is kept only when it was computed with them <c>ready</c>; a found contact is kept at once.
    /// </summary>
    public sealed class BorrowedContacts
    {
        readonly System.Collections.Generic.Dictionary<(string Wargear, bool Heavy, int Step), string?> _known = new();

        /// <summary>The borrowed contact (null: none). <paramref name="computed"/>: this call looked it up (not a kept result), for the log line.</summary>
        public string? Get(string wargear, bool heavy, int step, bool ready, Func<bool, int, string?> stepSystem, out bool computed)
        {
            var key = (wargear, heavy, step);
            if (_known.TryGetValue(key, out var known)) { computed = false; return known; }
            computed = true;
            var borrowed = BorrowContact(heavy, step, stepSystem);
            if (borrowed is not null || ready) _known[key] = borrowed;
            return borrowed;
        }

        /// <summary>How many results are kept.</summary>
        public int Count => _known.Count;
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
