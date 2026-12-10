using System;
using System.Collections.Generic;
using System.Linq;
using N2 = System.Numerics.Vector2;
using V3 = System.Numerics.Vector3;

namespace SmBots;

/// <summary>
/// Classic bots always busy (bot-busy-1210, owner 2026-12-10, agent-coordination <c>decisions/2026-12-10-owner-cards-lead53.md</c> item 4; test script, **ours**, not the original AI, which
/// had no bots): "no bot ever stands dead still or stares at nothing"; A/D strafes keep facing one direction (the target, or the threat direction when there is none), no turning in circles;
/// a capper strafes inside its point facing the likely enemy approach; the cover pauses and peeks become movement; a heavy bolter that braces stays braced at least 5 s. The engine-free
/// rules (every value ours, an estimate, except the owner's 5 s); the brain's glue is ClassicBotBrain.Busy.cs. Restore switch <c>--bot-old-busy</c> and the per-part switches there.
/// </summary>
public static class BotBusyRules
{
    /// <summary>Seconds a still input may stand before the busy layer strafes it (ours: a walk's turn at its goal or a path's re-plan, not a stand).</summary>
    public const double Grace = 0.25;
    /// <summary>Metres either side of the anchor the busy strafe turns back at (ours; the fight's A/D swing uses 1.5 m too).</summary>
    public const float Half = 1.5f;
    /// <summary>Half width (m) of a retreating bot's strafe in its cover (ours: small, so it stays behind the cover it found).</summary>
    public const float RetreatHalf = 0.6f;
    /// <summary>Stick magnitude of the busy strafe (ours: a walk, not a run; the still guard's shuffle uses 0.7).</summary>
    public const float Speed = 0.7f;
    /// <summary>Metres off the strafe line before a W/S nudge brings the bot back onto it (ours; as the fight's swing).</summary>
    public const float Line = 0.3f;
    /// <summary>Metres from the anchor after which the strafe takes a new anchor where the bot stands (ours: something pushed it away).</summary>
    public const float Respot = 3f;
    /// <summary>Seconds without a busy strafe tick after which the next one takes a new anchor (ours).</summary>
    public const double Gap = 0.5;
    /// <summary>Degrees the threat direction must move before the held facing follows it at once (ours: smaller changes wait <see cref="FaceSettle"/> s).</summary>
    public const float FaceJump = 30f;
    /// <summary>Seconds a held facing keeps a smaller change (above <see cref="FaceSmall"/> degrees) waiting (ours).</summary>
    public const double FaceSettle = 3.0;
    /// <summary>Degrees below which a change of the threat direction never moves the held facing (ours).</summary>
    public const float FaceSmall = 8f;
    /// <summary>Seconds a heavy bolter stays braced at least once it braces (owner 2026-12-10: "at least 5 s").</summary>
    public const double BraceMin = 5.0;
    /// <summary>Share of the idle patrol legs that go to a point anywhere on the map instead of round the centre (ours; owner: "patrols cover the map, not only near the centre").</summary>
    public const double WidePatrolShare = 0.35;
    /// <summary>Fraction of the way from the cover spot to its peek cell the strafe-peek goes out to between the planned peeks (ours; a planned peek goes all the way).</summary>
    public const float PeekHalfWay = 0.5f;
    /// <summary>Metres from a strafe-peek end at which it turns back (ours).</summary>
    public const float PeekTurn = 0.35f;
    /// <summary>A new enemy takes over from the target fought last only when it is nearer than this share of that target's distance (ours).</summary>
    public const float TargetSwitch = 0.6f;
    /// <summary>Metres the walk-ahead check looks to the side before a strafe step (as the fight's <c>BotStrafeCheck</c>).</summary>
    public const float Check = 1.5f;
    /// <summary>Metres of the shorter side check used when both sides fail the <see cref="Check"/> (ours: a narrow cover or cell still gets a short strafe).</summary>
    public const float ShortCheck = 0.6f;
    /// <summary>Seconds a supply run presses interact on a drop in reach before it gives that drop up (ours: the world collects on the first press edge, so a drop still there is refused).</summary>
    public const double PickupGiveUp = 2.0;

    /// <summary>Metres (flat) from the bot within which a map-wide patrol point is not taken (ours: a leg goes somewhere).</summary>
    public const float WideMinLeg = 15f;

    /// <summary>
    /// The map-wide patrol points (ours): roam points, lanes, the middle of each route and the capture points, without those in the enemy's no-loiter zone (<paramref name="noLoiter"/>) or within
    /// <see cref="WideMinLeg"/> m of the bot.
    /// </summary>
    public static List<V3> WidePatrolPoints(IEnumerable<V3> roam, IEnumerable<V3> lanes, IEnumerable<IReadOnlyList<V3>> routes, IEnumerable<V3> capturePoints, V3 me, Func<V3, bool> noLoiter)
    {
        var points = new List<V3>(roam);
        points.AddRange(lanes);
        foreach (var r in routes) if (r.Count > 2) points.Add(r[r.Count / 2]);
        points.AddRange(capturePoints);
        points.RemoveAll(p => noLoiter(p) || FlatOf(p, me) < WideMinLeg);
        return points;
    }

    /// <summary>The patrol points of a bot without a plan (ours): capture points, spawns and the centre, without those within the no-loiter radius of the enemy's side (<paramref name="enemySide"/>).</summary>
    public static List<V3> FallbackPoints(IEnumerable<V3> capturePoints, IEnumerable<V3> spawns, V3? centre, V3? enemySide)
    {
        var points = new List<V3>(capturePoints);
        points.AddRange(spawns);
        if (centre is { } c) points.Add(c);
        if (enemySide is { } e) points.RemoveAll(p => FlatOf(p, e) < SmSim.BotMapPlan.NoLoiterRadius);
        return points;
    }

    /// <summary>
    /// The next patrol point of a bot without a plan: a seeded first point, then a seeded stride of 1 to 3 made co-prime with the count, so the walk visits every point before it repeats
    /// (round 2, review F3: a stride of 3 over 6 points visited only two of them).
    /// </summary>
    public static int NextFallback(int previous, int seed, int count)
    {
        if (count <= 0) return -1;
        seed = Math.Abs(seed);
        if (previous < 0 || previous >= count) return seed * 7 % count;
        int stride = 1 + seed % 3;
        while (count > 1 && Gcd(stride, count) != 1) stride++;
        return (previous + stride) % count;
    }

    static int Gcd(int a, int b) { while (b != 0) (a, b) = (b, a % b); return a; }
    static float FlatOf(V3 a, V3 b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>An angle wrapped into -pi..pi.</summary>
    public static float Wrap(float a)
    {
        a %= MathF.Tau;
        if (a > MathF.PI) a -= MathF.Tau;
        else if (a < -MathF.PI) a += MathF.Tau;
        return a;
    }

    /// <summary>The yaw that looks from <paramref name="from"/> toward <paramref name="to"/> (direction (-sin yaw, cos yaw)); null when they are on top of each other.</summary>
    public static float? YawTo(V3 from, V3 to)
    {
        float dx = to.X - from.X, dy = to.Y - from.Y;
        return dx * dx + dy * dy < 1e-4f ? null : MathF.Atan2(-dx, dy);
    }
}

/// <summary>
/// The held facing of a busy strafe (ours): the facing follows the wanted threat direction only when it moved more than <see cref="BotBusyRules.FaceJump"/> degrees, or more than
/// <see cref="BotBusyRules.FaceSmall"/> degrees for <see cref="BotBusyRules.FaceSettle"/> s, so the strafe line does not turn with every small change (the circles).
/// </summary>
public sealed class BotHeldFacing
{
    bool _has;
    float _yaw;
    double _offSince = double.NaN;

    /// <summary>The facing held now (radians).</summary>
    public float Yaw => _yaw;

    public void Reset() { _has = false; _offSince = double.NaN; }

    /// <summary>One tick at <paramref name="now"/> with the wanted yaw: the facing to use.</summary>
    public float Step(double now, float want)
    {
        if (!_has) { _has = true; _yaw = want; _offSince = double.NaN; return _yaw; }
        float off = MathF.Abs(BotBusyRules.Wrap(want - _yaw)) * 180f / MathF.PI;
        if (off > BotBusyRules.FaceJump) { _yaw = want; _offSince = double.NaN; }
        else if (off > BotBusyRules.FaceSmall)
        {
            if (double.IsNaN(_offSince)) _offSince = now;
            else if (now - _offSince >= BotBusyRules.FaceSettle) { _yaw = want; _offSince = double.NaN; }
        }
        else _offSince = double.NaN;
        return _yaw;
    }
}

/// <summary>
/// The busy strafe (ours): A/D along a line through an anchor, perpendicular to a held facing, turning back <paramref name="half"/> m either side of the anchor or where the side is not
/// walkable or leaves the allowed area; a W/S nudge brings the bot back onto the line when it is more than <see cref="BotBusyRules.Line"/> m off. The view stays on the facing, so the
/// strafe never turns the bot (the brain sends the facing as the input's yaw).
/// </summary>
public sealed class BotBusyLine
{
    V3 _anchor;
    int _side;
    bool _has;
    double _seen = double.NegativeInfinity;
    readonly int _firstSide;

    public BotBusyLine(int seed) { _firstSide = (seed & 1) == 0 ? 1 : -1; }

    /// <summary>The anchor and side now (test read; side -1 left, 1 right, 0 none yet).</summary>
    public (V3 Anchor, int Side) State => (_anchor, _has ? _side : 0);

    /// <summary>Forgets the anchor (the next step takes the bot's position).</summary>
    public void Reset() => _has = false;

    /// <summary>Sets the anchor (a capper's stand inside its point, a cover spot).</summary>
    public void Anchor(V3 at, double now)
    {
        if (!_has || V3.DistanceSquared(at, _anchor) > 0.01f) { _anchor = at; _side = _has ? _side : _firstSide; _has = true; }
        _seen = now;
    }

    /// <summary>
    /// One tick at <paramref name="now"/>: the stick (MoveX right, MoveY forward) for a bot at <paramref name="me"/> whose view is <paramref name="faceYaw"/>. <paramref name="walkable"/>
    /// (world offset from the bot): whether the ground that way is walkable (null: always); <paramref name="keep"/> (a world point): whether the bot may go there (a capture area).
    /// </summary>
    public (float MoveX, float MoveY) Step(double now, V3 me, float faceYaw, float half, Func<N2, bool>? walkable = null, Func<V3, bool>? keep = null, float speed = BotBusyRules.Speed)
    {
        if (!_has || now - _seen > BotBusyRules.Gap || Flat(me, _anchor) > BotBusyRules.Respot || MathF.Abs(me.Z - _anchor.Z) > 2f)
        {
            if (!_has) _side = _firstSide;
            _anchor = me; _has = true;
        }
        _seen = now;
        var ahead = new N2(-MathF.Sin(faceYaw), MathF.Cos(faceYaw));
        var right = new N2(ahead.Y, -ahead.X);
        float ox = me.X - _anchor.X, oy = me.Y - _anchor.Y;
        float lateral = ox * right.X + oy * right.Y, along = ox * ahead.X + oy * ahead.Y;
        float forward = MathF.Abs(along) > BotBusyRules.Line ? Math.Clamp(-along, -1f, 1f) * 0.6f : 0f;
        if (lateral * _side >= half) _side = -_side;
        if (!Open(me, right * _side, walkable, keep, BotBusyRules.Check))
        {
            if (lateral * -_side < half && Open(me, right * -_side, walkable, keep, BotBusyRules.Check)) _side = -_side;
            // Both sides fail the full check (a narrow cover or cell): a shorter strafe on the same line, else a W/S rock along the facing; the view never turns.
            else if (Open(me, right * _side, walkable, keep, BotBusyRules.ShortCheck)) { }
            else if (Open(me, right * -_side, walkable, keep, BotBusyRules.ShortCheck)) _side = -_side;
            else
            {
                if (along * _side >= MathF.Min(half, BotBusyRules.ShortCheck)) _side = -_side;
                if (!Open(me, ahead * _side, walkable, keep, BotBusyRules.ShortCheck))
                {
                    if (!Open(me, ahead * -_side, walkable, keep, BotBusyRules.ShortCheck)) return (0f, 0f);
                    _side = -_side;
                }
                return (0f, _side * speed);
            }
        }
        return (_side * speed, forward);
    }

    static bool Open(V3 me, N2 dir, Func<N2, bool>? walkable, Func<V3, bool>? keep, float check) =>
        (walkable is null || walkable(dir * check)) && (keep is null || keep(new V3(me.X + dir.X * 0.75f, me.Y + dir.Y * 0.75f, me.Z)));

    static float Flat(V3 a, V3 b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}

/// <summary>
/// Start areas for a map without both (ours; bot-busy-1210): the bot plan (lanes, centre holds, roam points, cover spots) needs one start per side. A side's own start area is used when the
/// map has it; otherwise the spawns are split into the two clusters farthest apart (two-means on the ground plane, seeded by the farthest pair), the bot's own side being the cluster
/// nearer <c>ownHint</c> (where it spawned) or the given own start.
/// </summary>
public static class BotStartAreas
{
    /// <summary>The own and enemy start for a map: <paramref name="own"/>/<paramref name="theirs"/> when given, else derived from <paramref name="spawns"/>; null with fewer than two spawns to split.</summary>
    public static (V3 Own, V3 Theirs)? Derive(IReadOnlyList<V3> spawns, V3? own, V3? theirs, V3? ownHint)
    {
        if (own is { } o && theirs is { } t) return (o, t);
        if (spawns.Count < 2) return null;
        // The farthest pair seeds the two clusters.
        int a = 0, b = 1;
        float best = -1f;
        for (int i = 0; i < spawns.Count; i++)
            for (int j = i + 1; j < spawns.Count; j++)
                if (Flat2(spawns[i], spawns[j]) is var d && d > best) { best = d; a = i; b = j; }
        if (best < 1f) return null;
        V3 ca = spawns[a], cb = spawns[b];
        for (int round = 0; round < 8; round++)
        {
            V3 sa = default, sb = default; int na = 0, nb = 0;
            foreach (var s in spawns)
                if (Flat2(s, ca) <= Flat2(s, cb)) { sa += s; na++; } else { sb += s; nb++; }
            if (na == 0 || nb == 0) break;
            ca = sa / na; cb = sb / nb;
        }
        // Which cluster is the bot's: the given start of one side, else the one nearer where it spawned, else the first.
        V3? hint = own ?? ownHint;
        if (theirs is { } th) return Flat2(ca, th) <= Flat2(cb, th) ? (cb, th) : (ca, th);
        if (hint is { } h && Flat2(cb, h) < Flat2(ca, h)) (ca, cb) = (cb, ca);
        return (own ?? ca, cb);
    }

    static float Flat2(V3 a, V3 b) => (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y);
}
