using System;
using System.Runtime.CompilerServices;
using SmContent;
using SmNet;
using SmSim;

namespace SmClient;

/// <summary>
/// Strafe start and stop (batch strafe-legs-1206 milestone L2; ours, presentation only; every profile and mode, the own marine, remote players and bots). The networked view decides what
/// is a strafe start or stop (<see cref="StrafeEdges.IsStrafe"/>: 30 to 150 degrees off forward) and hands it to the viewer (CharacterViewer.StrafeEdges.cs):
/// <list type="bullet">
/// <item>A start from standing (the relaxed or ready run's blend entered while the target stance is not a gait, its damped speed near zero): with <c>--strafe-start-foot</c> the gait starts on the strafe side's foot
/// (<see cref="StrafeEdges.StartPhase"/>), the leg correction is per layer for <see cref="StrafeEdges.StartWindowSeconds"/>, and the ready run takes the graph's walk-on-the-spot band until its
/// damped speed reaches the walk band (<see cref="StrafeWosUntilSpeed"/>; the relaxed run always had it).</item>
/// <item>A stop whose last heading was a strafe: the stop settle's steps go around the other boot (<see cref="CharacterViewer.StopSettleRequest.Strafe"/>).</item>
/// <item><c>--original-strafe-fade</c>: the graph's idle-to-run blend at the start (<see cref="CharacterViewer.OriginalStartBlend"/>) and no stop settle (the boots slide in the graphs'
/// run-to-idle blend, as in the original).</item>
/// </list>
/// Forward and backward starts and stops, sprints, turns, reversals and steady running are untouched. <c>--old-strafe-legs</c> restores all of it.
/// </summary>
public partial class NetworkView
{
    /// <summary>The ready run's walk-on-the-spot band of a strafe start gives way to the usual ready blend at this damped speed (m/s): the graph's walk band, where the band's weight is 0 and both blends pose alike.</summary>
    const float StrafeWosUntilSpeed = 2.0f;

    /// <summary>A start counts as from standing while the damped speed it starts from is below this (m/s; ours): above it the marine was already moving (a posture change, a landing).</summary>
    const float StrafeStartFromSpeed = 0.5f;

    sealed class StrafeEdgeTrack
    {
        public float Right, Forward;   // the last heading the marine moved at (body frame, m/s), for its stop
        public bool Wos;               // the ready run's walk-on-the-spot band holds (a strafe start's first steps)
    }

    readonly ConditionalWeakTable<LocoTrack, StrafeEdgeTrack> _strafeEdges = new();

    /// <summary>Test aid counters: strafe starts begun (own and others), strafe stops handed to the viewer.</summary>
    public static int StrafeStartsBegun, StrafeStopsBegun;

    StrafeEdgeTrack StrafeEdgeOf(LocoTrack t) => _strafeEdges.GetValue(t, _ => new StrafeEdgeTrack());

    bool StrafeWosOf(LocoTrack t) => !CharacterViewer.NoStrafeStart && StrafeEdgeOf(t).Wos;

    /// <summary>
    /// Before the relaxed or ready run's blend is posed: when this frame begins a strafe start from standing, tells the viewer (start legs, start foot) and returns the start's fade (the original's
    /// under <c>--original-strafe-fade</c>); else <paramref name="fadeSeconds"/> unchanged.
    /// </summary>
    float StrafeStartBegin(CharacterViewer character, PlayerState s, LocoTrack t, bool ready, float fadeSeconds)
    {
        if (CharacterViewer.OldStrafeLegs) return fadeSeconds;
        bool inGait = character.StanceKey?.StartsWith("gait:", StringComparison.Ordinal) == true;
        if (inGait) return fadeSeconds;
        double since = double.IsFinite(t.GaitAt) ? _connectedFor - t.GaitAt : double.PositiveInfinity;
        bool fromStand = since > VelocityDamper.GapSeconds || t.Damper.Value.Length() < StrafeStartFromSpeed;
        if (!fromStand) return fadeSeconds;
        if (CharacterViewer.OriginalStrafeFade) fadeSeconds = CharacterViewer.OriginalStartBlend;   // every start from standing: the graphs' 'Idle To Nav'
        var se = StrafeEdgeOf(t);
        se.Wos = false;
        float fx = -MathF.Sin(s.Yaw), fy = MathF.Cos(s.Yaw);
        float right = s.Velocity.X * fy - s.Velocity.Y * fx, forward = s.Velocity.X * fx + s.Velocity.Y * fy;
        if (CharacterViewer.NoStrafeStart || !StrafeEdges.IsStrafe(right, forward)) return fadeSeconds;
        StrafeStartsBegun++;
        character.StrafeStartFor(StrafeEdges.StartWindowSeconds);
        if (!CharacterViewer.OriginalStrafeFade) character.SeedStrafePhase(StrafeEdges.StartPhase(right));
        se.Wos = ready;
        return fadeSeconds;
    }

    /// <summary>After the blend is posed (<paramref name="placed"/>: it showed): drops a seed nothing took and ends the ready walk-on-the-spot band at the walk band or when the marine stands.</summary>
    void StrafeStartEnd(CharacterViewer character, LocoTrack t, bool placed)
    {
        if (CharacterViewer.OldStrafeLegs) return;
        character.ClearStrafeSeed();
        var se = StrafeEdgeOf(t);
        if (se.Wos && (!placed || t.Damper.Value.Length() >= StrafeWosUntilSpeed)) se.Wos = false;
    }

    /// <summary>Each stop-settle step (<see cref="StopSettleStep"/>): keeps the heading the marine last moved at (body frame), for the strafe flag of its stop.</summary>
    void StrafeHeadingNote(PlayerState s, LocoTrack t, System.Numerics.Vector2 v)
    {
        float fx = -MathF.Sin(s.Yaw), fy = MathF.Cos(s.Yaw);
        float right = v.X * fy - v.Y * fx, forward = v.X * fx + v.Y * fy;
        if (MathF.Sqrt(right * right + forward * forward) < StrafeStartFromSpeed) return;
        var se = StrafeEdgeOf(t);
        se.Right = right; se.Forward = forward;
    }

    /// <summary>Whether the stop beginning now ends a strafe (its last heading; <see cref="StrafeEdges.IsStrafe"/>).</summary>
    bool StrafeStopNow(LocoTrack t)
    {
        if (CharacterViewer.NoStrafeStop) return false;
        var se = StrafeEdgeOf(t);
        bool strafe = StrafeEdges.IsStrafe(se.Right, se.Forward);
        if (strafe) StrafeStopsBegun++;
        return strafe;
    }
}
