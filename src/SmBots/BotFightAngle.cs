using System;
using System.Collections.Generic;
using SmSim;
using V3 = System.Numerics.Vector3;

namespace SmBots;

/// <summary>
/// Classic bots always busy, round 2 (bot-busy-1210, owner 2026-12-10, agent-coordination <c>decisions/2026-12-10-owner-cards-lead53.md</c> items 4 and 16; test script, **ours**, not the
/// original AI, which had no bots; every value an estimate): "in a fight a bot does not just hold W at the enemy: it flanks and looks for an angle that puts the enemy in its weapon's ideal
/// range", and "strafes keep facing one direction ... no turning in circles". The engine-free rules; the brain's glue is ClassicBotBrain.FightAngle.cs. Restore switches
/// <c>--bot-old-angle</c> (the angle spots) and <c>--bot-old-fight-face</c> (the held fight facing); <c>--bot-old-busy</c> turns both off with the rest of the busy layer.
/// </summary>
public static class BotAngleRules
{
    // ---- the held fight facing ----

    /// <summary>Degrees the target's bearing may move off the held fight facing before the facing turns after it (ours: within it only the shot follows the target).</summary>
    public const float HoldCone = 10f;
    /// <summary>Degrees per second the held fight facing turns once the bearing left <see cref="HoldCone"/> (ours: a deliberate re-face, slower than the close-range turn cap of 160).</summary>
    public const float TurnRate = 90f;
    /// <summary>Degrees off the bearing at which a re-face stops (ours).</summary>
    public const float Settle = 2f;
    /// <summary>Most degrees the shot is led off the held facing toward the target through the protocol's shot offset (ours; inside the server's 30 degree shot cone with room for the scatter).</summary>
    public const float ShotLead = 15f;
    /// <summary>Seconds without a fight-facing tick after which the next fight faces its target at once (ours; as long as <see cref="FaceKeep"/>, so a target back in sight is met from the held facing).</summary>
    public const double FaceGap = 1.0;
    /// <summary>
    /// Seconds after the last ranged-fight tick during which a bot that lost sight of its target keeps the held fight facing while it moves (ours; the live runs: most of the fights' view turn was
    /// the snap between the walk's view and the target when sight came and went tick to tick).
    /// </summary>
    public const double FaceKeep = 1.0;

    // ---- the angle spot ----

    /// <summary>Degrees round the enemy, from the bot's own side of it, at which angle spots are tried (ours: the side the bot is on first, then wider either way).</summary>
    public static readonly float[] Offsets = [0f, 30f, -30f, 55f, -55f, 80f, -80f];
    /// <summary>Most metres (flat) from the bot to an angle spot (ours: a short reposition under fire, not a new route).</summary>
    public const float MaxWalk = 20f;
    /// <summary>Share of the ideal range a spot's distance from the enemy may be off by (ours).</summary>
    public const float RangeFit = 0.35f;
    /// <summary>Degrees round the enemy within which a teammate near the same enemy counts as stacked with a spot (ours; teammates spread out rather than stack).</summary>
    public const float MateSpread = 40f;
    /// <summary>Metres (flat) from a spot within which a teammate counts as standing on it (ours).</summary>
    public const float MateClear = 4f;
    /// <summary>Degrees off the enemy's facing from which the bot has a flank (a line of fire from the side; ours, the measurement's threshold).</summary>
    public const float FlankDegrees = 45f;
    /// <summary>Metres from the spot at which the bot has arrived and fights there (the A/D swing round it), and beyond which it walks back (ours).</summary>
    public const float Arrive = 1.2f, Leave = 3f;
    /// <summary>Seconds a spot is kept at least and at most before the next pick, drawn per pick by the seed (ours: the bot keeps looking for a better angle).</summary>
    public const double KeepMin = 5.0, KeepMax = 8.0;
    /// <summary>Metres the enemy may move from where it stood at the pick before the spot is picked again (ours).</summary>
    public const float EnemyMoved = 6f;
    /// <summary>Seconds without getting nearer the spot before it is given up (ours).</summary>
    public const double NoProgress = 2.0;
    /// <summary>Seconds before the next try after no spot was found or one was given up (ours).</summary>
    public const double Retry = 1.0;
    /// <summary>Seconds between the checks that the spot still sees the enemy at a fitting range (ours).</summary>
    public const double Recheck = 0.5;
    /// <summary>Metres beyond the ideal range's far fit at which the pick is an approach step instead of a spot on the ideal range's ring (ours: the ring is out of reach).</summary>
    public const float ApproachBeyond = 8f;
    /// <summary>Metres of an approach step (ours).</summary>
    public const float ApproachStep = 12f;
    /// <summary>Degrees off the line to the enemy at which approach steps are tried (ours: oblique first, the straight step last with a penalty).</summary>
    public static readonly float[] ApproachOffsets = [35f, -35f, 55f, -55f, 20f, -20f, 0f];
    /// <summary>Metres (flat) from the enemy within which teammates count for the spread (ours).</summary>
    public const float MateNear = 40f;

    /// <summary>
    /// The ideal fight range (m, flat) of a weapon for a bot whose profile band is <paramref name="bandMin"/>-<paramref name="bandMax"/>: a hit-scan weapon with a damage fall-off fights at the
    /// fall-off's start (full damage that far, from the wargear's <c>damage_fall_off</c>), kept inside the band; a cone weapon (the melta) at 70 % of its cone; any other weapon at the band's
    /// middle; never beyond 80 % of the weapon's range, never under 4 m.
    /// </summary>
    public static float IdealRange(float bandMin, float bandMax, WeaponSpec? weapon)
    {
        float lo = MathF.Min(bandMin, bandMax), hi = MathF.Max(bandMin, bandMax);
        float ideal = (lo + hi) * 0.5f;
        if (weapon is { Delivery: DeliveryKind.Cone, Cone: { Length: > 0f } cone }) return MathF.Max(2f, cone.Length * 0.7f);
        if (weapon is { Delivery: DeliveryKind.Raycast, FallOffStart: > 0f } w && w.FallOffEnd > w.FallOffStart) ideal = Math.Clamp(w.FallOffStart, lo, hi);
        if (weapon is { MaxRange: > 0f } r) ideal = MathF.Min(ideal, r.MaxRange * 0.8f);
        return MathF.Max(4f, ideal);
    }

    /// <summary>Degrees between the enemy's facing (<paramref name="enemyYaw"/>) and the line from the enemy to <paramref name="at"/>: 0 in front of it, 180 behind it.</summary>
    public static float OffFacing(V3 enemy, float enemyYaw, V3 at)
    {
        if (BotBusyRules.YawTo(enemy, at) is not { } toAt) return 0f;
        return MathF.Abs(BotBusyRules.Wrap(toAt - enemyYaw)) * 180f / MathF.PI;
    }
}

/// <summary>
/// The held fight facing (ours): in a ranged fight the bot's view (its body) stays on one facing while the target's bearing moves within <see cref="BotAngleRules.HoldCone"/> degrees of it, and
/// turns after it at <see cref="BotAngleRules.TurnRate"/> degrees per second once the bearing leaves that cone, until within <see cref="BotAngleRules.Settle"/>. The shot follows the target
/// exactly through the lead (at most <see cref="BotAngleRules.ShotLead"/> degrees off the facing). The A/D strafe runs across the held facing, so the strafe line does not turn every tick.
/// </summary>
public sealed class BotFightFacing
{
    bool _has, _turning;
    float _face;
    double _seen = double.NegativeInfinity;

    /// <summary>The facing held now (radians).</summary>
    public float Face => _face;

    /// <summary>A throw or another exact aim took the view: the facing continues from <paramref name="yaw"/>.</summary>
    public void Set(double now, float yaw) { _has = true; _face = yaw; _turning = false; _seen = now; }

    /// <summary>One fight tick at <paramref name="now"/> of <paramref name="dt"/> s with the target's exact <paramref name="bearing"/>: the facing to send and the shot's lead (radians, bearing minus facing, clamped).</summary>
    public (float Face, float Lead) Step(double now, float dt, float bearing)
    {
        const float Deg = MathF.PI / 180f;
        if (!_has || now - _seen > BotAngleRules.FaceGap) { _has = true; _face = bearing; _turning = false; }
        _seen = now;
        float off = BotBusyRules.Wrap(bearing - _face);
        if (MathF.Abs(off) > BotAngleRules.HoldCone * Deg) _turning = true;
        if (_turning)
        {
            float most = BotAngleRules.TurnRate * Deg * MathF.Max(dt, 0f);
            _face = MathF.Abs(off) <= most ? bearing : BotBusyRules.Wrap(_face + MathF.Sign(off) * most);
            if (MathF.Abs(BotBusyRules.Wrap(bearing - _face)) <= BotAngleRules.Settle * Deg) _turning = false;
        }
        float lead = Math.Clamp(BotBusyRules.Wrap(bearing - _face), -BotAngleRules.ShotLead * Deg, BotAngleRules.ShotLead * Deg);
        return (_face, lead);
    }
}

/// <summary>An angle spot: where to fight from, its score, whether a wall is beside it, and how far round the enemy's facing it is (degrees).</summary>
public readonly record struct BotAngleSpot(V3 Spot, float Score, bool Covered, float OffFacing);

/// <summary>
/// The angle spot picker (ours): points round the enemy at the ideal range (<see cref="BotAngleRules.Offsets"/> from the bot's own side of it), snapped to the navigation graph, that see the
/// enemy and are at most <see cref="BotAngleRules.MaxWalk"/> m away; scored for a line of fire from the side (off the enemy's facing), a wall beside the spot, a short walk, the ideal range,
/// and room from teammates near the same enemy (spread, not stack). Pure: the world comes in as delegates.
/// </summary>
public static class BotFightAngle
{
    /// <summary>
    /// The best spot, or null when none sees the enemy at a fitting range within reach. <paramref name="snap"/>: the graph cell for a point (null: off the graph or not allowed);
    /// <paramref name="sees"/>: whether the enemy is in sight from a spot; <paramref name="covered"/>: whether a wall is beside a spot (null: never); <paramref name="mates"/>: teammates near the enemy.
    /// </summary>
    public static BotAngleSpot? Pick(V3 me, V3 enemy, float enemyYaw, float ideal, IReadOnlyList<V3> mates, int seed,
        Func<V3, V3?> snap, Func<V3, bool> sees, Func<V3, bool>? covered = null)
    {
        const float Deg = MathF.PI / 180f;
        float fromEnemy = BotBusyRules.YawTo(enemy, me) ?? enemyYaw;
        int sideFirst = (seed & 1) == 0 ? 1 : -1;
        // Far beyond the ideal range: an oblique step toward the enemy, not straight at it (the ring at the ideal range is out of reach).
        if (Flat(me, enemy) > ideal * (1f + BotAngleRules.RangeFit) + BotAngleRules.ApproachBeyond)
            return Approach(me, enemy, enemyYaw, ideal, mates, sideFirst, snap, sees, covered);
        BotAngleSpot? best = null;
        foreach (float offDeg in BotAngleRules.Offsets)
        {
            float a = fromEnemy + offDeg * sideFirst * Deg;
            var want = new V3(enemy.X - MathF.Sin(a) * ideal, enemy.Y + MathF.Cos(a) * ideal, me.Z);
            if (snap(want) is not { } spot) continue;
            float range = Flat(spot, enemy);
            if (MathF.Abs(range - ideal) > BotAngleRules.RangeFit * ideal) continue;
            float walk = Flat(spot, me);
            if (walk > BotAngleRules.MaxWalk) continue;
            if (!sees(spot)) continue;
            float off = BotAngleRules.OffFacing(enemy, enemyYaw, spot);
            float score = MathF.Min(off, 120f) / 90f;                // a line of fire from the side
            score -= walk / BotAngleRules.MaxWalk * 0.5f;             // a short reposition
            score -= MathF.Abs(range - ideal) / ideal;                // the ideal range
            bool cover = covered?.Invoke(spot) ?? false;
            if (cover) score += 0.6f;                                 // a wall beside it
            float spotAround = BotBusyRules.YawTo(enemy, spot) ?? a;
            foreach (var m in mates)
            {
                if (BotBusyRules.YawTo(enemy, m) is not { } mateAround) continue;
                float sep = MathF.Abs(BotBusyRules.Wrap(spotAround - mateAround)) / Deg;
                if (sep < BotAngleRules.MateSpread) score -= (BotAngleRules.MateSpread - sep) / BotAngleRules.MateSpread * 1.5f;
                if (Flat(spot, m) < BotAngleRules.MateClear) score -= 1f;
            }
            if (best is null || score > best.Value.Score) best = new BotAngleSpot(spot, score, cover, off);
        }
        return best;
    }

    /// <summary>
    /// The approach from far beyond the ideal range (ours): points <see cref="BotAngleRules.ApproachStep"/> m from the bot at <see cref="BotAngleRules.ApproachOffsets"/> degrees off the line to the
    /// enemy (the straight step last, with a penalty), on the graph and seeing the enemy, scored for the metres gained, a line of fire from the side, a wall beside it and room from teammates.
    /// </summary>
    static BotAngleSpot? Approach(V3 me, V3 enemy, float enemyYaw, float ideal, IReadOnlyList<V3> mates, int sideFirst, Func<V3, V3?> snap, Func<V3, bool> sees, Func<V3, bool>? covered)
    {
        const float Deg = MathF.PI / 180f;
        float toEnemy = BotBusyRules.YawTo(me, enemy) ?? 0f;
        float now = Flat(me, enemy);
        BotAngleSpot? best = null;
        foreach (float offDeg in BotAngleRules.ApproachOffsets)
        {
            float a = toEnemy + offDeg * sideFirst * Deg;
            var want = new V3(me.X - MathF.Sin(a) * BotAngleRules.ApproachStep, me.Y + MathF.Cos(a) * BotAngleRules.ApproachStep, me.Z);
            if (snap(want) is not { } spot) continue;
            float walk = Flat(spot, me);
            if (walk > BotAngleRules.MaxWalk || walk < 3f) continue;
            float gained = now - Flat(spot, enemy);
            if (gained < 2f || Flat(spot, enemy) < ideal * (1f - BotAngleRules.RangeFit)) continue;
            if (!sees(spot)) continue;
            float off = BotAngleRules.OffFacing(enemy, enemyYaw, spot);
            float score = gained / BotAngleRules.ApproachStep + MathF.Min(off, 120f) / 90f * 0.5f;
            if (offDeg == 0f) score -= 0.4f;                                  // not straight at the enemy
            bool cover = covered?.Invoke(spot) ?? false;
            if (cover) score += 0.6f;
            foreach (var m in mates) if (Flat(spot, m) < BotAngleRules.MateClear) score -= 1f;
            if (best is null || score > best.Value.Score) best = new BotAngleSpot(spot, score, cover, off);
        }
        return best;
    }

    static float Flat(V3 a, V3 b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}
