using SmSim;

namespace SmNet;

/// <summary>What a <see cref="DevTuneEdit"/> asks for (tuning-panel, protocol 101).</summary>
public enum DevTuneOp : byte
{
    /// <summary>Sets each entry's slot (row, target, variant) to its value; a value equal to the match's own drops the slot (deltas only).</summary>
    Apply = 1,
    /// <summary>Puts each entry's slot back to the match's own value; the entries' values are ignored.</summary>
    ResetEntries = 2,
    /// <summary>Puts every slot back (no entries): the match plays its join config again.</summary>
    ResetAll = 3,
}

/// <summary>
/// Client to server (tuning-panel, protocol 101; ours, a test aid): an edit of the live tuning set, made from the tuning panel. Obeyed on the same terms as the F8 cancel editor's
/// <see cref="DevCancelEdit"/> (a <c>--dev-tools</c> server listening on loopback alone, a loopback requester, never a bot or a spectator; Musou Mode and Warfront refuse it); otherwise ignored.
/// Session u32, op u8, count u8, then count entries of <see cref="TuneEntry.Size"/> bytes (u16 row, u16 target, u8 variant, f32 value), at most <see cref="Protocol.MaxTuneEntries"/>.
/// </summary>
public sealed record DevTuneEdit(uint Session, DevTuneOp Op, IReadOnlyList<TuneEntry> Entries) : Message;

/// <summary>
/// Server to client (tuning-panel, protocol 101): the live tuning set in force. <see cref="Hash"/> is <see cref="TuningSet.Hash"/> of the set. With no chunks it is the beacon a <c>--dev-tools</c> server sends once a
/// second to every loopback player and bot; a client whose own set has another hash asks for the set (<see cref="DevCommandKind.TuneSync"/>). With chunks it is the set itself, <see cref="Chunks"/> messages of at most
/// <see cref="Protocol.MaxTuneEntries"/> entries (an empty set is one chunk with no entries); a client that has every chunk of one hash plays the set. Hash u32, chunk u8, chunks u8, count u8, entries.
/// </summary>
public sealed record DevTuneSync(uint Hash, int Chunk, int Chunks, IReadOnlyList<TuneEntry> Entries) : Message;

public static partial class Protocol
{
    /// <summary>Most entries in one tuning message (100 x 9 bytes, inside one datagram).</summary>
    public const int MaxTuneEntries = 100;
    /// <summary>Most chunks of one tuning sync (6400 entries: a set needing more is not synced and the server says so in its log).</summary>
    public const int MaxTuneChunks = 64;

    static void WriteTuneEntries(Writer w, IReadOnlyList<TuneEntry> entries)
    {
        int n = Math.Min(entries.Count, MaxTuneEntries);
        w.U8((byte)n);
        for (int i = 0; i < n; i++)
        {
            var e = entries[i];
            w.U16(e.Row); w.U16(e.Target); w.U8(e.Variant); w.F32(e.Value);
        }
    }

    static List<TuneEntry>? ReadTuneEntries(ref Reader r)
    {
        int n = r.U8();
        if (n > MaxTuneEntries) return null;
        var list = new List<TuneEntry>(n);
        for (int i = 0; i < n; i++)
        {
            ushort row = r.U16(), target = r.U16(); byte variant = r.U8(); float value = r.F32();
            if (row == TuneEntry.NoRow || !float.IsFinite(value)) return null;
            list.Add(new TuneEntry(row, target, variant, value));
        }
        return list;
    }

    static void WriteDevTuneEdit(Writer w, DevTuneEdit e)
    {
        w.U8((byte)Kind.DevTuneEdit); w.U32(e.Session); w.U8((byte)e.Op);
        WriteTuneEntries(w, e.Entries);
    }

    static DevTuneEdit? ReadDevTuneEdit(ref Reader r)
    {
        uint session = r.U32();
        int op = r.U8();
        if (op < (int)DevTuneOp.Apply || op > (int)DevTuneOp.ResetAll) return null;
        var entries = ReadTuneEntries(ref r);
        return entries is null || (op == (int)DevTuneOp.ResetAll && entries.Count != 0) ? null : new DevTuneEdit(session, (DevTuneOp)op, entries);
    }

    static void WriteDevTuneSync(Writer w, DevTuneSync s)
    {
        w.U8((byte)Kind.DevTuneSync); w.U32(s.Hash); w.U8((byte)Math.Clamp(s.Chunk, 0, 255)); w.U8((byte)Math.Clamp(s.Chunks, 0, MaxTuneChunks));
        WriteTuneEntries(w, s.Entries);
    }

    static DevTuneSync? ReadDevTuneSync(ref Reader r)
    {
        uint hash = r.U32();
        int chunk = r.U8(), chunks = r.U8();
        if (chunks > MaxTuneChunks || (chunks > 0 && chunk >= chunks)) return null;
        var entries = ReadTuneEntries(ref r);
        return entries is null || (chunks == 0 && entries.Count != 0) ? null : new DevTuneSync(hash, chunk, chunks, entries);
    }

    /// <summary>The sync messages for a set: its entries split into chunks of <see cref="MaxTuneEntries"/> (an empty set: one chunk with none); null when it needs more than <see cref="MaxTuneChunks"/>.</summary>
    public static List<DevTuneSync>? TuneSyncChunks(TuningSet set)
    {
        int chunks = Math.Max(1, (set.Count + MaxTuneEntries - 1) / MaxTuneEntries);
        if (chunks > MaxTuneChunks) return null;
        var list = new List<DevTuneSync>(chunks);
        for (int i = 0; i < chunks; i++) list.Add(new DevTuneSync(set.Hash, i, chunks, set.Entries.Skip(i * MaxTuneEntries).Take(MaxTuneEntries).ToList()));
        return list;
    }

    /// <summary>The edit messages for a batch of entries: one datagram per <see cref="MaxTuneEntries"/> (a reset-all is one message with no entries).</summary>
    public static List<DevTuneEdit> TuneEditMessages(uint session, DevTuneOp op, IReadOnlyList<TuneEntry> entries)
    {
        if (op == DevTuneOp.ResetAll || entries.Count == 0) return [new DevTuneEdit(session, op, [])];
        var list = new List<DevTuneEdit>();
        for (int i = 0; i < entries.Count; i += MaxTuneEntries) list.Add(new DevTuneEdit(session, op, entries.Skip(i).Take(MaxTuneEntries).ToList()));
        return list;
    }
}

/// <summary>
/// tuning-panel (protocol 101): puts a set back together from its <see cref="DevTuneSync"/> chunks, in any order. Chunks of another hash than the ones held start over; a set is given out once
/// every chunk of its hash is in, and only when its own hash is the one announced (a mixed or corrupted set is dropped and the next beacon asks again).
/// </summary>
public sealed class TuneSyncAssembler
{
    readonly Dictionary<int, DevTuneSync> _chunks = new();
    uint _hash;

    /// <summary>Takes one chunk; true with the whole set when it was the last one missing.</summary>
    public bool Take(DevTuneSync s, out TuningSet set)
    {
        set = TuningSet.Empty;
        if (s.Chunks == 0) return false;   // a beacon carries no set
        if (s.Hash != _hash || _chunks.Values.Any(c => c.Chunks != s.Chunks)) { _chunks.Clear(); _hash = s.Hash; }
        _chunks[s.Chunk] = s;
        for (int i = 0; i < s.Chunks; i++) if (!_chunks.ContainsKey(i)) return false;
        var whole = TuningSet.FromEntries(Enumerable.Range(0, s.Chunks).SelectMany(i => _chunks[i].Entries));
        _chunks.Clear();
        if (whole.Hash != s.Hash) return false;
        set = whole;
        return true;
    }

    /// <summary>Forgets any chunks held (a new connection or Challenge).</summary>
    public void Clear() { _chunks.Clear(); _hash = 0; }
}
