using System.Buffers.Binary;
using System.Numerics;
using SmSim.Extras.AddedEquipment;

namespace SmNet.Extras.AddedEquipment;

/// <summary>One stealthed player a recipient may know of (himself or an ally): his id and the server tick his field ends at the latest.</summary>
public readonly record struct StealthEntry(ushort Player, uint EndTick);

/// <summary>One player's added overshield as a fraction of its full layer (<paramref name="Fraction"/> 1..255 of 255; a player without one is left out of the list).</summary>
public readonly record struct OvershieldShare(ushort Player, byte Fraction);

/// <summary>A stealth field's activation (server to every client, one-shot): who, where (game space, metres) and the server tick of the release.</summary>
public readonly record struct StealthFlash(ushort Player, Vector3 Position, uint Tick);

/// <summary>
/// The added equipment's wire (stims-1213 T2; docs/added-content.md section 21): envelope tag <see cref="Tag"/> (54, the next free one: 50 executions, 51 and 52 Warfront, 53 the lascannon laser sight; was 53 until stims-1213 T3), sent only by a server whose match plays the
/// added equipment (<see cref="AddedEquipmentRules.On"/>: Classic Extended), so a faithful, Musou or Warfront server never sends it; <c>Protocol.Version</c> and
/// <c>ContentExtras.WireVersion</c> do not move (the config hash's added-equipment block does, <see cref="AddedEquipmentRules.Version"/>). Nothing rides the snapshots, kill entries or the
/// Hello (rule 3). Every payload starts with a kind byte. Little-endian. Decoders return false on anything malformed (wrong kind, a count above its cap, a length that does not match, a
/// non-finite position, a zero fraction, a cloud that ends before it starts) and never throw.
/// <list type="bullet">
/// <item>Stealth (kind 1, per recipient: the player himself and his allies only): <c>[u8 1][u8 n]{[u16 player][u32 end tick]}</c>, at most <see cref="MaxEntries"/>; an empty list says
/// nobody the recipient may know of is stealthed (an own field that is gone has ended).</item>
/// <item>Smoke clouds (kind 2, every client): <c>[u8 2][u8 n]{[u16 id][f32 x][f32 y][f32 z][u32 start tick][u32 end tick]}</c>, at most <see cref="AddedEquipmentRules.MaxSmokeClouds"/>.</item>
/// <item>Overshield list (kind 3, every client, the own entry included: the client cannot split its <c>Shield</c> into armour and layer): <c>[u8 3][u8 n]{[u16 player][u8 fraction]}</c>,
/// at most <see cref="MaxEntries"/>.</item>
/// <item>Stealth activation flash (kind 4, every client, one-shot sent in <see cref="FlashRepeats"/> consecutive messages; the client plays each (player, tick) once):
/// <c>[u8 4][u16 player][f32 x][f32 y][f32 z][u32 tick]</c>.</item>
/// </list>
/// Lists go on every change and again at <see cref="ResendHz"/> while not empty, and their change to empty in <see cref="FlashRepeats"/> consecutive messages (the executions wire's rule).
/// </summary>
public static class AddedEquipmentWire
{
    /// <summary>The envelope tag (the next free one after the laser sight's 53).</summary>
    public const byte Tag = 54;
    public const byte StealthKind = 1, SmokeKind = 2, OvershieldKind = 3, FlashKind = 4;
    /// <summary>Most entries in one stealth or overshield list (ours: Classic PvP's 8 v 8 has 16 players).</summary>
    public const int MaxEntries = 16;
    public const int StealthEntryBytes = 6, SmokeEntryBytes = 22, OvershieldEntryBytes = 3, FlashBytes = 19;
    /// <summary>A one-shot (or a list's change to empty) goes in this many consecutive messages (a lost datagram is covered).</summary>
    public const int FlashRepeats = 3;
    /// <summary>A list that is not empty is resent this often (Hz) besides on every change.</summary>
    public const double ResendHz = 1.0;

    /// <summary>Whether <paramref name="tag"/> is this wire's.</summary>
    public static bool Owns(byte tag) => tag == Tag;

    /// <summary>The message kind of a payload (0 when empty or unknown).</summary>
    public static byte KindOf(ReadOnlySpan<byte> data) => data.Length > 0 && data[0] is >= StealthKind and <= FlashKind ? data[0] : (byte)0;

    // ---- Stealth (kind 1) ----

    public static byte[] Encode(IReadOnlyList<StealthEntry> entries)
    {
        if (entries.Count > MaxEntries) throw new ArgumentException($"At most {MaxEntries} stealth entries in one list.");
        var b = new byte[2 + StealthEntryBytes * entries.Count];
        b[0] = StealthKind; b[1] = (byte)entries.Count;
        for (int i = 0; i < entries.Count; i++)
        {
            int at = 2 + StealthEntryBytes * i;
            BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(at), entries[i].Player);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at + 2), entries[i].EndTick);
        }
        return b;
    }

    public static bool TryDecode(ReadOnlySpan<byte> data, out StealthEntry[] entries)
    {
        entries = [];
        if (data.Length < 2 || data[0] != StealthKind || data[1] > MaxEntries || data.Length != 2 + StealthEntryBytes * data[1]) return false;
        var list = new StealthEntry[data[1]];
        for (int i = 0; i < list.Length; i++)
        {
            int at = 2 + StealthEntryBytes * i;
            list[i] = new StealthEntry(BinaryPrimitives.ReadUInt16LittleEndian(data[at..]), BinaryPrimitives.ReadUInt32LittleEndian(data[(at + 2)..]));
        }
        entries = list;
        return true;
    }

    // ---- Smoke clouds (kind 2) ----

    public static byte[] Encode(IReadOnlyList<SmokeCloud> clouds)
    {
        if (clouds.Count > AddedEquipmentRules.MaxSmokeClouds) throw new ArgumentException($"At most {AddedEquipmentRules.MaxSmokeClouds} smoke clouds in one list.");
        var b = new byte[2 + SmokeEntryBytes * clouds.Count];
        b[0] = SmokeKind; b[1] = (byte)clouds.Count;
        for (int i = 0; i < clouds.Count; i++)
        {
            int at = 2 + SmokeEntryBytes * i;
            var c = clouds[i];
            BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(at), c.Id);
            BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(at + 2), c.Centre.X);
            BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(at + 6), c.Centre.Y);
            BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(at + 10), c.Centre.Z);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at + 14), c.StartTick);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at + 18), c.EndTick);
        }
        return b;
    }

    public static bool TryDecode(ReadOnlySpan<byte> data, out SmokeCloud[] clouds)
    {
        clouds = [];
        if (data.Length < 2 || data[0] != SmokeKind || data[1] > AddedEquipmentRules.MaxSmokeClouds || data.Length != 2 + SmokeEntryBytes * data[1]) return false;
        var list = new SmokeCloud[data[1]];
        for (int i = 0; i < list.Length; i++)
        {
            int at = 2 + SmokeEntryBytes * i;
            var centre = new Vector3(BinaryPrimitives.ReadSingleLittleEndian(data[(at + 2)..]), BinaryPrimitives.ReadSingleLittleEndian(data[(at + 6)..]),
                BinaryPrimitives.ReadSingleLittleEndian(data[(at + 10)..]));
            uint start = BinaryPrimitives.ReadUInt32LittleEndian(data[(at + 14)..]), end = BinaryPrimitives.ReadUInt32LittleEndian(data[(at + 18)..]);
            if (!float.IsFinite(centre.X) || !float.IsFinite(centre.Y) || !float.IsFinite(centre.Z) || end < start) return false;
            list[i] = new SmokeCloud(BinaryPrimitives.ReadUInt16LittleEndian(data[at..]), centre, start, end);
        }
        clouds = list;
        return true;
    }

    // ---- Overshield (kind 3) ----

    public static byte[] Encode(IReadOnlyList<OvershieldShare> entries)
    {
        if (entries.Count > MaxEntries) throw new ArgumentException($"At most {MaxEntries} overshield entries in one list.");
        var b = new byte[2 + OvershieldEntryBytes * entries.Count];
        b[0] = OvershieldKind; b[1] = (byte)entries.Count;
        for (int i = 0; i < entries.Count; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(2 + OvershieldEntryBytes * i), entries[i].Player);
            b[4 + OvershieldEntryBytes * i] = entries[i].Fraction;
        }
        return b;
    }

    public static bool TryDecode(ReadOnlySpan<byte> data, out OvershieldShare[] entries)
    {
        entries = [];
        if (data.Length < 2 || data[0] != OvershieldKind || data[1] > MaxEntries || data.Length != 2 + OvershieldEntryBytes * data[1]) return false;
        var list = new OvershieldShare[data[1]];
        for (int i = 0; i < list.Length; i++)
        {
            byte fraction = data[4 + OvershieldEntryBytes * i];
            if (fraction == 0) return false;
            list[i] = new OvershieldShare(BinaryPrimitives.ReadUInt16LittleEndian(data[(2 + OvershieldEntryBytes * i)..]), fraction);
        }
        entries = list;
        return true;
    }

    /// <summary>A layer as a wire fraction of the full layer: 0 for none, else 1..255 (a sliver is never sent as none).</summary>
    public static byte Fraction(float layer, float full) =>
        !(layer > 0f) || !(full > 0f) ? (byte)0 : (byte)Math.Clamp((int)MathF.Ceiling(layer / full * 255f), 1, 255);

    // ---- Stealth activation flash (kind 4) ----

    public static byte[] Encode(StealthFlash f)
    {
        var b = new byte[FlashBytes];
        b[0] = FlashKind;
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(1), f.Player);
        BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(3), f.Position.X);
        BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(7), f.Position.Y);
        BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(11), f.Position.Z);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(15), f.Tick);
        return b;
    }

    public static bool TryDecode(ReadOnlySpan<byte> data, out StealthFlash flash)
    {
        flash = default;
        if (data.Length != FlashBytes || data[0] != FlashKind) return false;
        var at = new Vector3(BinaryPrimitives.ReadSingleLittleEndian(data[3..]), BinaryPrimitives.ReadSingleLittleEndian(data[7..]), BinaryPrimitives.ReadSingleLittleEndian(data[11..]));
        if (!float.IsFinite(at.X) || !float.IsFinite(at.Y) || !float.IsFinite(at.Z)) return false;
        flash = new StealthFlash(BinaryPrimitives.ReadUInt16LittleEndian(data[1..]), at, BinaryPrimitives.ReadUInt32LittleEndian(data[15..]));
        return true;
    }
}
