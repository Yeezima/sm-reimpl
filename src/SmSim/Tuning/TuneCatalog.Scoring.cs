using System.Runtime.CompilerServices;

namespace SmSim;

/// <summary>
/// tuning-panel M3d (plan m3-architect.md section 2 "M3d", narrowed by decision 2026-12-20 lead 63: the score values per kill, headshot and assist are not converted or offered): the Scoring &amp;
/// pickups tab's editable rows and the Rapid Deployment rows on the Perks tab. The M1 read-only mirrors (ids 100..107) stay in <see cref="CoreRows"/>.
/// <list type="bullet">
/// <item>Rewards and spawn times (global): the savior window, the long-shot distance, a control point's spawn extra (<see cref="TuneScoringConstants"/>, <see cref="SimConfig.Tunables"/>).</item>
/// <item>Rapid Deployment (global, on the Perks tab): its home and point factors and its old rule's seconds (<c>--old-spawn-times</c>).</item>
/// <item>Pickups (<see cref="SimConfig.Pickups"/>; every row hidden and refused while a config has none): per pickup type its draw weight, lifetime and reach; the most pickups in the world and
/// the ground search (global); rounds the ammunition drop gives per weapon and items the grenade drop gives per thrown item (the first drop of each kind; index-aligned lists, never resized).</item>
/// </list>
/// None of these values is on the wire: both ends compute them from the same config (the tuning sync). Ranges are ours (generous editing bounds, not balance limits).
/// </summary>
public sealed partial class TuneCatalog
{
    /// <summary>The first id of this family's rows (ids 1300..1499).</summary>
    public const ushort ScoringFirstId = 1300;

    static readonly PickupSpec NoPickups = new([]);
    static readonly ConditionalWeakTable<IReadOnlyList<PickupType>, string[]> PickupNameCache = new();

    /// <summary>Whether a config drops pickups at all (the pickup rows exist only then).</summary>
    static bool HasPickups(SimConfig c) => c.Pickups is not null;

    /// <summary>The pickup types' blueprint names by index (empty without pickups).</summary>
    public static IReadOnlyList<string> PickupNames(SimConfig c) => c.Pickups is { } p ? PickupNameCache.GetValue(p.Types, l => l.Select(t => t.Blueprint).ToArray()) : [];

    static SimConfig WithScoring(SimConfig c, Func<TuneScoringConstants, TuneScoringConstants> f) => c with { Tunables = c.Tunables with { Scoring = f(c.Tunables.Scoring) } };

    static TuneRow ScoringRow(ushort id, string key, TuneTab tab, string label, string unit, float max, TuneTiming timing, Func<TuneScoringConstants, float> get,
        Func<TuneScoringConstants, float, TuneScoringConstants> set) =>
        new(id, key, tab, label, unit, 0f, max, 0f, timing) { Get = (c, _, _) => get(c.Tunables.Scoring), Set = (c, _, _, v) => WithScoring(c, s => set(s, v)) };

    static SimConfig WithPickups(SimConfig c, Func<PickupSpec, PickupSpec> f) => c with { Pickups = f(c.Pickups!) };

    static TuneRow PickupGlobal(ushort id, string field, string label, string unit, float min, float max, TuneTiming timing, Func<PickupSpec, float> get, Func<PickupSpec, float, PickupSpec> set) =>
        new(id, "pickup/" + field, TuneTab.Scoring, label, unit, min, max, 0f, timing)
        {
            Get = (c, _, _) => get(c.Pickups ?? NoPickups), Set = (c, _, _, v) => WithPickups(c, p => set(p, v)), Loaded = HasPickups,
        };

    static TuneRow PickupTypeRow(ushort id, string field, string label, string unit, float min, float max, TuneTiming timing, Func<PickupType, float> get, Func<PickupType, float, PickupType> set) =>
        new(id, "pickup/" + TuneRow.TargetSlot + "/" + field, TuneTab.Scoring, label, unit, min, max, 0f, timing)
        {
            Get = (c, t, _) => get(c.Pickups!.Types[t]),
            Set = (c, t, _, v) => WithPickups(c, p => p with { Types = Replace(p.Types, t, set(p.Types[t], v)) }),
            TargetNames = PickupNames, Loaded = HasPickups,
        };

    /// <summary>The first pickup type of a kind (the install has one of each), or -1.</summary>
    static int FirstOfKind(SimConfig c, PickupKind kind)
    {
        if (c.Pickups is not { } p) return -1;
        for (int i = 0; i < p.Types.Count; i++) if (p.Types[i].Kind == kind) return i;
        return -1;
    }

    /// <summary>
    /// A row over the config's weapons or thrown items: what the first drop of <paramref name="kind"/> adds to that target (<see cref="PickupType.WeaponAmounts"/> or
    /// <see cref="PickupType.ThrownAmounts"/>, index for index with the target list). Listed for a target only where the amount list reaches it.
    /// </summary>
    static TuneRow PickupAmountRow(ushort id, string list, string field, string label, string unit, float max, PickupKind kind, Func<SimConfig, IReadOnlyList<string>> names,
        Func<PickupType, IReadOnlyList<int>> amounts, Func<PickupType, IReadOnlyList<int>, PickupType> with)
    {
        bool Reaches(SimConfig c, int t) => FirstOfKind(c, kind) is var k and >= 0 && t >= 0 && t < amounts(c.Pickups!.Types[k]).Count;
        return new TuneRow(id, list + "/" + TuneRow.TargetSlot + "/" + field, TuneTab.Scoring, label, unit, 0f, max, 0f, TuneTiming.Live)
        {
            Get = (c, t, _) => Reaches(c, t) ? amounts(c.Pickups!.Types[FirstOfKind(c, kind)])[t] : float.NaN,
            Set = (c, t, _, v) =>
            {
                int k = FirstOfKind(c, kind);
                var type = c.Pickups!.Types[k];
                return WithPickups(c, p => p with { Types = Replace(p.Types, k, with(type, Replace(amounts(type), t, (int)v))) });
            },
            Has = Reaches, TargetNames = names, Loaded = HasPickups, Whole = true,
            Note = "from the next pickup; what a player gains is still capped by the weapon's reserve (or clip) and the item's most carried",
        };
    }

    /// <summary>This family's rows (ids 1300..1499).</summary>
    internal static IEnumerable<TuneRow> ScoringRows()
    {
        // rewards and spawn times (ids 1300..1309)
        yield return ScoringRow(1300, "scoring/reward_savior_window", TuneTab.Scoring, "Savior window", "s", 600f, TuneTiming.Live,
            s => s.SaviorWindow, (s, v) => s with { SaviorWindow = v }) with { Note = "a kill is a save when the opponent hurt a teammate within this; from the next kill" };
        yield return ScoringRow(1301, "scoring/reward_long_shot_distance", TuneTab.Scoring, "Long Shot distance", "m", 10000f, TuneTiming.Live,
            s => s.LongShotDistance, (s, v) => s with { LongShotDistance = v }) with { Note = "a weapon kill from at least this far; from the next kill (measured at shot time)" };
        yield return ScoringRow(1302, "scoring/spawn_point_extra", TuneTab.Scoring, "Control point extra wait", "s over the respawn time", 600f, TuneTiming.NextDeath,
            s => s.PointExtraSeconds, (s, v) => s with { PointExtraSeconds = v }) with
        {
            Note = "Classic PvP's spawn list (not with --old-spawn-times); the host rule \"Seize point spawn delay\" is catalogued but not wired, so this row edits the value in force",
        };

        // Rapid Deployment, on the Perks tab (ids 1310..1319)
        yield return ScoringRow(1310, "perk/rapid_home_factor", TuneTab.Perks, "Rapid Deployment: home and Homer spawn", "x the respawn time", 10f, TuneTiming.NextDeath,
            s => s.RapidHomeFactor, (s, v) => s with { RapidHomeFactor = v }) with { Note = "Classic PvP's spawn list (not with --old-spawn-times)" };
        yield return ScoringRow(1311, "perk/rapid_point_factor", TuneTab.Perks, "Rapid Deployment: control point time", "x (respawn time + extra)", 10f, TuneTiming.NextDeath,
            s => s.RapidPointFactor, (s, v) => s with { RapidPointFactor = v }) with { Note = "Classic PvP's spawn list (not with --old-spawn-times)" };
        yield return ScoringRow(1312, "perk/rapid_old_rule_seconds", TuneTab.Perks, "Rapid Deployment: respawn time, old rule", "s (at most the respawn time)", 600f, TuneTiming.NextDeath,
            s => s.RapidDeploymentSeconds, (s, v) => s with { RapidDeploymentSeconds = v }) with { Note = "only with --old-spawn-times" };

        // pickups: general (ids 1320..1329)
        yield return PickupGlobal(1320, "drop_most_live", "Pickups: most in the world", "pickups", 1f, PickupSpec.MaxLiveLimit, TuneTiming.NextDeath,
            p => p.MaxLive, (p, v) => p with { MaxLive = (int)v }) with
        {
            Whole = true, WireMax = PickupSpec.MaxLiveLimit, WireNote = "the pickup message carries 64", Note = "from the next drop: one more expires the oldest early",
        };
        yield return PickupGlobal(1321, "drop_ground_search", "Pickups: ground searched below a death", "m", 0f, 1000f, TuneTiming.NextDeath,
            p => p.GroundSearch, (p, v) => p with { GroundSearch = v }) with { Note = "no ground within it: nothing drops" };

        // pickups: per pickup type (ids 1330..1339)
        yield return PickupTypeRow(1330, "drop_weight", "Drop chance weight", "weight", 0f, 1000f, TuneTiming.NextDeath, t => t.Weight, (t, v) => t with { Weight = (int)v }) with
        {
            Whole = true, Note = "a death drops each type by its share of the weights; 0: never",
        };
        yield return PickupTypeRow(1331, "drop_lifetime", "Lies on the ground for", "s", 0.1f, 3600f, TuneTiming.NextDeath, t => t.Lifetime, (t, v) => t with { Lifetime = v }) with
        {
            Note = "from the next drop: a pickup on the ground keeps the time it dropped with",
        };
        yield return PickupTypeRow(1332, "collect_radius", "Collected within", "m of the feet", 0f, 100f, TuneTiming.Live, t => t.Radius, (t, v) => t with { Radius = v });

        // pickups: amounts per weapon and per thrown item (ids 1340..1349)
        yield return PickupAmountRow(1340, "ammodrop", "ammo_rounds", "Ammunition drop gives", "rounds", 10000f, PickupKind.Ammo, WeaponNames, t => t.WeaponAmounts, (t, l) => t with { WeaponAmounts = l });
        yield return PickupAmountRow(1341, "grenadedrop", "grenade_items", "Grenade drop gives", "items", 255f, PickupKind.Grenades, ThrownNames, t => t.ThrownAmounts, (t, l) => t with { ThrownAmounts = l });
    }
}
