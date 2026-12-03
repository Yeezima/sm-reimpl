using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SmClient.Customizer.Model;

/// <summary>
/// The HUD profile's share code (owner 2026-12-01: "a share code covering the whole profile"; ours): every HUD setting and the layout in a short text a player can copy and paste, like
/// <c>SMH1-0ABC-DEFG-...</c>. Bytes: a version, the global scale, opacity and vignette (percent), the kill feed's lines and seconds, the colour set (the two custom colours only for CUSTOM), the
/// elements' switches, then a mask of the parts with their own scale (one byte each, percent) and a mask of the moved parts (anchor byte and two signed 16-bit offsets each), and a CRC-8;
/// written in Crockford's base 32 in groups of four. Never the crosshair (it has its own code). Engine-free.
/// </summary>
public static class HudShareCode
{
    public const string Prefix = "SMH1";
    const byte Version = 1;
    const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    public static string Encode(HudSettings settings)
    {
        var s = settings.Clamped();
        var b = new List<byte> { Version, Pct(s.Scale), Pct(s.Opacity), Pct(s.Vignette), (byte)s.FeedLines, (byte)MathF.Round(s.FeedSeconds), (byte)s.Colours };
        if (s.Colours == TeamColourSet.Custom) { U32(b, s.CustomAlly); U32(b, s.CustomEnemy); }
        byte shown = 0;
        foreach (var e in Enum.GetValues<HudElement>()) if (s.IsShown(e)) shown |= (byte)(1 << (int)e);
        b.Add(shown);
        var parts = Enum.GetValues<HudPart>();
        ushort scaled = 0, moved = 0;
        foreach (var p in parts) { var l = s.Part(p); if (Pct(l.Scale) != 100) scaled |= (ushort)(1 << (int)p); if (l.Moved) moved |= (ushort)(1 << (int)p); }
        U16(b, scaled); U16(b, moved);
        foreach (var p in parts) if ((scaled & (1 << (int)p)) != 0) b.Add(Pct(s.Part(p).Scale));
        foreach (var p in parts)
            if ((moved & (1 << (int)p)) != 0)
            {
                var l = s.Part(p);
                b.Add((byte)(AnchorIndex(l.Ax) * 3 + AnchorIndex(l.Ay)));
                U16(b, (ushort)(short)Math.Clamp(MathF.Round(l.Dx), short.MinValue, short.MaxValue));
                U16(b, (ushort)(short)Math.Clamp(MathF.Round(l.Dy), short.MinValue, short.MaxValue));
            }
        b.Add(Crc8(b));
        var text = Base32(b.ToArray());
        var sb = new StringBuilder(Prefix);
        for (int i = 0; i < text.Length; i += 4) sb.Append('-').Append(text, i, Math.Min(4, text.Length - i));
        return sb.ToString();
    }

    /// <summary>Reads a code (case, spaces and dashes do not matter; O reads as 0, I and L as 1). Null with <paramref name="error"/> when it is not a HUD code or is damaged.</summary>
    public static HudSettings? Decode(string? code, out string error)
    {
        error = "";
        var clean = new string((code ?? "").ToUpperInvariant().Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());
        if (!clean.StartsWith(Prefix, StringComparison.Ordinal)) { error = "Not a HUD share code (it starts with " + Prefix + ")."; return null; }
        var bytes = FromBase32(clean[Prefix.Length..]);
        if (bytes is null || bytes.Length < 12) { error = "The code is damaged or incomplete."; return null; }
        if (Crc8(bytes.AsSpan(0, bytes.Length - 1).ToArray()) != bytes[^1]) { error = "The code is damaged (its check does not match)."; return null; }
        try
        {
            int i = 0;
            byte Next() => i < bytes.Length - 1 ? bytes[i++] : throw new FormatException();
            if (Next() != Version) { error = "The code is from a newer version of the game."; return null; }
            float scale = Next() / 100f, opacity = Next() / 100f, vignette = Next() / 100f;
            int lines = Next(); float seconds = Next();
            var colours = (TeamColourSet)Next();
            if (!Enum.IsDefined(colours)) colours = TeamColourSet.Original;
            var def = HudSettings.Default;
            uint ally = def.CustomAlly, enemy = def.CustomEnemy;
            if (colours == TeamColourSet.Custom) { ally = R32(Next); enemy = R32(Next); }
            byte shownMask = Next();
            var shown = Enum.GetValues<HudElement>().Select(e => (shownMask & (1 << (int)e)) != 0).ToArray();
            ushort scaled = R16(Next), moved = R16(Next);
            var parts = Enumerable.Repeat(HudPartLayout.Default, HudSettings.PartCount).ToArray();
            foreach (var p in Enum.GetValues<HudPart>()) if ((scaled & (1 << (int)p)) != 0) parts[(int)p] = parts[(int)p] with { Scale = Next() / 100f };
            foreach (var p in Enum.GetValues<HudPart>())
                if ((moved & (1 << (int)p)) != 0)
                {
                    int a = Next();
                    float dx = (short)R16(Next), dy = (short)R16(Next);
                    if (HudLayout.Def(p).Movable) parts[(int)p] = parts[(int)p] with { Moved = true, Ax = (a / 3 % 3) / 2f, Ay = (a % 3) / 2f, Dx = dx, Dy = dy };
                }
            if (i != bytes.Length - 1) { error = "The code is damaged (extra data)."; return null; }
            return new HudSettings { Scale = scale, Opacity = opacity, Vignette = vignette, FeedLines = lines, FeedSeconds = seconds, Colours = colours, CustomAlly = ally, CustomEnemy = enemy, Shown = shown, Parts = parts }.Clamped();
        }
        catch (FormatException) { error = "The code is damaged or incomplete."; return null; }
    }

    static byte Pct(float v) => (byte)Math.Clamp((int)MathF.Round(v * 100f), 0, 255);
    static int AnchorIndex(float a) => a < 0.25f ? 0 : a > 0.75f ? 2 : 1;
    static void U16(List<byte> b, ushort v) { b.Add((byte)(v >> 8)); b.Add((byte)v); }
    static void U32(List<byte> b, uint v) { b.Add((byte)(v >> 24)); b.Add((byte)(v >> 16)); b.Add((byte)(v >> 8)); b.Add((byte)v); }
    static ushort R16(Func<byte> next) { int hi = next(); return (ushort)((hi << 8) | next()); }
    static uint R32(Func<byte> next) { uint v = 0; for (int k = 0; k < 4; k++) v = (v << 8) | next(); return v; }

    /// <summary>CRC-8 (polynomial 0x07).</summary>
    static byte Crc8(IEnumerable<byte> data)
    {
        byte crc = 0;
        foreach (byte d in data) { crc ^= d; for (int k = 0; k < 8; k++) crc = (byte)((crc & 0x80) != 0 ? (crc << 1) ^ 0x07 : crc << 1); }
        return crc;
    }

    static string Base32(byte[] data)
    {
        var sb = new StringBuilder();
        int buffer = 0, bits = 0;
        foreach (byte d in data)
        {
            buffer = (buffer << 8) | d; bits += 8;
            while (bits >= 5) { sb.Append(Alphabet[(buffer >> (bits - 5)) & 31]); bits -= 5; }
        }
        if (bits > 0) sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    static byte[]? FromBase32(string text)
    {
        var bytes = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (char ch in text)
        {
            char c = ch switch { 'O' => '0', 'I' or 'L' => '1', _ => ch };
            int v = Alphabet.IndexOf(c);
            if (v < 0) return null;
            buffer = (buffer << 5) | v; bits += 5;
            if (bits >= 8) { bytes.Add((byte)(buffer >> (bits - 8))); bits -= 8; buffer &= (1 << bits) - 1; }
        }
        return bytes.ToArray();
    }
}
