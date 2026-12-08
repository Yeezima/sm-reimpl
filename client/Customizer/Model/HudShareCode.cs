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
/// Version 2 (batch 8, lead 51 review L2): after the moved parts, the POINT ICONS choice and the HUD editor's capture point settings (a 32-bit mask of the values that differ from the defaults, then
/// each value: scales and fractions in percent, offsets and the inset as signed 16-bit, colour overrides as 32-bit). A profile whose point settings are all default and POINT ICONS Auto still writes
/// version 1, so those codes stay readable by older clients; version 1 codes are read as before (point settings default).
/// </summary>
public static class HudShareCode
{
    public const string Prefix = "SMH1";
    const byte Version = 1, PointsVersion = 2;
    const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    public static string Encode(HudSettings settings)
    {
        var s = settings.Clamped();
        bool points = s.PointIcons != PointIconMode.Auto || !Equals(s.Points, PointHudSettings.Default);
        var b = new List<byte> { points ? PointsVersion : Version, Pct(s.Scale), Pct(s.Opacity), Pct(s.Vignette), (byte)s.FeedLines, (byte)MathF.Round(s.FeedSeconds), (byte)s.Colours };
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
        if (points) WritePoints(b, s.PointIcons, s.Points);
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
            byte version = Next();
            if (version != Version && version != PointsVersion) { error = NewerVersion; return null; }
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
            var points = version == PointsVersion ? ReadPoints(Next) : (PointIconMode.Auto, PointHudSettings.Default);
            if (points is not { } read) { error = NewerVersion; return null; }   // b8b (review L6): a point field this build does not know
            var (icons, pointSettings) = read;
            if (i != bytes.Length - 1) { error = "The code is damaged (extra data)."; return null; }
            return new HudSettings { Scale = scale, Opacity = opacity, Vignette = vignette, FeedLines = lines, FeedSeconds = seconds, Colours = colours, CustomAlly = ally, CustomEnemy = enemy, Shown = shown, Parts = parts,
                PointIcons = icons, Points = pointSettings }.Clamped();
        }
        catch (FormatException) { error = "The code is damaged or incomplete."; return null; }
    }

    // ---- version 2: the point settings ----

    /// <summary>Field order of the point block's mask: 0-13 the editor's numbers, 14 the corner row hidden (no data), 15-19 the colour overrides (<see cref="PointHudSettings.ColourSlots"/>).</summary>
    enum PointField { StandardScale, LabelOffset, BeamHeight, BeamWidth, BeamIntensity, EdgeScale, EdgeInset, BarScale, BarOffset, RowX, RowY, RowScale, Wear, BlinkSpeed, RowHidden, Colour0 }

    static readonly PointField[] Percent = [PointField.StandardScale, PointField.BeamHeight, PointField.BeamWidth, PointField.BeamIntensity, PointField.EdgeScale, PointField.BarScale, PointField.RowScale, PointField.Wear, PointField.BlinkSpeed];

    static float Get(PointHudSettings p, PointField f) => f switch
    {
        PointField.StandardScale => p.StandardScale, PointField.LabelOffset => p.LabelOffset, PointField.BeamHeight => p.BeamHeight, PointField.BeamWidth => p.BeamWidth,
        PointField.BeamIntensity => p.BeamIntensity, PointField.EdgeScale => p.EdgeScale, PointField.EdgeInset => p.EdgeInset, PointField.BarScale => p.BarScale, PointField.BarOffset => p.BarOffset,
        PointField.RowX => p.RowX, PointField.RowY => p.RowY, PointField.RowScale => p.RowScale, PointField.Wear => p.Wear, PointField.BlinkSpeed => p.BlinkSpeed, _ => 0f,
    };

    static PointHudSettings With(PointHudSettings p, PointField f, float v) => f switch
    {
        PointField.StandardScale => p with { StandardScale = v }, PointField.LabelOffset => p with { LabelOffset = v }, PointField.BeamHeight => p with { BeamHeight = v },
        PointField.BeamWidth => p with { BeamWidth = v }, PointField.BeamIntensity => p with { BeamIntensity = v }, PointField.EdgeScale => p with { EdgeScale = v },
        PointField.EdgeInset => p with { EdgeInset = v }, PointField.BarScale => p with { BarScale = v }, PointField.BarOffset => p with { BarOffset = v }, PointField.RowX => p with { RowX = v },
        PointField.RowY => p with { RowY = v }, PointField.RowScale => p with { RowScale = v }, PointField.Wear => p with { Wear = v }, PointField.BlinkSpeed => p with { BlinkSpeed = v }, _ => p,
    };

    static void WritePoints(List<byte> b, PointIconMode icons, PointHudSettings p)
    {
        var d = PointHudSettings.Default;
        b.Add((byte)icons);
        uint mask = 0;
        for (var f = PointField.StandardScale; f <= PointField.BlinkSpeed; f++) if (Get(p, f) != Get(d, f)) mask |= 1u << (int)f;
        if (!p.RowVisible) mask |= 1u << (int)PointField.RowHidden;
        var slots = PointHudSettings.ColourSlots;
        for (int k = 0; k < slots.Length; k++) if (p.Override(slots[k]) != 0) mask |= 1u << ((int)PointField.Colour0 + k);
        U32(b, mask);
        for (var f = PointField.StandardScale; f <= PointField.BlinkSpeed; f++)
        {
            if ((mask & (1u << (int)f)) == 0) continue;
            if (Array.IndexOf(Percent, f) >= 0) b.Add(Pct(Get(p, f)));
            else U16(b, (ushort)(short)Math.Clamp(MathF.Round(Get(p, f)), short.MinValue, short.MaxValue));
        }
        for (int k = 0; k < slots.Length; k++) if ((mask & (1u << ((int)PointField.Colour0 + k))) != 0) U32(b, p.Override(slots[k]));
    }

    /// <summary>The refusal for a code this build cannot read whole: a later version, or (b8b, review L6) a point field added after this build.</summary>
    public const string NewerVersion = "The code is from a newer version of the game.";

    /// <summary>The point mask's bits this build reads: the numeric fields, RowHidden and one per colour slot. Any other bit is a later field (refused as a newer version).</summary>
    static readonly uint KnownPointBits = (1u << ((int)PointField.Colour0 + PointHudSettings.ColourSlots.Length)) - 1;

    /// <summary>The point block; null when its icon mode or a field its mask names is one this build does not know.</summary>
    static (PointIconMode Icons, PointHudSettings Points)? ReadPoints(Func<byte> next)
    {
        var icons = (PointIconMode)next();
        if (!Enum.IsDefined(icons)) return null;   // b8b round 2 (review nit): a point icon mode added later reads as a newer version, as an unknown field does
        uint mask = R32(next);
        if ((mask & ~KnownPointBits) != 0) return null;
        var p = PointHudSettings.Default;
        for (var f = PointField.StandardScale; f <= PointField.BlinkSpeed; f++)
        {
            if ((mask & (1u << (int)f)) == 0) continue;
            p = With(p, f, Array.IndexOf(Percent, f) >= 0 ? next() / 100f : (short)R16(next));
        }
        if ((mask & (1u << (int)PointField.RowHidden)) != 0) p = p with { RowVisible = false };
        var slots = PointHudSettings.ColourSlots;
        for (int k = 0; k < slots.Length; k++) if ((mask & (1u << ((int)PointField.Colour0 + k))) != 0) p = p.WithOverride(slots[k], R32(next));
        return (icons, p);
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
