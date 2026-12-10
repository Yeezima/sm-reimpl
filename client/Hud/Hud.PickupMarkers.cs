using System;
using Godot;
using SmContent;

namespace SmClient;

// Fidelity close-out A7 (2026-12-08): the drops' world icons. The pickup blueprints name the decorators ammo_pickup_decorator / grenade_pickup_decorator (decorator_occlusion_distance
// 75); Decorator.gfx exports their pictures as the symbols AmmoPickup and GrenadePickup, drawn here from the install's movie over each lying drop (spec "Ammunition and grenade drops").
// The height over the drop, the size by distance and the fade near the range are ours. pickup-icons-1210 (owner 2026-12-10): each icon is pinned by the middle of its art's bottom edge
// (PickupMarkRules.Pin, from the symbol's own drawn box), not by the symbol's origin, which lies left of and above the art.
public sealed partial class Hud
{
    /// <summary>
    /// One lying drop's world icon this frame: the screen position (viewport pixels) of the point over it where the icon's bottom middle goes (with <c>--old-pickup-icons</c>: the symbol's
    /// origin), whether it is the grenade drop, and the distance (m).
    /// </summary>
    public readonly record struct PickupMark(Vector2 Screen, bool Grenade, float Distance);

    static bool? _oldPickupIcons;

    /// <summary><c>--old-pickup-icons</c> (restore switch, pickup-icons-1210): the drop icons as before 2026-12-10: the symbol's origin 0.6 m over the drop, a third of the stage size.</summary>
    public static bool OldPickupIcons => _oldPickupIcons ??= Array.IndexOf(OS.GetCmdlineUserArgs(), "--old-pickup-icons") >= 0;

    /// <summary>Each drop symbol's pinned point (movie pixels; <see cref="PickupMarkRules.Pin"/> of its frame's drawn box), found once per symbol and frame.</summary>
    readonly System.Collections.Generic.Dictionary<(int Sprite, int Frame), Vector2> _pickupPins = new();

    Vector2 PickupPin(HudMovie deco, int sprite, int frame)
    {
        if (_pickupPins.TryGetValue((sprite, frame), out var pin)) return pin;
        var b = SmFormats.Gfx.GfxRaster.Bounds(deco.Movie, sprite, frame, SmFormats.Gfx.GfxMatrix.Identity, visibleOnly: true);
        var (x, y) = b is { } box ? PickupMarkRules.Pin((float)box.X0, (float)box.X1, (float)box.Y1) : (0f, 0f);
        pin = new Vector2(x, y);
        _pickupPins[(sprite, frame)] = pin;
        GD.Print($"hud: pickup symbol {sprite} frame {frame} pinned at {x:F1},{y:F1} movie pixels{(b is { } bb ? $" (drawn box {bb.X0:F1},{bb.Y0:F1} .. {bb.X1:F1},{bb.Y1:F1})" : " (draws nothing)")}");
        return pin;
    }

    /// <summary>The exported symbol names of the two drop decorators in <c>Decorator.gfx</c>.</summary>
    public const string AmmoPickupSymbol = "AmmoPickup", GrenadePickupSymbol = "GrenadePickup";

    /// <summary>
    /// b8b round 3 capture aid (none saved): <c>--hud-pickup-demo d1,d2,..</c> replaces the frame's drop icons with an ammunition and a grenade icon per distance (m), side by side across the
    /// screen's middle, each kept or dropped by <see cref="PickupMarkRules.Shown"/> as a real drop at that distance would be (with <c>--hud-score-demo</c> to save the picture).
    /// </summary>
    static readonly float[]? PickupDemo = ReadPickupDemo();

    static float[]? ReadPickupDemo()
    {
        var args = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(args, "--hud-pickup-demo");
        if (i < 0 || i + 1 >= args.Length) return null;
        var list = new System.Collections.Generic.List<float>();
        foreach (var t in args[i + 1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (float.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float d) && d >= 0f) list.Add(d);
        return list.Count > 0 ? list.ToArray() : null;
    }

    void RunPickupDemo()
    {
        if (PickupDemo is not { } distances) return;
        Data.PickupMarks.Clear();
        var size = GetViewportRect().Size;
        for (int i = 0; i < distances.Length; i++)
        {
            if (!PickupMarkRules.Shown(distances[i], true)) continue;
            float x = size.X * (i + 1f) / (distances.Length + 1f);
            Data.PickupMarks.Add(new PickupMark(new Vector2(x - 0.03f * size.X, 0.5f * size.Y), false, distances[i]));
            Data.PickupMarks.Add(new PickupMark(new Vector2(x + 0.03f * size.X, 0.5f * size.Y), true, distances[i]));
        }
    }

    /// <summary>
    /// The drops' icons, far ones first: each symbol's own timeline (looped at the movie's 30 fps) at <see cref="PickupMarkRules.Scale"/> of the stage size, faded by
    /// <see cref="PickupMarkRules.Alpha"/>, its bottom middle (<see cref="PickupPin"/>) on the mark's point. Drawn only with the HUD movies loaded and the symbol exported (else none: no stand-in art).
    /// </summary>
    void DrawPickupMarkers(Vector2 vs)
    {
        RunPickupDemo();
        if (Data.PickupMarks.Count == 0 || OldHud || _movieArt?.Movies?.Decorator is not { } deco) return;
        Data.PickupMarks.Sort((a, b) => b.Distance.CompareTo(a.Distance));
        foreach (var m in Data.PickupMarks)
        {
            if (!deco.Movie.Exports.TryGetValue(m.Grenade ? GrenadePickupSymbol : AmmoPickupSymbol, out int sprite)) continue;
            var pos = m.Screen / _scale;
            if (pos.X < -60f || pos.X > vs.X + 60f || pos.Y < -60f || pos.Y > vs.Y + 60f) continue;
            float a = PickupMarkRules.Alpha(m.Distance);
            if (a <= 0.01f) continue;
            bool old = OldPickupIcons;
            float s = StageToVirtual * PickupMarkRules.Scale(m.Distance, old);
            int frames = deco.FrameCount(sprite);
            int frame = frames <= 1 ? 0 : (int)(_time * DecoratorRules.FrameRate) % frames;
            var root = new Transform2D(0f, new Vector2(s, s), 0f, pos);
            if (!old) root *= new Transform2D(0f, -PickupPin(deco, sprite, frame));   // the art's bottom middle on the point, not the symbol's origin
            DrawWalk(deco, sprite, frame, root, null, _ => false, _ => null, null, a);
        }
    }
}
