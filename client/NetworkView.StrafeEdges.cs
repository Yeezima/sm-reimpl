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
/// <item>A start from standing (the relaxed or ready run's blend entered while the target stance is not a gait and the body stood planted last frame or this one; <see cref="StrafeEdges.FromStanding"/>): with <c>--strafe-start-foot</c> the gait starts on the strafe side's foot
/// (<see cref="StrafeEdges.StartPhase"/>), the leg correction is per layer for <see cref="StrafeEdges.StartWindowSeconds"/>, and the ready run takes the graph's walk-on-the-spot band until its
/// damped speed reaches the walk band (<see cref="StrafeWosUntilSpeed"/>; the relaxed run always had it).</item>
/// <item>A stop whose last heading was a strafe: the stop settle's steps go around the other boot (<see cref="CharacterViewer.StopSettleRequest.Strafe"/>).</item>
/// <item>The original fade, on by default since leg-fade-default-1210 (owner 2026-12-10; <see cref="CharacterViewer.OriginalStrafeFade"/>): the graph's idle-to-run blend at the start
/// (<see cref="CharacterViewer.OriginalStartBlend"/>) and no stop settle (the boots slide in the graphs' run-to-idle blend, as in the original). <c>--our-strafe-fade</c> restores the stop steps.</item>
/// </list>
/// The strafe items leave forward and backward starts and stops, sprints, turns, reversals and steady running untouched; the default original fade covers every start from standing and every stop.
/// <c>--old-strafe-legs</c> restores all of it.
/// </summary>
public partial class NetworkView
{
    /// <summary>The ready run's walk-on-the-spot band of a strafe start gives way to the usual ready blend at this damped speed (m/s): the graph's walk band, where the band's weight is 0 and both blends pose alike.</summary>
    const float StrafeWosUntilSpeed = 2.0f;

    /// <summary>A quick return to the gait (within <see cref="VelocityDamper.GapSeconds"/> of its last frame) counts as a start from standing while the damped speed is below this (m/s; ours).
    /// After a longer gap only the standing flags count (<see cref="StrafeEdges.FromStanding"/>; review M3): a roll, jump, melee or sprint exit is not a start.</summary>
    const float StrafeStartFromSpeed = 0.5f;

    sealed class StrafeEdgeTrack
    {
        public float Right, Forward;   // the last heading the marine moved at (body frame, m/s), for its stop
        public bool Wos;               // the ready run's walk-on-the-spot band holds (a strafe start's first steps)
        public double WosUntil;        // review M7: the band ends with the start window at the latest
    }

    readonly ConditionalWeakTable<LocoTrack, StrafeEdgeTrack> _strafeEdges = new();

    /// <summary>Test aid counters: strafe starts begun (own and others), strafe stops handed to the viewer.</summary>
    public static int StrafeStartsBegun, StrafeStopsBegun;

    StrafeEdgeTrack StrafeEdgeOf(LocoTrack t) => _strafeEdges.GetValue(t, _ => new StrafeEdgeTrack());

    bool StrafeWosOf(LocoTrack t) => !CharacterViewer.NoStrafeStart && StrafeEdgeOf(t) is { Wos: true } se && _connectedFor < se.WosUntil;   // review N3: never past the start window

    /// <summary>
    /// Before the relaxed or ready run's blend is posed: when this frame begins a strafe start from standing, tells the viewer (start legs, start foot) and returns the start's fade (the original's
    /// by default; ours under <c>--our-strafe-fade</c>); else <paramref name="fadeSeconds"/> unchanged.
    /// </summary>
    float StrafeStartBegin(CharacterViewer character, PlayerState s, LocoTrack t, bool ready, float fadeSeconds)
    {
        if (CharacterViewer.OldStrafeLegs) return fadeSeconds;
        bool inGait = character.StanceKey?.StartsWith("gait:", StringComparison.Ordinal) == true;
        if (inGait) return fadeSeconds;
        double since = double.IsFinite(t.GaitAt) ? _connectedFor - t.GaitAt : double.PositiveInfinity;
        bool fromStand = StrafeEdges.FromStanding(t.PrevStanding, t.WasStanding, since, t.Damper.Value.Length(), VelocityDamper.GapSeconds, StrafeStartFromSpeed,
            flagsKnown: !NoTurns && TurnData() is not null);   // review M3: BodyYawFor clears the flags through actions and keeps them false without turns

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
        // Review M3: a start already at the walk band takes the usual ready layer and its own fade. Review N2: after a gap the damper still holds the last gait frame's value (it snaps to the
        // raw speed only when stepped, later this frame), so the raw speed decides then.
        float speed = StrafeEdges.StartSpeed(since, VelocityDamper.GapSeconds, MathF.Sqrt(s.Velocity.X * s.Velocity.X + s.Velocity.Y * s.Velocity.Y), t.Damper.Value.Length());
        se.Wos = ready && speed < StrafeWosUntilSpeed;
        se.WosUntil = _connectedFor + StrafeEdges.StartWindowSeconds;
        return fadeSeconds;
    }

    /// <summary>After the blend is posed (<paramref name="placed"/>: it showed): drops a seed nothing took and ends the ready walk-on-the-spot band at the walk band, when the marine stands, or at the
    /// end of the start window (<see cref="StrafeEdges.StartWindowSeconds"/>; review M7: a marine that stays slow does not keep the band).</summary>
    void StrafeStartEnd(CharacterViewer character, LocoTrack t, bool placed)
    {
        if (CharacterViewer.OldStrafeLegs) return;
        character.ClearStrafeSeed();
        var se = StrafeEdgeOf(t);
        if (se.Wos && (!placed || t.Damper.Value.Length() >= StrafeWosUntilSpeed || _connectedFor >= se.WosUntil)) se.Wos = false;   // review M7: and at the end of the start window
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
