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

/// <summary>One sound post of a classified hit: the armour case or the flesh case, and whether only the event's switched actions play (<see cref="AudioCatalog.SwitchedOnly"/>).</summary>
public readonly record struct StruckPost(bool Armour, bool SwitchedOnly);

/// <summary>The engine-free rules of part S (spec "What a hit struck").</summary>
public static class HitStruckRules
{
    /// <summary>Part S is on unless <c>--old-hit-sound-state</c> (the default constant, flipped in one line should the owner ever want the old fallback back).</summary>
    public const bool DefaultOn = true;

    /// <summary>The visual treatment until the owner picks from the clips (<c>--hit-signature a|b|off</c>; lead ruling 2026-11-30: off, selected by flag).</summary>
    public const string DefaultTreatment = "off";

    /// <summary>The class of a hit from the damage it did (an own hit report): above <see cref="HitFeedbackRules.DamageEpsilon"/> counts.</summary>
    public static HitStruck OfDamage(float shieldDamage, float healthDamage) =>
        OfMark(shieldDamage > HitFeedbackRules.DamageEpsilon, healthDamage > HitFeedbackRules.DamageEpsilon);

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

    /// <summary>The own player as the victim: from the own shield and health a little before the hit and now.</summary>
    public static HitStruck OfOwn(float shieldBefore, float shieldNow, float healthBefore, float healthNow)
    {
        var known = OfDamage(shieldBefore - shieldNow, healthBefore - healthNow);
        if (known != HitStruck.Unknown) return known;
        // No fall seen yet (the shot's record can arrive a frame before the predicted state follows): the shield before decides.
        return shieldBefore > HitFeedbackRules.ShieldUp ? HitStruck.Armour : HitStruck.Flesh;
    }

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
        HitStruck.Flesh => [new StruckPost(false, fleshSwitchedOnly)],
        HitStruck.Breaking => [new StruckPost(true, false), new StruckPost(false, true)],
        _ => [new StruckPost(true, false)],
    };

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
