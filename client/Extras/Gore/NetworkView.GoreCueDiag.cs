using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;
using SmClient.ImpactRules;

namespace SmClient;

/// <summary>
/// DIAGNOSIS INSTRUMENT (branch diag/gore-cues-1129, player feel batch item 6; never merged as it is). <c>--gore-cue-diag</c>: counts the server-confirmed hits BY THE LOCAL PLAYER and
/// which contact cue each one got, split by the cause of a missing one, and prints a <c>GORECUE</c> line every 10 s (cumulative, with per-minute rates) plus a <c>GORECUEFX</c> line (the
/// effect player's refusals and evictions by tier, the sound instance limits' kills and drops by emitter label). Counting only: no cue, cap or budget is changed by it.
/// <list type="bullet">
/// <item>Warfront (MusouHitFx, own = e.Player is the local player): the predicted contact (drawn at the shot or swing), the blood streak (its drop reason in StreakWarfrontHit, the frame's
/// admission, the view's join: new, upgrade, merge, ignore, later an eviction), the Ork blood/impact (far, the gore budget, played) and the hit sound (the gun sound budget).</item>
/// <item>Classic Extended (ClassicHitDir): an own shot's or own melee blow's confirmed health mark and what the streak did (excluded wargear, join result).</item>
/// </list>
/// A hit "has a visible contact cue" when its contact was predicted, or its Ork blood played, or its streak started, upgraded or merged into a showing streak. Merges are counted apart
/// ("burst merge": visible, but no fresh cue of its own).
/// </summary>
public partial class NetworkView
{
    static readonly bool GoreCueDiagOn = CmdFlag("gore-cue-diag");
    readonly Dictionary<string, long> _cue = new();
    double _cueStartAt = double.NaN, _cueLastPrint = double.NegativeInfinity;
    GoreStreakTicker? _cueTicker;

    // the current own Warfront hit's layers (set by MusouHitFx's callees, read by GoreCueAfterWarfrontHit)
    internal enum CueStreak : byte { Unset, NotOwn, Far, EnemyRate, Pixels, Excluded, NoWargear, Pending, Off }
    internal enum CueBlood : byte { Unset, Predicted, Far, Budget, Played, NotReached, NoToken }   // NoToken: gore-cues kept the token (no Ork blood plays for it)
    CueStreak _cueStreak;
    CueBlood _cueBlood;
    bool _cuePredicted;
    bool _cueArc;   // the melee slash or the swing's arc drawn for this hit (NetworkView.MusouSlash.cs)
    byte _cueSound;   // the own gun hit sound: 0 not tried, 1 posted, 2 skipped (same tick), 3 skipped (budget)
    int _cuePendingIdx = -1;
    /// <summary>Open own hits waiting for the streak's admission, aligned by <see cref="WfPending"/> index (-1: not an own diag hit).</summary>
    readonly List<(bool Predicted, CueBlood Blood, int Melee, bool Arc)> _cueOpen = new();

    void CueAdd(string key, long n = 1)
    {
        if (!GoreCueDiagOn) return;
        _cue[key] = _cue.GetValueOrDefault(key) + n;
        GoreCueEnsure();
    }

    void GoreCueEnsure()
    {
        if (!GoreCueDiagOn || _cueTicker is not null) return;
        _cueStartAt = _connectedFor;
        _cueTicker = new GoreStreakTicker { Name = "GoreCueDiag", Tick = GoreCueTick };
        AddChild(_cueTicker);
        GD.Print("GORECUE diag on (diag/gore-cues-1129): counts only, nothing changed");
    }

    // frame times from the first counted own hit on (in the fight): p50/p95/p99, hitches over 33.3 and 50 ms
    readonly List<float> _cueFrameMs = new();
    void GoreCueFrameStat()
    {
        if (_cueFrameMs.Count == 0) return;
        var s = _cueFrameMs.ToArray(); Array.Sort(s);
        float P(double q) => s[Math.Clamp((int)(q * (s.Length - 1)), 0, s.Length - 1)];
        double secs = 0; foreach (var v in s) secs += v / 1000.0;
        int h33 = s.Count(v => v > 33.3f), h50 = s.Count(v => v > 50f);
        GD.Print(System.FormattableString.Invariant($"GORECUEFRAMES t {_connectedFor:F1}: {s.Length} frames over {secs:F1} s in the fight ({RenderingServer.GetCurrentRenderingMethod()}): p50 {P(0.5):F2} p95 {P(0.95):F2} p99 {P(0.99):F2} max {s[^1]:F1} ms; hitches >33.3 ms {h33} ({h33 / Math.Max(secs / 60, 1e-6):F1}/min), >50 ms {h50} ({h50 / Math.Max(secs / 60, 1e-6):F1}/min)"));
    }

    void GoreCueTick()
    {
        _cueFrameMs.Add((float)(GetProcessDeltaTime() * 1000.0));
        if (_connectedFor - _cueLastPrint < 10.0) return;
        GoreCueFrameStat();
        _cueLastPrint = _connectedFor;
        double min = Math.Max(1e-6, (_connectedFor - _cueStartAt) / 60.0);
        var sb = new StringBuilder($"GORECUE t {_connectedFor:F1} over {min:F2} min:");
        foreach (var (k, v) in _cue.OrderBy(kv => kv.Key, StringComparer.Ordinal)) sb.Append(System.FormattableString.Invariant($" {k}={v} ({v / min:F1}/min);"));
        GD.Print(sb.ToString());
        var fx = new StringBuilder($"GORECUEFX t {_connectedFor:F1}:");
        if (_fx is { } f)
        {
            fx.Append(" fx refused by tier [-1..4]");
            for (int i = 0; i < f.Refused.Length; i++) fx.Append($" {f.Refused[i]}");
            fx.Append("; evicted");
            for (int i = 0; i < f.Evicted.Length; i++) fx.Append($" {f.Evicted[i]}");
            fx.Append(';');
        }
        if (_goreStreaks is { } gs && GodotObject.IsInstanceValid(gs))
            fx.Append($" streaks {gs.Counters()}, own-tagged evicted {gs.DiagOwnEvicted} (mean age {(gs.DiagOwnEvicted > 0 ? gs.DiagOwnEvictedAge / gs.DiagOwnEvicted : 0):F2} s);");
        fx.Append(" sound limits (kills/drops by label):");
        lock (SoundSystem.DiagLimits)
            foreach (var (k, v) in SoundSystem.DiagLimits.OrderBy(kv => kv.Key, StringComparer.Ordinal)) fx.Append($" '{k}' {v.Kills}/{v.Drops};");
        GD.Print(fx.ToString());
    }

    /// <summary>Before MusouHitFx: reset the current hit's layers.</summary>
    void GoreCueBeforeWarfrontHit(bool own)
    {
        if (!GoreCueDiagOn) return;
        _cueStreak = own ? CueStreak.Unset : CueStreak.NotOwn; _cueBlood = CueBlood.Unset; _cuePredicted = false; _cuePendingIdx = -1; _cueArc = false; _cueSound = 0;
    }

    /// <summary>After MusouHitFx for an own hit: finalized now, or left open for the streak's admission (<see cref="GoreCueAdmission"/>).</summary>
    void GoreCueAfterWarfrontHit(bool own, int value)
    {
        if (!GoreCueDiagOn || !own) return;
        string kind = CueKindOf(value);   // qa/gore-cues fix 2: marker 0 (knock-down kills, blasts) is not a shot
        CueAdd($"wf.{kind}.eligible");
        if (value is 1 or 2) CueAdd($"wf.{kind}.sound-{(_cueSound switch { 1 => "posted", 2 => "skipped-same-tick", 3 => "skipped-budget", _ => "not-tried" })}");
        else CueAdd($"wf.{kind}.arc-{(_cueArc ? "drawn" : "none")}");
        var blood = _cueBlood == CueBlood.Unset ? CueBlood.NotReached : _cueBlood;
        if (_cuePendingIdx >= 0)
        {
            while (_cueOpen.Count <= _cuePendingIdx) _cueOpen.Add((false, CueBlood.Unset, -1, false));
            _cueOpen[_cuePendingIdx] = (_cuePredicted, blood, value == 3 ? 1 : value is 1 or 2 ? 0 : 2, _cueArc);
            return;
        }
        var streak = _cueStreak == CueStreak.Unset ? (StreakDraws ? CueStreak.NotOwn : CueStreak.Off) : _cueStreak;
        GoreCueFinal(kind, _cuePredicted, blood, $"streak-{streak}", visibleStreak: false, _cueArc);
    }

    /// <summary>The frame's admission of pending own hit <paramref name="index"/>: <paramref name="result"/> is "refused", "frame-dup" (another hit on the enemy won the frame's ask) or the view's join.</summary>
    void GoreCueAdmission(int index, string result, bool visible)
    {
        if (!GoreCueDiagOn || index < 0 || index >= _cueOpen.Count || _cueOpen[index].Melee < 0) return;
        var o = _cueOpen[index];
        GoreCueFinal(CueKind(o.Melee), o.Predicted, o.Blood, $"streak-{result}", visible, o.Arc);
    }

    void GoreCueFlushDone() { if (GoreCueDiagOn) _cueOpen.Clear(); }

    /// <summary>
    /// qa/gore-cues fix 2 (counting only): the counters' kind by hit marker: 3 melee, 1 and 2 a shot, anything else (marker 0: the own melee's knock-down kills, blasts) its own kind
    /// <c>marker0</c>, which never plays Ork blood. Before, marker 0 was counted as a shot (QA report 3, n3-s15: 160 of them in K1).
    /// </summary>
    static string CueKindOf(int value) => value == 3 ? "melee" : value is 1 or 2 ? "shot" : "marker0";
    static string CueKind(int melee) => melee == 1 ? "melee" : melee == 2 ? "marker0" : "shot";

    // ---- qa/gore-cues-1130 (counting only): the cleave stagger's waiting own hits and the own-hit priority counters ----

    /// <summary>Open own hits waiting in the cleave stagger, by enemy (the queue holds one per enemy).</summary>
    readonly Dictionary<ushort, (bool Predicted, CueBlood Blood, int Melee, bool Arc)> _cueWaiting = new();

    /// <summary>Fresh own hit <paramref name="index"/> started waiting: its open record moves with the queue entry.</summary>
    void GoreCueStaggerWait(int index, ushort enemy)
    {
        if (!GoreCueDiagOn || index < 0 || index >= _cueOpen.Count || _cueOpen[index].Melee < 0) return;
        _wfStagger.Ended ??= GoreCueStaggerEnded;
        _cueWaiting[enemy] = _cueOpen[index];
        CueAdd($"wf.{CueKind(_cueOpen[index].Melee)}.stagger-waited");
    }

    /// <summary>A waiting own hit got its streak late (<paramref name="join"/> the view's join).</summary>
    void GoreCueStaggerShown(ushort enemy, string join, bool visible)
    {
        if (!GoreCueDiagOn || !_cueWaiting.Remove(enemy, out var o)) return;
        string kind = CueKind(o.Melee);
        CueAdd($"wf.{kind}.streak-staggered");
        GoreCueFinal(kind, o.Predicted, o.Blood, $"streak-{join}", visible, o.Arc);
    }

    /// <summary>The queue removed a waiting entry (<paramref name="why"/>: Shown, Expired, Superseded, Gone, CapDropped, Overflow).</summary>
    void GoreCueStaggerEnded(ushort enemy, string why)
    {
        if (why == "Shown" || !_cueWaiting.Remove(enemy, out var o)) return;   // a shown one was finalized at its spawn
        GoreCueFinal(CueKind(o.Melee), o.Predicted, o.Blood, $"streak-refused-stagger-{(why == "CapDropped" ? "Cap" : why)}", false, o.Arc);
    }

    readonly List<System.Numerics.Vector3> _cuePrioPoints = new();
    readonly List<int> _cuePrioIndex = new();

    /// <summary>
    /// The frame's priority own hits (the same pure measures in every arm): the fresh own non-killing ask nearest the own player's chest and the one under the reticle
    /// (<see cref="GoreStreakRules.PickReticle"/> on the drawn camera's centre ray). Each counts <c>wf.own.priority-asked</c>, then <c>-admitted</c>, <c>-outranked</c> (refused while a
    /// lesser own non-killing ask of the frame got a streak), <c>-window-spent</c> (refused by the own window, nothing lesser admitted) or <c>-refused-reason</c>.
    /// </summary>
    void GoreCuePriority(int fresh)
    {
        _cuePrioPoints.Clear(); _cuePrioIndex.Clear();
        int nearest = -1; float best = float.MaxValue;
        foreach (var a in _wfAsks)
        {
            if (!a.Own || a.Lethal || a.Deferred || a.Index >= fresh) continue;
            var p = _wfPending[a.Index];
            if (p.OwnDistance < best || p.OwnDistance == best && a.Index < nearest) { best = p.OwnDistance; nearest = a.Index; }
            _cuePrioPoints.Add(GsN(p.Chest)); _cuePrioIndex.Add(a.Index);
        }
        if (nearest < 0) return;
        int reticle = -1;
        if (_camera is { } cam && GodotObject.IsInstanceValid(cam))
        {
            int k = GoreStreakRules.PickReticle(_cuePrioPoints, GsN(cam.GlobalPosition), GsN(-cam.GlobalTransform.Basis.Z));
            if (k >= 0) reticle = _cuePrioIndex[k];
        }
        for (int n = 0; n < 2; n++)
        {
            int prio = n == 0 ? nearest : reticle;
            if (prio < 0 || n == 1 && prio == nearest) continue;
            CueAdd("wf.own.priority-asked");
            var why = _wfWhy[prio];
            if (why == GoreStreakRules.Refusal.None) { CueAdd("wf.own.priority-admitted"); continue; }
            bool lesser = false;
            foreach (var a in _wfAsks)
                if (a.Own && !a.Lethal && a.Index != nearest && a.Index != reticle && _wfWhy[a.Index] == GoreStreakRules.Refusal.None) { lesser = true; break; }
            CueAdd(lesser ? "wf.own.priority-outranked" : why == GoreStreakRules.Refusal.OwnWindow ? "wf.own.priority-window-spent" : $"wf.own.priority-refused-{why}");
        }
    }

    void GoreCueFinal(string kind, bool predicted, CueBlood blood, string streak, bool visibleStreak, bool arc = false)
    {
        if (!(predicted || blood == CueBlood.Played || visibleStreak || arc)) CueAdd($"wf.{kind}.MISSED-ANY");   // no cue at all, the swing arc counted
        CueAdd($"wf.{kind}.{streak}");
        CueAdd($"wf.{kind}.blood-{blood}");
        bool visible = predicted || blood == CueBlood.Played || visibleStreak;
        if (visible) { CueAdd($"wf.{kind}.cue"); if (!predicted && blood != CueBlood.Played && streak == "streak-Merge") CueAdd($"wf.{kind}.cue-only-by-merge"); return; }
        CueAdd($"wf.{kind}.MISSED");
        CueAdd($"wf.{kind}.MISSED.{streak}+blood-{blood}");
    }

    /// <summary>Classic Extended: an own confirmed health mark and what its streak did.</summary>
    void GoreCueClassic(string kind, string result)
    {
        if (!GoreCueDiagOn) return;
        CueAdd($"classic.{kind}.eligible");
        CueAdd($"classic.{kind}.{result}");
        if (result is not ("New" or "Upgrade" or "Merge")) CueAdd($"classic.{kind}.NOSTREAK");
    }
}
