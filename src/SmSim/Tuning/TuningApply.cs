namespace SmSim;

/// <summary>An entry that was not applied and why (<see cref="TuneRefusal"/>).</summary>
public readonly record struct TuneRefused(TuneEntry Entry, TuneRefusal Reason);

/// <summary>What an edit of the set in force gave (<see cref="TuningApply.ResolveEdit"/>): the result and every slot the edit did not get, with why (an entry with a NaN value: a refused reset).</summary>
public sealed record EditResult(TuningResult Result, IReadOnlyList<TuneRefused> Dropped);

/// <summary>
/// What applying a set gave: the effective config, the entries in force (refused ones and ones equal to the config's value left out: the set a beacon hashes and an export writes) and the
/// refused entries with their reasons.
/// </summary>
public sealed record TuningResult(SimConfig Config, TuningSet Applied, IReadOnlyList<TuneRefused> Refused);

/// <summary>
/// tuning-panel (architect notes sections 3.1, 3.3 and 3.5): the override layer. <see cref="Apply"/> builds a match's effective config from its join config (the config the handshake
/// hashes: install values, owner balance, added content, host rules and any promoted default) and a <see cref="TuningSet"/>. An empty set returns the very same instance, so a match with no
/// edits plays and hashes exactly as before. Never adds or removes a list entry (every wire index stays valid). Musou Mode and Warfront never take a set (<see cref="Allowed"/>).
/// <para>
/// Each entry is checked on its own (<see cref="Check"/>: row, target, mode, finite, range, whole, step, wire limit); a refused one is skipped and the rest of the batch applies (the F8 rule).
/// Relations (<see cref="TuneRow.Relation"/>) are checked on the config with the whole batch applied, so two values moved together (fall-off start and end) pass where either alone would not;
/// entries whose relation fails are refused and the rest is applied again, until no relation fails. Deterministic: server, clients and bots get the same result from the same inputs.
/// </para>
/// </summary>
public static class TuningApply
{
    /// <summary>Whether a config may take a tuning set: never Musou Mode or Warfront (whose profile includes Musou's flag).</summary>
    public static bool Allowed(SimConfig config) => (config.Extras & (ContentExtras.Musou | ContentExtras.Warfront)) == 0;

    /// <summary>The effective config: <paramref name="join"/> with the set's valid entries applied (an empty set, or nothing valid to apply: <paramref name="join"/> itself).</summary>
    public static SimConfig Apply(SimConfig join, TuningSet set, TuneCatalog? catalog = null) => Resolve(join, set, catalog).Config;

    /// <summary>
    /// A promoted default (<c>config/tuning-default.json</c>, loaded for every Classic match on server, client and bots alike): <see cref="Apply"/> plus the applied set recorded as
    /// <see cref="SimConfig.TuningDefault"/>, which the config hash covers (a build with a promoted default meets only builds with the same one). An empty set, Musou Mode and Warfront:
    /// <paramref name="config"/> itself. Entries whose target this profile does not load are skipped.
    /// </summary>
    public static SimConfig ApplyDefault(SimConfig config, TuningSet set, TuneCatalog? catalog = null)
    {
        var r = Resolve(config, set, catalog);
        return r.Applied.IsEmpty ? config : r.Config with { TuningDefault = r.Applied };
    }

    /// <summary>Whether one entry may be applied to <paramref name="join"/> (relations aside: those need the whole batch, see <see cref="Resolve"/>).</summary>
    public static TuneRefusal Check(SimConfig join, TuneEntry e, TuneCatalog? catalog = null)
    {
        catalog ??= TuneCatalog.Default;
        if (!Allowed(join)) return TuneRefusal.NotInThisMode;
        if (catalog.Row(e.Row) is not { } row) return TuneRefusal.UnknownRow;
        if (row.ReadOnly) return TuneRefusal.ReadOnly;
        if (row.Loaded is { } loaded && !loaded(join)) return TuneRefusal.NotLoaded;
        if (!TuneCatalog.TryNames(row, join, e.Target, e.Variant, out _, out _)) return TuneRefusal.UnknownTarget;
        if (row.IsList)
        {
            // tuning-panel M2: the target has no such field (heat on a gun without heat). M3b (review N6): a perk copy is checked against the copy itself, not its base: a copy without the
            // field (no penetration record where the base has one) is refused before its setter would meet a missing record; a copy with a field its base lacks may be edited.
            if (e.Variant == TuneEntry.BaseVariant ? !row.Applies(join, e.Target) : float.IsNaN(row.Get(join, e.Target, e.Variant))) return TuneRefusal.UnknownTarget;
        }
        float v = e.Value;
        if (!float.IsFinite(v)) return TuneRefusal.NotFinite;
        if (v < row.Min || v > row.Max) return TuneRefusal.OutOfRange;
        if (row.Whole && v != MathF.Round(v)) return TuneRefusal.NotWhole;
        if (row.Step > 0f)
        {
            double steps = (v - (double)row.Min) / row.Step;
            if (Math.Abs(steps - Math.Round(steps)) > 1e-4) return TuneRefusal.OffStep;
        }
        if ((row.WireMin is { } lo && v < lo) || (row.WireMax is { } hi && v > hi)) return TuneRefusal.WireLimit;
        return TuneRefusal.None;
    }

    /// <summary>Applies a set and says what was applied and what was refused (see the class remarks).</summary>
    public static TuningResult Resolve(SimConfig join, TuningSet set, TuneCatalog? catalog = null)
    {
        ArgumentNullException.ThrowIfNull(join);
        ArgumentNullException.ThrowIfNull(set);
        if (set.IsEmpty) return new TuningResult(join, TuningSet.Empty, []);
        catalog ??= TuneCatalog.Default;
        var refused = new List<TuneRefused>();
        var candidates = new List<(TuneEntry Entry, TuneRow Row)>(set.Count);
        foreach (var e in set.Entries)
        {
            var why = Check(join, e, catalog);
            if (why != TuneRefusal.None) { refused.Add(new(e, why)); continue; }
            var row = catalog.Row(e.Row)!;
            if (row.Get(join, e.Target, e.Variant) == e.Value) continue;   // equal to the config's value: nothing to apply, dropped (deltas only)
            candidates.Add((e, row));
        }
        var config = Build(join, candidates);
        // relations on the whole batch; drop the entries whose relation fails and build again (each round removes at least one, so this ends)
        while (candidates.Count > 0)
        {
            var failing = candidates.Where(x => FailsRelation(join, config, x.Entry, x.Row)).ToList();
            if (failing.Count == 0) break;
            foreach (var x in failing) { refused.Add(new(x.Entry, TuneRefusal.Relational)); candidates.Remove(x); }
            config = Build(join, candidates);
        }
        refused.Sort((a, b) => TuneEntry.Compare(a.Entry, b.Entry));
        return new TuningResult(config, TuningSet.FromEntries(candidates.Select(x => x.Entry)), refused);
    }

    /// <summary>
    /// tuning-panel M2 (review P3): an edit of the set in force. <paramref name="wanted"/> is <paramref name="live"/> with the edit's slots (<paramref name="edited"/>) changed or reset. A refused new
    /// value never takes an earlier entry with it: a refused edited slot keeps its value in force (its live entry), and an edited slot whose new value (or reset) would make an earlier, valid entry fail
    /// its relation (fall-off start 210 and end 220 in force, then end 205) is put back to its value in force and reported as <see cref="TuneRefusal.Relational"/>; first the edited slots on the same
    /// tab and target as the entry that would be lost, then, if that is not enough, every edited slot. <see cref="EditResult.Dropped"/> names every slot the edit did not get, each once.
    /// </summary>
    public static EditResult ResolveEdit(SimConfig join, TuningSet live, TuningSet wanted, IReadOnlyCollection<(ushort Row, ushort Target, byte Variant)> edited, TuneCatalog? catalog = null)
    {
        catalog ??= TuneCatalog.Default;
        var editedSet = edited.ToHashSet();
        var dropped = new Dictionary<(ushort, ushort, byte), TuneRefused>();
        var current = wanted;
        TuningSet Revert(TuningSet set, (ushort Row, ushort Target, byte Variant) slot) =>
            live.TryGet(slot.Row, slot.Target, slot.Variant, out float was) ? set.With(new TuneEntry(slot.Row, slot.Target, slot.Variant, was)) : set.Reset(slot.Row, slot.Target, slot.Variant);
        TuneEntry WantedEntry((ushort Row, ushort Target, byte Variant) slot) =>
            wanted.TryGet(slot.Row, slot.Target, slot.Variant, out float v) ? new TuneEntry(slot.Row, slot.Target, slot.Variant, v) : new TuneEntry(slot.Row, slot.Target, slot.Variant, float.NaN);
        bool InForce(TuningSet set, (ushort Row, ushort Target, byte Variant) slot, out float v) => set.TryGet(slot.Row, slot.Target, slot.Variant, out v);
        for (int round = 0; ; round++)
        {
            var r = Resolve(join, current, catalog);
            // a refused edited slot: its value in force stays (not the original)
            var refusedEdited = r.Refused.Where(x => editedSet.Contains(x.Entry.Slot) && !dropped.ContainsKey(x.Entry.Slot)).ToList();
            foreach (var x in refusedEdited) dropped[x.Entry.Slot] = x;
            // an earlier entry (not edited) the edit would lose
            var lost = live.Entries.Where(e => !editedSet.Contains(e.Slot) && !(InForce(r.Applied, e.Slot, out float now) && now == e.Value)).ToList();
            var toRevert = refusedEdited.Select(x => x.Entry.Slot).Where(slot => InForce(live, slot, out _) && !(InForce(current, slot, out float c) && InForce(live, slot, out float l) && c == l)).ToList();
            if (lost.Count > 0)
            {
                var near = editedSet.Where(slot => !SameAsLive(current, slot) && lost.Any(e => SameItem(catalog, e.Slot, slot))).ToList();
                if (near.Count == 0) near = editedSet.Where(slot => !SameAsLive(current, slot)).ToList();
                foreach (var slot in near)
                {
                    toRevert.Add(slot);
                    dropped.TryAdd(slot, new TuneRefused(WantedEntry(slot), TuneRefusal.Relational));
                }
            }
            toRevert = toRevert.Distinct().ToList();
            if (toRevert.Count == 0 || round > editedSet.Count + 1)
            {
                foreach (var e in lost) dropped.TryAdd(e.Slot, new TuneRefused(e, r.Refused.FirstOrDefault(x => x.Entry.Slot == e.Slot).Reason is var why && why != TuneRefusal.None ? why : TuneRefusal.Relational));
                var list = dropped.Values.ToList();
                list.Sort((a, b) => TuneEntry.Compare(a.Entry, b.Entry));
                return new EditResult(r, list);
            }
            foreach (var slot in toRevert) current = Revert(current, slot);
        }

        bool SameAsLive(TuningSet set, (ushort Row, ushort Target, byte Variant) slot)
        {
            bool a = set.TryGet(slot.Row, slot.Target, slot.Variant, out float x), b = live.TryGet(slot.Row, slot.Target, slot.Variant, out float y);
            return a == b && (!a || x == y);
        }
    }

    /// <summary>
    /// Whether an entry's relation fails in the effective config: at its own target and variant, and (M3b, review N7) for a base entry at every perk copy of its target that kept the relation
    /// in the join config, since the base edit carries into the copies that did not change the field (<see cref="TuneCarry"/>): a copy whose other end the perk changed could otherwise end up with
    /// its fall-off start past its end. A copy the data already leave inconsistent does not refuse the edit.
    /// </summary>
    static bool FailsRelation(SimConfig join, SimConfig config, TuneEntry e, TuneRow row)
    {
        if (row.Relation is not { } rel) return false;
        if (!rel(config, e.Target, e.Variant)) return true;
        if (e.Variant != TuneEntry.BaseVariant || !row.IsList || row.VariantNames is not { } variants) return false;
        int count = Math.Min(variants(config, e.Target).Count, TuneEntry.BaseVariant);
        for (int v = 0; v < count; v++)
            if (rel(join, e.Target, v) && !rel(config, e.Target, v)) return true;
        return false;
    }

    /// <summary>
    /// Whether two slots are of one item: rows of the same tab, the same list (M3b: the key's kind, its first segment, so a strike and a pack at the same index on one tab are two items) and
    /// the same target (a global row: the same tab and kind).
    /// </summary>
    static bool SameItem(TuneCatalog catalog, (ushort Row, ushort Target, byte Variant) a, (ushort Row, ushort Target, byte Variant) b) =>
        catalog.Row(a.Row) is { } ra && catalog.Row(b.Row) is { } rb && ra.Tab == rb.Tab && KindOf(ra.Key) == KindOf(rb.Key) && a.Target == b.Target;

    /// <summary>A key's kind: its first segment (<c>weapon</c>, <c>thrown</c>, <c>upgrade</c>, ...).</summary>
    internal static string KindOf(string key)
    {
        int slash = key.IndexOf('/', StringComparison.Ordinal);
        return slash < 0 ? key : key[..slash];
    }

    static SimConfig Build(SimConfig join, List<(TuneEntry Entry, TuneRow Row)> entries)
    {
        var c = join;
        foreach (var (e, row) in entries) c = row.Set!(c, e.Target, e.Variant, e.Value);
        return c;
    }
}

/// <summary>
/// tuning-panel (architect notes section 3.2; owner question 4, the brief's default): a perk's copy of an item (<see cref="UpgradeVariant{T}"/>) follows an edit of the base item's field
/// unless the perk itself changed that field, which keeps the perk's value (edited in the Perks tab under its <c>@upgrade</c> key). Rows over items with variants call it in their setter.
/// </summary>
public static class TuneCarry
{
    /// <summary>
    /// The variants with the base edit carried: each variant whose field equals <paramref name="baseBefore"/> (the join config's base value: the perk did not change it) gets
    /// <paramref name="baseAfter"/>; the others keep theirs. Nothing to carry: the same list instance (so an unchanged config stays equal by reference).
    /// </summary>
    public static IReadOnlyList<UpgradeVariant<T>> Variants<T>(IReadOnlyList<UpgradeVariant<T>> variants, float baseBefore, float baseAfter, Func<T, float> get, Func<T, float, T> set) where T : class
    {
        if (variants.Count == 0 || baseBefore == baseAfter) return variants;
        UpgradeVariant<T>[]? copy = null;
        for (int i = 0; i < variants.Count; i++)
        {
            var v = variants[i];
            if (get(v.Spec) != baseBefore) continue;
            copy ??= variants.ToArray();
            copy[i] = v with { Spec = set(v.Spec, baseAfter) };
        }
        return copy is null ? variants : Array.AsReadOnly(copy);
    }
}

/// <summary>
/// tuning-panel (owner card 2026-12-19: "Linked, can unlink"): the Loyalist, Chaos and relic (<c>_gold</c>) twins of an item are edited together by default. Twins share an item name
/// (<see cref="PerkValues.ItemName"/>: the power axe and the chain axe, the thunder hammer and the daemon maul) or, for an item it does not know, the wargear name without its
/// <c>sm_</c> / <c>csm_</c> prefix and <c>_gold</c> suffix. The data model stays per name: a linked edit is one entry per twin.
/// </summary>
public static class TuneTwins
{
    /// <summary>The name twins share. A composite target (<see cref="TuneTargets"/>, <c>wargear#part</c>) stems its wargear and keeps its part, so a Loyalist strike and its Chaos twin's strike share one.</summary>
    public static string Stem(string wargear)
    {
        var (item, part) = TuneTargets.Split(wargear);
        if (part is not null) return StemOfItem(item) + TuneTargets.Part + part;
        return StemOfItem(wargear);
    }

    static string StemOfItem(string wargear)
    {
        string item = PerkValues.ItemName(wargear);
        if (!string.Equals(item, wargear, StringComparison.Ordinal)) return item;
        string n = wargear.ToLowerInvariant();
        foreach (var prefix in new[] { "csm_", "sm_" }) if (n.StartsWith(prefix, StringComparison.Ordinal)) { n = n[prefix.Length..]; break; }
        return n.EndsWith("_gold", StringComparison.Ordinal) ? n[..^5] : n;
    }

    /// <summary>The indices of <paramref name="index"/>'s twins in <paramref name="names"/> (itself included), in list order; empty for an index outside the list.</summary>
    public static IReadOnlyList<int> Of(IReadOnlyList<string> names, int index)
    {
        if (index < 0 || index >= names.Count) return [];
        string stem = Stem(names[index]);
        var list = new List<int>();
        for (int i = 0; i < names.Count; i++) if (string.Equals(Stem(names[i]), stem, StringComparison.Ordinal)) list.Add(i);
        return list;
    }

    /// <summary>
    /// A linked edit: the entry for each twin of its target (same row, variant and value), in list order. A global entry and a perk-variant entry are returned alone (twins' variant
    /// lists differ; the Perks tab maps them by upgrade).
    /// </summary>
    public static IReadOnlyList<TuneEntry> Linked(TuneEntry entry, IReadOnlyList<string> names)
    {
        if (entry.Target == TuneEntry.GlobalTarget || entry.Variant != TuneEntry.BaseVariant) return [entry];
        var twins = Of(names, entry.Target);
        return twins.Count == 0 ? [entry] : twins.Select(i => entry with { Target = (ushort)i }).ToArray();
    }

    /// <summary>
    /// tuning-panel M3b: a linked edit that may be a perk copy's (the Perks tab). A base entry is linked as <see cref="Linked"/> does; a perk-copy entry goes to the same perk's copy on each
    /// twin, matched by its upgrades (order and case ignored), where that twin has such a copy with the field; a global entry or a row without targets: the entry alone. In list order.
    /// </summary>
    public static IReadOnlyList<TuneEntry> LinkedVariant(TuneEntry entry, TuneRow row, SimConfig config)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(config);
        if (!row.IsList || entry.Target == TuneEntry.GlobalTarget) return [entry];
        var names = row.TargetNames!(config);
        if (entry.Variant == TuneEntry.BaseVariant) return Linked(entry, names);
        var own = row.VariantNames?.Invoke(config, entry.Target) ?? [];
        if (entry.Variant >= own.Count) return [entry];
        string key = UpgradeKey(own[entry.Variant]);
        var list = new List<TuneEntry>();
        foreach (int t in Of(names, entry.Target))
        {
            if (t == entry.Target) { list.Add(entry); continue; }
            var variants = row.VariantNames!(config, t);
            for (int v = 0; v < variants.Count && v < TuneEntry.BaseVariant; v++)
            {
                if (UpgradeKey(variants[v]) != key || float.IsNaN(row.Get(config, t, v))) continue;
                list.Add(entry with { Target = (ushort)t, Variant = (byte)v });
                break;
            }
        }
        return list.Count == 0 ? [entry] : list;
    }

    /// <summary>A variant name's upgrades in one comparable form (sorted, lower case).</summary>
    static string UpgradeKey(string variant) =>
        string.Join("+", variant.Split('+').Select(u => u.ToLowerInvariant()).Order(StringComparer.Ordinal));
}
