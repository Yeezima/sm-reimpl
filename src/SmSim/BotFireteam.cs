using System.Numerics;

namespace SmSim;

/// <summary>
/// Classic PvP bot fireteams (owner 2026-12-01, "Classic PvP bots: Fireteams"; bot tactics plan M1; test script, **ours**, not the original AI): pairs formed each life,
/// "the covering-fire priority is Lascannon/heavy (Devastator, Havoc) first, then Tactical, then Assault/Raptor last", and within a class the loadout: "Prefer covering
/// fire: lascannon, heavy bolter, autocannon, Stalker, launcher. Prefer to move and flank: storm bolter, melta, plasma, and all Assaults." Every rule here is computed from
/// what both ends of a pair see (positions, classes, the primary weapon shown in hand, player ids), so the two bots reach complementary roles without a message.
/// <list type="bullet">
/// <item><b>Cover order</b>: (class tier, weapon preference, player id), lower covers (<see cref="CoversFirst"/>);</item>
/// <item><b>buddy</b>: a greedy matching of the side's living players by distance, pairs within <see cref="BuddyRange"/> m, the remembered pair counting
/// <see cref="BuddySwitchGain"/> m nearer (<see cref="Buddy"/>);</item>
/// <item><b>who moves</b>: in a pair of different order keys the lower-priority one is the mover; in a pair of the same key the rear bot (farther from the enemy
/// by more than <see cref="RearMargin"/> m) moves, else the higher id (<see cref="DesignatedMover"/>), so equal pairs leapfrog;</item>
/// <item><b>heavy displacement</b> (owner 2026-12-01: "it moves up when left behind"): a cover partner bounds once when its mover is more than
/// <see cref="DisplaceDistance"/> m ahead or it has had no sight for <see cref="DisplaceNoSight"/> s (<see cref="ShouldDisplace"/>).</item>
/// </list>
/// </summary>
public static partial class BotFireteam
{
    /// <summary>Metres within which a teammate can be a buddy, and how much nearer (m) the remembered pair counts (plan tunables 40 / 8 m).</summary>
    public const float BuddyRange = 40f, BuddySwitchGain = 8f;
    /// <summary>A player is "set" while its horizontal speed stays below <see cref="SetSpeed"/> m/s for <see cref="SetTime"/> s (plan 1.0 m/s, 0.5 s).</summary>
    public const float SetSpeed = 1.0f;
    public const double SetTime = 0.5;
    /// <summary>In a pair of the same order key, the bot farther from the enemy by more than this (m) moves next (plan 3 m).</summary>
    public const float RearMargin = 3f;
    /// <summary>Heavy displacement (owner 2026-12-01): the mover more than this far ahead (m), or no sight for this long (s).</summary>
    public const float DisplaceDistance = 35f;
    public const double DisplaceNoSight = 6;
    /// <summary>Bounds run only with an enemy (outside its spawn room and zone) within this many metres (flat; plan "Bound engage range 60 m").</summary>
    public const float EngageRange = 60f;
    /// <summary>Every fireteam state yields to the existing charge, melee and jump scripts with an enemy this near (m, flat; plan "Close range 9 m").</summary>
    public const float YieldRange = 9f;
    /// <summary>The class tiers of the cover order (owner 2026-12-01: heavies, then Tacticals, then Assaults).</summary>
    public const int HeavyTier = 0, TacticalTier = 1, AssaultTier = 2;
    /// <summary>Weapon preference inside a class: covering fire 0, neutral (the plain bolter, unknown, anything unlisted) 0.5, move and flank 1 (addendum section 3).</summary>
    public const float CoverWeapon = 0f, NeutralWeapon = 0.5f, MoverWeapon = 1f;

    /// <summary>Wargear stems (after <c>_mp_</c>; Chaos twins share them) of the weapons that prefer covering fire: lascannon, heavy bolter, Stalker (Daemon Eye), launcher.</summary>
    public static readonly IReadOnlyList<string> CoverStems = ["exotic_las_cannon", "exotic_heavy_bolter", "ranged_sniper_rifle", "ranged_grenade_launcher"];
    /// <summary>Stems of the weapons that prefer to move and flank: storm bolter (twin bolter), melta, plasma gun, plasma cannon.</summary>
    public static readonly IReadOnlyList<string> MoverStems = ["ranged_storm_bolter", "ranged_melta", "ranged_plasma_gun", "exotic_plasma_cannon"];

    /// <summary>A player's class tier from its role (<see cref="ClassLoadout.Role"/>); an unknown role counts as Tactical.</summary>
    public static int Tier(string? role) => role switch { "heavy" => HeavyTier, "assault" => AssaultTier, _ => TacticalTier };

    /// <summary>The weapon preference of wargear <paramref name="wargear"/> (<see cref="CoverWeapon"/>, <see cref="NeutralWeapon"/> or <see cref="MoverWeapon"/>).</summary>
    public static float WeaponPreference(SimConfig? config, string? wargear)
    {
        if (string.IsNullOrEmpty(wargear)) return NeutralWeapon;
        foreach (var s in CoverStems) if (BotLoadouts.Matches(wargear, s)) return CoverWeapon;
        foreach (var s in MoverStems) if (BotLoadouts.Matches(wargear, s)) return MoverWeapon;
        bool cover = false;
        if (config is not null) ExtrasCoverWeapon(config, wargear, ref cover);   // EXTRAS-HOOK: added content's cover weapons (the autocannon)
        return cover ? CoverWeapon : NeutralWeapon;
    }

    /// <summary>Added content's weapons that prefer covering fire (src/SmSim/Extras/BotFireteam.Extras.cs: Classic's autocannon); none in a build without added content.</summary>
    static partial void ExtrasCoverWeapon(SimConfig config, string wargear, ref bool cover);

    /// <summary>
    /// One player of a side as a fireteam rule sees it: id, feet, class tier and the weapon preference of its first primary (as last shown in hand; neutral when not
    /// seen yet). <paramref name="Excluded"/>: not paired (a post holder).
    /// </summary>
    public readonly record struct Member(int Id, Vector3 Position, int Tier, float Weapon, bool Excluded = false);

    /// <summary>The pair role of a bot.</summary>
    public enum Role { None, Solo, Cover, Mover }

    /// <summary>Whether <paramref name="a"/> comes before <paramref name="b"/> in the cover order (class tier, then weapon preference, then id).</summary>
    public static bool CoversFirst(in Member a, in Member b) =>
        a.Tier != b.Tier ? a.Tier < b.Tier : a.Weapon != b.Weapon ? a.Weapon < b.Weapon : a.Id < b.Id;

    /// <summary>Whether two members have the same order key apart from the id (same tier and weapon preference): such a pair leapfrogs.</summary>
    public static bool SameKey(in Member a, in Member b) => a.Tier == b.Tier && a.Weapon == b.Weapon;

    static float Flat(Vector3 a, Vector3 b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>
    /// The buddy of <paramref name="me"/> on a side whose living players are <paramref name="team"/> (<paramref name="me"/> included), or -1: a greedy matching over every
    /// pair within <see cref="BuddyRange"/> m (excluded members left out), shortest first (ties by the lower id, then the higher). The pair (<paramref name="me"/>,
    /// <paramref name="remembered"/>) counts <see cref="BuddySwitchGain"/> m nearer and may be up to that much farther than the range, so a buddy is kept through small
    /// changes (both ends of a pair remember it, so both apply the same gain).
    /// </summary>
    public static int Buddy(int me, IReadOnlyList<Member> team, int remembered = -1)
    {
        var pairs = new List<(float D, int Lo, int Hi)>();
        for (int i = 0; i < team.Count; i++)
        {
            if (team[i].Excluded) continue;
            for (int j = i + 1; j < team.Count; j++)
            {
                if (team[j].Excluded) continue;
                int lo = Math.Min(team[i].Id, team[j].Id), hi = Math.Max(team[i].Id, team[j].Id);
                if (lo == hi) continue;
                float d = Flat(team[i].Position, team[j].Position);
                bool kept = remembered >= 0 && ((lo == me && hi == remembered) || (hi == me && lo == remembered));
                if (kept) d -= BuddySwitchGain;
                if (d > BuddyRange) continue;
                pairs.Add((d, lo, hi));
            }
        }
        pairs.Sort((a, b) => a.D != b.D ? a.D.CompareTo(b.D) : a.Lo != b.Lo ? a.Lo.CompareTo(b.Lo) : a.Hi.CompareTo(b.Hi));
        var taken = new HashSet<int>();
        foreach (var (_, lo, hi) in pairs)
        {
            if (taken.Contains(lo) || taken.Contains(hi)) continue;
            taken.Add(lo); taken.Add(hi);
            if (lo == me) return hi;
            if (hi == me) return lo;
        }
        return -1;
    }

    /// <summary>
    /// Whether <paramref name="me"/> is the pair's designated mover against <paramref name="buddy"/>: with different order keys the one that does not cover first; with the
    /// same key the rear bot (farther from <paramref name="focus"/>, the enemy the pair faces, by more than <see cref="RearMargin"/> m), else the one that does not cover first.
    /// </summary>
    public static bool DesignatedMover(in Member me, in Member buddy, Vector3? focus)
    {
        if (!SameKey(me, buddy)) return !CoversFirst(me, buddy);
        if (focus is { } f)
        {
            float dMe = Flat(me.Position, f), dBuddy = Flat(buddy.Position, f);
            if (dMe > dBuddy + RearMargin) return true;
            if (dBuddy > dMe + RearMargin) return false;
        }
        return !CoversFirst(me, buddy);
    }

    /// <summary>
    /// Heavy displacement (owner 2026-12-01): a cover partner moves up when its mover is more than <see cref="DisplaceDistance"/> m away and nearer the enemy than itself, or
    /// when it has had no sight of an enemy for <see cref="DisplaceNoSight"/> s.
    /// </summary>
    public static bool ShouldDisplace(Vector3 me, Vector3? buddy, Vector3? focus, double noSightSeconds)
    {
        if (noSightSeconds >= DisplaceNoSight) return true;
        if (buddy is not { } b || focus is not { } f) return false;
        return Flat(me, b) > DisplaceDistance && Flat(b, f) < Flat(me, f);
    }
}
