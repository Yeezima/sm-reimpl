using System;
using System.Collections.Generic;
using SmSim;

namespace SmClient.Looks;

/// <summary>Which panel a death shows: the killer card (an enemy or an ally) or one of the compact panels (own hand, a fall, an unknown cause).</summary>
public enum DeathCardKind { Killer, Ally, OwnHand, Fall, Unknown }

/// <summary>
/// M4 (protocol 96, <c>KillInfo</c>): the killer's armour and health at the kill tick and their maxima. Not filled before M4: the card then has no vitals rows (never placeholders).
/// </summary>
public sealed record DeathCardVitals(float Armour, float ArmourMax, float Health, float HealthMax, bool KillerAlive)
{
    public string ArmourText => KillerAlive ? Whole(Armour) : "";
    public string HealthText => KillerAlive ? Whole(Health) : "";
    static string Whole(float v) => ((int)MathF.Ceiling(MathF.Max(0f, v))).ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>M4: one of the killer's perks (its name and the picture's key). Not filled before M4.</summary>
public sealed record DeathCardPerk(string Name, string Picture);

/// <summary>
/// The death screen's panel, frozen when the kill entry arrives (death screen redesign M3): the killer's death changing class or leaving later does not change it. Names come from the
/// scoreboard (kept for leavers); the side and class from the killer's record at the kill's receipt; the killing blow from the kill entry (<c>KillView</c>: cause, index, headshot).
/// The M4 rows (<see cref="Vitals"/>, <see cref="Perks"/>, <see cref="DistanceMetres"/>) stay empty until the server sends them (protocol 96).
/// </summary>
public sealed record DeathCard(DeathCardKind Kind, string Header, string KillerName, string SideClass, Team KillerTeam, int KillerId, string Weapon, string WeaponWargear, bool Headshot, int Sequence)
{
    public DeathCardVitals? Vitals { get; init; }
    public IReadOnlyList<DeathCardPerk> Perks { get; init; } = [];
    /// <summary>M4: the exact distance (metres) between killer and victim after the kill tick; null before M4 (no approximation is shown).</summary>
    public float? DistanceMetres { get; init; }
    /// <summary>A compact panel: the own hand, a fall, an unknown cause (no identity rows).</summary>
    public bool Compact => Kind is DeathCardKind.OwnHand or DeathCardKind.Fall or DeathCardKind.Unknown;
    /// <summary>"23 M" (whole metres, at least 1) when the distance is known, else empty.</summary>
    public string DistanceText => DistanceMetres is { } d ? Math.Max(1, (int)MathF.Round(d)).ToString(System.Globalization.CultureInfo.InvariantCulture) + " M" : "";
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

    static string Upper(string s) => s.ToUpperInvariant();
}
