namespace SmNet;

/// <summary>
/// feel/flight-camera (player feel batch items 3 + 4, 2026-11-30; client presentation, ours): one steady clock value per client frame for the own marine's drawing and the
/// client's tick schedule.
/// <para>
/// Before: every draw read the live wall clock, which jitters against the frame delta (about ±8 ms locally, ±20 ms on a loaded machine), so the drawn fraction between two
/// predicted ticks advanced unevenly and was clamped at 1 when a due tick had not run yet: the drawn marine stalled and leapt (worst at flight speed). Now the value advances by
/// the frame's delta and is slewed gently toward the real client clock: the correction per step is proportional to the error (time constant <see cref="Smoothing"/>) and never
/// more than <see cref="MaxSlew"/> of the advance, and the value never strays more than <see cref="MaxOffsetSeconds"/> from the real clock. An error beyond
/// <see cref="SnapSeconds"/> (a stall, a first frame) is taken at once. The value never runs backwards. Modelled on <see cref="RenderClock"/>.
/// </para>
/// Engine-free; the simulation and the protocol never use it (tick numbers, inputs and sim steps are unchanged; only the moment a tick runs follows this clock).
/// Tested in <c>FrameClockTests</c>; <c>--old-draw-clock</c> (<see cref="ClientOptions.SteadyDrawClock"/> false) restores the wall clock.
/// </summary>
public sealed class FrameClock
{
    /// <summary>Ours: seconds, the time constant of the pull toward the real clock.</summary>
    public const double Smoothing = 0.5;
    /// <summary>Ours: the largest correction as a fraction of the advance in one step (the value runs at 0.98 to 1.02 of the frame delta).</summary>
    public const double MaxSlew = 0.02;
    /// <summary>Ours: seconds; the value is never further than this from the real clock.</summary>
    public const double MaxOffsetSeconds = 0.025;
    /// <summary>Ours: seconds; an error beyond this is not slewed but taken at once (= <see cref="GameClient.StallGap"/>).</summary>
    public const double SnapSeconds = 0.1;

    /// <summary>The clock value (seconds on the real clock's timeline), meaningful once <see cref="Started"/>.</summary>
    public double Value { get; private set; }
    public bool Started { get; private set; }
    /// <summary>The real clock minus the value after the last step (seconds; diagnostics).</summary>
    public double Error { get; private set; }

    /// <summary>Forgets the value; the next step takes the real clock.</summary>
    public void Reset() { Started = false; Value = 0; Error = 0; }

    /// <summary>
    /// One frame: advances by <paramref name="delta"/> seconds toward the real clock <paramref name="real"/> (seconds) and returns the new value. Not started, an error beyond
    /// <see cref="SnapSeconds"/>, or a delta that is negative or not finite: the real clock itself.
    /// </summary>
    public double Step(double real, double delta)
    {
        if (!double.IsFinite(real)) return Value;
        if (!Started || !double.IsFinite(delta) || delta < 0 || !double.IsFinite(Value) || Math.Abs(real - Value) > SnapSeconds)
        {
            Value = real; Started = true; Error = 0;
            return Value;
        }
        double previous = Value;
        double advance = delta;
        double error = real - (Value + advance);
        double correction = Math.Clamp(error * (1.0 - Math.Exp(-delta / Smoothing)), -MaxSlew * advance, MaxSlew * advance);
        double value = Value + advance + correction;
        value = Math.Max(value, real - MaxOffsetSeconds);
        if (value > real + MaxOffsetSeconds) value = Math.Max(previous, real + MaxOffsetSeconds);
        Value = value;
        Error = real - Value;
        return Value;
    }
}
