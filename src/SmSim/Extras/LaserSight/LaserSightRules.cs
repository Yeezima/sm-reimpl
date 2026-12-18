using System.Numerics;

namespace SmSim.Extras.LaserSight;

/// <summary>What the laser sight's end lies on: nothing within the lascannon's reach (the point at reach), level collision (a wall, the cover a blocked barrel meets), or a body.</summary>
public enum LaserEndKind : byte { None = 0, World = 1, Body = 2 }

/// <summary>Where a lascannon's laser sight ends (game space) and what it lies on.</summary>
public readonly record struct LaserEnd(Vector3 Point, LaserEndKind Kind);

/// <summary>
/// The lascannon laser sight (barrel-shots-1213 T4; owner 2026-12-13: "i want the lascannon to have a laser sight that points directly out of the center of the barrel. it paints where the shot will
/// land before it lands, and anyone in the game can see it. the laser is green."; cards "Always while held", "Thin beam + dot", "All modes, extras switch", "After barrel shots"). Added content: the 2011
/// game had no laser sight. Engine-free: the gate, the held test, where the laser ends (the shot's own rule) and the look's numbers (all ours, estimates for the owner's look check).
/// docs/added-content.md section 22.
/// </summary>
public static class LaserSightRules
{
    /// <summary>
    /// Whether a match shows the laser sight: Classic PvP Extended (every flag of <see cref="ContentExtrasInfo.All"/>, the weather bit either way) or Warfront. Off in the faithful game, Musou Mode
    /// alone and any hand-made partial list (no flag of its own: a new list name would push the server's refusal of <c>extended</c> past its 200 characters, added-content section 14's precedent).
    /// </summary>
    public static bool On(SimConfig c)
    {
        var extras = c.Extras;
        if (extras.HasFlag(ContentExtras.Warfront)) return true;
        const ContentExtras ignored = ContentExtras.Weather;
        return (extras & ~ignored) == (ContentExtras.All & ~ignored);
    }

    /// <summary>Whether <paramref name="s"/> holds a lascannon ready ("always while held"): alive, the lascannon in hand and no weapon switch under way. Sprint, reload and aim mode do not matter.</summary>
    public static bool Holds(SimConfig c, PlayerState s) =>
        s.Alive && s.SwitchLeft <= 0f && Loadouts.InHand(c, s) is { } weapon && LascannonTapTuning.IsLascannon(weapon);

    /// <summary>
    /// Where the lascannon shot of <paramref name="input"/> fired from <paramref name="s"/> would land, by the shot's own rule: under barrel shots <see cref="BarrelShots.WeaponRay"/> (the crosshair picks
    /// who, the barrel picks cover): a blocked barrel ends on its cover, else at the aim point (the crosshair ray's first body, else its first level stop, else its point at reach). Without the barrel rule
    /// (<c>--old-camera-ray-shots</c>) or without a muzzle row: the camera ray's own first stop. Null when the laser is not shown (<see cref="Holds"/>). No scatter: the laser points at the centre of
    /// the next shot's scatter (review B1: <see cref="PlayerState.SpreadYaw"/> / <see cref="PlayerState.SpreadPitch"/> keep the last shot's random turn until the next firing tick, and the next shot draws a
    /// fresh one, so reading them would leave the dot off the crosshair after every shot).
    /// </summary>
    /// <param name="targets">The bodies the aim ray may stop on (the server: every other living player as he stands; the client: the others as drawn).</param>
    public static LaserEnd? End(PlayerState s, PlayerInput input, SimConfig c, CollisionWorld? world, AimTargets? targets)
    {
        if (!Holds(c, s) || Loadouts.InHand(c, s) is not { } weapon) return null;
        s = s with { SpreadYaw = 0f, SpreadPitch = 0f };   // the centre of the scatter, not the last shot's turn (review B1)
        float reach = BarrelShots.HitScanRange(weapon, 0) is var r && float.IsFinite(r) && r > 0f ? r : c.MaxRange;
        bool body = false;
        AimTargets? probe = targets is null ? null : (origin, direction, max) =>
        {
            var hit = targets(origin, direction, max);
            body = hit is float d && float.IsFinite(d) && d >= 0f && d < max;
            return hit;
        };
        if (BarrelShots.WeaponRay(s, input, c, world, probe, weapon) is { } ray)
        {
            if (ray.Blocked) return new LaserEnd(ray.BlockPoint, LaserEndKind.World);
            if (body) return new LaserEnd(ray.AimPoint, LaserEndKind.Body);
            float along = Vector3.Distance(ray.AimPoint, BarrelShots.AimOrigin(s, input, c, world));
            return new LaserEnd(ray.AimPoint, along < reach - 1e-3f ? LaserEndKind.World : LaserEndKind.None);
        }
        // The camera-ray rule (the restore switch, a body without a muzzle row): the shot's own ray.
        var o = Combat.ShotOrigin(s, input, c, world);
        var dir = Combat.ShotDirection(input, c, s);
        var pierce = Pierces.Of(weapon, 0, upgrade => Pierces.HasUpgrade(c, s, upgrade));
        float t = reach;
        var kind = LaserEndKind.None;
        if (world is not null && world.TraceShot(o, dir, reach, pierce).Stop is { } stop && stop.Distance < t) { t = MathF.Max(0f, stop.Distance); kind = LaserEndKind.World; }
        if (targets?.Invoke(o, dir, t) is float d && float.IsFinite(d) && d >= 0f && d < t) { t = d; kind = LaserEndKind.Body; }
        return new LaserEnd(o + dir * t, kind);
    }

    /// <summary>
    /// Where the drawn laser ends (fog-glow-1218 T4; owner 2026-12-19: "the laser should always point directly out of the barrel exactly where the actual gun is pointed", card "Laser = barrel, shot
    /// unchanged"): straight out of the drawn <paramref name="muzzle"/> along the drawn barrel's own <paramref name="axis"/> (game space; the muzzle locator's +Y), whatever the crosshair does. A muzzle
    /// the <paramref name="eye"/> cannot see (level weapon collision between them) ends on that crossing (World: the cover's near face, <see cref="Presentation"/>); else the axis' first level stop
    /// within the lascannon's reach under its pierce rules (World), then its first body (Body), else the point at reach (None: the beam's tip, no dot). No scatter, input or crosshair. The shot keeps its
    /// own rule (<see cref="End"/>, barrel to the aim point), so the dot marks where the shot lands only while the gun is aimed. Client only: the server never calls it and still sends <see cref="End"/>.
    /// Null when the laser is not shown (<see cref="Holds"/>) or the muzzle or axis is unusable.
    /// </summary>
    /// <param name="bodies">The bodies the beam may stop on (the client: every other player as drawn, the viewer included, the holder excluded).</param>
    public static LaserEnd? AlongBarrel(PlayerState s, SimConfig c, Vector3 eye, Vector3 muzzle, Vector3 axis, CollisionWorld? world, AimTargets? bodies)
    {
        if (!Holds(c, s) || Loadouts.InHand(c, s) is not { } weapon) return null;
        float length = axis.Length();
        if (!float.IsFinite(length) || length < 1e-6f || !float.IsFinite(muzzle.X) || !float.IsFinite(muzzle.Y) || !float.IsFinite(muzzle.Z)) return null;
        var dir = axis / length;
        float reach = BarrelShots.HitScanRange(weapon, 0) is var r && float.IsFinite(r) && r > 0f ? r : c.MaxRange;
        if (world is not null && float.IsFinite(eye.X) && float.IsFinite(eye.Y) && float.IsFinite(eye.Z))
        {
            var reachOut = muzzle - eye;
            float span = reachOut.Length();
            if (span > 1e-4f && world.Weapons.Raycast(eye, reachOut / span, span) is { } wall && wall.Distance < span) return new LaserEnd(wall.Point, LaserEndKind.World);
        }
        float t = reach;
        var kind = LaserEndKind.None;
        var pierce = Pierces.Of(weapon, 0, upgrade => Pierces.HasUpgrade(c, s, upgrade));
        if (world is not null && world.TraceShot(muzzle, dir, reach, pierce).Stop is { } stop && stop.Distance < t) { t = MathF.Max(0f, stop.Distance); kind = LaserEndKind.World; }
        if (bodies?.Invoke(muzzle, dir, t) is float d && float.IsFinite(d) && d >= 0f && d < t) { t = d; kind = LaserEndKind.Body; }
        return new LaserEnd(muzzle + dir * t, kind);
    }

    /// <summary><c>--laser-probe</c>: the angle, degrees, between the drawn barrel <paramref name="axis"/> and the crosshair or aim <paramref name="aim"/> direction (NaN when either is unusable).</summary>
    public static float AxisOffDegrees(Vector3 axis, Vector3 aim)
    {
        float la = axis.Length(), lb = aim.Length();
        if (!(la > 1e-6f) || !(lb > 1e-6f) || !float.IsFinite(la) || !float.IsFinite(lb)) return float.NaN;
        return MathF.Acos(Math.Clamp(Vector3.Dot(axis / la, aim / lb), -1f, 1f)) * (180f / MathF.PI);
    }

    // ---- the look (client; ours, estimates for the owner's look check) ----

    /// <summary>The beam's full width, metres (thin; never under <see cref="BeamMinPixels"/> on screen).</summary>
    public const float BeamWidth = 0.006f;
    /// <summary>The beam's least width on screen, pixels (so it does not flicker away at range).</summary>
    public const float BeamMinPixels = 1.2f;
    /// <summary>The beam's opacity (additive).</summary>
    public const float BeamAlpha = 0.35f;
    /// <summary>The dot's diameter, metres (a camera-facing round dot; never under <see cref="DotMinPixels"/> on screen).</summary>
    public const float DotSize = 0.04f;
    /// <summary>The dot's least diameter on screen, pixels (readable at range, scoped or not).</summary>
    public const float DotMinPixels = 3f;
    /// <summary>The dot's soft round halo, times the dot's diameter, and its opacity at the centre (clear at its rim).</summary>
    public const float HaloScale = 3f, HaloAlpha = 0.35f;
    /// <summary>
    /// The zoomed scope (owner card 2026-12-14, "Round, smaller in scope"): the viewing camera's vertical field of view under this many degrees counts as scoped (the lascannon's steps are 5.75 and
    /// 2, the stalker's 10 and 5; the narrowest other view, the rifle aim set, is 20).
    /// </summary>
    public const float ScopedFovBelow = 12f;
    /// <summary>The dot's diameter in the zoomed scope, metres (never under <see cref="DotMinPixels"/> nor over <see cref="DotMaxPixelsScoped"/> on screen).</summary>
    public const float DotSizeScoped = 0.012f;
    /// <summary>The dot's greatest diameter on screen in the zoomed scope, pixels (the scope magnifies 10-30x; a near wall would otherwise fill the reticle).</summary>
    public const float DotMaxPixelsScoped = 8f;
    /// <summary>The halo in the zoomed scope, times the dot's diameter.</summary>
    public const float HaloScaleScoped = 2.5f;
    /// <summary>The dot and its halo are drawn as fans of this many triangles (round).</summary>
    public const int DotSegments = 20;

    /// <summary>The beam's greatest width on screen in the zoomed scope, pixels (review F8: near the camera the 0.006 m beam was 10-18 px through the reticle).</summary>
    public const float BeamMaxPixelsScoped = 2f;

    /// <summary>The beam's width, metres, at <paramref name="distance"/> metres from a camera of <paramref name="fovDegrees"/> (vertical) whose pixel is <paramref name="pixel"/> metres at 1 m.</summary>
    public static float BeamWidthAt(float fovDegrees, float pixel, float distance)
    {
        float px = pixel * MathF.Max(0.3f, distance);
        float w = MathF.Max(BeamWidth, BeamMinPixels * px);
        return fovDegrees < ScopedFovBelow ? MathF.Min(w, MathF.Max(BeamMinPixels, BeamMaxPixelsScoped) * px) : w;
    }

    /// <summary>
    /// Review F3: a blocked barrel's end that lies between the holder's <paramref name="eye"/> and his drawn <paramref name="muzzle"/> (the muzzle is past the cover): the dot's place on the cover's near
    /// face, <see cref="DotLift"/> toward the eye; null when the end lies beyond the muzzle (the usual case: the beam runs from the muzzle to it).
    /// </summary>
    public static Vector3? BehindMuzzle(Vector3 eye, Vector3 muzzle, Vector3 end)
    {
        var back = eye - end;
        float d = back.Length();
        if (d < 1e-4f || !float.IsFinite(d) || Vector3.Dot(muzzle - end, -back) <= 0f) return null;
        return end + back / d * MathF.Min(DotLift, d * 0.5f);
    }

    /// <summary>Draw the dot at the selected hit and let normal scene depth hide it. Level collision may shorten the ribbon from the drawn muzzle.</summary>
    public static (Vector3? BeamEnd, Vector3? Dot) Presentation(Vector3 eye, Vector3 muzzle, LaserEnd end, StaticMesh? level)
    {
        if (end.Kind == LaserEndKind.World && BehindMuzzle(eye, muzzle, end.Point) is { } nearFace)
            return (null, nearFace);

        var line = end.Point - muzzle;
        float span = line.Length();
        if (span < 1e-3f || !float.IsFinite(span)) return (null, null);
        var direction = line / span;
        var endpoint = end.Point - direction * MathF.Min(DotLift, span);
        var beamEnd = level?.Raycast(muzzle, direction, span) is { } wall && wall.Distance < span
            ? muzzle + direction * MathF.Max(0f, wall.Distance - DotLift)
            : endpoint;
        return (beamEnd, end.Kind == LaserEndKind.None ? null : endpoint);
    }

    /// <summary>The dot's diameter and its halo's, metres, at <paramref name="distance"/> metres from a camera of <paramref name="fovDegrees"/> (vertical) whose pixel is <paramref name="pixel"/> metres at 1 m.</summary>
    public static (float Dot, float Halo) DotDiameters(float fovDegrees, float pixel, float distance)
    {
        float px = pixel * MathF.Max(0.3f, distance);   // metres per pixel at the dot
        if (fovDegrees < ScopedFovBelow)
        {
            float d = Math.Clamp(DotSizeScoped, DotMinPixels * px, MathF.Max(DotMinPixels, DotMaxPixelsScoped) * px);
            return (d, d * HaloScaleScoped);
        }
        float dot = MathF.Max(DotSize, DotMinPixels * px);
        return (dot, dot * HaloScale);
    }
    /// <summary>The dot sits this far off the surface toward the muzzle, metres (so it is not buried in the wall or body it lies on).</summary>
    public const float DotLift = 0.02f;
    /// <summary>The laser's green (linear RGB).</summary>
    public static readonly Vector3 Green = new(0.15f, 1f, 0.2f);
    /// <summary>The dot's brighter centre (linear RGB).</summary>
    public static readonly Vector3 DotCore = new(0.6f, 1f, 0.6f);
    /// <summary>A remote holder's laser is no longer drawn this many ticks after the newest laser section (a lost datagram, a holder gone).</summary>
    public const int StaleTicks = 10;
}
