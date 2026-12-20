using System;
using System.Globalization;
using System.Linq;
using Godot;
using SmNet;
using SmSim;

namespace SmClient;

/// <summary>
/// net/responsive (ours; client only, no wire change): the switches of the latency pass, the latency readout's feed, and the predicted ranged hit feedback.
/// <list type="bullet">
/// <item><c>--old-input-lead</c>: the input lead steered by whole ticks as before (<see cref="ClientOptions.SmoothInputLead"/> off).</item>
/// <item><c>--old-own-draw</c>: the own marine drawn between the previous predicted tick and the newest, a tick later (<see cref="ClientOptions.DrawOwnAhead"/> off).</item>
/// <item><c>--interp-delay &lt;ms&gt;</c>: the remote players' interpolation delay fixed at that (<see cref="ClientOptions.AdaptiveInterpolation"/> off; 100 was the value before).</item>
/// <item><c>--no-predicted-hits</c>: the hit marker and hit confirmation of an own ranged hit wait for the server's report, as before.</item>
/// <item><c>--lead-ticks</c>: the input lead steered on the server's whole-tick lead report to 2 ticks (net/responsive's first step) instead of the input slack.</item>
/// <item><c>--no-extrapolation</c>: remote players wait at the newest snapshot when it is late, as before.</item>
/// <item><c>--old-net-feel</c>: the four above and no extrapolation. The server's <c>--snapshot-rate 20</c> restores its old snapshot rate.</item>
/// <item><c>--net-latency [s]</c> (or <c>SM_NET_LATENCY=&lt;s&gt;</c>): a <c>NETLAT</c> line every s seconds (default 5) with each latency stage (<see cref="NetLatencyReadout"/>).</item>
/// </list>
/// </summary>
public partial class NetworkView
{
    bool OldNetFeel => CmdFlag("old-net-feel");
    bool NoPredictedHits => _noPredictedHits ??= CmdFlag("no-predicted-hits") || OldNetFeel;
    bool? _noPredictedHits;
    readonly PredictedHitLedger _predictedHits = new();
    /// <summary><c>--bot-predicted-hits</c> (test aid, sound-reliability-1209): a test bot predicts its own ranged hits as a human client does (the hit marker and confirmation on the shot's frame), so the audit sees the predicted path.</summary>
    bool BotPredictedHits => _botPredictedHits ??= CmdFlag("bot-predicted-hits");
    bool? _botPredictedHits;

    /// <summary>The latency switches and the readout, applied to the connection's options.</summary>
    ClientOptions WithNetFeelArgs(ClientOptions o)
    {
        bool old = OldNetFeel;
        if (old || CmdFlag("old-input-lead")) o = o with { SmoothInputLead = false };
        if (CmdFlag("lead-ticks")) o = o with { PreciseLead = false };
        if (old || CmdFlag("no-extrapolation")) o = o with { MaxExtrapolationTicks = 0 };
        if (old || CmdFlag("old-own-draw")) o = o with { DrawOwnAhead = false };
        bool oldFlight = old || CmdFlag("old-flight-draw");   // feel/flight-camera: the three parts below together (--old-net-feel: the drawing before net/responsive)
        if (oldFlight || CmdFlag("old-draw-clock")) o = o with { SteadyDrawClock = false };
        if (oldFlight || CmdFlag("old-draw-blend")) o = o with { SmoothDrawBlend = false };
        if (oldFlight || CmdFlag("old-correction-fade")) o = o with { SpeedAwareFade = false };
        if (oldFlight || CmdFlag("old-landing-step")) o = o with { StopStep = false };
        if (old || CmdFlag("old-move-edge")) o = o with { MoveEdgeAtOnce = false };   // perf-batch1-1209 L4
        if (CmdArg("interp-delay") is { } ms && double.TryParse(ms, NumberStyles.Float, CultureInfo.InvariantCulture, out double delay) && delay >= 0 && delay <= 500)
            o = o with { AdaptiveInterpolation = false, InterpolationDelay = TimeSpan.FromMilliseconds(delay) };
        else if (old) o = o with { AdaptiveInterpolation = false };
        if (CmdFlag("net-latency"))
            o = o with { LatencyReadout = CmdArg("net-latency") is { } s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds) && seconds > 0 ? seconds : 5.0 };
        o = o with { LatencyLog = line => GD.Print(line) };
        GD.Print($"net feel: input lead {(!o.SmoothInputLead ? "old steps" : o.PreciseLead ? $"on the server's slack ({o.LeadLossTicks:0.#} tick + jitter + {o.LeadMarginMs:0} ms)" : $"slewed to {o.TargetInputLead} ticks")}, extrapolation {o.MaxExtrapolationTicks:0.#} tick, own marine {(o.DrawOwnAhead ? "drawn ahead" : "old draw")}, " +
                 $"draw clock {(o.SteadyDrawClock ? "steady" : "old")}, draw blend {(o.SmoothDrawBlend ? "spring" : "old")}{(o.SmoothDrawBlend && !o.StopStep ? " (old landing step)" : "")}, correction fade {(o.SpeedAwareFade ? "speed-aware" : "old 3 m")}, move start {(o.MoveEdgeAtOnce ? "at once (one tick, within a tick's travel)" : "blended (old)")}, " +
                 $"interpolation {(o.AdaptiveInterpolation ? $"adaptive {o.MinInterpolationDelay.TotalMilliseconds:F0}-{o.MaxInterpolationDelay.TotalMilliseconds:F0} ms" : $"fixed {o.InterpolationDelay.TotalMilliseconds:F0} ms")}, " +
                 $"predicted hits {(NoPredictedHits ? "off" : "on")}{(o.LatencyReadout > 0 || NetLatencyReadout.EnvSeconds > 0 ? ", latency readout on" : "")}");
        // feel/flight-camera: the rig camera's state in force (the QA asked for each switch on a banner line).
        // pf-int g3/g4 (review-2 R2-N3, review-3 R3-N4): on the default path the rear-only pull-in replaces the legs and their guard, and only its line is printed; the legs' line
        // describes --old-camera-pullin (or --old-boom-pull, --old-camera-collision).
        if (RearPull) GD.Print($"camera pull-in: rear only (playtest-fixes-1221), two routes, line of sight from the head kept ({RearPullRig.NearRadius:0.00} m sphere, the second leg shortened), lookahead on both legs, braked pull {CameraBoom.RearPullMaxSpeed:0} m/s and {CameraBoom.RearPullAccel:0} m/s², " +
                               $"hard guard on the route and the line of sight capped at {RearPullRig.GuardCutMaxSpeed:0} m/s while a {RearPullRig.NearRadius:0.00} m sphere reaches the place; --old-camera-pullin restores the legs");
        else GD.Print($"flight camera ({(OldCameraCollision ? "--old-camera-collision" : OldBoomPull ? "--old-boom-pull" : "--old-camera-pullin")}, the rig's legs; review-4 R4-N6): boom pull {(OldCameraCollision ? "M40-T6 (--old-camera-collision)" : OldBoomPull ? "old legs (--old-boom-pull)" : $"acceleration-limited legs ({RigPullAccel:0} m/s²), coupled")}, " +
                 $"wall guard {(!NewBoomPull ? "none" : GuardLegs ? "along the legs (--guard-legs)" : GuardHoldAlways ? "straight line from the head, held in metres on every frame (--guard-hold-always)" : "straight line from the head, held in metres while the line is clear to it")}, drawn-head test {(NewBoomPull && !OldHeadRadius ? "hard radius" : "soft radius (old)")}, " +
                 $"guard cut {(!NewBoomPull || GuardLegs ? "n/a" : OldGuardCut ? "instant (--old-guard-cut)" : "capped while the validated pivot sees it")}, blocked head {(NoDrawnCameraCast ? "n/a" : !NewBoomPull || OldHeadFallback ? "falls back to the simulation's head (--old-head-fallback)" : "stops where blocked")}");
        return o;
    }

    /// <summary>
    /// From the own shot's effects (<c>FxPlayOwnShot</c>): a hit-scan shot whose traced ray strikes an enemy as drawn shows the hit marker and plays the hit confirmation now
    /// (<see cref="PredictedHitLedger"/>). Not for bots, spectators, allies or a cone or projectile weapon.
    /// </summary>
    void PredictOwnHit(PlayerState me, WeaponSpec weapon, int victim, ShotHit hit)
    {
        if (NoPredictedHits || (_bot && !BotPredictedHits) || _client is null || _config is null || victim <= 0 || weapon.Delivery != DeliveryKind.Raycast || hit is not (ShotHit.Body or ShotHit.Head)) return;
        var target = System.Linq.Enumerable.FirstOrDefault(_lastOthers, o => o.PlayerId == victim);
        if (target.PlayerId != victim || !target.Alive) return;
        bool teams = _client.Scoreboard?.Teams ?? true;
        if (teams && target.Team == me.Team) return;
        bool head = hit == ShotHit.Head;
        _predictedHits.Predict(victim, head, _connectedFor);
        _hudView?.ShowHitMarker(false, head);
        _client.NoteHitMarker(predicted: true);
        if (Loadouts.InHand(_config, me) is { } w && _soundTriggers?.File(w.Name) is { } wf && wf.Of("player_hit_something_action").FirstOrDefault() is { } confirm)
            HitConfirmSound(confirm, new HitReport(1, 0f, 0f, 0, victim, head, false, false, false, 0f, 0f, OwnHitArmoured(victim) ?? true), w.Name, "predicted");
    }

    /// <summary>
    /// From <c>UpdateHits</c>: whether the server's report still shows its marker and whether it plays its ranged hit confirmation (<see cref="PredictedHitLedger.Confirm"/>:
    /// a kill or an unpredicted headshot shows its marker but plays no second confirmation; only hits no prediction showed play one).
    /// </summary>
    ReportFeedback ReportFeedbackOf(HitReport hits) =>
        NoPredictedHits ? new(true, true) : _predictedHits.Confirm(hits.Hits, hits.LastVictim, hits.LastHead, hits.Kills > 0 || hits.LastKilled, hits.LastMelee, hits.LastSplash, _connectedFor);

    GameClient? _ledgerClient;
    int _ledgerPlayer = -1;
    bool _ledgerAlive;

    /// <summary>Once a frame (from <c>UpdateHits</c>): the predictions are forgotten on a respawn and on a new connection or player id (review: <c>Clear</c> was never called).</summary>
    void PredictedHitsLife()
    {
        if (_client is not { } c) return;
        bool alive = c.Predicted.Alive;
        if (!ReferenceEquals(c, _ledgerClient) || c.PlayerId != _ledgerPlayer || (alive && !_ledgerAlive)) _predictedHits.Clear();
        _ledgerClient = c; _ledgerPlayer = c.PlayerId; _ledgerAlive = alive;
    }
}
