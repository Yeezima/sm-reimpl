using SmSim;

namespace SmContent;

/// <summary>
/// hit-signatures part S (owner 2026-11-30: "No armor clang should ever play when a target is taking damage with no armor left", every melee and ranged hit, Faithful and Extended):
/// what one hit on a player struck. Client presentation only; nothing here is simulated or sent.
/// </summary>
public enum HitStruck
{
    /// <summary>Not known from this source (resolved by <see cref="HitStruckRules.Resolve"/> before anything is posted; never "both").</summary>
    Unknown,
    /// <summary>The hit took shield and no health: the event's <c>ceramite_armour</c> case, the armour impact state.</summary>
    Armour,
    /// <summary>The hit took the last shield AND health (the breaking hit): the armour post plus a flesh post of the switched actions only (owner card "Crunch + flesh").</summary>
    Breaking,
    /// <summary>The hit took health only: the <c>flesh</c> case, the broken-armour state.</summary>
    Flesh,
}

/// <summary>One sample of the own player's trail (the client keeps the last 1.5 s, oldest first): time (s, connected time), shield, feet position (game space), health.</summary>
public readonly record struct OwnSample(double T, float Shield, System.Numerics.Vector3 Position, float Health);

/// <summary>One sound post of a classified hit: the armour case or the flesh case, and whether only the event's switched actions play (<see cref="AudioCatalog.SwitchedOnly"/>).</summary>
public readonly record struct StruckPost(bool Armour, bool SwitchedOnly);

/// <summary>The engine-free rules of part S (spec "What a hit struck").</summary>
public static class HitStruckRules
{
    /// <summary>Part S is on unless <c>--old-hit-sound-state</c> (the default constant, flipped in one line should the owner ever want the old fallback back).</summary>
    public const bool DefaultOn = true;

    /// <summary>
    /// The core's visual treatment (<c>--hit-signature a|b|off</c>): A, the data's own armour contact effect, in both Classic profiles (the owner's pick from the clips, 2026-12-02: Faithful
    /// treatment A). Classic Extended's default is added content's (<c>HitSignatureRules.DefaultTreatment</c>, B). <c>--old-hit-signature</c>: off, the behaviour before the pick.
    /// </summary>
    /// Owner 2026-12-06 ("make the old look default for extended and faithful mode, as well as warfront mode"): off by default in every profile; <c>--hit-signature a|b</c> select the others.
    public const string DefaultTreatment = "off";

    /// <summary>The class of a hit from the damage it did (an own hit report): above <see cref="HitFeedbackRules.DamageEpsilon"/> counts.</summary>
    public static HitStruck OfDamage(float shieldDamage, float healthDamage) =>
        OfMark(shieldDamage > HitFeedbackRules.DamageEpsilon, healthDamage > HitFeedbackRules.DamageEpsilon);

    /// <summary>
    /// The class of an own hit report's LAST hit (review finding 1, 2026-12-02; the melee reports M2 / M3 and the late body impact R3b). A report's shield and health damage are summed over
    /// every hit of the frame, possibly on several victims, while the report names only the last one, so the sums cannot class it (an armoured A and a bare B in one tick made B's hit
    /// "breaking"). The last hit's own fields decide: <paramref name="lastArmoured"/> false (the server's bit: no raised armour before it) is flesh; armour left after it
    /// (<paramref name="victimShield"/> above <see cref="HitFeedbackRules.DamageEpsilon"/>) is armour; armour gone after it is the breaking hit when the report took health, else armour.
    /// </summary>
    public static HitStruck OfReport(bool lastArmoured, float victimShield, float healthDamage) =>
        !lastArmoured ? HitStruck.Flesh
        : victimShield > HitFeedbackRules.DamageEpsilon ? HitStruck.Armour
        : healthDamage > HitFeedbackRules.DamageEpsilon ? HitStruck.Breaking
        : HitStruck.Armour;

    /// <summary>The class of a hit from a damage mark's bits (protocol 71: the last damaging tick, ORed within the tick): both = the breaking hit.</summary>
    public static HitStruck OfMark(bool shield, bool health) => (shield, health) switch
    {
        (true, true) => HitStruck.Breaking,
        (true, false) => HitStruck.Armour,
        (false, true) => HitStruck.Flesh,
        _ => HitStruck.Unknown,
    };

    /// <summary>The server's armour bit of another player's shot (<c>ShotView.Armoured</c>: shield above 0 before the hit). It cannot tell the breaking hit (a limit, spec).</summary>
    public static HitStruck OfBit(bool armouredBefore) => armouredBefore ? HitStruck.Armour : HitStruck.Flesh;

    /// <summary>How far back the own state is searched for the fall that confirmed a hit on the own player (s; ours, the window <c>OwnVictimStruck</c> always used).</summary>
    public const double OwnFallWindowSeconds = 0.25;

    /// <summary>
    /// The own player as the victim (review F1, 2026-12-02): classed from the LAST fall of the own shield or health in the trail (<paramref name="trail"/>, oldest first; the samples of the
    /// last <paramref name="window"/> s and the newest one older than that, then the state now), with the sample just before that fall as "before". So a health hit landing within the window of
    /// the hit that broke the armour reads as flesh (the old rule compared now with the state 0.25 s ago, saw the armour's fall too and called it breaking).
    /// <list type="bullet">
    /// <item><paramref name="armouredBefore"/> false (the server's bit of a shot: no armour before it): flesh.</item>
    /// <item>No fall in the window (the record can arrive a frame before the predicted state follows): the bit when known, else the newest shield decides.</item>
    /// <item>The bit true: the breaking hit when that fall took health and left no shield, else armour.</item>
    /// <item>No bit (melee, the damage mark): flesh when the shield just before the fall was at or under <see cref="HitFeedbackRules.ShieldUp"/>; else the fall's own split.</item>
    /// </list>
    /// One fall breaks once: <paramref name="brokenFallAt"/> is the fall a breaking class was last given for (<c>FallAt</c> of that result); a second hit read from the same fall (two shots whose
    /// records come in one frame) is armour with the bit, flesh without. <c>FallAt</c>: the time of the fall when the result is breaking, else NaN.
    /// </summary>
    public static (HitStruck Struck, double FallAt) OfOwnTrail(ReadOnlySpan<OwnSample> trail, double now, float shieldNow, float healthNow, bool? armouredBefore,
        double window = OwnFallWindowSeconds, double brokenFallAt = double.NaN)
    {
        if (armouredBefore == false) return (HitStruck.Flesh, double.NaN);
        int start = 0;
        for (int i = trail.Length - 1; i >= 0; i--)
            if (now - trail[i].T >= window) { start = i; break; }
        float prevShield = trail.Length > 0 ? trail[start].Shield : shieldNow, prevHealth = trail.Length > 0 ? trail[start].Health : healthNow;
        bool fall = false;
        float shieldBefore = 0f, shieldAfter = 0f, healthBefore = 0f, healthAfter = 0f;
        double fallAt = double.NaN;
        for (int i = start + 1; i <= trail.Length; i++)
        {
            bool isNow = i == trail.Length;
            float shield = isNow ? shieldNow : trail[i].Shield, health = isNow ? healthNow : trail[i].Health;
            if (prevShield - shield > HitFeedbackRules.DamageEpsilon || prevHealth - health > HitFeedbackRules.DamageEpsilon)
            {
                fall = true;
                shieldBefore = prevShield; shieldAfter = shield; healthBefore = prevHealth; healthAfter = health;
                fallAt = isNow ? now : trail[i].T;
            }
            prevShield = shield; prevHealth = health;
        }
        if (!fall) return (armouredBefore == true || prevShield > HitFeedbackRules.ShieldUp ? HitStruck.Armour : HitStruck.Flesh, double.NaN);
        bool sameFall = fallAt == brokenFallAt;
        if (armouredBefore == true)
            return shieldAfter <= HitFeedbackRules.ShieldUp && healthBefore - healthAfter > HitFeedbackRules.DamageEpsilon && !sameFall ? (HitStruck.Breaking, fallAt) : (HitStruck.Armour, double.NaN);
        if (shieldBefore <= HitFeedbackRules.ShieldUp) return (HitStruck.Flesh, double.NaN);   // the F1 line: the armour was gone just before the fall
        var s = OfDamage(shieldBefore - shieldAfter, healthBefore - healthAfter);
        if (s != HitStruck.Breaking) return (s, double.NaN);
        return sameFall ? (HitStruck.Flesh, double.NaN) : (HitStruck.Breaking, fallAt);
    }

    /// <summary>
    /// Review F2 (2026-12-02): whether an own shot of this delivery books a prediction in the armour book (<c>OwnShotStruck</c>): hit-scan only, the shots whose impact sounds and confirm
    /// play on the shot frame. A projectile or cone shot's effects read the book without booking (its hit comes later, through the report).
    /// </summary>
    public static bool OwnShotBooks(DeliveryKind delivery) => delivery == DeliveryKind.Raycast;

    /// <summary>
    /// An unknown class with the armour book's word (<paramref name="bookUp"/>: null when the book never saw the victim): armour when up or never seen, flesh when down. Known
    /// classes pass through. Never "both".
    /// </summary>
    public static HitStruck Resolve(HitStruck known, bool? bookUp) =>
        known != HitStruck.Unknown ? known : bookUp == false ? HitStruck.Flesh : HitStruck.Armour;

    /// <summary>The <c>--hit-armour up|down</c> test aid as a class (up: armour, down: flesh); null when not forced.</summary>
    public static HitStruck? Forced(bool? forced) => forced is { } f ? f ? HitStruck.Armour : HitStruck.Flesh : null;

    /// <summary>The armour look for the effects (the visuals and the shooter's confirm material): the armour and the breaking hit.</summary>
    public static bool ArmourVisual(HitStruck s) => s is HitStruck.Armour or HitStruck.Breaking or HitStruck.Unknown;

    /// <summary>
    /// The posts one classified hit makes (<see cref="Resolve"/> first; an unknown class is posted as armour, the never-seen case): armour one armour post; flesh one flesh post
    /// (<paramref name="fleshSwitchedOnly"/>: the <c>--hit-flesh-switched-only</c> comparison aid, the event's common layers silent); breaking the armour post plus a flesh post of the
    /// switched actions only, so the event's common layers play once. A flesh hit never has an armour post (the F1 line).
    /// </summary>
    public static IReadOnlyList<StruckPost> Posts(HitStruck s, bool fleshSwitchedOnly = false) => s switch
    {
        HitStruck.Flesh => fleshSwitchedOnly ? FleshSwitchedPosts : FleshPosts,
        HitStruck.Breaking => BreakingPosts,
        _ => ArmourPosts,
    };

    // Review F7 (2026-12-02): the post lists are built once (read-only), not per hit.
    static readonly IReadOnlyList<StruckPost> FleshPosts = Array.AsReadOnly(new[] { new StruckPost(false, false) });
    static readonly IReadOnlyList<StruckPost> FleshSwitchedPosts = Array.AsReadOnly(new[] { new StruckPost(false, true) });
    static readonly IReadOnlyList<StruckPost> BreakingPosts = Array.AsReadOnly(new[] { new StruckPost(true, false), new StruckPost(false, true) });
    static readonly IReadOnlyList<StruckPost> ArmourPosts = Array.AsReadOnly(new[] { new StruckPost(true, false) });

    /// <summary>The class's name in the log lines (<c>HITSIG</c>).</summary>
    public static string Name(HitStruck s) => s switch { HitStruck.Armour => "armour", HitStruck.Breaking => "breaking", HitStruck.Flesh => "flesh", _ => "unknown" };
}

/// <summary>hit-signatures 4.4: the late body impact of an own ranged hit no prediction showed (R3b).</summary>
public static class LateImpactRules
{
    /// <summary>
    /// Whether the server's report of an own hit plays ONE late body impact at the victim: a ranged, non-splash report whose confirm sound plays (<paramref name="feedbackSound"/>: hits no
    /// prediction showed) with a victim this view knows. A predicted hit already had its impact; melee has its own report sound; a blast is a detonation.
    /// </summary>
    public static bool Plays(bool feedbackSound, bool melee, bool splash, bool victimKnown) => feedbackSound && !melee && !splash && victimKnown;
}
