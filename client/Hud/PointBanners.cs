using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Godot;
using SmClient.Customizer.Model;

namespace SmClient;

/// <summary>
/// The NEW point icons' art (seize-point-hud-1208): the reviewed banner standard's 19 transparent layers (agent-coordination <c>specifications/2026-12-08-ui-art/point-markers/layers</c>, embedded from
/// <c>client/assets/point-markers</c>; the letters derive from Oswald, SIL OFL 1.1), rasterised once at <see cref="Raster"/> px per 96-unit box, with the approved v3 wear baked in (owner 2026-12-08, lead 51
/// item 4: "some roughness ... too sharp and clean"): rough, chipped edges, grime, fine light specks and a muted tint, the same generated noise over every layer so the layers stay in register.
/// The mockup's SVG filter (std.js "grunge") is the model; the numbers are ours (spec "Seize point HUD: wear"). One texture set per wear step, the last <see cref="KeepSets"/> kept.
/// Review L4: the SVG parse and the wear pass run on a worker task, never on the draw path; <see cref="Textures"/> returns the nearest finished set (or null for the first frames) until the step asked for
/// is ready, and only the texture upload happens on the main thread. Batch 8: <see cref="Settle"/> stops and awaits the worker when a HUD leaves the tree (quitting mid-build). Owner 2026-12-08 ("brighter ... pop just like the old ones"): the colour masks' alpha is lifted at load (<see cref="LiftMask"/>).
/// </summary>
public static class PointBanners
{
    /// <summary>Pixels per 96-unit box (two per unit).</summary>
    public const int Raster = 192;
    const int KeepSets = 3;

    static Dictionary<string, Image>? _clean;
    static readonly List<(int Step, Dictionary<string, Texture2D> Set)> _sets = new();
    static volatile bool _failed;
    static Task<(int Step, Dictionary<string, Image> Images)?>? _pending;
    /// <summary>Batch 8 (lead 51 review L4, low risk B): set by <see cref="Settle"/>; the worker stops between layers and drops its work.</summary>
    static volatile bool _cancel;

    /// <summary>The longest <see cref="Settle"/> waits for the worker (one layer's SVG parse or wear pass is far shorter).</summary>
    public const int SettleTimeoutMs = 3000;

    /// <summary>
    /// Batch 8 (lead 51 review L4, low risk B): called when a HUD leaves the tree (a match ends, the HUD editor closes, the client quits; the engine frees the scene before it shuts its servers
    /// down). Asks a running build to stop at its next layer and waits for it (at most <see cref="SettleTimeoutMs"/>), so no pool thread is still inside Godot's image code while the engine shuts down.
    /// A stopped build is started again by the next <see cref="Textures"/> call; one that had already finished is kept. After a timeout the stop request stays set only until that next start
    /// (<see cref="Textures"/> clears it before <c>Task.Run</c>; review L1). Main thread only. True when no build is left running.
    /// </summary>
    public static bool Settle()
    {
        if (_pending is not { } task) return true;
        _cancel = true;
        bool done;
        try { done = task.Wait(SettleTimeoutMs); }
        catch (AggregateException) { done = true; }   // a failed build: Textures reports it if it is still asked for
        if (done) _cancel = false;   // b8b (review L2): the finished task stays in _pending, so a build that had already finished is kept (Textures takes it); a stopped one (null result) is simply started again
        else GD.PrintErr($"point icons: the banner build did not stop within {SettleTimeoutMs} ms");
        return done;
    }

    /// <summary>True once the art could not be read (the caller draws its plain plate).</summary>
    public static bool Failed => _failed;

    /// <summary>
    /// The layer textures at <paramref name="wear"/> (0..1, 5 % steps): that step's set when ready, else the most recent finished set while it is built in the background; null when none is ready yet or
    /// the art could not be read (<see cref="Failed"/>). Also the warm-up: the first call starts the build.
    /// </summary>
    public static Dictionary<string, Texture2D>? Textures(float wear)
    {
        if (_failed) return null;
        int step = Math.Clamp((int)MathF.Round(wear * 20f), 0, 20);
        for (int i = 0; i < _sets.Count; i++)
            if (_sets[i].Step == step) { var hit = _sets[i]; _sets.RemoveAt(i); _sets.Add(hit); return hit.Set; }
        if (_pending is { IsCompleted: true } done)
        {
            _pending = null;
            if (!done.IsCompletedSuccessfully) { GD.PrintErr("point icons: the banner art could not be built: " + done.Exception?.GetBaseException().Message); _failed = true; return null; }
            if (done.Result is { } built)
            {
                var set = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
                foreach (var (name, img) in built.Images) set[name] = ImageTexture.CreateFromImage(img);
                _sets.Add((built.Step, set));
                while (_sets.Count > KeepSets) _sets.RemoveAt(0);
                if (built.Step == step) return set;
            }
        }
        if (_pending is null && !_failed)
        {
            int want = step;
            _cancel = false;   // b8b (review L1): no worker runs here (the _pending gate), so a stop request left by a Settle that timed out must not end this new build at once
            _pending = Task.Run(() => Build(want));
        }
        return _sets.Count > 0 ? _sets[^1].Set : null;
    }

    /// <summary>The worker task: loads the clean layers once, then wears and mipmaps every layer for <paramref name="step"/>. Godot images only, no scene or texture calls.</summary>
    static (int Step, Dictionary<string, Image> Images)? Build(int step)
    {
        if (_clean is null && !Load()) return null;
        var images = new Dictionary<string, Image>(StringComparer.Ordinal);
        foreach (var (name, img) in _clean!)
        {
            if (_cancel) return null;   // batch 8: Settle asked the build to stop
            var worn = Worn(img, step / 20f);
            worn.GenerateMipmaps();
            images[name] = worn;
        }
        return (step, images);
    }

    static bool Load()
    {
        var clean = new Dictionary<string, Image>(StringComparer.Ordinal);
        foreach (var name in PointHudRules.AllLayers)
        {
            if (_cancel) return false;   // batch 8: Settle asked the build to stop (not a failure: _clean stays unset and the next build loads again)
            using var stream = typeof(PointBanners).Assembly.GetManifestResourceStream("PointMarkers/" + name + ".svg");
            if (stream is null) { GD.PrintErr("point icons: layer missing: " + name); _failed = true; return false; }
            using var reader = new StreamReader(stream);
            var img = new Image();
            if (img.LoadSvgFromString(reader.ReadToEnd(), Raster / 96f) != Error.Ok) { GD.PrintErr("point icons: layer does not load: " + name); _failed = true; return false; }
            if (img.GetFormat() != Image.Format.Rgba8) img.Convert(Image.Format.Rgba8);
            if (name.EndsWith("-mask", StringComparison.Ordinal)) LiftMask(img);
            clean[name] = img;
        }
        _clean = clean;
        GD.Print($"point icons: {clean.Count} banner layers loaded ({Raster} px)");
        return true;
    }

    /// <summary>
    /// A colour mask's alpha lifted so the team colour covers the dark cloth (owner 2026-12-08: brighter): each pixel's alpha over the layer's strongest alpha, to the power <see cref="MaskLiftPower"/>
    /// (the dye's top-to-bottom shading kept, at full strength where the art was strongest). The art's cloth mask peaks at 51 %, its trim at 20 %. Ours.
    /// </summary>
    public static void LiftMask(Image img)
    {
        var data = img.GetData();
        int max = 0;
        for (int i = 3; i < data.Length; i += 4) if (data[i] > max) max = data[i];
        if (max == 0) return;
        for (int i = 3; i < data.Length; i += 4)
            if (data[i] > 0) data[i] = (byte)Math.Clamp((int)MathF.Round(255f * MathF.Pow(data[i] / (float)max, MaskLiftPower)), 0, 255);
        img.SetData(img.GetWidth(), img.GetHeight(), false, Image.Format.Rgba8, data);
    }

    const float MaskLiftPower = 0.6f;

    // ---- the wear ----

    static float Hash(int x, int y, int seed)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + seed * 2147483647);
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xFFFFFF) / 16777215f;
        }
    }

    static float Value(float x, float y, int seed)
    {
        int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
        float fx = x - ix, fy = y - iy;
        fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy);
        float a = Hash(ix, iy, seed), b = Hash(ix + 1, iy, seed), c = Hash(ix, iy + 1, seed), d = Hash(ix + 1, iy + 1, seed);
        return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
    }

    /// <summary>Fractal value noise, about 0..1 (mean 0.5); <paramref name="freq"/> in cycles per viewBox unit.</summary>
    static float Fbm(float u, float v, float freq, int octaves, int seed)
    {
        float sum = 0f, amp = 0.5f, norm = 0f, f = freq;
        for (int o = 0; o < octaves; o++) { sum += amp * Value(u * f, v * f, seed + o * 31); norm += amp; amp *= 0.5f; f *= 2f; }
        return sum / norm;
    }

    /// <summary>
    /// One layer worn at <paramref name="wear"/> (0: the clean art). Edges displaced up to 1.1 units; chips where a 0.45-cycle noise passes 0.72; grime multiplied in from a 0.05-cycle noise toward
    /// (0.90, 0.88, 0.84); light specks (1, 0.96, 0.88) at 18 % where a 1.4-cycle noise passes 0.8; saturation 94 % (std.js v3 filter, eased 2026-12-08 for the owner's "brighter": grime darkening less than half, saturation 82 % to 94 %; ours).
    /// </summary>
    public static Image Worn(Image src, float wear)
    {
        int w = src.GetWidth(), h = src.GetHeight();
        if (wear <= 0.001f) return (Image)src.Duplicate();
        var data = src.GetData();
        var outData = new byte[data.Length];
        float unit = w / 96f;   // pixels per viewBox unit
        float shift = 1.1f * unit * wear;
        float sat = 1f - 0.06f * wear;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float u = x / unit, v = y / unit;
                // Rough edges: sample the art a little displaced.
                int sx = Math.Clamp((int)MathF.Round(x + (Fbm(u, v, 0.7f, 2, 7) - 0.5f) * 2f * shift), 0, w - 1);
                int sy = Math.Clamp((int)MathF.Round(y + (Fbm(u, v, 0.7f, 2, 8) - 0.5f) * 2f * shift), 0, h - 1);
                int si = (sy * w + sx) * 4, di = (y * w + x) * 4;
                float a = data[si + 3] / 255f;
                if (a <= 0f) continue;
                float r = data[si] / 255f, g = data[si + 1] / 255f, b = data[si + 2] / 255f;
                // Chips.
                float chip = Fbm(u, v, 0.45f, 3, 3);
                a *= 1f - wear * Math.Clamp((chip - 0.72f) * 28f, 0f, 1f);
                // Grime.
                float grime = Math.Clamp(1.2f * Fbm(u, v, 0.05f, 4, 11) - 0.45f, 0f, 1f) * wear;
                r *= 1f - grime * 0.10f; g *= 1f - grime * 0.12f; b *= 1f - grime * 0.16f;
                // Specks.
                float speck = Math.Clamp((Fbm(u, v, 1.4f, 1, 9) - 0.8f) * 12f, 0f, 1f) * 0.18f * wear;
                r += speck; g += speck * 0.96f; b += speck * 0.88f;
                // Muted.
                float lum = 0.2126f * r + 0.7152f * g + 0.0722f * b;
                r = lum + (r - lum) * sat; g = lum + (g - lum) * sat; b = lum + (b - lum) * sat;
                outData[di] = (byte)Math.Clamp((int)(r * 255f + 0.5f), 0, 255);
                outData[di + 1] = (byte)Math.Clamp((int)(g * 255f + 0.5f), 0, 255);
                outData[di + 2] = (byte)Math.Clamp((int)(b * 255f + 0.5f), 0, 255);
                outData[di + 3] = (byte)Math.Clamp((int)(a * 255f + 0.5f), 0, 255);
            }
        return Image.CreateFromData(w, h, false, Image.Format.Rgba8, outData);
    }
}
