using System.Numerics;

namespace SmSim;

/// <summary>
/// The first hit, as a distance from <paramref name="origin"/> along the unit <paramref name="direction"/>, of the bodies a shooter's aim ray may stop on (the shooter excluded), no farther than
/// <paramref name="maxDistance"/>; null when none. The server passes the targets as the shooter saw them (lag rewind); the client its drawn players. Engine-free on purpose.
/// </summary>
public delegate float? AimTargets(Vector3 origin, Vector3 direction, float maxDistance);

/// <summary>
/// A shot's barrel ray (<see cref="BarrelShots.Ray"/>): it leaves <paramref name="Origin"/> (the muzzle) along the unit <paramref name="Direction"/> (scatter, the cone bound and a projectile's
/// extra aim angle applied), toward <paramref name="AimPoint"/> (the crosshair ray's first hit, or its point at range). <paramref name="Blocked"/>: level weapon collision lies between the eye and
/// the muzzle (the gun pokes into a wall); the shot is a world hit at <paramref name="BlockPoint"/> and damages nothing. <paramref name="Fallback"/>: the barrel cannot reach the aim point (it lies
/// less than <see cref="BarrelShots.NearAimMetres"/> ahead of the muzzle, or the turn toward it passes the <see cref="SimConfig.ShotConeDegrees"/> bound): a hit-scan shot's line runs parallel to the
/// crosshair ray; a cone or projectile (<see cref="BarrelShots.Ray"/>) leaves the crosshair ray itself, at its point abreast of the muzzle (never beyond the aim point), along it.
/// <paramref name="Abreast"/>: for such a cone or projectile, how far that launch point lies ahead of the aim ray's origin along the aim ray, metres (the cone counts its coverage from the aim ray's
/// origin, so nothing between it and the launch point is dropped); 0 otherwise. <paramref name="BlockFrom"/>: for a blocked shot, where the blocked line starts (the eye for a muzzle the eye cannot
/// see, the muzzle for cover in front of the barrel); a blocked projectile launches just short of <paramref name="BlockPoint"/> back toward it.
/// </summary>
public readonly record struct BarrelRay(Vector3 Origin, Vector3 Direction, Vector3 AimPoint, bool Blocked, Vector3 BlockPoint, bool Fallback, float Abreast = 0f, Vector3 BlockFrom = default);

/// <summary>
/// Barrel shots (barrel-shots-1213; owner 2026-12-13: "Real path from barrel", "Hit the cover, no mark", "All modes, switch kept"; rule ours, no evidence of the 2011 game's own rule):
/// every gun shot leaves the barrel and flies straight to the crosshair's aim point. Hit-scan shots follow the owner's parallax rule (<see cref="HitScan"/>, "Crosshair picks who, barrel picks
/// cover"); the melta cone and fired projectiles use <see cref="Ray"/> below.
/// <list type="number">
/// <item>The aim ray is today's camera ray: origin <see cref="AimOrigin"/> (<see cref="Combat.ShotOrigin"/> cut at <see cref="MaxAimOriginOffset"/> 2.0 m instead of 1.5 m, and the wall-to-eye fallback), direction <see cref="Combat.ShotDirection(PlayerInput, SimConfig)"/>
/// without scatter. A bot's or AI's input (no origin offset) aims from the eye along its view plus offsets. A projectile's base view is the one <c>World.Launch</c> always used (the input's view for a
/// converged move-fire input, else the body's heading).</item>
/// <item>The aim point: the first thing on the aim ray within the weapon's range: level weapon collision with the shot's pierce rules (<see cref="CollisionWorld.TraceShot"/>'s stop), or a body
/// (<see cref="AimTargets"/>); else the point at range.</item>
/// <item>The muzzle: <see cref="Muzzle"/> (<see cref="MuzzleTable"/>; null: the old rule for this shot).</item>
/// <item>The barrel direction: toward the aim point when it lies at least <see cref="NearAimMetres"/> ahead of the muzzle along the aim ray and the turn toward it stays within the
/// <see cref="SimConfig.ShotConeDegrees"/> bound around the view; then the shooter's scatter (<see cref="Spread.Turn"/>) and the cone bound, in that order, as
/// <see cref="Combat.ShotAim(PlayerInput, SimConfig, float, float)"/> does; then a projectile's extra aim angle. <b>Close range</b> (review B2, lead 58: the barrel cannot reach the aim point, nearer
/// than that or past the bound): a cone or projectile leaves the crosshair ray at its point abreast of the muzzle (the muzzle's projection on it, never behind its origin and never beyond the aim point
/// less <see cref="AbreastMargin"/>) along the aim ray, so it goes where the crosshair is, as before the rule (today's line started forward).</item>
/// <item>The shot runs from the muzzle: range, fall-off and a cone's reach are measured from it. Cover between the muzzle and the aim point takes the hit (no special code: the trace stops there).</item>
/// <item>A muzzle behind level collision as seen from the eye (<see cref="Blocked"/>): a hit-scan or cone shot is a world hit at the crossing; a projectile launches <see cref="BlockedLaunchBack"/> m
/// short of it and goes off on the cover (self damage under today's rules; owner 2026-12-13 Q5).</item>
/// </list>
/// Not for throws (a grenade leaves the hand: today's origin; owner Q2). On in every content profile except Musou Mode alone (<see cref="Active"/>: Musou unchanged; Warfront on). Restore switch
/// <c>--old-camera-ray-shots</c> (<see cref="SimConfig.BarrelShots"/> false, server and every client; config hash): today's camera-ray rule. Hashed only when active, so the switch hashes as before.
/// </summary>
public static class BarrelShots
{
    /// <summary>The rule's version in the config hash: raise it on any rule or <see cref="MuzzleTable"/> change.</summary>
    public const int Version = 5;   // 5 (recheck N1, lead 58): the close-range branch checks the barrel's cover (muzzle to the launch point and to the aim point); 2: T0's measured table (8 families, pitch gain, no Orks), the hit-scan parallax rule, the wall-hug clamp; 3: the autocannon rows (T2), the aim ray's own origin cut (MaxAimOriginOffset); 4 (review repair, lead 58): close range abreast of the muzzle (AbreastMargin), a blocked projectile steps back along the eye-to-muzzle line, Warfront's enemies on the aim ray and the who-ray for added content
    /// <summary>
    /// The farthest the aim (crosshair) ray's origin may lie from the eye for a shot under this rule, metres (ours; owner 2026-12-13 "Raise the limit": the camera slider's 3.00x shift of about 1.0 m
    /// at 120 degrees, on either shoulder). Applies only where the shot leaves a muzzle (<see cref="AimOriginLimit"/>): the aim ray then only picks the aim point (and for hit-scan who is hit), while
    /// the damaging line starts at the muzzle and cover between the muzzle and the aim point takes the shot, so a wider origin cannot shoot round a corner. The eye-to-origin wall check stays. Bodies
    /// without a muzzle row, the restore switch and Musou Mode keep <see cref="SimConfig.MaxShotOriginOffset"/> (1.5 m) or the body's own cut. Hashed with the rule.
    /// </summary>
    public const float MaxAimOriginOffset = 2.0f;
    /// <summary>The nearest an aim point may lie ahead of the muzzle (along the aim ray) for the barrel to turn toward it, metres (ours, estimate); nearer, the shot runs parallel to the aim ray.</summary>
    public const float NearAimMetres = 1.0f;
    /// <summary>How far short of the blocked-barrel crossing a projectile launches, back along the eye-to-muzzle line, metres (ours).</summary>
    public const float BlockedLaunchBack = 0.02f;
    /// <summary>Close range (review B2): how far short of the aim point the abreast launch point stays at most, metres (ours), so a projectile starts outside the body it was aimed at.</summary>
    public const float AbreastMargin = 0.02f;
    /// <summary>The muzzle's lateral offset stays this far inside the capsule radius (0.40 m at 0.45; ours, plan section 3 "wall hugging").</summary>
    public const float WallHugMargin = 0.05f;

    /// <summary>
    /// The aim ray's origin cut for <paramref name="s"/> (metres from the eye): <see cref="MaxAimOriginOffset"/> (never below the body's own cut) while the rule is on and the weapon in hand has a muzzle row,
    /// else the body's <see cref="SimConfig.MaxShotOriginOffset"/> (<see cref="SimConfig.For"/>). The client's camera keeps its crosshair ray within this (less its margin).
    /// </summary>
    public static float AimOriginLimit(PlayerState s, SimConfig c)
    {
        float body = c.For(s.Class).MaxShotOriginOffset;
        return Active(c) && MuzzleTable.Row(c, s) is not null ? MathF.Max(MaxAimOriginOffset, body) : body;
    }

    /// <summary>The aim ray's origin (<see cref="Combat.ShotOrigin"/> cut at <see cref="AimOriginLimit"/>; the eye-to-origin wall check as ever).</summary>
    public static Vector3 AimOrigin(PlayerState s, PlayerInput input, SimConfig c, CollisionWorld? world) => Combat.ShotOrigin(s, input, c, world, AimOriginLimit(s, c));

    /// <summary>Whether the rule is on under <paramref name="c"/>: switched on, and not Musou Mode alone (the Warfront profile carries the Musou bit too and is on).</summary>
    public static bool Active(SimConfig c) => c.BarrelShots && (!c.Extras.HasFlag(ContentExtras.Musou) || c.Extras.HasFlag(ContentExtras.Warfront));

    /// <summary>
    /// Where the barrel of the weapon in <paramref name="s"/>'s hand ends for a view of <paramref name="yaw"/> and <paramref name="pitch"/> (radians): the row's pivot above the feet plus its offset turned
    /// by the yaw and by the pitch clamped to the row's reach and scaled by its gain (<see cref="MuzzleRow"/>); the lateral offset at most <see cref="SimConfig.CapsuleRadius"/> - <see cref="WallHugMargin"/>.
    /// Null when there is no row (<see cref="MuzzleTable.Row"/>). Does not look at <see cref="Active"/>.
    /// </summary>
    public static Vector3? Muzzle(PlayerState s, float yaw, float pitch, SimConfig c)
    {
        if (MuzzleTable.Row(c, s) is not { } row) return null;
        if (!float.IsFinite(yaw)) yaw = 0f;
        if (!float.IsFinite(pitch)) pitch = 0f;
        const float deg = MathF.PI / 180f;
        float gain = float.IsFinite(row.PitchGain) ? row.PitchGain : 1f;
        float p = Math.Clamp(gain * Math.Clamp(pitch, -MathF.Max(0f, row.MaxPitchDown) * deg, MathF.Max(0f, row.MaxPitchUp) * deg), -MathF.PI / 2f, MathF.PI / 2f);
        var forward = Combat.AimDirection(yaw, p);
        var right = new Vector3(MathF.Cos(yaw), MathF.Sin(yaw), 0f);
        var up = Vector3.Cross(right, forward);
        float side = MathF.Max(0f, c.CapsuleRadius - WallHugMargin);   // wall hugging: a flat wall beside the body never takes every shot
        float lateral = Math.Clamp(row.Offset.X, -side, side);
        return s.Position + new Vector3(0f, 0f, row.PivotHeight) + right * lateral + forward * row.Offset.Y + up * row.Offset.Z;
    }

    /// <summary>
    /// The barrel ray of a shot (see the class), or null when the rule is off (<see cref="Active"/>) or the shooter has no muzzle row (the caller keeps <see cref="Combat.ShotOrigin"/> and
    /// <see cref="Combat.ShotDirection(PlayerInput, SimConfig, PlayerState)"/>).
    /// </summary>
    /// <param name="from">The shooter's state the shot leaves from (the world's <c>MoveFire.AimedFrom</c>).</param>
    /// <param name="range">The shot's reach (the weapon's or charged stage's range, a cone's length); not positive or not finite: <see cref="SimConfig.MaxRange"/>.</param>
    /// <param name="pierce">The shot's penetration: the aim point lies where it stops (props it can pass do not end the aim ray).</param>
    /// <param name="scatterAcross">The scatter turn across, radians (<see cref="PlayerState.SpreadYaw"/>).</param>
    /// <param name="scatterUp">The scatter turn up, radians (<see cref="PlayerState.SpreadPitch"/>).</param>
    /// <param name="projectileView">A fired projectile: the base view is the input's for a converged move-fire input, else the body's heading and pitch (as <c>World.Launch</c>).</param>
    /// <param name="extraAimDegrees">A projectile's extra aim angle, added to the barrel direction's pitch (never past <see cref="PlayerInput.MaxPitch"/>).</param>
    public static BarrelRay? Ray(PlayerState from, PlayerInput input, SimConfig c, CollisionWorld? world, AimTargets? targets,
        float range, PierceSpec? pierce, float scatterAcross, float scatterUp, bool projectileView = false, float extraAimDegrees = 0f)
    {
        if (!Active(c)) return null;
        input = input.Sanitized();
        var view = projectileView && !(c.MoveFire && MoveFire.Converged(input)) ? input with { Yaw = from.Yaw, Pitch = from.Pitch } : input;
        if (Muzzle(from, view.Yaw, view.Pitch, c) is not { } muzzle) return null;

        // The aim ray and its first hit.
        var aimOrigin = AimOrigin(from, input, c, world);
        var aim = Combat.ShotDirection(view, c);
        float reach = float.IsFinite(range) && range > 0f ? range : c.MaxRange;
        float t = reach;
        if (world is not null && world.TraceShot(aimOrigin, aim, reach, pierce).Stop is { } stop && stop.Distance < t) t = MathF.Max(0f, stop.Distance);
        if (targets?.Invoke(aimOrigin, aim, t) is float body && float.IsFinite(body) && body >= 0f && body < t) t = body;
        var aimPoint = aimOrigin + aim * t;

        // The barrel's direction toward it; at close range (the barrel cannot reach it: nearer than NearAimMetres ahead of the muzzle, or past the cone bound) the crosshair ray abreast of the muzzle.
        var viewDirection = Combat.AimDirection(view.Yaw, view.Pitch);
        var toward = aimPoint - muzzle;
        bool fallback = Vector3.Dot(toward, aim) < NearAimMetres || toward.LengthSquared() < 1e-8f || !InCone(viewDirection, Vector3.Normalize(toward), c);
        float abreast = 0f;
        var launch = muzzle;
        if (fallback)
        {
            abreast = Math.Clamp(Vector3.Dot(muzzle - aimOrigin, aim), 0f, MathF.Max(0f, t - AbreastMargin));
            launch = aimOrigin + aim * abreast;
        }
        var wanted = fallback ? aim : Vector3.Normalize(toward);
        wanted = Spread.Turn(wanted, float.IsFinite(scatterAcross) ? scatterAcross : 0f, float.IsFinite(scatterUp) ? scatterUp : 0f);
        var direction = WithinCone(viewDirection, wanted, c);
        if (extraAimDegrees != 0f && float.IsFinite(extraAimDegrees))
        {
            float yaw = MathF.Atan2(-direction.X, direction.Y), pitch = MathF.Asin(Math.Clamp(direction.Z, -1f, 1f));
            direction = Combat.AimDirection(yaw, MathF.Min(pitch + extraAimDegrees * (MathF.PI / 180f), PlayerInput.MaxPitch));
        }

        // A muzzle the eye cannot see (inside or behind level collision).
        var eye = Combat.EyePosition(from, c);
        var reachOut = muzzle - eye;
        float length = reachOut.Length();
        if (world is not null && length > 1e-4f && world.Weapons.Raycast(eye, reachOut / length, length) is { } wall && wall.Distance < length)
            return new BarrelRay(muzzle, direction, aimPoint, true, wall.Point, fallback, 0f, eye);
        // Close range (review N1, lead 58): the shot leaves the crosshair ray, not the gun, so the barrel's cover is checked as for hit-scan: level weapon collision (props under the shot's pierce
        // rules) between the muzzle and the launch point, or between the muzzle and the aim point, blocks it there (a projectile goes off on it, a cone hits it). The nearer cover wins.
        if (fallback && world is not null && CoverFrom(world, muzzle, launch, aimPoint, pierce) is { } cover)
            return new BarrelRay(muzzle, direction, aimPoint, true, cover, fallback, 0f, muzzle);
        return new BarrelRay(launch, direction, aimPoint, false, default, fallback, abreast);
    }

    /// <summary>The nearest level weapon collision on the lines from <paramref name="muzzle"/> to <paramref name="launch"/> and to <paramref name="aimPoint"/> (pierce rules as the shot's), or null.</summary>
    static Vector3? CoverFrom(CollisionWorld world, Vector3 muzzle, Vector3 launch, Vector3 aimPoint, PierceSpec? pierce)
    {
        Vector3? best = null;
        float bestAt = float.MaxValue;
        foreach (var to in new[] { launch, aimPoint })
        {
            var line = to - muzzle;
            float span = line.Length();
            if (span > 2e-3f && world.TraceShot(muzzle, line / span, span - 1e-3f, pierce).Stop is { } stop && stop.Distance < bestAt) { bestAt = stop.Distance; best = stop.Point; }
        }
        return best;
    }

    /// <summary>
    /// A hit-scan shot under the owner's parallax rule (2026-12-13, "Crosshair picks who, barrel picks cover"): <b>who</b> is hit is decided along the crosshair ray exactly as before
    /// (<see cref="Combat.ShotOrigin"/> along <see cref="Combat.ShotDirection(PlayerInput, SimConfig, PlayerState)"/>, the shooter's scatter included; rewound bodies; a pierce line-up along it);
    /// <b>cover</b> is decided from the barrel: level weapon collision (props under the shot's pierce rules) between the eye and the muzzle, or between the muzzle and the crosshair ray's first stop
    /// (the first body, else the level, else the point at reach: <see cref="BarrelRay.AimPoint"/>), blocks the shot, which then hits that cover (<see cref="BarrelRay.BlockPoint"/>). The returned
    /// direction runs from the muzzle to the aim point (the tracer's line; <see cref="NearAimMetres"/>: parallel to the crosshair ray when nearer). Null as <see cref="Ray"/>.
    /// </summary>
    public static BarrelRay? HitScan(PlayerState from, PlayerInput input, SimConfig c, CollisionWorld? world, AimTargets? targets, float range, PierceSpec? pierce)
    {
        if (!Active(c)) return null;
        input = input.Sanitized();
        if (Muzzle(from, input.Yaw, input.Pitch, c) is not { } muzzle) return null;
        var aimOrigin = AimOrigin(from, input, c, world);
        var aim = Combat.ShotDirection(input, c, from);
        float reach = float.IsFinite(range) && range > 0f ? range : c.MaxRange;
        float t = reach;
        if (world is not null && world.TraceShot(aimOrigin, aim, reach, pierce).Stop is { } stop && stop.Distance < t) t = MathF.Max(0f, stop.Distance);
        if (targets?.Invoke(aimOrigin, aim, t) is float body && float.IsFinite(body) && body >= 0f && body < t) t = body;
        var aimPoint = aimOrigin + aim * t;
        var toward = aimPoint - muzzle;
        bool fallback = Vector3.Dot(toward, aim) < NearAimMetres || toward.LengthSquared() < 1e-8f;
        var direction = fallback ? aim : Vector3.Normalize(toward);
        if (world is null) return new BarrelRay(muzzle, direction, aimPoint, false, default, fallback);
        var eye = Combat.EyePosition(from, c);
        var reachOut = muzzle - eye;
        float length = reachOut.Length();
        if (length > 1e-4f && world.Weapons.Raycast(eye, reachOut / length, length) is { } wall && wall.Distance < length)
            return new BarrelRay(muzzle, direction, aimPoint, true, wall.Point, fallback, 0f, eye);
        float span = toward.Length();
        if (span > 2e-3f && world.TraceShot(muzzle, toward / span, span - 1e-3f, pierce).Stop is { } cover)
            return new BarrelRay(muzzle, direction, aimPoint, true, cover.Point, fallback, 0f, muzzle);
        return new BarrelRay(muzzle, direction, aimPoint, false, default, fallback);
    }

    /// <summary>
    /// The barrel ray of the shot <paramref name="stage"/> of <paramref name="weapon"/> fired from <paramref name="from"/>, with the reach, penetration and projectile rules the world uses for it
    /// (a cone: its length; a projectile: the weapon's range, the projectile view and its extra aim angle; hit-scan: <see cref="HitScan"/> with the charged stage's range or the weapon's, and its pierce).
    /// Null as <see cref="Ray"/>.
    /// The client's own-shot picture uses it (<see cref="MoveFire.ShotRay"/>).
    /// </summary>
    public static BarrelRay? WeaponRay(PlayerState from, PlayerInput input, SimConfig c, CollisionWorld? world, AimTargets? targets, WeaponSpec weapon, int stage = 0)
    {
        if (!Active(c)) return null;
        if (stage == 0 && weapon.Delivery == DeliveryKind.Cone && weapon.Cone is { } cone)
            return Ray(from, input, c, world, targets, cone.Length, null, from.SpreadYaw, from.SpreadPitch);
        if (Shots.ProjectileOf(weapon, stage) is { } projectile)
            return Ray(from, input, c, world, targets, weapon.MaxRange, null, from.SpreadYaw, from.SpreadPitch, projectileView: true, extraAimDegrees: projectile.ExtraAimAngle);
        return HitScan(from, input, c, world, targets, HitScanRange(weapon, stage), Pierces.Of(weapon, stage, upgrade => Pierces.HasUpgrade(c, from, upgrade)));
    }

    /// <summary>A hit-scan shot's reach: the charged stage's range when it has one, else the weapon's (as <c>World.ResolveShot</c>).</summary>
    public static float HitScanRange(WeaponSpec weapon, int stage) => Shots.ChargeShotOf(weapon, stage) is { MaxRange: > 0f } charged ? charged.MaxRange : weapon.MaxRange;

    /// <summary>Whether unit <paramref name="wanted"/> lies within <see cref="SimConfig.ShotConeDegrees"/> of unit <paramref name="view"/> (<see cref="WithinCone"/> leaves it as it is).</summary>
    public static bool InCone(Vector3 view, Vector3 wanted, SimConfig c)
    {
        float max = Math.Clamp(float.IsFinite(c.ShotConeDegrees) ? c.ShotConeDegrees : 0f, 0f, 180f) * (MathF.PI / 180f);
        return MathF.Acos(Math.Clamp(Vector3.Dot(view, wanted), -1f, 1f)) <= max;
    }

    /// <summary><paramref name="wanted"/> kept within <see cref="SimConfig.ShotConeDegrees"/> of <paramref name="view"/> (turned back onto the cone's edge toward its side; straight behind: the view).</summary>
    public static Vector3 WithinCone(Vector3 view, Vector3 wanted, SimConfig c)
    {
        float max = Math.Clamp(float.IsFinite(c.ShotConeDegrees) ? c.ShotConeDegrees : 0f, 0f, 180f) * (MathF.PI / 180f);
        float cos = Math.Clamp(Vector3.Dot(view, wanted), -1f, 1f);
        if (MathF.Acos(cos) <= max) return wanted;
        var side = wanted - view * cos;
        if (side.LengthSquared() < 1e-12f) return view;
        return Vector3.Normalize(view * MathF.Cos(max) + Vector3.Normalize(side) * MathF.Sin(max));
    }
}

public sealed partial record SimConfig
{
    /// <summary>
    /// Barrel shots (barrel-shots-1213, owner 2026-12-13; <see cref="SmSim.BarrelShots"/>): shots leave the barrel and fly to the crosshair's aim point. False (restore switch
    /// <c>--old-camera-ray-shots</c> on the server and every client; config hash): the camera-ray rule. Hashed only while active (not in Musou Mode alone), so the switch hashes as before.
    /// </summary>
    public bool BarrelShots { get; init; } = true;

    /// <summary>The muzzle rows (<see cref="MuzzleTable"/>; the measured defaults). Hashed with the rule.</summary>
    public IReadOnlyList<MuzzleRow> Muzzles { get; init; } = MuzzleTable.Defaults;
}

public sealed partial class World
{
    /// <summary>The bodies a shooter's aim ray stops on: every other living player as the shooter saw them (<c>SeenAt</c>), allies included (hit volumes are physical).</summary>
    AimTargets ShotTargets(int shooter, IReadOnlyDictionary<int, PlayerState> seen, IReadOnlyDictionary<int, FlightView> flight,
        Func<PlayerState, bool>? visible = null) => (origin, direction, maxDistance) =>
    {
        float? best = null;
        foreach (var (id, then) in seen)
        {
            if (id == shooter || !then.Alive || !_players.TryGetValue(id, out var now) || !now.Alive) continue;
            if (visible is not null && !visible(then)) continue;
            var (zone, distance) = Combat.HitTest(origin, direction, then.Position, BodyOf(id, then, flight), maxDistance, then.Yaw);
            if (zone != HitZone.None && distance <= maxDistance && (best is null || distance < best)) best = distance;
        }
        ExtrasAimTargets(origin, direction, maxDistance, ref best);   // EXTRAS-HOOK: an added mode's own enemies stop the aim ray too (review B1: Warfront's Orks and Chaos)
        return best;
    };

    /// <summary>Added content: its own targets on the aim ray (<paramref name="best"/> shortened to the first met within <paramref name="maxDistance"/>). No-op without them.</summary>
    partial void ExtrasAimTargets(Vector3 origin, Vector3 direction, float maxDistance, ref float? best);

    /// <summary>A blocked barrel's shot (<see cref="BarrelRay.Blocked"/>): a world hit on the cover at <see cref="BarrelRay.BlockPoint"/> (the eye-to-muzzle crossing, or the cover between the muzzle and the aim point), with that surface's material; nothing is damaged.</summary>
    ShotOutcome BlockedBarrel(PlayerState from, BarrelRay ray)
    {
        var eye = Combat.EyePosition(from, Config);
        var line = ray.Origin - eye;
        float length = line.Length();
        int surface = -1;
        if (length > 1e-4f && Collision?.Weapons.Raycast(eye, line / length, length) is { } wall && wall.Distance < length) surface = Collision.Weapons.MaterialOf(wall.Triangle);
        else if (Collision is not null && ray.BlockPoint - ray.Origin is var cover && cover.Length() > 1e-4f
                 && Collision.Weapons.Raycast(ray.Origin, Vector3.Normalize(cover), cover.Length() + 1e-3f) is { } hit)
            surface = Collision.Weapons.MaterialOf(hit.Triangle);
        return new ShotOutcome(ray.Origin, ray.BlockPoint, ShotHit.World, surface, 0);
    }
}
