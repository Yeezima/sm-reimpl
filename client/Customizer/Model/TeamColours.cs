using System;
using System.Globalization;

namespace SmClient.Customizer.Model;

/// <summary>A colour-vision type of the colour-blind check (Machado, Oliveira and Fernandes 2009, full severity).</summary>
public enum ColourVision { Normal, Deuteranopia, Protanopia, Tritanopia }

/// <summary>
/// The HUD's ally / enemy colour sets (owner 2026-12-01; mockup r2 07, approved; ours) for name tags and point markers, with the colour-blind check the owner asked for: each pair seen with normal vision and
/// with the three dichromacies (Machado 2009 at full severity, applied to linear sRGB), the difference as CIE76 ΔE in CIELAB (D65). A pair is "clearly apart" for a vision at ΔE 40 or more.
/// <list type="bullet">
/// <item><see cref="TeamColourSet.Original"/>: the HUD's gold and red, the red nudged 8° of hue toward magenta (#E61412 → #E6122C, ΔE 12 from the original red) so it clears the deuteranopia check (36 → 41);
/// a deliberate change from the original (docs/changes-from-original.md).</item>
/// <item><see cref="TeamColourSet.Deuteranopia"/> (shown as COLOUR-BLIND SAFE): blue and orange, apart for all three dichromacies.</item>
/// <item><see cref="TeamColourSet.Protanopia"/>, <see cref="TeamColourSet.Tritanopia"/>: apart for their own vision (and normal vision).</item>
/// <item><see cref="TeamColourSet.HighContrast"/>: lime and magenta (the mockup's cyan / magenta was only 43 for deuteranopia), apart by more than 130 for every vision.</item>
/// </list>
/// Engine-free; colours are 0xRRGGBBAA.
/// </summary>
public static class TeamColours
{
    /// <summary>The level a pair must reach for a vision to count as clearly apart (owner 2026-12-01).</summary>
    public const double MinDeltaE = 40.0;

    /// <summary>The HUD's own gold (<c>Hud.Gold</c>, 0.98 0.80 0.12) and red (<c>Hud.RedText</c>, 0.90 0.08 0.07) before the nudge.</summary>
    public const uint OriginalGold = 0xFACC1FFF, OriginalRed = 0xE61412FF;

    /// <summary>The Original set's nudge of the red: 8° of hue toward magenta (as a share of the hue circle, negative = toward magenta); the HUD turns its red pixels by it.</summary>
    public const float NudgeHueShift = -8f / 360f;

    public readonly record struct Pair(uint Ally, uint Enemy, string Label, ColourVision? Target);

    static readonly Pair[] Sets =
    [
        new(OriginalGold, 0xE6122CFF, "ORIGINAL", ColourVision.Deuteranopia),
        new(0x4499FFFF, 0xF0302AFF, "BLUE / RED", null),
        new(0x3D8BFFFF, 0xFF9500FF, "COLOUR-BLIND SAFE", ColourVision.Deuteranopia),
        new(0x4FA8FFFF, 0xFFD700FF, "PROTANOPIA", ColourVision.Protanopia),
        new(0x00DFC8FF, 0xFF3D7FFF, "TRITANOPIA", ColourVision.Tritanopia),
        new(0x40FF00FF, 0xFF00FFFF, "HIGH CONTRAST", null),
    ];

    /// <summary>A preset's pair (CUSTOM has none of its own: the Original pair is returned for it).</summary>
    public static Pair Of(TeamColourSet set) => set is >= TeamColourSet.Original and < TeamColourSet.Custom ? Sets[(int)set] : Sets[0] with { Label = "CUSTOM" };

    public static string Label(TeamColourSet set) => set == TeamColourSet.Custom ? "CUSTOM" : Of(set).Label;

    // ---- colour arithmetic ----

    public static (double R, double G, double B) Rgb(uint c) => (((c >> 24) & 0xFF) / 255.0, ((c >> 16) & 0xFF) / 255.0, ((c >> 8) & 0xFF) / 255.0);
    public static double Alpha(uint c) => (c & 0xFF) / 255.0;

    public static uint Pack(double r, double g, double b, double a = 1.0)
    {
        uint B(double v) => (uint)Math.Clamp((int)Math.Round(v * 255.0), 0, 255);
        return (B(r) << 24) | (B(g) << 16) | (B(b) << 8) | B(a);
    }

    public static string Hex(uint c) => "#" + c.ToString("X8", CultureInfo.InvariantCulture);

    /// <summary>Reads <c>#RRGGBB</c> or <c>#RRGGBBAA</c> (the # optional).</summary>
    public static bool TryParseHex(string? text, out uint colour)
    {
        colour = 0;
        if (text is null) return false;
        var s = text.Trim().TrimStart('#');
        if (s.Length == 6) s += "FF";
        return s.Length == 8 && uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out colour);
    }

    static double Lin(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    static double Gam(double c) { c = Math.Clamp(c, 0.0, 1.0); return c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1.0 / 2.4) - 0.055; }

    // Machado, Oliveira and Fernandes (2009), "A Physiologically-based Model for Simulation of Color Vision Deficiency", severity 1.0 matrices (published table).
    static readonly double[,] Deut = { { 0.367322, 0.860646, -0.227968 }, { 0.280085, 0.672501, 0.047413 }, { -0.011820, 0.042940, 0.968881 } };
    static readonly double[,] Prot = { { 0.152286, 1.052583, -0.204868 }, { 0.114503, 0.786281, 0.099216 }, { -0.003882, -0.048116, 1.051998 } };
    static readonly double[,] Trit = { { 1.255528, -0.076749, -0.178779 }, { -0.078411, 0.930809, 0.147602 }, { 0.004733, 0.691367, 0.303900 } };

    /// <summary>A colour as a person with <paramref name="vision"/> sees it (sRGB 0..1).</summary>
    public static (double R, double G, double B) Simulate((double R, double G, double B) c, ColourVision vision)
    {
        var m = vision switch { ColourVision.Deuteranopia => Deut, ColourVision.Protanopia => Prot, ColourVision.Tritanopia => Trit, _ => null };
        if (m is null) return c;
        double r = Lin(c.R), g = Lin(c.G), b = Lin(c.B);
        return (Gam(m[0, 0] * r + m[0, 1] * g + m[0, 2] * b), Gam(m[1, 0] * r + m[1, 1] * g + m[1, 2] * b), Gam(m[2, 0] * r + m[2, 1] * g + m[2, 2] * b));
    }

    /// <summary>CIELAB (D65) of an sRGB colour.</summary>
    public static (double L, double A, double B) Lab((double R, double G, double B) c)
    {
        double r = Lin(c.R), g = Lin(c.G), b = Lin(c.B);
        double x = (0.4124564 * r + 0.3575761 * g + 0.1804375 * b) / 0.95047, y = 0.2126729 * r + 0.7151522 * g + 0.0721750 * b, z = (0.0193339 * r + 0.1191920 * g + 0.9503041 * b) / 1.08883;
        static double F(double t) => t > 216.0 / 24389.0 ? Math.Cbrt(t) : (24389.0 / 27.0 * t + 16.0) / 116.0;
        double fx = F(x), fy = F(y), fz = F(z);
        return (116.0 * fy - 16.0, 500.0 * (fx - fy), 200.0 * (fy - fz));
    }

    /// <summary>The CIE76 difference of two colours as a person with <paramref name="vision"/> sees them.</summary>
    public static double DeltaE(uint a, uint b, ColourVision vision = ColourVision.Normal)
    {
        var la = Lab(Simulate(Rgb(a), vision)); var lb = Lab(Simulate(Rgb(b), vision));
        return Math.Sqrt((la.L - lb.L) * (la.L - lb.L) + (la.A - lb.A) * (la.A - lb.A) + (la.B - lb.B) * (la.B - lb.B));
    }

    /// <summary>The smallest of a pair's differences over every vision.</summary>
    public static double WorstDeltaE(uint a, uint b)
    {
        double m = double.MaxValue;
        foreach (var v in Enum.GetValues<ColourVision>()) m = Math.Min(m, DeltaE(a, b, v));
        return m;
    }
}
