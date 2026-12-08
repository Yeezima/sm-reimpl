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
    void DrawPickupMarkers(Vector2 vs)
    {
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
