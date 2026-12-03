using System;
using System.Collections.Generic;

namespace SmClient.Customizer.Model;

/// <summary>
/// crosshair-1201 (owner decision 2026-12-01: "a share code (copy/paste)"; ours): the main crosshair as a short text the player can copy and paste. <c>SMXH-1-</c> followed by the look's values packed into
/// bytes, base64url, with a checksum byte. The <c>1</c> is the version: a newer version's code is refused with its own message, never misread. A code that does not read changes nothing. Engine-free.
/// </summary>
public static class CrosshairShareCode
{
    public const string Prefix = "SMXH-";
    public const int Version = 1;
    const int PayloadBytes = 39;

    /// <summary>The words shown for a code that cannot be used (the tab puts them in its toast).</summary>
    public const string NotACode = "NOT A CROSSHAIR CODE", Damaged = "THAT CROSSHAIR CODE IS DAMAGED", Newer = "THAT CODE IS FROM A NEWER VERSION";

    public static string Encode(CrosshairLook look)
    {
        var l = look.Clamped();
        var b = new List<byte>(PayloadBytes + 1) { (byte)l.Style };
        void C(uint c) { b.Add(ColourValue.R(c)); b.Add(ColourValue.G(c)); b.Add(ColourValue.B(c)); b.Add(ColourValue.A(c)); }
        static byte P(float v) => (byte)Math.Clamp((int)MathF.Round(v * 100f), 0, 100);
        C(l.Colour); b.Add(P(l.Opacity));
        b.Add((byte)l.Size); b.Add((byte)l.Thickness); b.Add((byte)l.Gap); b.Add((byte)l.Rotation);
        b.Add((byte)((l.PerArm ? 1 : 0) | (l.Outline ? 2 : 0) | (l.CentreDot ? 4 : 0) | (l.DotColour is null ? 8 : 0) | (l.FollowSpread ? 16 : 0)));
        b.Add((byte)l.Top); b.Add((byte)l.Bottom); b.Add((byte)l.Left); b.Add((byte)l.Right);
        b.Add((byte)l.OutlineThickness); C(l.OutlineColour); b.Add(P(l.OutlineOpacity));
        C(l.DotColour ?? 0); b.Add((byte)l.DotSize); b.Add(P(l.DotOpacity));
        b.Add((byte)l.Tint); C(l.TintColour);
        b.Add((byte)l.HitMarker); C(l.HitColour); b.Add((byte)l.HitSize);
        b.Add((byte)l.Scoped);
        b.Add(Check(b));
        return Prefix + Version + "-" + Convert.ToBase64String(b.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>Reads a code (spaces around it ignored, the prefix in any case). On failure <paramref name="error"/> says why and <paramref name="look"/> is null.</summary>
    public static bool TryDecode(string? text, out CrosshairLook? look, out string? error)
    {
        look = null; error = NotACode;
        if (text is null) return false;
        var s = text.Trim();
        if (!s.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return false;
        s = s[Prefix.Length..];
        int dash = s.IndexOf('-');
        if (dash <= 0 || !int.TryParse(s[..dash], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int version)) return false;
        if (version > Version) { error = Newer; return false; }
        if (version < 1) return false;
        byte[] b;
        try
        {
            string body = s[(dash + 1)..].Replace('-', '+').Replace('_', '/');
            b = Convert.FromBase64String(body + new string('=', (4 - body.Length % 4) % 4));
        }
        catch (FormatException) { error = Damaged; return false; }
        if (b.Length != PayloadBytes + 1 || Check(b.AsSpan(0, PayloadBytes)) != b[PayloadBytes]) { error = Damaged; return false; }
        int i = 0;
        byte N() => b[i++];
        uint C() { uint c = ColourValue.Of(b[i], b[i + 1], b[i + 2], b[i + 3]); i += 4; return c; }
        float P() => N() / 100f;
        var style = (CrosshairStyle)N();
        uint colour = C(); float opacity = P();
        int size = N(), thick = N(), gap = N(), rot = N();
        int flags = N();
        int top = N(), bottom = N(), left = N(), right = N();
        int ot = N(); uint oc = C(); float oo = P();
        uint dc = C(); int ds = N(); float dop = P();
        var tint = (CrosshairTint)N(); uint tc = C();
        var hit = (CrosshairHitMarker)N(); uint hc = C(); int hs = N();
        var scoped = (CrosshairScoped)N();
        if (!Enum.IsDefined(style) || !Enum.IsDefined(tint) || !Enum.IsDefined(hit) || !Enum.IsDefined(scoped)) { error = Damaged; return false; }
        look = new CrosshairLook(style, colour, opacity, size, thick, gap, rot, (flags & 1) != 0, top, bottom, left, right, (flags & 2) != 0, ot, oc, oo,
            (flags & 4) != 0, (flags & 8) != 0 ? null : dc, ds, dop, (flags & 16) != 0, tint, tc, hit, hc, hs, scoped).Clamped();
        error = null;
        return true;
    }

    /// <summary>A checksum byte (the bytes' sum, each weighted by its place, mod 251), so a mistyped character is caught.</summary>
    static byte Check(IReadOnlyList<byte> b) { int sum = 0; for (int i = 0; i < b.Count; i++) sum = (sum + b[i] * (i + 1)) % 251; return (byte)sum; }

    static byte Check(ReadOnlySpan<byte> b) { int sum = 0; for (int i = 0; i < b.Length; i++) sum = (sum + b[i] * (i + 1)) % 251; return (byte)sum; }
}
