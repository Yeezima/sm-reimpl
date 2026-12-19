using System.Buffers.Binary;

namespace SmSim;

/// <summary>
/// tuning-panel: one edited value: catalog row <paramref name="Row"/> (<see cref="TuneRow.Id"/>), a list row's target (index into the config's list; <see cref="GlobalTarget"/> for a
/// global row), a perk variant of that target (<see cref="BaseVariant"/> for the item itself) and the new absolute value. Never an original value. On the wire 9 bytes
/// (u16 row, u16 target, u8 variant, f32 value, little-endian), the same as <see cref="TuningSet.CanonicalBytes"/>.
/// </summary>
public readonly record struct TuneEntry(ushort Row, ushort Target, byte Variant, float Value)
{
    /// <summary>The target of a global row (a value of the config itself, not of a list entry).</summary>
    public const ushort GlobalTarget = 0xFFFF;
    /// <summary>The variant of the item itself (no perk copy).</summary>
    public const byte BaseVariant = 0xFF;
    /// <summary>An id no row has (reserved).</summary>
    public const ushort NoRow = 0xFFFF;
    /// <summary>Bytes of one entry on the wire and in <see cref="TuningSet.CanonicalBytes"/>.</summary>
    public const int Size = 9;

    /// <summary>The (row, target, variant) the entry edits: a set holds one value per slot.</summary>
    public (ushort Row, ushort Target, byte Variant) Slot => (Row, Target, Variant);

    /// <summary>Two entries are equal when they edit the same slot with the same bits (so NaN equals NaN and 0 does not equal -0: <see cref="TuningSet"/> normalises -0 to 0).</summary>
    public bool Equals(TuneEntry other) => Row == other.Row && Target == other.Target && Variant == other.Variant
        && BitConverter.SingleToInt32Bits(Value) == BitConverter.SingleToInt32Bits(other.Value);

    public override int GetHashCode() => HashCode.Combine(Row, Target, Variant, BitConverter.SingleToInt32Bits(Value));

    internal static int Compare(TuneEntry a, TuneEntry b)
    {
        int c = a.Row.CompareTo(b.Row);
        if (c != 0) return c;
        c = a.Target.CompareTo(b.Target);
        return c != 0 ? c : a.Variant.CompareTo(b.Variant);
    }

    internal TuneEntry Normalized() => Value == 0f ? this with { Value = 0f } : this;   // -0 → 0 (so a set's bytes and hash have one form)
}

/// <summary>
/// tuning-panel (architect notes sections 3.1-3.2): an immutable set of edits, deltas only: one <see cref="TuneEntry"/> per (row, target, variant), sorted by them, never an original value.
/// The override layer applies it on top of a match's config (<see cref="TuningApply"/>); an empty set changes nothing. <see cref="Hash"/> is order independent (the entries are sorted),
/// so server and clients compare it in the once-a-second beacon as F8 compares <c>CancelData.Hash</c>. Value equality over the entries.
/// </summary>
public sealed class TuningSet : IEquatable<TuningSet>
{
    readonly TuneEntry[] _entries;

    TuningSet(TuneEntry[] sorted)
    {
        _entries = sorted;
        Hash = ComputeHash(sorted);
    }

    /// <summary>No edits.</summary>
    public static readonly TuningSet Empty = new([]);

    /// <summary>The edits, sorted by (row, target, variant).</summary>
    public IReadOnlyList<TuneEntry> Entries => _entries;
    /// <summary>How many edits.</summary>
    public int Count => _entries.Length;
    /// <summary>Whether the set edits nothing.</summary>
    public bool IsEmpty => _entries.Length == 0;
    /// <summary>A stable 32-bit hash of the entries (FNV-1a over <see cref="CanonicalBytes"/>): equal sets have equal hashes whatever order their edits were made in.</summary>
    public uint Hash { get; }

    /// <summary>A set of these entries (the last of two for one slot wins; -0 becomes 0). No entries: <see cref="Empty"/>.</summary>
    public static TuningSet FromEntries(IEnumerable<TuneEntry> entries)
    {
        var bySlot = new Dictionary<(ushort, ushort, byte), TuneEntry>();
        foreach (var e in entries) bySlot[e.Slot] = e.Normalized();
        if (bySlot.Count == 0) return Empty;
        var sorted = bySlot.Values.ToArray();
        Array.Sort(sorted, TuneEntry.Compare);
        return new TuningSet(sorted);
    }

    /// <summary>The set with <paramref name="entry"/> set (replacing the slot's value). With <paramref name="baseline"/>: an entry equal to the baseline's value removes the slot instead.</summary>
    public TuningSet With(TuneEntry entry, SimConfig? baseline = null, TuneCatalog? catalog = null)
    {
        if (baseline is not null && EqualsConfig(entry, baseline, catalog ?? TuneCatalog.Default)) return Reset(entry.Row, entry.Target, entry.Variant);
        return FromEntries(_entries.Where(e => e.Slot != entry.Slot).Append(entry));
    }

    /// <summary>The set without the slot (back to the config's value).</summary>
    public TuningSet Reset(ushort row, ushort target, byte variant)
    {
        int i = Array.FindIndex(_entries, e => e.Row == row && e.Target == target && e.Variant == variant);
        if (i < 0) return this;
        return _entries.Length == 1 ? Empty : new TuningSet([.. _entries[..i], .. _entries[(i + 1)..]]);
    }

    /// <summary>No edits (<see cref="Empty"/>).</summary>
    public TuningSet ResetAll() => Empty;

    /// <summary>The slot's edited value, if the set has one.</summary>
    public bool TryGet(ushort row, ushort target, byte variant, out float value)
    {
        foreach (var e in _entries)
            if (e.Row == row && e.Target == target && e.Variant == variant) { value = e.Value; return true; }
        value = 0f;
        return false;
    }

    /// <summary>The set without the entries whose value equals <paramref name="baseline"/>'s (the build default: deltas only). Entries the catalog or config cannot read are kept.</summary>
    public TuningSet WithoutDefaults(SimConfig baseline, TuneCatalog? catalog = null)
    {
        catalog ??= TuneCatalog.Default;
        var kept = _entries.Where(e => !EqualsConfig(e, baseline, catalog)).ToArray();
        return kept.Length == _entries.Length ? this : kept.Length == 0 ? Empty : new TuningSet(kept);
    }

    static bool EqualsConfig(TuneEntry e, SimConfig c, TuneCatalog catalog) =>
        catalog.Row(e.Row) is { } row && TuneCatalog.TryNames(row, c, e.Target, e.Variant, out _, out _) && row.Get(c, e.Target, e.Variant) == e.Value;

    /// <summary>The entries as bytes: 9 per entry in order (<see cref="TuneEntry"/>), little-endian. The config hash of a promoted default and the wire use them.</summary>
    public byte[] CanonicalBytes()
    {
        var bytes = new byte[_entries.Length * TuneEntry.Size];
        for (int i = 0; i < _entries.Length; i++)
        {
            var span = bytes.AsSpan(i * TuneEntry.Size, TuneEntry.Size);
            var e = _entries[i];
            BinaryPrimitives.WriteUInt16LittleEndian(span, e.Row);
            BinaryPrimitives.WriteUInt16LittleEndian(span[2..], e.Target);
            span[4] = e.Variant;
            BinaryPrimitives.WriteSingleLittleEndian(span[5..], e.Value);
        }
        return bytes;
    }

    /// <summary>A set from <see cref="CanonicalBytes"/> (any order; the last of two for one slot wins); false when the length is not a whole number of entries.</summary>
    public static bool TryFromCanonical(ReadOnlySpan<byte> bytes, out TuningSet set)
    {
        set = Empty;
        if (bytes.Length % TuneEntry.Size != 0) return false;
        var list = new TuneEntry[bytes.Length / TuneEntry.Size];
        for (int i = 0; i < list.Length; i++)
        {
            var span = bytes.Slice(i * TuneEntry.Size, TuneEntry.Size);
            list[i] = new TuneEntry(BinaryPrimitives.ReadUInt16LittleEndian(span), BinaryPrimitives.ReadUInt16LittleEndian(span[2..]), span[4], BinaryPrimitives.ReadSingleLittleEndian(span[5..]));
        }
        set = FromEntries(list);
        return true;
    }

    static uint ComputeHash(TuneEntry[] sorted)
    {
        uint h = 2166136261;
        void Mix(byte b) { h ^= b; h *= 16777619; }
        Span<byte> one = stackalloc byte[TuneEntry.Size];
        foreach (var e in sorted)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(one, e.Row);
            BinaryPrimitives.WriteUInt16LittleEndian(one[2..], e.Target);
            one[4] = e.Variant;
            BinaryPrimitives.WriteSingleLittleEndian(one[5..], e.Value);
            foreach (byte b in one) Mix(b);
        }
        return h;
    }

    public bool Equals(TuningSet? other) => other is not null && (ReferenceEquals(this, other) || (Hash == other.Hash && _entries.AsSpan().SequenceEqual(other._entries)));
    public override bool Equals(object? obj) => Equals(obj as TuningSet);
    public override int GetHashCode() => (int)Hash;
    public static bool operator ==(TuningSet? a, TuningSet? b) => a is null ? b is null : a.Equals(b);
    public static bool operator !=(TuningSet? a, TuningSet? b) => !(a == b);

    public override string ToString() => IsEmpty ? "no edits" : $"{Count} edit{(Count == 1 ? "" : "s")} (hash {Hash:X8})";
}
