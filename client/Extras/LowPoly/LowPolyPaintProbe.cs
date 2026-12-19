using System;
using Godot;
using SmContent.Extras.LowPoly;

namespace SmClient.Extras.LowPoly;

/// <summary>
/// Test aid (<c>--low-poly-debug</c>, lowpoly-shapes-1218 T2 pad repair): for each painted surface of a converted character piece, one log line with what the
/// flat shader's per-vertex vote reads there: the mask's size, mips and format, the share of the drawn vertices whose UV falls on a painted texel at the vote's
/// mip and at mip 0, the UV range and the mask's mean at both levels.
/// </summary>
static class LowPolyPaintProbe
{
    static int _lines;

    internal static void Log(MeshInstance3D mi)
    {
        if (!LowPolyMaterials.DebugLog || _lines > 200 || mi.Mesh is not ArrayMesh am) return;
        for (int s = 0; s < am.GetSurfaceCount(); s++)
        {
            var src = mi.GetSurfaceOverrideMaterial(s);
            if (src is not ShaderMaterial f || !f.HasMeta(LowPolyMaterials.OursMeta) || !f.GetShaderParameter("use_mask").AsBool()) continue;
            if (f.GetShaderParameter("paint_mask").Obj is not Texture2D mask || mask.GetImage() is not { } img || img.IsEmpty()) continue;
            _lines++;
            try
            {
                var a = am.SurfaceGetArrays(s);
                var uv = a[(int)Mesh.ArrayType.TexUV].AsVector2Array();
                var idx = a[(int)Mesh.ArrayType.Index].AsInt32Array();
                var used = new bool[uv.Length];
                foreach (int i in idx) if ((uint)i < (uint)used.Length) used[i] = true;
                int level = (int)LowPolyPaint.MaskMip;
                var lo = LowPolyMaterials.LevelOf(img, Math.Min(level, img.GetMipmapCount()));
                var hi = LowPolyMaterials.LevelOf(img, 0);
                int n = 0, votesLo = 0, votesHi = 0;
                float u0 = float.MaxValue, v0 = float.MaxValue, u1 = float.MinValue, v1 = float.MinValue;
                for (int i = 0; i < uv.Length; i++)
                {
                    if (!used[i]) continue;
                    n++;
                    var t = uv[i];
                    u0 = Math.Min(u0, t.X); v0 = Math.Min(v0, t.Y); u1 = Math.Max(u1, t.X); v1 = Math.Max(v1, t.Y);
                    if (Painted(lo, t)) votesLo++;
                    if (Painted(hi, t)) votesHi++;
                }
                var primary = f.GetShaderParameter("primary").AsColor();
                var baseC = f.GetShaderParameter("base_colour").AsColor();
                GD.Print($"low poly debug: probe {mi.GetParent()?.Name}/{mi.Name} mesh '{am.ResourceName}' #{s}: mask {img.GetWidth()} x {img.GetHeight()} {img.GetFormat()} mips {img.GetMipmapCount()}; "
                         + $"vertices drawn {n}, painted vote at mip {level} ({lo.GetWidth()} x {lo.GetHeight()}) {votesLo}, at mip 0 {votesHi}; uv {u0:F2}..{u1:F2} x {v0:F2}..{v1:F2}; "
                         + $"mask mean mip {level} {MeanText(lo)}, mip 0 {MeanText(hi)}; primary {primary.R:F3},{primary.G:F3},{primary.B:F3}; unpainted {baseC.R:F2},{baseC.G:F2},{baseC.B:F2}");
            }
            catch (Exception ex) { GD.Print($"low poly debug: probe failed: {ex.Message}"); }
        }
    }

    static bool Painted(Image img, Vector2 uv)
    {
        int w = img.GetWidth(), h = img.GetHeight();
        float fu = uv.X - MathF.Floor(uv.X), fv = uv.Y - MathF.Floor(uv.Y);
        var p = img.GetPixel(Math.Clamp((int)(fu * w), 0, w - 1), Math.Clamp((int)(fv * h), 0, h - 1));
        return LowPolyPaint.IsPainted(new Rgb(p.R, p.G, p.B));
    }

    static string MeanText(Image img)
    {
        double r = 0, g = 0, b = 0; int n = 0;
        int step = Math.Max(1, img.GetWidth() / 64);
        for (int y = 0; y < img.GetHeight(); y += step)
            for (int x = 0; x < img.GetWidth(); x += step) { var p = img.GetPixel(x, y); r += p.R; g += p.G; b += p.B; n++; }
        return n == 0 ? "-" : $"{r / n:F2},{g / n:F2},{b / n:F2}";
    }
}
