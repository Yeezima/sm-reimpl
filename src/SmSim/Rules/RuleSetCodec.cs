using System.Buffers.Binary;

namespace SmSim;

/// <summary>
/// Host rules M1: the canonical bytes of a <see cref="RuleSet"/>, used in the server's <c>Challenge</c>, in the config hash (<see cref="SimConfig.Rules"/>) and under the share
/// code (<see cref="RuleShareCode"/>). Layout: a <see cref="Version"/> byte; a presence mask of 7 rule bits per byte (bit i of byte k = rule 7k + i, <see cref="RuleId"/>), the
/// top bit set on every mask byte but the last, no trailing zero byte (one byte 0 for none); then, in rule order, the value of each present rule, little-endian in its row's
/// <see cref="RuleEntry.Bytes"/>. Only rules that differ from their default are present, so a default set is 2 bytes and every set has exactly one encoding. Never larger
/// than <see cref="MaxBytes"/>.
/// </summary>
public static class RuleSetCodec
{
    /// <summary>The layout version (1: host rules M1). A reader refuses any other.</summary>
    public const byte Version = 1;
    /// <summary>The largest blob a Challenge carries (the whole catalog with every rule changed is far smaller; this caps what a reader accepts).</summary>
    public const int MaxBytes = 96;

    /// <summary>The canonical bytes of <paramref name="rules"/>.</summary>
    public static byte[] Encode(RuleSet rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var all = RuleCatalog.All;
        int maskBytes = 1, valueBytes = 0, last = -1;
        for (int i = 0; i < all.Count; i++)
            if (rules[all[i].Id] != all[i].Default) { last = i; valueBytes += all[i].Bytes; }
        if (last >= 0) maskBytes = last / 7 + 1;
        var blob = new byte[1 + maskBytes + valueBytes];
        blob[0] = Version;
        int at = 1 + maskBytes;
        for (int i = 0; i < all.Count; i++)
        {
            var e = all[i];
            int v = rules[e.Id];
            if (v == e.Default) continue;
            blob[1 + i / 7] |= (byte)(1 << (i % 7));
            switch (e.Bytes)
            {
                case 1: blob[at] = (byte)v; break;
                case 2: BinaryPrimitives.WriteUInt16LittleEndian(blob.AsSpan(at), (ushort)v); break;
                default: BinaryPrimitives.WriteInt32LittleEndian(blob.AsSpan(at), v); break;
            }
            at += e.Bytes;
        }
        for (int k = 0; k < maskBytes - 1; k++) blob[1 + k] |= 0x80;
        return blob;
    }

    /// <summary>
    /// Reads a blob; false with a short <paramref name="error"/> for another version, a truncated or overlong blob, an unknown rule bit, a non-canonical mask, or a value the
    /// rule does not take (out of range, off its step, or equal to its default).
    /// </summary>
    public static bool TryDecode(ReadOnlySpan<byte> blob, out RuleSet rules, out string error)
    {
        rules = RuleSet.Default; error = "";
        if (blob.Length == 0) { error = "no rules blob"; return false; }
        if (blob.Length > MaxBytes) { error = $"rules blob of {blob.Length} bytes (at most {MaxBytes})"; return false; }
        if (blob[0] != Version) { error = $"rules version {blob[0]} (this build reads {Version})"; return false; }
        var all = RuleCatalog.All;
        int at = 1;
        var present = new List<int>();
        for (int k = 0; ; k++)
        {
            if (at >= blob.Length) { error = "rules blob truncated in its mask"; return false; }
            byte m = blob[at++];
            bool more = (m & 0x80) != 0;
            for (int bit = 0; bit < 7; bit++)
            {
                if ((m & (1 << bit)) == 0) continue;
                int id = k * 7 + bit;
                if (id >= all.Count) { error = $"unknown rule {id}"; return false; }
                present.Add(id);
            }
            if (!more)
            {
                if ((m & 0x7F) == 0 && k > 0) { error = "rules mask not canonical"; return false; }
                break;
            }
            if ((k + 1) * 7 >= all.Count) { error = "rules mask too long"; return false; }   // the next byte could hold unknown rules only
        }
        var values = all.Select(e => e.Default).ToArray();
        foreach (int id in present)
        {
            var e = all[id];
            if (at + e.Bytes > blob.Length) { error = $"rules blob truncated at {e.Key}"; return false; }
            int v = e.Bytes switch
            {
                1 => blob[at],
                2 => BinaryPrimitives.ReadUInt16LittleEndian(blob[at..]),
                _ => BinaryPrimitives.ReadInt32LittleEndian(blob[at..]),
            };
            at += e.Bytes;
            if (!e.Accepts(v) || v == e.Default) { error = $"rule {e.Key}: value {v} refused"; return false; }
            values[id] = v;
        }
        if (at != blob.Length) { error = $"rules blob has {blob.Length - at} extra bytes"; return false; }
        rules = RuleSet.FromValues(values);
        return true;
    }

    /// <summary>The set a blob holds; throws <see cref="FormatException"/> where <see cref="TryDecode"/> refuses.</summary>
    public static RuleSet Decode(ReadOnlySpan<byte> blob) => TryDecode(blob, out var rules, out string error) ? rules : throw new FormatException(error);
}
