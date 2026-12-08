using System;
using Godot;
using SmContent;

namespace SmClient;

// Fidelity close-out A7 (2026-12-08): the drops' world icons. The pickup blueprints name the decorators ammo_pickup_decorator / grenade_pickup_decorator (decorator_occlusion_distance
// 75); Decorator.gfx exports their pictures as the symbols AmmoPickup and GrenadePickup, drawn here from the install's movie over each lying drop (spec "Ammunition and grenade drops").
// The height over the drop, the size by distance and the fade near the range are ours.
public sealed partial class Hud
{
    /// <summary>One lying drop's world icon this frame: the screen position (viewport pixels) of the point over it, whether it is the grenade drop, and the distance (m).</summary>
    public readonly record struct PickupMark(Vector2 Screen, bool Grenade, float Distance);

    /// <summary>The exported symbol names of the two drop decorators in <c>Decorator.gfx</c>.</summary>
    public const string AmmoPickupSymbol = "AmmoPickup", GrenadePickupSymbol = "GrenadePickup";

    /// <summary>
    /// The drops' icons, far ones first: each symbol's own timeline (looped at the movie's 30 fps) at <see cref="PickupMarkRules.Scale"/> of the stage size, faded by
    /// <see cref="PickupMarkRules.Alpha"/>. Drawn only with the HUD movies loaded and the symbol exported (else none: no stand-in art).
    /// </summary>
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
            float s = StageToVirtual * PickupMarkRules.Scale(m.Distance);
            int frames = deco.FrameCount(sprite);
            int frame = frames <= 1 ? 0 : (int)(_time * DecoratorRules.FrameRate) % frames;
            DrawWalk(deco, sprite, frame, new Transform2D(0f, new Vector2(s, s), 0f, pos), null, _ => false, _ => null, null, a);
        }
    }
}
