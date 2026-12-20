using SmSim;

namespace SmNet;

/// <summary>What a Seize Ground sound step asks the client to post.</summary>
public enum SeizeSoundKind
{
    /// <summary><c>play_mp_point_being_captured</c> (a 36 ms click; one post per tick).</summary>
    CaptureTick,
    /// <summary><c>stop_mp_point_being_captured</c> (the bank's matching stop event).</summary>
    CaptureStop,
    /// <summary><c>Play_Objective_Complete</c>: a point passed to the local player's side.</summary>
    ObjectiveComplete,
    /// <summary><c>Play_MP_Points_Total</c> (an 88 ms low-passed tick at -20 dB): the local side's score rose.</summary>
    ScoreTick,
}

/// <summary>One sound to post (the <paramref name="Point"/> it concerns, or -1).</summary>
public readonly record struct SeizeSoundEvent(SeizeSoundKind Kind, int Point);

/// <summary>
/// The Seize Ground sounds the original's scripts post (fidelity gap 9; client side, nothing on the wire). The events are the data's
/// (<c>In_Game_Default</c>): <see cref="CaptureTickEvent"/> and its stop, <see cref="ObjectiveCompleteEvent"/> (the lua's
/// <c>Sound_PlayObjectiveCompleteNoise</c>), <see cref="PointsTotalEvent"/> (posted by the HUD movie for the XP tally). **When they are posted is not in the data**
/// (the scripts are compiled; only their constant pools are read): the capture sound is a 36 ms click, so it is read as a tick, posted once per
/// <see cref="TickInterval"/> while a point the local player stands on is moving or contested (**ours**; contested since capture-feedback-1220); the objective noise plays when a point becomes the local side's
/// (**interpretation**); the points-total tick, which has no XP tally to belong to, plays when the local side's score rises (**ours**, at most every
/// <see cref="ScoreTickSpacing"/> s). Pure: it keeps the last points seen and returns the posts.
/// </summary>
public sealed class SeizeSounds
{
    public const string CaptureTickEvent = "play_mp_point_being_captured", CaptureStopEvent = "stop_mp_point_being_captured",
        ObjectiveCompleteEvent = "Play_Objective_Complete", PointsTotalEvent = "Play_MP_Points_Total";

    /// <summary>Seconds between capture ticks while a point is moving (ours).</summary>
    public const double TickInterval = 1.0;
    /// <summary>Least seconds between two score ticks (ours).</summary>
    public const double ScoreTickSpacing = 1.0;
    /// <summary>A point's progress counts as moving for this long after it last changed (s; snapshots carry it in 1/255 steps, a 20 s capture steps about every 80 ms).</summary>
    public const double MovingHold = 0.4;
    /// <summary>Margin over one 1/255 progress step in <see cref="MovingHoldFor"/> (s; snapshot timing jitter; ours, capture-feedback-1220 review-1 F3).</summary>
    public const double MovingHoldMargin = 0.15;

    /// <summary>
    /// The moving hold for a layout's capture and neutralise times (s): <see cref="MovingHold"/>, or one 1/255 progress step of the longer time plus <see cref="MovingHoldMargin"/> when that is longer
    /// (capture-feedback-1220 review-1 F3: the host rules allow up to 120 s, a step every 0.47 s, so the fixed 0.4 s hold stopped and restarted the tick between steps). Bad times: the default.
    /// </summary>
    public static double MovingHoldFor(float captureTime, float neutraliseTime)
    {
        float longest = MathF.Max(float.IsFinite(captureTime) ? captureTime : 0f, float.IsFinite(neutraliseTime) ? neutraliseTime : 0f);
        return Math.Max(MovingHold, longest / 255.0 + MovingHoldMargin);
    }

    /// <summary>
    /// The point the capture tick and the capture bar read (capture-feedback-1220 review-1 F1): <paramref name="inside"/> while the match is <see cref="MatchState.Playing"/>, else -1. The sim stops stepping
    /// the points when a match ends, so a point contested on the last playing tick stays flagged Contested over the end screens until the restart; the client ignores it there.
    /// </summary>
    public static int OnPointWhilePlaying(int inside, MatchState state) => state == MatchState.Playing ? inside : -1;
    const float Epsilon = 1e-4f;

    readonly List<SeizeSoundEvent> _events = new();
    ControlPointView[] _prev = [];
    double[] _changedAt = [];
    int _tickPoint = -1;
    double _nextTick;
    int _prevScore = -1;
    double _lastScoreTick = double.NegativeInfinity;

    /// <summary>
    /// Whether a post plays its first pick only (BR-03). The three Play events are endless trigger-rate containers in the data (they tick until their Stop event: the tally's
    /// <c>Stop_MP_Points_Total</c> is never posted here, and every capture tick would add another chain beside the earlier ones), so posting them as they are stacked a growing
    /// hum. The client drops the container's continuation for these posts; one post, one sound. Stops are not posts of sound.
    /// </summary>
    public static bool SingleShot(SeizeSoundKind kind) => kind != SeizeSoundKind.CaptureStop;

    /// <summary>
    /// Whether the client plays a post of <paramref name="kind"/> (capture-feedback-1220): the capture tick when <paramref name="captureTick"/> (on by default in Classic since 2026-12-20,
    /// owner card "Yes, contested too"; <c>--no-capture-tick</c> turns it off), the score tick only when <paramref name="scoreTicks"/> (<c>--sound-seize-ticks</c>; off since the sound hunt of
    /// 2026-10-31); the stop and the objective noise always.
    /// </summary>
    public static bool Plays(SeizeSoundKind kind, bool captureTick, bool scoreTicks) => kind switch
    {
        SeizeSoundKind.CaptureTick => captureTick,
        SeizeSoundKind.ScoreTick => scoreTicks,
        _ => true,
    };

    /// <summary>
    /// The capture tick's switch on the client: on by default in Classic PvP (<paramref name="classic"/>), off with <paramref name="noCaptureTick"/> (<c>--no-capture-tick</c>), and on whatever
    /// else with <paramref name="seizeTicks"/> (<c>--sound-seize-ticks</c>, the older restore switch for both ticks).
    /// </summary>
    public static bool CaptureTickOn(bool classic, bool noCaptureTick, bool seizeTicks) => seizeTicks || (classic && !noCaptureTick);

    /// <summary>The event name of a post kind.</summary>
    public static string EventOf(SeizeSoundKind kind) => kind switch
    {
        SeizeSoundKind.CaptureTick => CaptureTickEvent,
        SeizeSoundKind.CaptureStop => CaptureStopEvent,
        SeizeSoundKind.ObjectiveComplete => ObjectiveCompleteEvent,
        _ => PointsTotalEvent,
    };

    /// <summary>
    /// One step. <paramref name="insidePoint"/>: the index of the point the local living player stands on (-1: none), <paramref name="own"/> the local side,
    /// <paramref name="ownScore"/> its score, <paramref name="now"/> seconds, <paramref name="movingHold"/> the hold after a progress change (<see cref="MovingHoldFor"/>). The first call and a change of the point count only note the state. The returned list is a buffer
    /// the next call clears (no allocation per frame): read it before stepping again.
    /// </summary>
    public IReadOnlyList<SeizeSoundEvent> Step(IReadOnlyList<ControlPointView> points, int insidePoint, Team own, int ownScore, double now, double movingHold = MovingHold)
    {
        var events = _events;
        events.Clear();
        if (_prev.Length != points.Count)
        {
            _prev = points.ToArray();
            _changedAt = new double[points.Count];
            Array.Fill(_changedAt, double.NegativeInfinity);
            _prevScore = ownScore;
            if (_tickPoint >= 0) events.Add(new SeizeSoundEvent(SeizeSoundKind.CaptureStop, _tickPoint));
            _tickPoint = -1;
            return events;
        }
        bool completedHere = false;
        for (int i = 0; i < points.Count; i++)
        {
            var (was, cur) = (_prev[i], points[i]);
            if (MathF.Abs(was.Progress - cur.Progress) > Epsilon || was.Side != cur.Side || was.Owner != cur.Owner) _changedAt[i] = now;
            if (was.Owner != cur.Owner)
            {
                if (own != Team.None && cur.Owner == own) events.Add(new SeizeSoundEvent(SeizeSoundKind.ObjectiveComplete, i));
                if (i == insidePoint) completedHere = true;
            }
        }
        // The tick: the point the player stands on moves (not just completed); capture-feedback-1220 (owner 2026-12-20, card "Yes, contested too"): or it is contested, frozen or not.
        // An owned point at full hold is idle even within the hold after its last change (live check 2026-12-20: the frame after a capture completed ticked once more).
        bool on = insidePoint >= 0 && insidePoint < points.Count && !completedHere;
        int moving = on && (points[insidePoint].Contested || (now - _changedAt[insidePoint] <= movingHold && points[insidePoint].Side != Team.None
                     && !(points[insidePoint].Owner != Team.None && points[insidePoint].Progress >= 1f - Epsilon))) ? insidePoint : -1;
        if (moving < 0)
        {
            if (_tickPoint >= 0) events.Add(new SeizeSoundEvent(SeizeSoundKind.CaptureStop, _tickPoint));
            _tickPoint = -1;
        }
        else if (moving != _tickPoint || now >= _nextTick)
        {
            if (_tickPoint >= 0 && moving != _tickPoint) events.Add(new SeizeSoundEvent(SeizeSoundKind.CaptureStop, _tickPoint));
            events.Add(new SeizeSoundEvent(SeizeSoundKind.CaptureTick, moving));
            _tickPoint = moving;
            _nextTick = now + TickInterval;
        }
        if (_prevScore >= 0 && ownScore > _prevScore && now - _lastScoreTick >= ScoreTickSpacing)
        {
            events.Add(new SeizeSoundEvent(SeizeSoundKind.ScoreTick, -1));
            _lastScoreTick = now;
        }
        _prevScore = ownScore;
        for (int i = 0; i < points.Count; i++) _prev[i] = points[i];
        return events;
    }

    /// <summary>Forgets everything (a new match, a lost connection): the next step only notes the state.</summary>
    public void Reset()
    {
        _prev = [];
        _tickPoint = -1;
        _prevScore = -1;
    }
}
