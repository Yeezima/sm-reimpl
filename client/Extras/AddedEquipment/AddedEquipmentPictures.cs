using System;
using System.Collections.Generic;
using Godot;
using SmSim.Extras.AddedEquipment;

namespace SmClient;

/// <summary>
/// The added equipment's pictures (stims-1213 T6; the owner-approved mockup equip-ui-1213 04, "ours"): drawn in code at the install's equipment picture size (96 x 64, RGBA) in the install
/// pictures' manner (a dark outline, banded bodies, one accent colour, a thin pale rim), nothing from the install read or stored. Smoke Grenades: two grey canisters with a puff; Stealth Field: a
/// belt generator with cyan rings; Overshield: a blue shield-generator disc. Made once per name and cached; a *placeholder demonstration* until final art replaces them.
/// </summary>
public static class AddedEquipmentPictures
{
    public const int Width = 96, Height = 64;
    static readonly Dictionary<string, ImageTexture> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The picture of the item named <paramref name="name"/> (any side prefix), or null when it is not one of the three.</summary>
    public static ImageTexture? For(string? name)
    {
        if (name is null) return null;
        string key = "";
        foreach (var n in AddedEquipmentRules.Names) if (n.Equals(name, StringComparison.OrdinalIgnoreCase)) key = n;
        if (key.Length == 0) return null;
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var known)) return known;
            var image = Image.CreateEmpty(Width, Height, false, Image.Format.Rgba8);
            var p = new Painter(image);
            if (key == AddedEquipmentRules.SmokeName) Smoke(p);
            else if (key == AddedEquipmentRules.StealthName) Stealth(p);
            else Overshield(p);
            var tex = ImageTexture.CreateFromImage(image);
            Cache[key] = tex;
            return tex;
        }
    }

    /// <summary>A tiny anti-aliased painter: filled ellipses and rounded rectangles, each with a dark outline, blended over what is there.</summary>
    sealed class Painter(Image image)
    {
        public void Blend(int x, int y, Color c)
        {
            if (x < 0 || y < 0 || x >= Width || y >= Height || c.A <= 0f) return;
            var under = image.GetPixel(x, y);
            float a = c.A + under.A * (1f - c.A);
            if (a <= 0f) return;
            var rgb = (new Vector3(c.R, c.G, c.B) * c.A + new Vector3(under.R, under.G, under.B) * under.A * (1f - c.A)) / a;
            image.SetPixel(x, y, new Color(rgb.X, rgb.Y, rgb.Z, a));
        }

        /// <summary>An ellipse (centre, radii) filled by <paramref name="fill"/>(u, v) with u, v in -1..1, outlined <paramref name="outline"/> pixels dark.</summary>
        public void Ellipse(float cx, float cy, float rx, float ry, Func<float, float, Color> fill, float outline = 1.6f, float ring = 0f)
        {
            for (int y = (int)(cy - ry - 3); y <= (int)(cy + ry + 3); y++)
                for (int x = (int)(cx - rx - 3); x <= (int)(cx + rx + 3); x++)
                {
                    float u = (x + 0.5f - cx) / rx, v = (y + 0.5f - cy) / ry;
                    float d = MathF.Sqrt(u * u + v * v);
                    float edge = (d - 1f) * MathF.Min(rx, ry);   // pixels outside the rim (negative inside)
                    if (ring > 0f && edge < -ring - outline) continue;   // a ring: only the band near the rim
                    float inside = Math.Clamp(0.5f - edge, 0f, 1f);
                    if (inside <= 0f) continue;
                    var c = fill(u, v);
                    bool line = edge > -outline || (ring > 0f && edge < -ring);
                    var col = line ? new Color(0.05f, 0.05f, 0.06f, c.A) : c;
                    Blend(x, y, col with { A = col.A * inside });
                }
        }

        public void Rect(float x0, float y0, float x1, float y1, float r, Func<float, float, Color> fill, float outline = 1.6f)
        {
            for (int y = (int)y0 - 2; y <= (int)y1 + 2; y++)
                for (int x = (int)x0 - 2; x <= (int)x1 + 2; x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    float dx = MathF.Max(MathF.Max(x0 + r - px, px - (x1 - r)), 0f), dy = MathF.Max(MathF.Max(y0 + r - py, py - (y1 - r)), 0f);
                    float edge = MathF.Sqrt(dx * dx + dy * dy) - r;
                    float inside = Math.Clamp(0.5f - edge, 0f, 1f);
                    if (inside <= 0f) continue;
                    var c = fill((px - x0) / MathF.Max(1f, x1 - x0) * 2f - 1f, (py - y0) / MathF.Max(1f, y1 - y0) * 2f - 1f);
                    var col = edge > -outline ? new Color(0.05f, 0.05f, 0.06f, c.A) : c;
                    Blend(x, y, col with { A = col.A * inside });
                }
        }
    }

    /// <summary>A shaded metal: lighter toward the top left, banded across.</summary>
    static Func<float, float, Color> Metal(Color baseColor, float bands = 0f) => (u, v) =>
    {
        float light = 1.15f - 0.35f * (u + v) * 0.5f;
        float band = bands > 0f ? 0.88f + 0.12f * MathF.Cos(v * bands * MathF.PI) : 1f;
        return new Color(baseColor.R * light * band, baseColor.G * light * band, baseColor.B * light * band, 1f);
    };

    static void Smoke(Painter p)
    {
        // The puff behind, top right: soft grey lobes.
        foreach (var (x, y, r) in new[] { (64f, 18f, 13f), (76f, 15f, 12f), (84f, 24f, 10f), (70f, 27f, 11f) })
            p.Ellipse(x, y, r, r * 0.85f, (u, v) => new Color(0.72f - 0.12f * v, 0.72f - 0.12f * v, 0.72f - 0.12f * v, 0.95f), 1.2f);
        // Two canisters, leaning.
        foreach (var x in new[] { 30f, 50f })
        {
            p.Rect(x - 10f, 26f, x + 10f, 56f, 6f, Metal(new Color(0.62f, 0.63f, 0.64f), 3f));
            p.Rect(x - 6f, 20f, x + 6f, 27f, 2f, Metal(new Color(0.35f, 0.36f, 0.38f)));   // the cap
            p.Ellipse(x + 2f, 17f, 3.5f, 3.5f, (u, v) => new Color(0.8f, 0.8f, 0.8f, 1f), 1.2f, ring: 1.4f);   // the ring pull
        }
    }

    static void Stealth(Painter p)
    {
        // Rings round the generator.
        foreach (var (rx, ry, a) in new[] { (44f, 26f, 0.55f), (36f, 20f, 0.75f) })
            p.Ellipse(48f, 33f, rx, ry, (u, v) => new Color(0.55f, 0.85f, 0.95f, a), 1.0f, ring: 3.2f);
        p.Rect(32f, 20f, 64f, 48f, 5f, Metal(new Color(0.22f, 0.25f, 0.28f), 2f));   // the belt generator
        p.Rect(38f, 15f, 41f, 21f, 1f, Metal(new Color(0.4f, 0.75f, 0.85f)));   // two antennas
        p.Rect(55f, 15f, 58f, 21f, 1f, Metal(new Color(0.4f, 0.75f, 0.85f)));
        p.Ellipse(48f, 34f, 8f, 8f, (u, v) => { float g = 1f - 0.5f * MathF.Sqrt(u * u + v * v); return new Color(0.35f + 0.5f * g, 0.85f + 0.15f * g, 1f, 1f); }, 1.4f);   // the cyan lens
    }

    static void Overshield(Painter p)
    {
        p.Ellipse(48f, 32f, 28f, 28f, (u, v) => new Color(0.42f, 0.62f, 1f, 0.9f), 1.4f, ring: 4f);   // the outer blue rim
        p.Ellipse(48f, 32f, 22f, 22f, Metal(new Color(0.2f, 0.24f, 0.32f), 0f), 1.4f);   // the disc
        p.Ellipse(48f, 32f, 13f, 13f, Metal(new Color(0.35f, 0.4f, 0.48f), 0f), 1.4f);
        for (int i = 0; i < 8; i++)   // the bolts round the hub
        {
            float a = i * MathF.Tau / 8f;
            p.Ellipse(48f + 17.5f * MathF.Cos(a), 32f + 17.5f * MathF.Sin(a), 1.6f, 1.6f, (u, v) => new Color(0.75f, 0.78f, 0.82f, 1f), 0.6f);
        }
        p.Ellipse(48f, 32f, 6.5f, 6.5f, (u, v) => { float g = 1f - 0.6f * MathF.Sqrt(u * u + v * v); return new Color(0.3f + 0.4f * g, 0.55f + 0.4f * g, 1f, 1f); }, 1.2f);   // the blue core
    }
}
