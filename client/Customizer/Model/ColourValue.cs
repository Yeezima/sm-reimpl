using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SmClient.Customizer.Model;

/// <summary>
/// crosshair-1201 (ours, client only): a colour of the Options menu as one 32-bit value <c>0xRRGGBBAA</c> (straight alpha), its hex text <c>#RRGGBBAA</c> and the hue / saturation / value the shared
/// colour picker (<c>ColourPicker</c>) edits. Engine-free (the tests and the crosshair settings use it; the client turns it into a Godot colour).
/// </summary>
public static class ColourValue
{
    public const uint White = 0xFFFFFFFF, Black = 0x000000FF;

    /// <summary>The picker's eight presets (owner-approved mockup r2, the order of its swatches): white, green, yellow, cyan, magenta, red, orange, black.</summary>
    public static readonly uint[] PickerPresets = [0xFFFFFFFF, 0x00FF00FF, 0xFFE600FF, 0x00E5FFFF, 0xFF00E6FF, 0xFF2418FF, 0xFF8A00FF, 0x000000FF];

    public static byte R(uint c) => (byte)(c >> 24);
    public static byte G(uint c) => (byte)(c >> 16);
    public static byte B(uint c) => (byte)(c >> 8);
    public static byte A(uint c) => (byte)c;

    public static uint Of(byte r, byte g, byte b, byte a = 255) => ((uint)r << 24) | ((uint)g << 16) | ((uint)b << 8) | a;

    /// <summary>The colour with its alpha replaced.</summary>
    public static uint WithAlpha(uint c, byte a) => (c & 0xFFFFFF00u) | a;

    /// <summary>Channels as 0..1 floats (straight alpha).</summary>
    public static (float R, float G, float B, float A) Floats(uint c) => (R(c) / 255f, G(c) / 255f, B(c) / 255f, A(c) / 255f);

    /// <summary>A colour from 0..1 floats (clamped, rounded).</summary>
    public static uint FromFloats(float r, float g, float b, float a = 1f)
    {
        static byte Q(float v) => (byte)Math.Clamp((int)MathF.Round((float.IsFinite(v) ? v : 0f) * 255f), 0, 255);
        return Of(Q(r), Q(g), Q(b), Q(a));
    }

    /// <summary><c>#RRGGBBAA</c>, upper case.</summary>
    public static string Hex(uint c) => "#" + c.ToString("X8", CultureInfo.InvariantCulture);

    /// <summary>
    /// Reads a typed hex colour: <c>#RRGGBBAA</c>, <c>#RRGGBB</c> (opaque), <c>#RGB</c> (each digit doubled, opaque), with or without the <c>#</c>, any case, spaces around ignored. False for anything
    /// else (the picker then keeps its colour and marks the field).
    /// </summary>
    public static bool TryParseHex(string? text, out uint colour)
    {
        colour = 0;
        if (text is null) return false;
        var s = text.Trim();
        if (s.StartsWith('#')) s = s[1..];
        if (s.Length is not (3 or 6 or 8) || !s.All(Uri.IsHexDigit)) return false;
        if (s.Length == 3) s = string.Concat(s.Select(ch => new string(ch, 2)));
        if (s.Length == 6) s += "FF";
        return uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out colour);
    }

    /// <summary>Hue (0..1, 0 red), saturation and value (0..1) of a colour (its alpha aside).</summary>
    public static (float H, float S, float V) ToHsv(uint c)
    {
        var (r, g, b, _) = Floats(c);
        float max = MathF.Max(r, MathF.Max(g, b)), min = MathF.Min(r, MathF.Min(g, b)), d = max - min;
        float h = 0f;
        if (d > 1e-6f)
        {
            if (max == r) h = ((g - b) / d) % 6f;
            else if (max == g) h = (b - r) / d + 2f;
            else h = (r - g) / d + 4f;
            h /= 6f;
            if (h < 0f) h += 1f;
        }
        return (h, max <= 1e-6f ? 0f : d / max, max);
    }

    /// <summary>The colour of a hue, saturation and value (0..1 each, hue wrapping) with alpha <paramref name="a"/> (0..1).</summary>
    public static uint FromHsv(float h, float s, float v, float a = 1f)
    {
        h = float.IsFinite(h) ? h - MathF.Floor(h) : 0f;
        s = Math.Clamp(float.IsFinite(s) ? s : 0f, 0f, 1f); v = Math.Clamp(float.IsFinite(v) ? v : 0f, 0f, 1f);
        float c = v * s, x = c * (1f - MathF.Abs(h * 6f % 2f - 1f)), m = v - c;
        (float r, float g, float b) = (int)(h * 6f) switch { 0 => (c, x, 0f), 1 => (x, c, 0f), 2 => (0f, c, x), 3 => (0f, x, c), 4 => (x, 0f, c), _ => (c, 0f, x) };
        return FromFloats(r + m, g + m, b + m, a);
    }

    /// <summary>The most a recent-colours list keeps (the picker's LAST 8).</summary>
    public const int RecentCount = 8;

    /// <summary>A recent-colours list with <paramref name="colour"/> in front (moved there when it was already in it), at most <see cref="RecentCount"/> long.</summary>
    public static IReadOnlyList<uint> PushRecent(IReadOnlyList<uint> recent, uint colour) =>
        new[] { colour }.Concat(recent.Where(c => c != colour)).Take(RecentCount).ToArray();

    /// <summary>The saved form of a recent-colours list: hex values joined by commas (<c>RRGGBBAA,RRGGBBAA</c>).</summary>
    public static string WriteRecent(IReadOnlyList<uint> recent) => string.Join(",", recent.Take(RecentCount).Select(c => c.ToString("X8", CultureInfo.InvariantCulture)));

    /// <summary>Reads <see cref="WriteRecent"/>'s text; bad entries are skipped, duplicates dropped, at most <see cref="RecentCount"/> kept.</summary>
    public static IReadOnlyList<uint> ReadRecent(string? text)
    {
        var list = new List<uint>();
        if (string.IsNullOrWhiteSpace(text)) return list;
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (part.Length == 8 && TryParseHex(part, out var c) && !list.Contains(c)) { list.Add(c); if (list.Count == RecentCount) break; }
        return list;
    }
}
