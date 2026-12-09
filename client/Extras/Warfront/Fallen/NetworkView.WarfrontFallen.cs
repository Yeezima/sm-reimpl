using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmClient.Extras.Warfront.Fallen;
using SmNet;
using SmSim;
using SmSim.Extras.Warfront;

namespace SmClient;

/// <summary>
/// Death screen redesign M5 (lead 43; owner-approved 2026-12-01): Warfront's fallen screen on the networked view. While the viewer is downed or spectating as a fallen player (the stage model's fresh Down section),
/// <see cref="WarfrontFallenScreen"/> shows FALLEN with the phase's countdown, the six rows and the footer in the Classic screen's frame and scale; it replaces the "DOWN 12 S" label and the spectate strip (a held
/// joiner keeps the strip). The fade before the landing-zone return is the Classic rule (<see cref="SmClient.Looks.DeathFadeRules"/>: out over the last 2 s, black at the return, in over 1 s), on its own layer; a revive
/// in place has none. Bug batch 10 (owner 2026-12-09): the fade is <see cref="SmClient.Looks.DeathFadeLayers.Fade"/>, over the HUD, under the fallen screen (the death screen's layer), the squad panel (a menu,
/// review finding 2), the progression layer with its level-up picker, the map peeks and every menu. Switches: <c>--warfront-old-fallen</c> (the label, the strip, no fade, no panel: as before), and the Classic <c>--no-death-fade</c>. Test aid <c>--warfront-fallen-shots &lt;dir&gt;</c>.
/// Nothing runs outside a Warfront match; the core's Classic screen stays out of Warfront through <see cref="WarfrontDeathScreen"/>. <b>Added content; kind ours.</b>
/// </summary>
public partial class NetworkView
{
    /// <summary><c>--warfront-old-fallen</c>: Warfront's fallen state as before M5 (the "DOWN 12 S" label, the spectate strip; no fallen screen, no fade).</summary>
    static bool WarfrontOldFallen => DeathArgs.Contains("--warfront-old-fallen");
    /// <summary><c>--warfront-fallen-shots &lt;dir&gt;</c> (test aid): stills of the downed and spectating phases and a frame sequence round the landing-zone return.</summary>
    static readonly string? WarfrontFallenShots = CmdArg("warfront-fallen-shots");

    WarfrontFallenScreen? _wfFallen;
    DeathFade? _wfFade;
    WarfrontDownPhase _wfFallenPhase;

    /// <summary>Whether the fallen screen is on screen this frame (the battle banner and the leader-change line move out of its way).</summary>
    internal bool WarfrontFallenShown => _wfFallen is { Visible: true };

    /// <summary>
    /// The death hook's Warfront part (the dispatcher in client/Extras/NetworkView.Extras.cs calls it from the core's EXTRAS-HOOK): every death in a Warfront match is Warfront's, so the core's Classic screen
    /// (SLAIN, the killer panel, its fade) stays out; this file draws the fallen screen instead (or the old lines with <c>--warfront-old-fallen</c>).
    /// </summary>
    partial void WarfrontDeathScreen(PlayerState me, ref bool handled)   // WARFRONT-HOOK: the fallen screen (death screen M5)
    {
        if (WarfrontOn) handled = true;
    }

    /// <summary>Hides the screen and clears the fade at once (no Warfront match, or the connection is gone).</summary>
    void WarfrontFallenOff()
    {
        _wfFallen?.HideScreen();
        _wfFade?.Step(false, false, 0f, 0f);
        WarfrontXpUnderFade();
        _wfFallenPhase = WarfrontDownPhase.None;
    }

    /// <summary>
    /// The one writer of the progression layer's XP HUD opacity (<c>Hud.Modulate</c>; review b10 finding 1: two writers a frame, the last one won). Hidden (alpha 0) while the squad panel (F4) is open
    /// or the war map is held, so neither has the XP box and LEVEL banner over it (as before bug batch 10); otherwise 1 - the fade's, because the fade sits under the progression layer so its level-up
    /// picker stays usable (<see cref="SmClient.Looks.DeathFadeLayers"/>) and the XP box and banner are HUD, which goes dark with the black.
    /// </summary>
    void WarfrontXpUnderFade()
    {
        if (_wfProgression is not { } prog) return;
        bool aside = _wfSquad is { Panel.Visible: true } || _wfPeekHeld;
        float a = aside ? 0f : 1f - (_wfFade?.Alpha ?? 0f);
        if (prog.Hud.Modulate.A != a) prog.Hud.Modulate = new Color(1f, 1f, 1f, a);
    }

    /// <summary>Once a frame at the end of Warfront's frame (after the squad, the co-op and the Battle section are read).</summary>
    void WarfrontFallenFrame(PlayerState me, double dt)
    {
        if (_bot || Lean || _hudView is null) return;
        if (_client is not { Status: ClientStatus.Connected } client || Left || _config is null) { WarfrontFallenOff(); return; }
        var m = WarfrontModel;
        double now = _connectedFor;
        bool fresh = m.DownLine(now).Length > 0;
        var phase = fresh ? m.Down.Phase : WarfrontDownPhase.None;
        float seconds = fresh ? m.DownSecondsAt(now) : 0f;
        bool ended = client.Match.State == MatchState.Ended;
        bool on = !WarfrontOldFallen && Spectate is null && !Observe;

        // The fade before the landing-zone return (none for a revive in place).
        if (on && !NoDeathFade && !ended)
        {
            if (_wfFade is null) { _wfFade = new DeathFade { Name = "WarfrontFallenFade" }; AddChild(_wfFade); }
            var (fadePhase, fadeSeconds) = m.DownRunOn(now);   // review N5: a gap in the Down sections does not end the down phase for the fade
            var (enabled, dead, left) = WarfrontFallenModel.FadeStep(true, me.Alive, fadePhase, fadeSeconds);
            _wfFade.Step(enabled, dead, left, (float)dt);
        }
        else _wfFade?.Step(false, false, 0f, 0f);
        WarfrontXpUnderFade();

        if (phase != _wfFallenPhase)
        {
            GD.Print($"t {now:F1} s: warfront: fallen screen phase {_wfFallenPhase} -> {phase} ({seconds:F1} s left, alive {me.Alive}){(WarfrontOldFallen ? " (old fallen lines)" : "")}");
            _wfFallenPhase = phase;
        }
        bool show = on && !ended && !me.Alive && WarfrontFallenModel.Shows(phase) && !_boardUp && !PickerOpen && !PickerBusy && !_wfPeekHeld && !NoHud;
        if (!show)
        {
            _wfFallen?.HideScreen();
            if (_wfSquad is { } sq0 && !sq0.Hud.Visible) sq0.Hud.Visible = true;
            _wfProgression?.Hud.SetUnderFallen(false);
            WarfrontFallenShotsFrame(phase, seconds, me.Alive);
            return;
        }
        if (_wfFallen is null)
        {
            _wfFallen = new WarfrontFallenScreen();
            (_deathLayer ?? _hudView.GetParent()).AddChild(_wfFallen);   // bug batch 10: the death screen's layer beside the Classic view (the same virtual units), over the fallen fade; Hide HUD hides it by name
        }
        _wfFallen.Show(WarfrontFallenInputsNow(me, phase, seconds));
        if (_wfSquad is { } sq && sq.Hud.Visible) sq.Hud.Visible = false;   // the squad line and its feed sit where the panel is; the panel's SQUAD row says it
        _wfProgression?.Hud.SetUnderFallen(true);   // the LEVEL N banner (y 180) would sit on FALLEN: zone F while the screen is up (seen in the first real capture)
        WarfrontFallenShotsFrame(phase, seconds, me.Alive);
    }

    /// <summary>The six rows' data from what the client already has: the frame's players, the squad's roster, the Hub's target, the Battle section, the co-op's watch.</summary>
    WarfrontFallenInputs WarfrontFallenInputsNow(PlayerState me, WarfrontDownPhase phase, float seconds)
    {
        double now = _connectedFor;
        var helpers = new List<(string Name, float X, float Y, bool Standing)>();
        var brothers = new List<WarfrontFallenBrother>();
        foreach (var o in _lastOthers)
        {
            if (o.PlayerId <= 0 || o.PlayerId == me.PlayerId || o.Team != me.Team) continue;
            if (SmSim.Extras.Musou.Campaign.TfwContracts.IsPuppet(o.PlayerId) || WarfrontIsRetainer(o.PlayerId)) continue;   // the humans only (the allied pair and the pods' Marines are puppets)
            string name = HudName(o.PlayerId);
            brothers.Add(new WarfrontFallenBrother(name, o.Alive));
            helpers.Add((name, o.Position.X, o.Position.Y, o.Alive));
        }
        int standing = 0, down = 0, outOf = 0;
        if (_wfSquad is { } squad)
        {
            var model = squad.Model;
            foreach (int i in model.Indices)
                if (model.TrySample(i, now, out var s)) helpers.Add((model.NameOfIndex(i), s.Position.X, s.Position.Y, !s.Downed));
            (standing, _, down) = model.OwnCounts(now);
            outOf = model.OwnOut();
        }
        var hub = WarfrontModel.Hub;
        var view = hub.View;
        WarfrontFallenBattle? battle = null;
        var section = WarfrontBattleSection;
        if (view.CurrentTarget is { } t)
        {
            int lane = t.Lane;
            bool laneOk = lane >= 0 && lane < view.Fronts.Count;
            battle = new WarfrontFallenBattle(t.Kind, lane, laneOk ? view.Fronts[lane] : 0, laneOk && lane < view.Advanced.Count && view.Advanced[lane],
                section is { IsHq: true } hq ? hq.Wave : 0, section is { IsHq: true } hq2 ? hq2.Waves : 0, hub.FortressName);
        }
        else if (section is { } s2)
            battle = new WarfrontFallenBattle(s2.IsHq ? SmSim.Extras.Warfront.Campaign.WarfrontTargetKind.Hq : s2.IsFortress ? SmSim.Extras.Warfront.Campaign.WarfrontTargetKind.Fortress : SmSim.Extras.Warfront.Campaign.WarfrontTargetKind.Node,
                -1, 0, true, s2.IsHq ? s2.Wave : 0, s2.IsHq ? s2.Waves : 0, hub.FortressName);
        return new WarfrontFallenInputs
        {
            Phase = phase,
            SecondsLeft = seconds,
            Aid = WarfrontFallenModel.NearestAid(me.Position.X, me.Position.Y, helpers),
            SquadStanding = standing, SquadDown = down, SquadOut = outOf,
            Brothers = brothers,
            Battle = battle,
            WatchName = WarfrontCoop.WatchName,
            NextViewKey = "F",
        };
    }

    // ---- --warfront-fallen-shots <dir> (test aid: real windowed captures of the fallen screen) ----

    double _wfShotPhaseAt = double.NegativeInfinity, _wfShotFrameAt, _wfShotAliveAt = double.NegativeInfinity;
    WarfrontDownPhase _wfShotPhase;
    bool _wfShotTaken, _wfShotSeq;
    int _wfShotFrames;

    /// <summary>
    /// The test aid: a still 3 s into each fallen phase (<c>downed-WxH.png</c>, <c>spectating-WxH.png</c>), and from 4 s before the landing-zone return until 2 s after it a JPG every 1/12 s of wall time
    /// (<c>return\f00000.jpg</c> up; <c>ffmpeg -framerate 12</c> joins them). Each logged as <c>WFFALLEN</c>.
    /// </summary>
    void WarfrontFallenShotsFrame(WarfrontDownPhase phase, float seconds, bool alive)
    {
        if (WarfrontFallenShots is not { Length: > 0 } dir) return;
        double now = _connectedFor;
        if (phase != _wfShotPhase) { _wfShotPhase = phase; _wfShotPhaseAt = now; _wfShotTaken = false; }
        var size = GetViewport().GetVisibleRect().Size;
        if (WarfrontFallenModel.Shows(phase) && !_wfShotTaken && now - _wfShotPhaseAt >= 3.0)
        {
            _wfShotTaken = true;
            System.IO.Directory.CreateDirectory(dir);
            string file = System.IO.Path.Combine(dir, $"{(phase == WarfrontDownPhase.Downed ? "downed" : "spectating")}-{(int)size.X}x{(int)size.Y}.png");
            bool ok = GetViewport().GetTexture().GetImage().SavePng(file) == Error.Ok;
            var panel = _wfFallen?.FrameLayout?.Panel;
            GD.Print($"WFFALLEN shot {phase} {(ok ? "saved" : "FAILED")} {file}; shown {WarfrontFallenShown}; panel {panel}; rows {_wfFallen?.Rows.Count ?? 0}: {string.Join(" | ", _wfFallen?.Rows.Select(r => r.Caption + ": " + string.Join("  ", r.Segments.Select(s => s.Text))) ?? [])}");
        }
        // The return sequence: from 4 s before the spectating ends until 2 s alive.
        if (phase == WarfrontDownPhase.Spectator && seconds <= 4f) _wfShotSeq = true;
        if (alive && _wfShotSeq && double.IsNegativeInfinity(_wfShotAliveAt)) _wfShotAliveAt = now;
        if (_wfShotSeq && now - _wfShotFrameAt >= 1.0 / 12.0)
        {
            _wfShotFrameAt = now;
            string seq = System.IO.Path.Combine(dir, "return");
            System.IO.Directory.CreateDirectory(seq);
            GetViewport().GetTexture().GetImage().SaveJpg(System.IO.Path.Combine(seq, $"f{_wfShotFrames:D5}.jpg"), 0.88f);
            GD.Print($"WFFALLEN frame {_wfShotFrames} t {now:F2} phase {phase} left {seconds:F2} alive {alive} fade {_wfFade?.Alpha ?? 0f:F2}");
            _wfShotFrames++;
        }
        if (_wfShotSeq && !double.IsNegativeInfinity(_wfShotAliveAt) && now - _wfShotAliveAt > 2.0) { _wfShotSeq = false; GD.Print($"WFFALLEN return sequence done: {_wfShotFrames} frames"); }
    }
}
