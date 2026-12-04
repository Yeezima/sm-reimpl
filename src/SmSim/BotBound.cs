namespace SmSim;

/// <summary>
/// One Classic PvP bot's bound cycle (owner 2026-12-01: "The cover partner lays down ranged fire from a distance or from cover. The mover goes to the next cover, flanks, or
/// sometimes charges; then they swap."; bot tactics plan M1; test script, **ours**, not the original AI). States:
/// <list type="bullet">
/// <item><b>Idle</b>: no engagement (the existing chase, roam and fight run);</item>
/// <item><b>Overwatch</b>: at a cover cell with a peek cycle, the fire cell for the profile's fire time and the hide cell for its hide time (each jittered by
/// <see cref="PeekJitter"/>), hiding early on a reload, an overheat or a hit;</item>
/// <item><b>Bound</b>: walking to the next cover cell <see cref="BoundMin"/> to <see cref="BoundMax"/> m on, firing at what it sees; it ends on arrival, after
/// <see cref="BoundTimeout"/> s, when the cell is seen by an enemy, when the bot must yield to a buddy that keeps moving, or when its walk gets stuck.</item>
/// </list>
/// A bound starts (<see cref="WantsBound"/>) only after the overwatch dwell (the profile's fire time, so a bot that arrives fires at least once) and then: the designated
/// mover once its buddy is observed set ("turn"); a solo mover ("solo"); a cover partner that must move up ("displace"); with both set for the profile's patience, the bot
/// later in the cover order ("deadlock"); a designated mover that waited the patience for a buddy that never stood still ("patience"). A profile with
/// <see cref="BotProfile.HoldWhileTarget"/> (the heavy bolters) never starts one while it has a target in sight (or, from M2, hears an approaching enemy). Seeded (the brain uses the player id),
/// so a run repeats for the same inputs (the client's <c>--bot-shadow</c> comparison).
/// </summary>
public sealed class BotBound(int seed)
{
    public enum State { Idle, Overwatch, Bound }

    /// <summary>A bound's length (m; plan 6 to 18 m) and its longest time (s; plan 8 s).</summary>
    public const float BoundMin = 6f, BoundMax = 18f;
    public const double BoundTimeout = 8;
    /// <summary>A peek phase lasts the profile's time times a uniform factor from 1 - this to 1 + this (ours).</summary>
    public const double PeekJitter = 0.25;
    /// <summary>A bound ends when the buddy (not this bot's turn) has kept moving this long (s; ours).</summary>
    public const double YieldAfter = 1.5;

    readonly Random _random = new(seed);
    double _since, _phaseUntil = double.NaN;

    public State Now { get; private set; } = State.Idle;
    /// <summary>Whether the overwatch peek is in its fire phase (at the fire cell); false in the hide phase and outside Overwatch.</summary>
    public bool Firing { get; private set; }
    /// <summary>Seconds in the current state at <paramref name="now"/>.</summary>
    public double InState(double now) => now - _since;
    /// <summary>Why the last bound started ("" before any).</summary>
    public string Started { get; private set; } = "";
    /// <summary>Why the last bound ended ("" before any).</summary>
    public string Ended { get; private set; } = "";

    public int Bounds { get; private set; }
    public int Arrivals { get; private set; }
    public int Timeouts { get; private set; }
    public int Seen { get; private set; }
    public int Yields { get; private set; }
    public int Stucks { get; private set; }
    public int Deadlocks { get; private set; }
    public int Displacements { get; private set; }
    public int Patiences { get; private set; }

    /// <summary>What the bot knows when it decides whether to bound.</summary>
    /// <param name="Role">Its pair role (<see cref="BotFireteam.Role.Solo"/> without a buddy).</param>
    /// <param name="DesignatedMover">It is the pair's designated mover (<see cref="BotFireteam.DesignatedMover"/>).</param>
    /// <param name="BuddySet">The buddy is observed set (<see cref="BotFireteam.SetSpeed"/> for <see cref="BotFireteam.SetTime"/> s).</param>
    /// <param name="BothSetFor">Seconds both partners have been set (0 when not).</param>
    /// <param name="LaterInOrder">It comes after its buddy in the cover order (the deadlock's tie-break both ends agree on).</param>
    /// <param name="Displace">The displacement rule holds (<see cref="BotFireteam.ShouldDisplace"/>; for a cover partner or a solo cover job).</param>
    /// <param name="SoloMover">Solo and its profile's job is not cover: it bounds alone.</param>
    /// <param name="Dwell">The least overwatch before a bound (s; the profile's fire time).</param>
    /// <param name="Patience">The profile's patience (s).</param>
    /// <param name="HoldWhileTarget">The profile's <see cref="BotProfile.HoldWhileTarget"/> (heavy bolters).</param>
    /// <param name="TargetInSight">The bot has a target in vision and range now.</param>
    /// <param name="HeardApproach">Hook for hearing (M2): it is aware of an approaching enemy by sound. Always false in M1.</param>
    public readonly record struct Facts(BotFireteam.Role Role, bool DesignatedMover, bool BuddySet, double BothSetFor, bool LaterInOrder, bool Displace, bool SoloMover, double Dwell, double Patience,
        bool HoldWhileTarget = false, bool TargetInSight = false, bool HeardApproach = false);

    double Jitter(double seconds) => seconds * (1.0 - PeekJitter + 2.0 * PeekJitter * _random.NextDouble());

    /// <summary>An engagement starts (from Idle): Overwatch, in the fire phase. Nothing in another state.</summary>
    public void Engage(double now)
    {
        if (Now != State.Idle) return;
        ToOverwatch(now);
    }

    /// <summary>The engagement ends (no enemy near, retreat, push, death): Idle.</summary>
    public void Disengage()
    {
        Now = State.Idle; Firing = false; _phaseUntil = double.NaN;
    }

    void ToOverwatch(double now)
    {
        Now = State.Overwatch; _since = now; Firing = true; _phaseUntil = double.NaN;
    }

    /// <summary>
    /// Overwatch: the peek cycle at <paramref name="now"/> with the profile's <paramref name="fire"/> and <paramref name="hide"/> seconds; <paramref name="hideEarly"/> (a reload,
    /// an overheat or a hit) ends a fire phase at once. Returns <see cref="Firing"/>.
    /// </summary>
    public bool Peek(double now, bool hideEarly, double fire, double hide)
    {
        if (Now != State.Overwatch) return false;
        if (double.IsNaN(_phaseUntil)) { Firing = true; _phaseUntil = now + Jitter(fire); }
        if (Firing && hideEarly) { Firing = false; _phaseUntil = now + Jitter(hide); return Firing; }
        if (now >= _phaseUntil)
        {
            Firing = !Firing;
            _phaseUntil = now + Jitter(Firing ? fire : hide);
        }
        return Firing;
    }

    /// <summary>Whether the bot should start a bound now (Overwatch only, after the dwell), with the reason in <paramref name="why"/>.</summary>
    public bool WantsBound(double now, in Facts f, out string why)
    {
        why = "";
        if (Now != State.Overwatch) return false;
        double held = now - _since;
        if (held < f.Dwell) return false;
        // Owner 2026-12-01 (heavy bolters): "they never move while they have a target in vision and range, or while they are aware of an approaching enemy by sound".
        if (f.HoldWhileTarget && (f.TargetInSight || f.HeardApproach)) return false;
        if (f.Role == BotFireteam.Role.Solo)
        {
            if (f.SoloMover) why = "solo";
            else if (f.Displace) why = "displace";
            return why != "";
        }
        if (f.Role is not (BotFireteam.Role.Cover or BotFireteam.Role.Mover)) return false;
        if (f.DesignatedMover && f.BuddySet) why = "turn";
        else if (!f.DesignatedMover && f.Displace) why = "displace";
        else if (f.BothSetFor >= f.Patience && f.LaterInOrder) why = "deadlock";
        else if (f.DesignatedMover && held >= f.Dwell + f.Patience) why = "patience";
        return why != "";
    }

    /// <summary>A bound starts (its cell was found) for the reason <paramref name="why"/> from <see cref="WantsBound"/>.</summary>
    public void StartBound(double now, string why)
    {
        Now = State.Bound; _since = now; Firing = false; _phaseUntil = double.NaN;
        Bounds++; Started = why;
        switch (why)
        {
            case "deadlock": Deadlocks++; break;
            case "displace": Displacements++; break;
            case "patience": Patiences++; break;
        }
    }

    /// <summary>
    /// A bound's tick: ends on <paramref name="arrived"/>, after <see cref="BoundTimeout"/> s, when the cell is <paramref name="cellSeen"/>, or on
    /// <paramref name="yieldToBuddy"/>, or when the walk got <paramref name="stuck"/> on the way (M1 fix pass; the caller forgets the cell) (back to Overwatch). Returns why it
    /// ended, or null while it goes on.
    /// </summary>
    public string? StepBound(double now, bool arrived, bool cellSeen, bool yieldToBuddy, bool stuck = false)
    {
        if (Now != State.Bound) return null;
        string? end = arrived ? "arrived" : stuck ? "stuck" : now - _since > BoundTimeout ? "timeout" : cellSeen ? "seen" : yieldToBuddy ? "yield" : null;
        if (end is null) return null;
        switch (end)
        {
            case "arrived": Arrivals++; break;
            case "stuck": Stucks++; break;
            case "timeout": Timeouts++; break;
            case "seen": Seen++; break;
            case "yield": Yields++; break;
        }
        Ended = end;
        ToOverwatch(now);
        return end;
    }
}
