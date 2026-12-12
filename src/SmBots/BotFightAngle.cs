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
    /// <summary>Degrees per second of round 2's re-face (<c>--bot-old-reface</c> only; round 3 re-faces at round 1's speed).</summary>
    public const float RoundTwoTurnRate = 90f;
    // Round 3 (review F2): the re-face once the bearing left HoldCone runs at round 1's speed: at once beyond BotTurnLimit.CloseRange (10 m), at the close-range turn cap of the bot's skill step
    // inside it (BotTurnLimit.CapDegreesPerSecond, 160-240 deg/s); round 2's flat 90 deg/s is gone. The brain passes the rate to BotFightFacing.Step.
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
    /// <summary>
    /// Round 3 (review F3): degrees between the walk's direction in the world and the held facing within which the kept facing keeps the walk's Sprint (ours: a sprint needs the stick forward);
    /// a walk that wants Sprint farther off than this ends the keep after <see cref="FaceKeepSprintAfter"/> s and faces its walk.
    /// </summary>
    public const float FaceKeepSprintCone = 45f;
    /// <summary>Seconds after the last ranged-fight tick after which a walk that wants Sprint more than <see cref="FaceKeepSprintCone"/> off the held facing ends the keep (ours; 0.3-0.5 s covers a sight flicker).</summary>
    public const double FaceKeepSprintAfter = 0.4;

    // ---- the turn toward a newly seen enemy (round 3, owner card "Smooth the turn") ----

    /// <summary>
    /// Degrees per second the view turns toward a newly acquired target, by skill step 1..5 (ours; the owner chose a short swing instead of a snap; quicker than the close-range cap of
    /// 160-240 deg/s so reactions stay quick: a 90 degree turn takes 0.30 s at step 1, 0.23 s at step 5).
    /// </summary>
    public static readonly float[] AcquireRate = [300f, 325f, 350f, 375f, 400f];
    /// <summary>Degrees the view must be off the wanted aim at a newly acquired target for the smoothed turn to run (ours; within the hold cone the aim is already on).</summary>
    public const float AcquireFrom = HoldCone;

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

    // ---- the flank on an enemy busy with a teammate (round 3, review F1) ----

    /// <summary>Degrees off the enemy's facing within which a teammate counts as the one it fights (ours; the bot itself must be farther off than that teammate).</summary>
    public const float OpponentCone = 35f;
    /// <summary>Degrees round the enemy from the teammate it fights at which flank spots are tried, the bot's own side of that line first (ours: a line of fire from the side).</summary>
    public static readonly float[] FlankOffsets = [90f, 70f, 110f, 55f, 130f];
    /// <summary>Degrees round the enemy from the teammate it fights that make a flank (ours; above the measurement's 45 degrees off the enemy's facing).</summary>
    public const float FlankWant = 50f;
    /// <summary>Most metres (flat) from the bot to a flank spot (ours; farther than <see cref="MaxWalk"/>: a flank is worth a longer walk while the enemy looks elsewhere).</summary>
    public const float FlankWalk = 25f;
    /// <summary>Seconds a spot is kept at least, whatever the enemy does, unless it cannot be reached or stops seeing the enemy (ours: commit to a spot).</summary>
    public const double CommitMin = 3.0;
    /// <summary>Failed sight checks in a row (<see cref="Recheck"/> s apart) before a spot counts as useless (ours: one blocked ray is a flicker).</summary>
    public const int SightFails = 2;
    /// <summary>Share of the ideal range a held spot's distance from the enemy may be off by before it counts as useless (ours; looser than <see cref="RangeFit"/> for the pick).</summary>
    public const float KeepFit = 0.6f;
    /// <summary>Seconds a spot given up (not reached) is remembered and not picked again, and metres round it that count as the same spot (ours).</summary>
    public const double GiveUpMemory = 10.0;
    public const float GiveUpRadius = 2.5f;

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
/// turns after it once the bearing leaves that cone, at the rate the brain passes (round 3: at once beyond 10 m, the close-range turn cap inside), until within <see cref="BotAngleRules.Settle"/>.
/// The shot follows the target exactly through the lead (at most <see cref="BotAngleRules.ShotLead"/> degrees off the facing); further off the lead is clamped and the brain holds the trigger.
/// The A/D strafe runs across the held facing, so the strafe line does not turn every tick.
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

    /// <summary>
    /// One fight tick at <paramref name="now"/> of <paramref name="dt"/> s with the target's exact <paramref name="bearing"/>: the facing to send, the shot's lead (radians, bearing minus facing,
    /// clamped) and whether the lead is clamped (the shot cannot reach the target). <paramref name="turnRate"/>: radians per second of a re-face (infinity: at once).
    /// </summary>
    public (float Face, float Lead, bool Clamped) Step(double now, float dt, float bearing, float turnRate = float.PositiveInfinity)
    {
        const float Deg = MathF.PI / 180f;
        if (!_has || now - _seen > BotAngleRules.FaceGap) { _has = true; _face = bearing; _turning = false; }
        _seen = now;
        float off = BotBusyRules.Wrap(bearing - _face);
        if (MathF.Abs(off) > BotAngleRules.HoldCone * Deg) _turning = true;
        if (_turning)
        {
            float most = float.IsPositiveInfinity(turnRate) ? float.PositiveInfinity : turnRate * MathF.Max(dt, 0f);
            _face = MathF.Abs(off) <= most ? bearing : BotBusyRules.Wrap(_face + MathF.Sign(off) * most);
            if (MathF.Abs(BotBusyRules.Wrap(bearing - _face)) <= BotAngleRules.Settle * Deg) _turning = false;
        }
        float rest = BotBusyRules.Wrap(bearing - _face);
        float lead = Math.Clamp(rest, -BotAngleRules.ShotLead * Deg, BotAngleRules.ShotLead * Deg);
        return (_face, lead, MathF.Abs(rest) > BotAngleRules.ShotLead * Deg);
    }
}

/// <summary>
/// The turn toward a newly seen enemy (round 3, owner card "Smooth the turn", 2026-12-10: "when an enemy newly comes into view, bots swing toward it over a short moment instead of snapping";
/// rate ours, <see cref="BotAngleRules.AcquireRate"/>). A fight tick after a tick without one, or against another enemy than the last, whose wanted view is more than
/// <see cref="BotAngleRules.AcquireFrom"/> degrees off the view sent last tick, starts a turn from that view; the turn runs at the rate passed until it reaches the wanted view. Pure.
/// </summary>
public sealed class BotAcquireTurn
{
    bool _active, _wasFight;
    float _view;
    int _target = int.MinValue;

    /// <summary>Whether a turn runs now.</summary>
    public bool Active => _active;
    /// <summary>Turns started so far (for the bot's log).</summary>
    public int Starts { get; private set; }

    /// <summary>Whether a fight tick against <paramref name="target"/> with this wanted view would turn (one runs, or would start from <paramref name="lastSent"/>).</summary>
    public bool WouldTurn(int target, float wanted, float lastSent) =>
        _active || ((!_wasFight || target != _target) && MathF.Abs(BotBusyRules.Wrap(wanted - lastSent)) > BotAngleRules.AcquireFrom * MathF.PI / 180f);

    /// <summary>A tick without a fight (or one an action took): no turn, and the next fight tick counts as new.</summary>
    public void NoFight() { _active = false; _wasFight = false; }

    /// <summary>A fight tick whose view an action took (a melee press, a jump, a throw): the turn ends there, the fight goes on.</summary>
    public void Taken(int target) { _active = false; _wasFight = true; _target = target; }

    /// <summary>
    /// One fight tick of <paramref name="dt"/> s against <paramref name="target"/>: the view to send for the brain's <paramref name="wanted"/> view, given the view sent last tick
    /// (<paramref name="lastSent"/>) and the turn rate (<paramref name="rate"/>, radians per second).
    /// </summary>
    public float Step(float dt, int target, float wanted, float lastSent, float rate)
    {
        const float Deg = MathF.PI / 180f;
        if ((!_wasFight || target != _target) && MathF.Abs(BotBusyRules.Wrap(wanted - lastSent)) > BotAngleRules.AcquireFrom * Deg) { _active = true; _view = lastSent; Starts++; }
        _wasFight = true; _target = target;
        if (!_active) return wanted;
        float off = BotBusyRules.Wrap(wanted - _view), most = rate * MathF.Max(dt, 0f);
        if (MathF.Abs(off) <= most) { _active = false; _view = wanted; return wanted; }
        _view = BotBusyRules.Wrap(_view + MathF.Sign(off) * most);
        return _view;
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
    /// <para>Round 3 (review F1): <paramref name="opponent"/>, the teammate the enemy fights (null: none), turns the pick into a flank (<see cref="Flank"/>); <paramref name="avoid"/> rejects a
    /// point (the spots given up lately, an area the bot must stay in); <paramref name="spreadSteps"/> weighs the teammates' spread on approach steps too (round 3; before only a teammate on the step).</para>
    /// <para>sg-bot-flank-1212: <paramref name="wide"/> (the wide approach) takes the approach steps out wide (<see cref="BotWideRules.ApproachOffsets"/>, no straight step), scored for the width.</para>
    public static BotAngleSpot? Pick(V3 me, V3 enemy, float enemyYaw, float ideal, IReadOnlyList<V3> mates, int seed,
        Func<V3, V3?> snap, Func<V3, bool> sees, Func<V3, bool>? covered = null, V3? opponent = null, Func<V3, bool>? avoid = null, bool spreadSteps = false, bool wide = false)
    {
        const float Deg = MathF.PI / 180f;
        if (avoid is not null) { var inner = snap; snap = p => inner(p) is { } at && !avoid(at) ? at : null; }
        if (opponent is { } busyWith && Flank(me, enemy, ideal, busyWith, mates, snap, sees, covered) is { } flank) return flank;
        float fromEnemy = BotBusyRules.YawTo(enemy, me) ?? enemyYaw;
        int sideFirst = (seed & 1) == 0 ? 1 : -1;
        // Far beyond the ideal range: an oblique step toward the enemy, not straight at it (the ring at the ideal range is out of reach).
        if (Flat(me, enemy) > ideal * (1f + BotAngleRules.RangeFit) + BotAngleRules.ApproachBeyond)
            return Approach(me, enemy, enemyYaw, ideal, mates, sideFirst, snap, sees, covered, spreadSteps, wide);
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
            score -= Spread(enemy, spot, mates, null);                // room from teammates near the same enemy
            if (best is null || score > best.Value.Score) best = new BotAngleSpot(spot, score, cover, off);
        }
        return best;
    }

    /// <summary>
    /// The approach from far beyond the ideal range (ours): points <see cref="BotAngleRules.ApproachStep"/> m from the bot at <see cref="BotAngleRules.ApproachOffsets"/> degrees off the line to the
    /// enemy (the straight step last, with a penalty), on the graph and seeing the enemy, scored for the metres gained, a line of fire from the side, a wall beside it and room from teammates.
    /// </summary>
    static BotAngleSpot? Approach(V3 me, V3 enemy, float enemyYaw, float ideal, IReadOnlyList<V3> mates, int sideFirst, Func<V3, V3?> snap, Func<V3, bool> sees, Func<V3, bool>? covered, bool spreadSteps,
        bool wide = false)
    {
        const float Deg = MathF.PI / 180f;
        float toEnemy = BotBusyRules.YawTo(me, enemy) ?? 0f;
        float now = Flat(me, enemy);
        BotAngleSpot? best = null;
        foreach (float offDeg in wide ? BotWideRules.ApproachOffsets : BotAngleRules.ApproachOffsets)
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
            // sg-bot-flank-1212 (the wide approach): out wide, the width weighed over the metres gained.
            if (wide) score = gained / BotAngleRules.ApproachStep * 0.5f + MathF.Min(MathF.Abs(offDeg), BotWideRules.WideWant) / BotWideRules.WideWant * 0.6f + MathF.Min(off, 120f) / 90f * 0.3f;
            bool cover = covered?.Invoke(spot) ?? false;
            if (cover) score += 0.6f;
            if (spreadSteps) score -= Spread(enemy, spot, mates, null);       // round 3 (review F1): teammates spread here too
            else foreach (var m in mates) if (Flat(spot, m) < BotAngleRules.MateClear) score -= 1f;
            if (best is null || score > best.Value.Score) best = new BotAngleSpot(spot, score, cover, off);
        }
        return best;
    }

    /// <summary>
    /// Round 3 (review F1): the flank on an enemy busy with a teammate at <paramref name="opponent"/>. Far beyond the ideal range: <see cref="BotAngleRules.ApproachStep"/> m steps toward the
    /// flank point (the ideal range's ring a right angle round the enemy from the opponent, on the bot's side of its line); else spots round the enemy at
    /// <see cref="BotAngleRules.FlankOffsets"/> degrees from the opponent (the bot's side first), at the ideal range kept near the bot's own distance, within
    /// <see cref="BotAngleRules.FlankWalk"/> m, seeing the enemy. Scored for the angle round the enemy from the opponent (weighed fully: the enemy looks at the opponent; up to 100 degrees), a short walk, the range,
    /// a wall beside it and room from the other teammates. The bot's own spot counts when it already flanks. Null when none: the caller falls back to the plain pick.
    /// </summary>
    static BotAngleSpot? Flank(V3 me, V3 enemy, float ideal, V3 opponent, IReadOnlyList<V3> mates, Func<V3, V3?> snap, Func<V3, bool> sees, Func<V3, bool>? covered)
    {
        const float Deg = MathF.PI / 180f;
        if (BotBusyRules.YawTo(enemy, opponent) is not { } oppAround) return null;
        float fromEnemy = BotBusyRules.YawTo(enemy, me) ?? oppAround;
        int side = BotBusyRules.Wrap(fromEnemy - oppAround) >= 0f ? 1 : -1;
        float dist = Flat(me, enemy);
        float SepOf(V3 p) => BotBusyRules.YawTo(enemy, p) is { } around ? MathF.Abs(BotBusyRules.Wrap(around - oppAround)) / Deg : 0f;
        float Score(V3 spot, float walk, float range, bool cover)
        {
            float sep = SepOf(spot);
            float score = MathF.Min(sep, 100f) / 90f * 1.5f;              // the side, a little past the right angle at most (a longer walk round the back is not worth it)
            if (sep < BotAngleRules.FlankWant) score -= 1f;
            score -= walk / BotAngleRules.FlankWalk * 0.8f;
            score -= MathF.Abs(range - ideal) / ideal;
            if (cover) score += 0.4f;
            return score - Spread(enemy, spot, mates, opponent);
        }
        BotAngleSpot? best = null;
        if (dist > ideal * (1f + BotAngleRules.RangeFit) + BotAngleRules.ApproachBeyond)
        {
            float flankAround = oppAround + side * 90f * Deg;
            var target = new V3(enemy.X - MathF.Sin(flankAround) * ideal, enemy.Y + MathF.Cos(flankAround) * ideal, me.Z);
            if (BotBusyRules.YawTo(me, target) is not { } toward) return null;
            float before = Flat(me, target);
            foreach (float offDeg in (ReadOnlySpan<float>)[0f, 20f, -20f, 35f, -35f])
            {
                float a = toward + offDeg * Deg;
                var want = new V3(me.X - MathF.Sin(a) * BotAngleRules.ApproachStep, me.Y + MathF.Cos(a) * BotAngleRules.ApproachStep, me.Z);
                if (snap(want) is not { } spot) continue;
                float walk = Flat(spot, me);
                if (walk > BotAngleRules.FlankWalk || walk < 3f) continue;
                float gained = before - Flat(spot, target);
                if (gained < 2f || Flat(spot, enemy) < ideal * (1f - BotAngleRules.RangeFit) || !sees(spot)) continue;
                bool cover = covered?.Invoke(spot) ?? false;
                float score = gained / BotAngleRules.ApproachStep + MathF.Min(SepOf(spot), 120f) / 90f + (cover ? 0.4f : 0f) - Spread(enemy, spot, mates, opponent);
                if (best is null || score > best.Value.Score) best = new BotAngleSpot(spot, score, cover, SepOf(spot));
            }
            return best;
        }
        float radius = Math.Clamp(dist, ideal * (1f - BotAngleRules.RangeFit * 0.7f), ideal * (1f + BotAngleRules.RangeFit * 0.7f));
        // Already on a flank at a fitting range: the bot's own spot (it fights from there).
        if (SepOf(me) >= BotAngleRules.FlankWant && MathF.Abs(dist - ideal) <= BotAngleRules.RangeFit * ideal && snap(me) is { } here && sees(here))
            best = new BotAngleSpot(here, Score(here, 0f, dist, covered?.Invoke(here) ?? false) + 0.2f, covered?.Invoke(here) ?? false, SepOf(here));
        foreach (int s in (ReadOnlySpan<int>)[side, -side])
            foreach (float offDeg in BotAngleRules.FlankOffsets)
            {
                float a = oppAround + s * offDeg * Deg;
                var want = new V3(enemy.X - MathF.Sin(a) * radius, enemy.Y + MathF.Cos(a) * radius, me.Z);
                if (snap(want) is not { } spot) continue;
                float range = Flat(spot, enemy);
                if (MathF.Abs(range - ideal) > BotAngleRules.RangeFit * ideal) continue;
                float walk = Flat(spot, me);
                if (walk > BotAngleRules.FlankWalk || !sees(spot)) continue;
                bool cover = covered?.Invoke(spot) ?? false;
                float score = Score(spot, walk, range, cover);
                if (best is null || score > best.Value.Score) best = new BotAngleSpot(spot, score, cover, SepOf(spot));
            }
        return best is { } b && SepOf(b.Spot) >= BotAngleRules.FlankWant * 0.8f ? best : null;
    }

    /// <summary>The spread penalty of <paramref name="spot"/>: teammates (but <paramref name="except"/>) within <see cref="BotAngleRules.MateSpread"/> degrees round the enemy or on the spot.</summary>
    static float Spread(V3 enemy, V3 spot, IReadOnlyList<V3> mates, V3? except)
    {
        const float Deg = MathF.PI / 180f;
        if (BotBusyRules.YawTo(enemy, spot) is not { } spotAround) return 0f;
        float penalty = 0f;
        foreach (var m in mates)
        {
            if (except is { } x && Flat(m, x) < 1f) continue;
            if (BotBusyRules.YawTo(enemy, m) is { } mateAround)
            {
                float sep = MathF.Abs(BotBusyRules.Wrap(spotAround - mateAround)) / Deg;
                if (sep < BotAngleRules.MateSpread) penalty += (BotAngleRules.MateSpread - sep) / BotAngleRules.MateSpread * 1.5f;
            }
            if (Flat(spot, m) < BotAngleRules.MateClear) penalty += 1f;
        }
        return penalty;
    }

    static float Flat(V3 a, V3 b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}
