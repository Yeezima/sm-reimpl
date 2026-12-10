using System;
using System.Collections.Generic;
using Godot;
using SmContent;
using SmNet;
using SmSim;

namespace SmClient;

/// <summary>
/// Player feel item 2 (movement transitions; owner approval 2026-11-30, all profiles; client presentation only, the simulation and the protocol are untouched): the stop settle.
/// <para>
/// The original has no run-stop clip: the graphs cross-fade the run into the idle (0.333 s relaxed, 0.15 s rifle ready, 0.1 s in the aim graph) and the boots slide. M40-T5 pinned the
/// boots through that blend and then stepped each to the idle on a timer, 0.35 to 0.4 s after the hips and the weapon had settled, and its trigger (the damped speed falling fast) also
/// fired in every reversal with the stick held. Now (F1, F2) the settle begins on the stop itself: the own marine's stick let go while the body is not speeding up, a remote marine at rest for
/// <see cref="FootPinRules.RemoteRestSeconds"/>; never while the own stick is held. The viewer (<see cref="CharacterViewer.BeginStopSettle"/>) then moves each boot at most once, straight
/// to its spot in the idle the stop ends in (<see cref="RestPoseOf"/>), the planted one after the other has landed, both done within the stop blend plus
/// <see cref="FootPinRules.StopSettleBudget"/> after the body is at rest. The settle lets go once (a 0.15 s slide onto the pose, <see cref="FootPinRules.StopReleaseSeconds"/>) when the stick is held
/// again, the speed rises, no rest comes, a prediction correction carries the own drawn body, or the sprint, the brace or the air takes over; that is the same in aim mode, which had no release.
/// </para>
/// <para>
/// Restore switches (test aids): <c>--old-transitions</c> (everything of item 2), <c>--old-stop-settle</c> (F1 + F2: the M40-T5 triggers, hold and two timed steps),
/// <c>--old-sprint-edge-stop</c> (F3, <c>NetworkView.SprintEdges.cs</c>), <c>--old-ready-reversal</c> (F4, <c>NetworkView.GaitBlend.cs</c>).
/// </para>
/// </summary>
public partial class NetworkView
{
    // Each switch reads the command line itself (a static field of one partial file must not read another's: their initialisation order is not fixed).
    /// <summary><c>--old-transitions</c> (test aid): every part of player feel item 2 off; the client behaves as before it.</summary>
    static readonly bool OldTransitions = OS.GetCmdlineUserArgs().Contains("--old-transitions");
    /// <summary><c>--old-stop-settle</c> (test aid; also <c>--old-transitions</c>): the M40-T5 stop pins (the damped-speed trigger, the hold and the two timed steps).</summary>
    static readonly bool OldStopSettle = OS.GetCmdlineUserArgs() is var a1 && (a1.Contains("--old-stop-settle") || a1.Contains("--old-transitions"));
    /// <summary><c>--old-sprint-edge-stop</c> (test aid; also <c>--old-transitions</c>): the full sprint-stop clip may start on the heuristic without the simulation's flag.</summary>
    static readonly bool OldSprintEdgeStop = OS.GetCmdlineUserArgs() is var a2 && (a2.Contains("--old-sprint-edge-stop") || a2.Contains("--old-transitions"));
    /// <summary><c>--old-ready-reversal</c> (test aid; also <c>--old-transitions</c>): the ready run's blend leaves on the damped leave speed during a reversal (the one-frame stance flip).</summary>
    static readonly bool OldReadyReversal = OS.GetCmdlineUserArgs() is var a3 && (a3.Contains("--old-ready-reversal") || a3.Contains("--old-transitions"));

    readonly Dictionary<int, StopSettleState> _stopSettles = new();
    int _stopPoseDebug;
    /// <summary>Test aid counters (printed in the <c>--feel-trace</c> summary): stop settles released (review I1: releases, not frames), and those a prediction correction carrying the own
    /// drawn body caused (QA fix, fourth rulings).</summary>
    public static int StopReleases, StopCorrectionReleases;
    /// <summary>Test aid counter: own stops whose begin waited for the drawn body to come back within the correction bound (I1 repair 1: a client stall; stops, not frames).</summary>
    public static int StopHeldBegins;

    StopSettleState StopSettleOf(int id)
    {
        if (!_stopSettles.TryGetValue(id, out var st))
        {
            if (_stopSettles.Count > _remotes.Count + 2)
                foreach (var gone in new List<int>(_stopSettles.Keys)) if (gone != id && gone != _client?.PlayerId && !_remotes.ContainsKey(gone)) _stopSettles.Remove(gone);
            _stopSettles[id] = st = new StopSettleState();
        }
        return st;
    }

    /// <summary>
    /// The stop settle's step for one marine this frame (from <see cref="BodyYawFor"/>, in place of the M40-T5 trigger): asks <see cref="FootPinRules.StopSettle"/> and does what it says.
    /// <paramref name="s"/> is the state <c>Place</c> was given (the own marine's speed comes from the predicted state).
    /// </summary>
    void StopSettleStep(CharacterViewer character, PlayerState s, LocoTrack t, bool own, float? throwTime)
    {
        if (NoTurns || CharacterViewer.NoFootPins || CharacterViewer.NoLegIk) return;   // no settle of either kind
        if (CharacterViewer.OriginalStrafeFade) return;   // the original fade (default since leg-fade-default-1210; --our-strafe-fade restores the steps): no steps, the boots slide in the graphs' run-to-idle blend (NetworkView.StrafeEdges.cs)
        var st = StopSettleOf(s.PlayerId);
        var v = own && _client is not null ? _client.Predicted.Velocity : s.Velocity;
        StrafeHeadingNote(s, t, new System.Numerics.Vector2(v.X, v.Y));   // strafe-legs-1206 L2: the heading a stop ends
        float raw = MathF.Sqrt(v.X * v.X + v.Y * v.Y);
        int id = s.PlayerId;
        // An action, death or a charge drops a settle at once (as M40-T5 did); review M5: the sprint, its edges, the brace and the air let it go with the slide (M40-T5 released on the
        // damped speed there: a drop popped a held boot onto their pose in one frame).
        bool excluded = TurnInAction(s, throwTime) || !s.Alive || s.Rush != RushPhase.None;
        bool soft = !s.Grounded || t.Sprint || SimSprintStopping(s) || s.Brace != BracePhase.None
            || SprintStartActive(id) || SprintTurnActive(id) || (_edges.TryGetValue(id, out var edge) && edge.Stop.Active);
        bool running = character.StopSettling;
        // QA fix (fourth rulings): a prediction correction carrying the own drawn body (QA: 1.1 m after a hitch) releases the pins instead of dragging the legs behind it (the rule, once).
        float correction = own ? RootOffsetOf(s, own).Length() : 0f;
        int heldBefore = st.HeldBegins;
        // B3-TR-02 fix: the settle's end dropped its boots at once in this frame's pose (before this frame's input): a re-press on this frame still lets it go with the slide.
        bool endedThisFrame = !running && character.StopJustEnded;
        var verdict = FootPinRules.StopSettle(st, _connectedFor, raw, own, own && _ownStickHeld, excluded, running, character.Settling && !running, soft, correction, endedThisFrame);
        if (st.HeldBegins != heldBefore) StopHeldBegins++;
        switch (verdict)
        {
            case StopSettleVerdict.Begin or StopSettleVerdict.BeginAtRest:
                if (own && FeelTrace.Enabled && _stopPoseDebug++ < 8 && RestPoseOf(s) is { } shown)   // test aid: the rest pose the settle aims at
                    GD.Print($"STOPPOSE blend {shown.Blend:F3} blended {shown.Blended} aiming {s.Aiming} ready {HipReady(s)} heavy {HeavyStaysReady(s)}: " + string.Join(" ", Array.ConvertAll(shown.Pose, p => $"{p.Clip}={p.Weight:F2}")));
                if (RestPoseOf(s) is { } rest)
                    character.BeginStopSettle(new CharacterViewer.StopSettleRequest(rest.Pose, rest.Blend, verdict == StopSettleVerdict.BeginAtRest, FootPinRules.ExpectedRestSeconds(raw, 0f), rest.Blended, RootOffsetOf(s, own), Strafe: StrafeStopNow(t)));
                break;
            case StopSettleVerdict.Rest: character.StopSettleBody(true, 0f, RootOffsetOf(s, own)); break;
            case StopSettleVerdict.Release:
                // Review B1: once per settle (the rule says None while the released boots slide); the viewer ignores a second release as well.
                if (character.ReleaseSettle(FootPinRules.StopReleaseSeconds, st.LastReleaseCorrection))   // re-review M-e: only releases the viewer accepted
                {
                    StopReleases++;
                    if (st.LastReleaseCorrection) StopCorrectionReleases++;
                }
                break;
            case StopSettleVerdict.Cancel: character.CancelSettle(); break;
            default:
                if (running)
                {
                    double since = _connectedFor - st.BeganAt;
                    float decel = since > 0.05 ? (float)((st.BeganSpeed - raw) / since) : 0f;
                    character.StopSettleBody(st.AtRest, st.AtRest ? 0f : FootPinRules.ExpectedRestSeconds(raw, decel), RootOffsetOf(s, own));
                }
                break;
        }
    }

    /// <summary>
    /// Where the own marine's drawn body will come to rest against where it is drawn (game space): the predicted position less the shown one (the drawn root runs ahead of the prediction and creeps
    /// back after a stop, <c>OwnShownState</c>; read only). Zero for remote marines.
    /// </summary>
    Vector3 RootOffsetOf(PlayerState shown, bool own)
    {
        if (!own || _client is null) return Vector3.Zero;
        var p = _client.Predicted.Position;
        return new Vector3(p.X - shown.Position.X, p.Y - shown.Position.Y, 0f);
    }

    /// <summary>
    /// The idle a stop ends in, as the placement code will show it (read only: the standing branches of <c>PlaceLocomotionCore</c> and <c>HipStancePlace</c>): the clips with their weights and the
    /// stop's cross-fade. Aiming: the family's standing aim triple by the pitch (0.1 s); a posture with turn data: its aim-offset idle by the twist and the pitch (the posture's stop blend); ready without
    /// one: the hip family's standing aim triple; else the plain idle clip (the stance fade, 0.15 s). Null when nothing resolves (no settle: the plain cross-fade).
    /// </summary>
    ((string Clip, float Weight)[] Pose, float Blend, bool Blended)? RestPoseOf(PlayerState s)
    {
        if (_assets is null || _config is null) return null;
        s = s with { Yaw = BodyYawOf(s) };
        if (s.Aiming)
        {
            if (AimClassOf(s) is not { } cls || !_aimStances.TryGetValue(AimKeys[(int)cls][0], out var aim)) return null;
            return (Triple(aim, s.Pitch), AimStopBlend, false);
        }
        var posture = TurnData() is { } data ? TurnPostureOf(s, data) : null;
        if (posture is not null && TurnRigOf(posture) is { } rig)
        {
            var t = LocoOf(s.PlayerId);
            float twist = t.Body.Valid ? t.Body.Twist(t.AimYaw) : 0f;
            float horizontal = Math.Clamp(-twist * 180f / MathF.PI, -rig.ReachLeft, rig.ReachRight);
            var weights = new float[rig.Weights.Length];
            rig.Grid.Weights(posture.Idle.ProceduralTwist ? 0f : horizontal, s.Pitch * 180f / MathF.PI, weights);
            var pose = new List<(string, float)>();
            for (int i = 0; i < weights.Length && i < rig.Set.Clips.Length; i++)
                if (weights[i] > 1e-4f && rig.Set.Clips[i].Clip is { } clip) pose.Add((clip, weights[i]));
            if (pose.Count == 0) return null;
            return (pose.ToArray(), posture.StopBlend, true);
        }
        if ((HipReady(s) || HeavyStaysReady(s)) && HipFamilyOf(s) is { } family)
            return _aimStances.TryGetValue(AimKeys[(int)family][0], out var stand) ? (Triple(stand, s.Pitch), CharacterViewer.StanceFadeSeconds, false) : null;
        string idle = IdleClipOf(s) ?? _idleAnimation ?? CharacterViewer.DefaultAnimation;
        return ([(idle, 1f)], CharacterViewer.StanceFadeSeconds, false);
    }

    /// <summary>A down / level / up triple weighted by the pitch as <see cref="CharacterViewer.Stance"/> weights it.</summary>
    static (string Clip, float Weight)[] Triple(AimTriple t, float pitch)
    {
        float pitchT = Math.Clamp(float.IsFinite(pitch) ? pitch / AimPitchRange : 0f, -1f, 1f);
        float low = t.Down is not null ? MathF.Max(0f, -pitchT) : 0f, high = t.Up is not null ? MathF.Max(0f, pitchT) : 0f;
        var pose = new List<(string, float)> { (t.Level, 1f - low - high) };
        if (low > 0f) pose.Add((t.Down!, low));
        if (high > 0f) pose.Add((t.Up!, high));
        return pose.ToArray();
    }

    /// <summary>Test aid (<c>--feel-trace</c>): hands this frame's own state to the trace (written after posing, <see cref="FeelTrace"/>). <paramref name="shown"/> is the state <c>Place</c> was given.
    /// A remote marine (<c>--feel-trace-remote</c>): its shown state stands in the predicted columns too.</summary>
    void FeelTraceFeed(CharacterViewer character, PlayerState shown, bool own = true)
    {
        if (_client is null) return;
        var me = own ? _client.Predicted : shown;
        FeelTrace.Own = character; FeelTrace.Tick = _client.Tick; FeelTrace.Time = _connectedFor;
        FeelTrace.PredPos = new Vector3(me.Position.X, me.Position.Y, me.Position.Z); FeelTrace.PredVel = new Vector3(me.Velocity.X, me.Velocity.Y, me.Velocity.Z);
        FeelTrace.ShownPos = new Vector3(shown.Position.X, shown.Position.Y, shown.Position.Z);
        FeelTrace.BodyYaw = BodyYawOf(me); FeelTrace.AimYaw = me.Yaw;
        FeelTrace.State = $"{(me.Aiming ? "aim" : "")}{(HipReady(me) ? "ready" : "")}{(me.Grounded ? "" : "air")}/{me.Brace}/r{me.ReloadLeft:F2}/{me.Slot}/c{me.Clip}/cd{me.Cooldown:F2}/sw{me.SwitchLeft:F2}/m{me.MeleeStep}/j{me.Jump}/e{me.EvadeTicks}/{me.Rush}";
    }
}
