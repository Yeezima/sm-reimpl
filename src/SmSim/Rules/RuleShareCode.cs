using System.Security.Cryptography;
using System.Text;

namespace SmSim;

/// <summary>
/// Host rules M1: a rule set as text a host can paste to another ("SMR1-AE4G-..."). It covers the rules only (owner, mockup round 1), never the map, mode or content
/// profile. The text is <see cref="Prefix"/> then the <see cref="RuleSetCodec"/> bytes and a 2-byte check (the first two bytes of their SHA-256) in Crockford base32
/// (digits and capitals without I, L, O, U), grouped by four with '-'. Reading ignores case, spaces and dashes, and takes I and L as 1 and O as 0.
/// </summary>
public static class RuleShareCode
{
    /// <summary>The code's prefix (version 1 of the share code; the blob carries its own <see cref="RuleSetCodec.Version"/>).</summary>
    public const string Prefix = "SMR1-";
    const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    const int CheckBytes = 2;

    /// <summary>The share code of <paramref name="rules"/>.</summary>
    public static string Encode(RuleSet rules)
    {
        var blob = RuleSetCodec.Encode(rules);
        var hash = SHA256.HashData(blob);
        var data = new byte[blob.Length + CheckBytes];
        blob.CopyTo(data, 0);
        data[^2] = hash[0]; data[^1] = hash[1];
        string text = Base32(data);
        var grouped = new StringBuilder(Prefix);
        for (int i = 0; i < text.Length; i++)
        {
            if (i > 0 && i % 4 == 0) grouped.Append('-');
            grouped.Append(text[i]);
        }
        return grouped.ToString();
    }

    /// <summary>Reads a share code; false with a short <paramref name="error"/> for another prefix, a character outside the alphabet, a failed check or a blob the codec refuses.</summary>
    public static bool TryDecode(string? code, out RuleSet rules, out string error)
    {
        rules = RuleSet.Default; error = "";
        string text = (code ?? "").Trim().ToUpperInvariant();
        if (!text.StartsWith(Prefix, StringComparison.Ordinal) && !text.StartsWith(Prefix.TrimEnd('-'), StringComparison.Ordinal)) { error = $"a rules code starts with {Prefix}"; return false; }
        text = text[(Prefix.Length - 1)..];
        var digits = new List<int>(text.Length);
        foreach (char raw in text)
        {
            if (raw is '-' or ' ') continue;
            char ch = raw switch { 'I' or 'L' => '1', 'O' => '0', _ => raw };
            int d = Alphabet.IndexOf(ch);
            if (d < 0) { error = $"'{raw}' is not a rules code character"; return false; }
            digits.Add(d);
        }
        if (digits.Count * 5 / 8 > RuleSetCodec.MaxBytes + CheckBytes) { error = "the rules code is too long"; return false; }
        var data = FromBase32(digits, out bool clean);
        if (!clean || data.Length < 1 + 1 + CheckBytes) { error = "the rules code is incomplete"; return false; }
        var blob = data.AsSpan(0, data.Length - CheckBytes);
        var hash = SHA256.HashData(blob);
        if (hash[0] != data[^2] || hash[1] != data[^1]) { error = "the rules code's check failed (a character is wrong or missing)"; return false; }
        return RuleSetCodec.TryDecode(blob, out rules, out error);
    }

    static string Base32(byte[] data)
    {
        var sb = new StringBuilder((data.Length * 8 + 4) / 5);
        int buffer = 0, bits = 0;
        foreach (byte b in data)
        {
            buffer = (buffer << 8) | b; bits += 8;
            while (bits >= 5) { sb.Append(Alphabet[(buffer >> (bits - 5)) & 31]); bits -= 5; }
            buffer &= (1 << bits) - 1;
        }
        if (bits > 0) sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    /// <summary>The bytes of base32 digits; <paramref name="clean"/> false when the padding bits are not zero or a whole digit is left over (a mistyped code).</summary>
    static byte[] FromBase32(List<int> digits, out bool clean)
    {
        var bytes = new List<byte>(digits.Count * 5 / 8);
        int buffer = 0, bits = 0;
        foreach (int d in digits)
        {
            buffer = (buffer << 5) | d; bits += 5;
            if (bits >= 8) { bytes.Add((byte)(buffer >> (bits - 8))); bits -= 8; buffer &= (1 << bits) - 1; }
        }
        clean = bits < 5 && buffer == 0;
        return bytes.ToArray();
    }
}
