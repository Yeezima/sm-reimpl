using System;
using System.Collections.Generic;

namespace SmClient.Customizer.Model;

public enum CrosshairPrimKind { Rect, Circle, Poly }

/// <summary>One shape of a drawn crosshair, in window pixels: a rectangle (<c>A</c>, <c>B</c> its corner, <c>C</c>, <c>D</c> its size), a filled circle (<c>A</c>, <c>B</c> centre, <c>C</c> radius) or a polygon (<see cref="Points"/> x, y pairs).</summary>
public readonly record struct CrosshairPrim(CrosshairPrimKind Kind, float A, float B, float C, float D, uint Colour, float[]? Points = null);

/// <summary>
/// crosshair-1201 (ours): the shapes of a custom crosshair at a window's size, engine-free so the HUD and the Options preview draw the same thing and the tests can measure it. Sizes are pixels at 1080p times
/// <c>pxPerUnit</c> (the window's height over 1080), rounded to whole pixels; axis-aligned lines sit on whole pixels (an odd thickness is centred on a pixel's centre, an even one on a pixel corner) so they draw
/// crisp at any resolution with no blur. A rotation that is not 0 or 90 degrees gives polygons. Outlines come first, then the lines, then the centre dot.
/// </summary>
public static class CrosshairGeometry
{
    /// <summary>
    /// The shapes of <paramref name="look"/> centred on (<paramref name="cx"/>, <paramref name="cy"/>) (window pixels: the screen centre, where the shots go). <paramref name="spreadUnits"/> is the scatter's opening
    /// (1080p pixels, <c>Hud.Frame.SpreadRadius</c>) that widens the Cross's gap when Follow spread is on; the dots never move. <paramref name="enemy"/>: an enemy is under the crosshair (the tint applies).
    /// Empty for the Original style (the HUD draws the game's own reticle).
    /// </summary>
    public static List<CrosshairPrim> Build(CrosshairLook look, float cx, float cy, float pxPerUnit, float spreadUnits = 0f, bool enemy = false)
    {
        var prims = new List<CrosshairPrim>();
        if (!look.Custom) return prims;
        float k = float.IsFinite(pxPerUnit) && pxPerUnit > 0f ? pxPerUnit : 1f;
        int Px(int units, int min) => Math.Max(min, (int)MathF.Round(units * k));
        uint baseColour = enemy && look.TintValue is { } tint ? tint : look.Colour;
        uint lineC = Fade(baseColour, look.Opacity);
        uint outC = Fade(look.OutlineColour, look.Opacity * look.OutlineOpacity);
        int ot = look.Outline ? Px(look.OutlineThickness, 1) : 0;
        switch (look.Style)
        {
            case CrosshairStyle.Dot:
            {
                int d = Px(look.Size, 1);
                var (ox, oy) = (Origin(cx, d), Origin(cy, d));
                if (ot > 0) prims.Add(new(CrosshairPrimKind.Circle, ox, oy, d / 2f + ot, 0f, outC));
                prims.Add(new(CrosshairPrimKind.Circle, ox, oy, d / 2f, 0f, lineC));
                break;
            }
            case CrosshairStyle.RedDot:
            {
                // A red-dot sight's mark (owner: "similar to a red dot sight"; r2: the dot and its glow, no ring): a soft glow, the dot, a hot centre.
                int d = Px(look.Size, 1);
                var (ox, oy) = (Origin(cx, d), Origin(cy, d));
                float r = d / 2f;
                prims.Add(new(CrosshairPrimKind.Circle, ox, oy, r * 2.6f + 1f, 0f, Fade(baseColour, look.Opacity * 0.12f)));
                prims.Add(new(CrosshairPrimKind.Circle, ox, oy, r * 1.8f + 0.5f, 0f, Fade(baseColour, look.Opacity * 0.25f)));
                prims.Add(new(CrosshairPrimKind.Circle, ox, oy, r * 1.3f, 0f, Fade(baseColour, look.Opacity * 0.45f)));
                prims.Add(new(CrosshairPrimKind.Circle, ox, oy, r, 0f, lineC));
                if (r >= 1.5f) prims.Add(new(CrosshairPrimKind.Circle, ox, oy, r * 0.45f, 0f, Fade(Mix(baseColour, ColourValue.White, 0.55f), look.Opacity)));
                break;
            }
            case CrosshairStyle.Cross:
            case CrosshairStyle.TStyle:
                Lines(look, cx, cy, k, spreadUnits, lineC, outC, ot, prims);
                if (look.CentreDot)
                {
                    int d = Px(look.DotSize, 1);
                    float ox = Origin(cx, d), oy = Origin(cy, d), h = d / 2f;
                    uint dotC = Fade(enemy && look.TintValue is { } t2 ? t2 : look.DotColour ?? baseColour, look.Opacity * look.DotOpacity);
                    if (ot > 0) prims.Add(new(CrosshairPrimKind.Rect, ox - h - ot, oy - h - ot, d + 2 * ot, d + 2 * ot, outC));
                    prims.Add(new(CrosshairPrimKind.Rect, ox - h, oy - h, d, d, dotC));
                }
                break;
        }
        return prims;
    }

    /// <summary>The Cross's (or T-style's) arms: every outline first, then the lines.</summary>
    static void Lines(CrosshairLook look, float cx, float cy, float k, float spreadUnits, uint lineC, uint outC, int ot, List<CrosshairPrim> prims)
    {
        int t = Math.Max(1, (int)MathF.Round(look.Thickness * k));
        float spread = look.FollowSpread && float.IsFinite(spreadUnits) ? Math.Clamp(spreadUnits, 0f, 120f) : 0f;
        int g = Math.Max(0, (int)MathF.Round((look.Gap + spread) * k));
        int L(int units) => Math.Max(0, (int)MathF.Round(units * k));
        int size = Math.Max(1, (int)MathF.Round(look.Size * k));
        int top = look.PerArm ? L(look.Top) : size, bottom = look.PerArm ? L(look.Bottom) : size, left = look.PerArm ? L(look.Left) : size, right = look.PerArm ? L(look.Right) : size;
        if (look.Style == CrosshairStyle.TStyle) top = 0;
        float ox = Origin(cx, t), oy = Origin(cy, t), h = t / 2f;
        // The arms as rectangles around the origin before the rotation: x0, y0, x1, y1.
        var arms = new List<(float X0, float Y0, float X1, float Y1)>(4);
        if (right > 0) arms.Add((h + g, -h, h + g + right, h));
        if (left > 0) arms.Add((-(h + g + left), -h, -(h + g), h));
        if (top > 0) arms.Add((-h, -(h + g + top), h, -(h + g)));
        if (bottom > 0) arms.Add((-h, h + g, h, h + g + bottom));
        int rot = look.Rotation % 360;
        foreach (bool outline in new[] { true, false })
        {
            if (outline && ot <= 0) continue;
            float grow = outline ? ot : 0f;
            foreach (var a in arms) Add(prims, a.X0 - grow, a.Y0 - grow, a.X1 + grow, a.Y1 + grow, ox, oy, rot, outline ? outC : lineC);
        }
    }

    /// <summary>A rectangle (relative to the origin) rotated clockwise by <paramref name="rot"/> degrees: a rectangle for 0 and 90, else a polygon.</summary>
    static void Add(List<CrosshairPrim> prims, float x0, float y0, float x1, float y1, float ox, float oy, int rot, uint colour)
    {
        if (rot == 0) { prims.Add(new(CrosshairPrimKind.Rect, ox + x0, oy + y0, x1 - x0, y1 - y0, colour)); return; }
        if (rot == 90) { prims.Add(new(CrosshairPrimKind.Rect, ox - y1, oy + x0, y1 - y0, x1 - x0, colour)); return; }   // (x, y) -> (-y, x)
        float rad = rot * MathF.PI / 180f, c = MathF.Cos(rad), s = MathF.Sin(rad);
        var pts = new float[8];
        int i = 0;
        foreach (var (x, y) in new[] { (x0, y0), (x1, y0), (x1, y1), (x0, y1) }) { pts[i++] = ox + x * c - y * s; pts[i++] = oy + x * s + y * c; }
        prims.Add(new(CrosshairPrimKind.Poly, 0f, 0f, 0f, 0f, colour, pts));
    }

    /// <summary>Where a shape <paramref name="size"/> pixels across is centred so that its edges fall on whole pixels: a pixel's centre for an odd size, a pixel corner for an even one.</summary>
    public static float Origin(float centre, int size) => size % 2 == 1 ? MathF.Floor(centre) + 0.5f : MathF.Round(centre);

    static uint Fade(uint c, float alpha) => ColourValue.WithAlpha(c, (byte)Math.Clamp((int)MathF.Round(ColourValue.A(c) * Math.Clamp(alpha, 0f, 1f)), 0, 255));

    static uint Mix(uint a, uint b, float t)
    {
        var (ar, ag, ab, aa) = ColourValue.Floats(a); var (br, bg, bb, _) = ColourValue.Floats(b);
        return ColourValue.FromFloats(ar + (br - ar) * t, ag + (bg - ag) * t, ab + (bb - ab) * t, aa);
    }
}
