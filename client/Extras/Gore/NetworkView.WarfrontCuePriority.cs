using System;
using System.Collections.Generic;
using Godot;
using SmClient.ImpactRules;
using SmNet.Extras.Musou;
using SmSim;
using SmSim.Extras.Musou;
using Num = System.Numerics;
using static SmClient.ImpactRules.GoreStreakRules;

namespace SmClient;

/// <summary>
/// gore-cues (owner 2026-11-30, decisions/2026-11-29-player-feel-batch.md "Item 6 options brief; owner go"; added content: Warfront and gore; client only, no sim, wire, protocol or
/// config-hash change): the Warfront blood cues the measurement found missing, a switch for each piece, all of them inert outside Warfront.
/// <list type="bullet">
/// <item>Own and allied blood token (<c>--old-own-blood-token</c>, <c>--old-ally-blood-token</c>): an own or allied Marine's hit that plays no Ork blood (a melee hit, marker 0) takes no
/// token from the Musou gore budget (<see cref="GoreStreakRules.BloodTokenTaken"/>), so the shots keep them. Fire support and Musou alone unchanged; <c>--musou-old-gore-budget</c> implies both.</item>
/// <item>Guaranteed shares (<c>--old-streak-shares</c>): the others' non-killing streaks at most 48 showing (<see cref="GoreStreakRules.WarfrontOthersLiveMax"/>); the own stay at 48, 64 in all.</item>
/// <item>Own-hit order (<c>--old-own-hit-order</c>): kills, the Ork nearest the own player's chest, the Ork under the reticle (<see cref="StreakWarfrontReticleAsk"/>), the rest nearest first.
/// Fix 2: an own killing hit whose death came in an earlier batch counts as killing (<see cref="StreakWarfrontLethal"/>).</item>
/// <item>Guaranteed shares, fix 2: the own share of 16 holds even when the others' killing streaks (exempt from their 48) fill the total.</item>
/// <item>Cleave stagger (<c>--old-cleave-stagger</c>; <c>--cleave-stagger 0.15|0.3</c>, default 0.15 s): an own melee hit refused by the own window waits one (two) further windows
/// for its streak, drawn where its Ork is shown then (<see cref="StreakWarfrontReanchor"/>; <see cref="GoreStreakRules.Stagger{T}"/>). Fix 2 (lead 43 fifth rulings): a late streak never
/// takes a fresh own hit's place under the total or the own showing cap, and a waiting hit refused by a cap waits on for its windows. Fix 3: a fresh own melee hit refused by a cap
/// (the total, the own showing) waits too, and the queue holds up to <see cref="GoreStreakRules.StaggerCapacity"/> (256) hits. Review fixes: a fresh hit on a waiting hit's
/// Ork replaces it only when it gets its streak or waits itself; a cap refusal or a held frame spends no window (only an own-window refusal at a restart does); with the late streaks
/// discounted (for the others too under the shares), the showing total can reach 64 plus the late streaks still showing (at most 48: the late discount is capped at the own showing cap; 35-42 seen in the QA runs before the follow-up), kills apart.</item>
/// <item>The measurement aid <c>--warfront-streak-limits-x2</c> (off by default, never in a release script or launcher): every streak limit and the others' bucket doubled; a banner.</item>
/// </list>
/// Every 10 s while Warfront hit events arrive a <c>warfront cue priority:</c> line (the rules in force first): tokens kept by source, the admission's counts (fix 3: <c>Own*</c> the
/// fresh own asks, each hit once; <c>Waiting*</c> the waiting hits' offers, one a frame), the stagger's counts (fix 3: <c>From*</c> the waits started by a cap, <c>WaitingPeak</c>).
/// </summary>
public partial class NetworkView
{
    static readonly bool OldOwnBloodToken = CmdFlag(GoreStreakRules.OldOwnBloodTokenFlag);
    static readonly bool OldAllyBloodToken = CmdFlag(GoreStreakRules.OldAllyBloodTokenFlag);
    static readonly bool OldStreakShares = CmdFlag(GoreStreakRules.OldSharesFlag);
    static readonly bool OldCleaveStagger = CmdFlag(GoreStreakRules.OldStaggerFlag);   // wins over --cleave-stagger
    static readonly double CleaveStaggerSeconds = GoreStreakRules.StaggerSeconds(CmdArg(GoreStreakRules.StaggerArg));
    static readonly bool OldOwnHitOrder = CmdFlag(GoreStreakRules.OldOwnOrderFlag);
    static readonly bool StreakLimitsX2 = CmdFlag(GoreStreakRules.LimitsX2Flag);   // test aid: the measurement only

    readonly long[] _wfTokensKept = new long[3];
    readonly AdmitCounters _wfCounters = new();
    readonly Stagger<WfPending> _wfStagger = new();
    /// <summary>gore-cues fix 2: the start times of the cleave stagger's late streaks (those within <see cref="GoreStreakRules.LifeSeconds"/> still show; a late streak merged into a showing one is counted too, capped at the own showing).</summary>
    readonly Queue<double> _wfLateStarts = new();
    Refusal[] _wfWhy = new Refusal[64];
    bool[] _wfIsAsk = new bool[64];
    bool[] _wfHeld = new bool[64];   // review L1: the waiting entries held back this frame (their enemy had a fresh ask)
    Func<WfPending, FlushHit>? _wfHitFn, _wfHitOwnFn;
    Func<WfPending, double>? _wfHitAtFn;
    int _wfOwnPlainInWindow;   // non-killing own streaks started in the current own window (the counters' OwnWindowPeak)
    Func<ushort, double>? _wfLastAtFn;
    Func<ushort, bool>? _wfShownFn;
    readonly List<Num.Vector3> _wfReticlePoints = new();
    readonly List<int> _wfReticleAsks = new();
    bool _wfCueRulesLogged;
    double _wfCueLogAt;
    long _wfCueLogged = -1;

    /// <summary>
    /// The one call from <c>MusouFx.MusouHitFx</c>, before its token: whether this hit keeps its token because no Ork blood will play for it (an own or allied melee hit or marker 0
    /// under the original Ork blood, Warfront only). It then plays nothing, exactly as after a taken token.
    /// </summary>
    bool StreakWarfrontTokenKept(in MusouEvent e, MusouGoreSource source)
    {
        if (GoreStreakRules.BloodTokenTaken(MatchExtras, OldOwnBloodToken, OldAllyBloodToken, MusouOldGoreBudget, (int)source, OrkBloodOn, e.Value, e.Player)) return false;
        _wfTokensKept[(int)source]++;
        return true;
    }

    /// <summary>The time of an enemy's last Warfront streak (-infinity: none remembered).</summary>
    double WfLastStreakAt(ushort enemy) => _wfEnemyLast.TryGetValue(enemy, out double t) ? t : double.NegativeInfinity;

    /// <summary>Whether the crowd shows the enemy this frame.</summary>
    bool WfShownNow(ushort enemy) => MusouFind(_tfwShown, enemy) >= 0;

    /// <summary>
    /// Marks the frame's fresh own non-killing ask under the reticle: the drawn camera's centre ray against the hits' chest points (<see cref="GoreStreakRules.PickReticle"/>, within
    /// <see cref="GoreStreakRules.WarfrontReticleMetres"/>, in front of the camera; no occlusion test). The melee-orbit camera's screen centre counts the same.
    /// </summary>
    void StreakWarfrontReticleAsk(int fresh)
    {
        if (_camera is not { } cam || !GodotObject.IsInstanceValid(cam)) return;
        _wfReticlePoints.Clear(); _wfReticleAsks.Clear();
        for (int k = 0; k < _wfAsks.Count; k++)
        {
            var a = _wfAsks[k];
            if (!a.Own || a.Lethal || a.Deferred || a.Index >= fresh) continue;
            _wfReticlePoints.Add(GsN(_wfPending[a.Index].Chest));
            _wfReticleAsks.Add(k);
        }
        if (_wfReticlePoints.Count == 0) return;
        int pick = PickReticle(_wfReticlePoints, GsN(cam.GlobalPosition), GsN(-cam.GlobalTransform.Basis.Z));
        if (pick < 0) return;
        int at = _wfReticleAsks[pick];
        _wfAsks[at] = _wfAsks[at] with { Reticle = true };
    }

    /// <summary>A waiting hit's chest moved with its Ork: the shown displacement since the hit (its axis, plane, size and seed stay the hit's).</summary>
    Vector3 StreakWarfrontReanchor(in WfPending p)
    {
        if (!p.WasShown) return p.Chest;
        int k = MusouFind(_tfwShown, p.Enemy);
        return k < 0 ? p.Chest : p.Chest + ToGodot(_tfwShown[k].Position) - ToGodot(p.ShownAtHit);
    }

    /// <summary>The <c>warfront cue priority:</c> lines (Warfront only): the rules once, then every 10 s while the counts move.</summary>
    void StreakWarfrontCueLog()
    {
        if (!MatchExtras.HasFlag(ContentExtras.Warfront)) return;
        string doubled = StreakLimitsX2 ? ", LIMITS DOUBLED (test aid)" : "";
        if (!_wfCueRulesLogged)
        {
            _wfCueRulesLogged = true;
            _wfCueLogAt = _connectedFor + 10.0;
            if (StreakLimitsX2) GD.Print("TEST AID: warfront streak limits doubled (--warfront-streak-limits-x2: total 128, own 96, others 96, own window 14 per 0.15 s, others' bucket 80/s burst 32; measurement only)");
            string On(bool old) => old ? "(old)" : "on";
            string tokens(bool old) => MusouOldGoreBudget ? "(old: musou-old-gore-budget)" : !OrkBloodOn ? "(n/a: no Ork blood)" : On(old);
            GD.Print($"warfront cue priority: rules own-blood-token {tokens(OldOwnBloodToken)}, ally-blood-token {tokens(OldAllyBloodToken)}, streak-shares {On(OldStreakShares)}, " +
                     $"cleave-stagger {(OldCleaveStagger ? "(old)" : $"{CleaveStaggerSeconds:0.00###} s ({StaggerWindows(CleaveStaggerSeconds)} window(s))")}, own-hit-order {On(OldOwnHitOrder)}, " +
                     $"streaks {(StreakDraws ? "on" : "off")}{doubled}");
            return;
        }
        if (_connectedFor < _wfCueLogAt) return;
        _wfCueLogAt = _connectedFor + 10.0;
        var c = _wfCounters;
        var q = _wfStagger;
        long sum = _wfTokensKept[0] + _wfTokensKept[1] + _wfTokensKept[2] + c.OwnAsked + c.OthersAsked + q.Deferred;
        if (sum == 0 || sum == _wfCueLogged) return;   // only while Warfront hit events arrive
        _wfCueLogged = sum;
        double meanDelay = q.Shown > 0 ? q.DelaySum / q.Shown : 0.0;
        GD.Print($"warfront cue priority: t {_connectedFor:F0} s{doubled}: tokens kept own {_wfTokensKept[0]} ally {_wfTokensKept[1]} other {_wfTokensKept[2]}; " +
                 $"OwnAsked={c.OwnAsked} OwnAdmitted={c.OwnAdmitted} OwnKills={c.OwnKills} OwnRefusedTotal={c.OwnRefusedTotal} OwnRefusedWindow={c.OwnRefusedWindow} OwnRefusedLive={c.OwnRefusedLive}; " +
                 $"WaitingOffers={c.WaitingOffers} WaitingAdmitted={c.WaitingAdmitted} WaitingRefusedTotal={c.WaitingRefusedTotal} WaitingRefusedWindow={c.WaitingRefusedWindow} WaitingRefusedLive={c.WaitingRefusedLive}; " +
                 $"OthersAsked={c.OthersAsked} OthersAdmitted={c.OthersAdmitted} OthersKills={c.OthersKills} OthersRefusedTotal={c.OthersRefusedTotal} OthersRefusedLive={c.OthersRefusedLive} OthersRefusedBucket={c.OthersRefusedBucket}; " +
                 $"OwnWindowPeak={c.OwnWindowPeak} LiveOwnPeak={c.LiveOwnPeak} LiveOthersPeak={c.LiveOthersPeak} LivePeak={c.LivePeak} LateLivePeak={c.LateLivePeak} OwnLateKills={c.OwnLateKills}; " +
                 $"stagger Deferred={q.Deferred} Shown={q.Shown} Expired={q.Expired} Superseded={q.Superseded} Gone={q.Gone} CapDropped={q.CapDropped} Overflow={q.Overflow} waiting={q.Count} meanDelay={meanDelay:F3} s " +
                 $"FromTotal={q.FromTotal} FromTotalShown={q.FromTotalShown} FromLive={q.FromLive} FromLiveShown={q.FromLiveShown} WaitingPeak={q.Peak} capacity {q.Capacity}; " +
                 $"ReticleMarked={c.ReticleMarked} ReticlePromoted={c.ReticlePromoted}");
    }
}
