using System;
using System.Collections.Generic;
using SmSim;

namespace SmClient.Looks;

/// <summary>Which panel a death shows: the killer card (an enemy or an ally) or one of the compact panels (own hand, a fall, an unknown cause).</summary>
public enum DeathCardKind { Killer, Ally, OwnHand, Fall, Unknown }

/// <summary>
/// M4 (protocol 96, <c>KillInfo</c>): the killer's armour and health at the kill tick and their maxima. Not filled until the message arrives: the card then has no vitals rows (never
/// placeholders). Numbers are whole points rounded up, so a living killer never reads 0 health; the meters are the fraction of the killer's own maxima. A killer slain at or before
/// the kill tick (<see cref="KillerAlive"/> false) has no numbers or meters: the row reads <see cref="DeathCardRules.KillerSlain"/>.
/// </summary>
public sealed record DeathCardVitals(float Armour, float ArmourMax, float Health, float HealthMax, bool KillerAlive)
{
    public string ArmourText => KillerAlive ? Whole(Armour).ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
    /// <summary>The health number: at least 1 while the killer lives.</summary>
    public string HealthText => KillerAlive ? Math.Max(1, Whole(Health)).ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
    /// <summary>The armour meter's fill, 0..1 of the killer's maximum (0 without a maximum or when he is slain).</summary>
    public float ArmourFraction => Fraction(Armour, ArmourMax);
    /// <summary>The health meter's fill, 0..1 of the killer's maximum.</summary>
    public float HealthFraction => Fraction(Health, HealthMax);
    float Fraction(float v, float max) => KillerAlive && max > 0f && float.IsFinite(v) ? Math.Clamp(v / max, 0f, 1f) : 0f;
    /// <summary>Whole points rounded up (a thousandth of a point of float noise is not a point).</summary>
    static int Whole(float v) => (int)MathF.Ceiling(float.IsFinite(v) ? MathF.Max(0f, v - 1e-3f) : 0f);
}

/// <summary>
/// M4: one of the killer's perk slots: its name and its data name (the key of the install's picture, as the armoury shows it; an engraved glyph stands in without one).
/// <see cref="Empty"/>: the slot holds no perk; the row reads <see cref="DeathCardRules.NoPerk"/> with the armoury's "No Perk" slot art.
/// </summary>
public sealed record DeathCardPerk(string Name, string Picture)
{
    public bool Empty { get; init; }
}

/// <summary>
/// The death screen's panel, frozen when the kill entry arrives (death screen redesign M3): the killer's death changing class or leaving later does not change it. Names come from the
/// scoreboard (kept for leavers); the side and class from the killer's record at the kill's receipt; the killing blow from the kill entry (<c>KillView</c>: cause, index, headshot).
/// The M4 rows (<see cref="Vitals"/>, <see cref="Perks"/>, <see cref="DistanceMetres"/>) stay empty until the server sends them (protocol 96).
/// </summary>
public sealed record DeathCard(DeathCardKind Kind, string Header, string KillerName, string SideClass, Team KillerTeam, int KillerId, string Weapon, string WeaponWargear, bool Headshot, int Sequence)
{
    public DeathCardVitals? Vitals { get; init; }
    public IReadOnlyList<DeathCardPerk> Perks { get; init; } = [];
    /// <summary>
    /// Death screen M3b (protocol 96, the killer's equipment slot in <c>KillInfo</c>): his equipment item (name and the install's picture key: the wargear file), or an empty slot (<see cref="DeathCardRules.NoEquipment"/>);
    /// null until the message arrives (no row is drawn).
    /// </summary>
    public DeathCardPerk? Equipment { get; init; }
    /// <summary>M4: the exact distance (metres) between killer and victim after the kill tick; null before M4 (no approximation is shown).</summary>
    public float? DistanceMetres { get; init; }
    /// <summary>A compact panel: the own hand, a fall, an unknown cause (no identity rows).</summary>
    public bool Compact => Kind is DeathCardKind.OwnHand or DeathCardKind.Fall or DeathCardKind.Unknown;
    /// <summary>"23 M" (whole metres, at least 1) when the distance is known, else empty.</summary>
    public string DistanceText => DistanceMetres is { } d ? Math.Max(1, (int)MathF.Round(d, MidpointRounding.AwayFromZero)).ToString(System.Globalization.CultureInfo.InvariantCulture) + " M" : "";
}

/// <summary>
/// Death screen redesign M3 (lead 43; the owner's answers of 2026-12-01): which panel a death shows and its words. The killer card restores the original's (PlayerDeathScreen.gfx
/// <c>killer_mc</c>: name, killing blow, then health, armour and perks); its placement centre-left, the emblem and the no-killer wording are ours (owner-approved).
/// <list type="bullet">
/// <item>Another player of the other side: SLAIN BY, his name in enemy red, side and class, the killing blow.</item>
/// <item>A player of the own side: SLAIN BY AN ALLY, the name in ally gold, the rest as above.</item>
/// <item>The own hand (own grenade or explosive): the compact BY YOUR OWN HAND with the weapon.</item>
/// <item>No attacker and the level's cause: the compact FELL FROM THE BATTLEFIELD (a fall and a kill volume cannot be told apart).</item>
/// <item>No attacker otherwise, or a cause code this build does not know: the compact SLAIN with no rows.</item>
/// </list>
/// </summary>
public static class DeathCardRules
{
    public const string SlainBy = "SLAIN BY", SlainByAlly = "SLAIN BY AN ALLY", OwnHand = "BY YOUR OWN HAND", Fell = "FELL FROM THE BATTLEFIELD", Slain = "SLAIN";
    public const string HeadshotTag = "HEADSHOT";
    /// <summary>M4: the vitals row when the killer died at or before the kill tick (plan section 6).</summary>
    public const string KillerSlain = "KILLER SLAIN";
    /// <summary>M4: an empty perk slot (the armoury's word).</summary>
    public const string NoPerk = "NO PERK";
    /// <summary>M3b: an empty equipment slot (255 on the wire; ours).</summary>
    public const string NoEquipment = "NO EQUIPMENT";
    /// <summary>The centre title (owner, 2026-12-01: "change the word killed to slain").</summary>
    public const string Title = "SLAIN";

    /// <summary>
    /// How long before the own death (as the client saw it) a kill entry may have arrived and still belong to it, seconds (ours): the entry and the snapshot that shows the death can come a
    /// frame apart in either order; an entry older than this is a past death's.
    /// </summary>
    public const double MatchWindowSeconds = 1.0;

    /// <summary>The panel (and the title and countdown) wait this long into a death before they show, seconds (ours, an estimate): a one-tick death (DEPLOY, round start) shows nothing.</summary>
    public const double ShowAfterSeconds = 0.2;

    /// <summary>The panel of a kill whose victim is the own player. <paramref name="cause"/> is the kill entry's raw cause code; the strings are already resolved by the view.</summary>
    public static DeathCard Build(int sequence, int killer, int victim, byte cause, bool headshot, Team killerTeam, Team victimTeam, string killerName, string sideClass, string weapon, string wargear)
    {
        bool known = Enum.IsDefined(typeof(KillCause), cause);
        var kc = (KillCause)cause;
        if (!known) return new DeathCard(DeathCardKind.Unknown, Slain, "", "", Team.None, 0, "", "", false, sequence);
        if (killer == victim && killer > 0)
            return new DeathCard(DeathCardKind.OwnHand, OwnHand, "", "", Team.None, killer, kc == KillCause.World ? "" : Upper(weapon), kc == KillCause.World ? "" : wargear, false, sequence);
        if (killer <= 0)
            return kc == KillCause.World
                ? new DeathCard(DeathCardKind.Fall, Fell, "", "", Team.None, 0, "", "", false, sequence)
                : new DeathCard(DeathCardKind.Unknown, Slain, "", "", Team.None, 0, "", "", false, sequence);
        bool ally = killerTeam != Team.None && killerTeam == victimTeam;
        string w = kc == KillCause.World ? "" : Upper(weapon);
        return new DeathCard(ally ? DeathCardKind.Ally : DeathCardKind.Killer, ally ? SlainByAlly : SlainBy, killerName, Upper(sideClass), killerTeam, killer,
            w, w.Length == 0 ? "" : wargear, headshot && w.Length > 0, sequence);
    }

    /// <summary>The panel when no kill entry belongs to this death (lost, or none was sent): the compact SLAIN.</summary>
    public static DeathCard Unknown(int sequence = 0) => new(DeathCardKind.Unknown, Slain, "", "", Team.None, 0, "", "", false, sequence);

    /// <summary>Whether a card taken at <paramref name="cardAt"/> belongs to the death that began at <paramref name="deathAt"/> (both on the view's clock, seconds).</summary>
    public static bool Belongs(double cardAt, double deathAt) => cardAt >= deathAt - MatchWindowSeconds;

    /// <summary>
    /// The side and class line ("CHAOS HAVOC", "ASSAULT MARINE"): a Chaos class is prefixed with its side unless its name already says it; the others say their class alone (the side icon
    /// beside the line tells the side). A data name ("csm - tactical", used before the customizer's catalogue is read) loses its side prefix ("CHAOS TACTICAL"). Empty without a class name.
    /// </summary>
    public static string SideClass(Team team, string className)
    {
        if (string.IsNullOrWhiteSpace(className)) return "";
        string c = className.Trim();
        int dash = c.IndexOf(" - ", StringComparison.Ordinal);   // a data name before the catalogue is read ("csm - tactical"): the part after the side's prefix
        if (dash >= 0 && dash + 3 < c.Length) c = c[(dash + 3)..].Trim();
        if (team == Team.Chaos && !c.StartsWith("Chaos", StringComparison.OrdinalIgnoreCase)) c = "Chaos " + c;
        return Upper(c);
    }

    /// <summary>
    /// M4 (protocol 96): the card with the server's <c>KillInfo</c> rows: the killer's armour and health at the kill tick, his two perk slots (an empty slot as NO PERK) and the exact
    /// distance (hidden when the killer was slain at or before the kill tick). Only a killer card (an enemy or an ally) takes them; a compact panel, a card of another death
    /// (<paramref name="sequence"/> differs, 16-bit) or a killer that does not match keep the card as it is. <paramref name="perks"/> are the two slots already resolved by the view
    /// (name and picture key; null: empty).
    /// </summary>
    public static DeathCard WithKillInfo(DeathCard card, int sequence, int killer, float health, float shield, float healthMax, float shieldMax, bool killerAlive, float distance,
        (string Name, string Picture)? perk1, (string Name, string Picture)? perk2)
    {
        if (card.Compact || (card.Sequence & 0xFFFF) != (sequence & 0xFFFF) || (card.KillerId > 0 && (card.KillerId & 0xFFFF) != (killer & 0xFFFF))) return card;
        static DeathCardPerk Slot((string Name, string Picture)? p) => p is { } v && v.Name.Length > 0 ? new DeathCardPerk(Upper(v.Name), v.Picture) : new DeathCardPerk(NoPerk, "") { Empty = true };
        return card with
        {
            Vitals = new DeathCardVitals(killerAlive ? shield : 0f, shieldMax, killerAlive ? health : 0f, healthMax, killerAlive),
            Perks = [Slot(perk1), Slot(perk2)],
            DistanceMetres = killerAlive && float.IsFinite(distance) ? MathF.Max(0f, distance) : null,
        };
    }

    /// <summary>
    /// Death screen M3b: the card with the killer's equipment slot (from <c>KillInfo</c>, resolved by the view: name and picture key; null: an empty slot, NO EQUIPMENT). A compact panel keeps the card as it is.
    /// </summary>
    public static DeathCard WithEquipment(DeathCard card, (string Name, string Picture)? equipment) =>
        card.Compact ? card : card with { Equipment = equipment is { } e && e.Name.Length > 0 ? new DeathCardPerk(Upper(e.Name), e.Picture) : new DeathCardPerk(NoEquipment, "") { Empty = true } };

    /// <summary>
    /// Death screen M3b: the Classic card's item rows in the original's order (PlayerDeathScreen.gfx <c>killer_mc</c>: three icon-and-name rows): the equipment item, then perk 1 and perk 2. Only rows the
    /// card carries (none before <c>KillInfo</c>, none on a compact panel).
    /// </summary>
    public static IReadOnlyList<DeathCardPerk> Items(DeathCard? card)
    {
        if (card is null || card.Compact) return [];
        var items = new List<DeathCardPerk>(3);
        if (card.Equipment is { } e) items.Add(e);
        items.AddRange(card.Perks);
        return items;
    }

    static string Upper(string s) => s.ToUpperInvariant();
}
