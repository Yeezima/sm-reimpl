using System;
using System.Linq;
using Godot;
using SmContent;
using SmNet;
using SmSim;

namespace SmClient;

/// <summary>
/// Fidelity gap 9: the match sounds the original's scripts post and the first version missed. The Seize Ground ones (<see cref="SeizeSounds"/>, tested): the capture tick
/// <c>play_mp_point_being_captured</c> (and its stop) while the local player stands on a point that is moving or contested (on by default in Classic since capture-feedback-1220), <c>Play_Objective_Complete</c> when a point passes to the local
/// side, <c>Play_MP_Points_Total</c> when the local side's score rises; the events are the data's (<c>In_Game_Default</c>), the moments are ours (spec "Match sounds
/// (fidelity gap 9)"). The menus' sounds (<see cref="UiSounds"/>) are handed to this view when a match starts, so the in-match customizer's buttons sound through the match's
/// sound system. All of them play on one non-positioned emitter. <c>--log-sound match</c> prints each post with the voices it resolved to.
/// </summary>
public partial class NetworkView
{
    readonly SeizeSounds _seizeSounds = new();
    readonly PointCaptureStingers _pointStingers = new();
    Team[] _stingerOwners = [];
    SoundEmitter? _uiEmitter;
    bool _uiConnected;
    double _voiceLogAt, _censusAt;

    /// <summary>Once the sound system exists: the menus' buttons post through it (see <see cref="UiSounds.Redirect"/>).</summary>
    void ConnectUiSounds()
    {
        if (_uiConnected || _sound is null) return;
        _uiConnected = true;
        // A match started without the front end (--connect) has no menu node yet: make one to carry the picker's sounds (not for a bot: it has no menu).
        var ui = UiSounds.Current ?? (_bot ? null : UiSounds.Ensure(GetParent() ?? this, _gameDir, NoSound));
        ui?.Redirect(e => PostUiEvent(e, "ui"), this);
        if (!_bot) SmClient.Customizer.FocusGlow.Ensure(this);   // ui/focus-glow: the in-match menus' glow (a --connect run has no front end)
        if (CmdFlag("ui-sound-probe")) ui?.Play(UiSoundRules.Select);   // test aid: one menu sound through the redirect, for --log-sound ui
    }

    /// <summary>Posts an event on the non-positioned UI emitter; counted as <paramref name="kind"/>, logged with <c>--log-sound match</c> (or <c>ui</c>).</summary>
    SoundPlay? PostUiEvent(string eventName, string kind, bool once = false)
    {
        if (_sound is null) return null;
        _uiEmitter ??= new SoundEmitter { Label = "ui" };
        var play = _sound.Post(eventName, _uiEmitter, once: once);
        CountSound(kind);
        if (LogSound("match") || (kind == "ui" && LogSound("ui")))
            GD.Print($"MATCH SOUND t {_connectedFor:F3} {kind} event {eventName} | {VoicesText(play)}");
        return play;
    }

    bool? _seizeTicks, _noCaptureTick;
    /// <summary><c>--sound-seize-ticks</c> (restore switch, sound-hunt, owner 2026-10-31 "a sound heard over and over"): plays Seize Ground's score tick (a second apart while the side scores) again, and the capture tick in any match; default off. The objective-complete sound and the end tally stay.</summary>
    bool SeizeTicks => _seizeTicks ??= CmdFlag("sound-seize-ticks");
    /// <summary><c>--no-capture-tick</c> (rollback switch, capture-feedback-1220): no capture tick, as before 2026-12-20 (the tick is on by default in Classic since then, owner card "Yes, contested too").</summary>
    bool NoCaptureTick => _noCaptureTick ??= CmdFlag("no-capture-tick");
    /// <summary>capture-feedback-1220: the capture tick plays in this match (<see cref="SeizeSounds.CaptureTickOn"/>: on in Classic unless <c>--no-capture-tick</c>; <c>--sound-seize-ticks</c> forces it).</summary>
    bool CaptureTickOn => SeizeSounds.CaptureTickOn(SmClient.ImpactRules.PlayerHitFxRules.Classic(MatchExtras), NoCaptureTick, SeizeTicks);

    /// <summary>
    /// The index of the Seize Ground point the local living player stands in (-1: none, dead, or no Seize layout): the cylinder test of <c>SmSim.ControlPoint.Contains</c>, without a record per frame.
    /// The capture tick and the capture bar (capture-feedback-1220, <see cref="Hud.CapturePoint"/>) both read it.
    /// </summary>
    int OnPointIndex(PlayerState me)
    {
        if (!me.Alive || _client?.Scoreboard?.Seize is not { } layout) return -1;
        for (int i = 0; i < layout.Points.Length; i++)
        {
            ref readonly var p = ref layout.Points[i];
            float dx = me.Position.X - p.Center.X, dy = me.Position.Y - p.Center.Y;
            if (dx * dx + dy * dy <= p.Radius * p.Radius && MathF.Abs(me.Position.Z - p.Center.Z) <= p.HalfHeight) return i;
        }
        return -1;
    }

    bool? _captureStingers, _seizeObjectiveNoise;
    /// <summary><c>--no-capture-stingers</c> (restore switch, survey-extras 2026-12-08): no capture stingers, and <c>Play_Objective_Complete</c> plays again when a point passes to the own side, as before.</summary>
    bool CaptureStingers => _captureStingers ??= !CmdFlag("no-capture-stingers");
    /// <summary><c>--seize-objective-noise</c> (survey-extras): <c>Play_Objective_Complete</c> plays beside the friendly capture stinger (default: the stinger alone).</summary>
    bool SeizeObjectiveNoise => _seizeObjectiveNoise ??= CmdFlag("seize-objective-noise");

    /// <summary>Per frame in Seize Ground: the capture tick, the objective noise and the score tick.</summary>
    void SoundSeize(PlayerState me)
    {
        if (_sound is not null && LogSound("census") && _connectedFor >= _censusAt)
        {
            _censusAt = _connectedFor + 30.0;
            GD.Print($"CENSUS_T {_connectedFor:F0} playing {_sound.ActiveCount} voices-started {_sound.VoicesStarted} continuations {_sound.Continuations} steals {_sound.Steals}");
            foreach (var l in _sound.CensusLines()) GD.Print(l);
        }
        if (_sound is null || _client is not { Status: ClientStatus.Connected } client || !SeizeGround || client.Scoreboard?.Seize is not { } layout)
        {
            _seizeSounds.Reset();
            _pointStingers.Reset();
            return;
        }
        var points = client.Points;
        var match = client.Match;
        int inside = SeizeSounds.OnPointWhilePlaying(OnPointIndex(me), match.State);   // review-1 F1: no tick over the end screens (the sim's Contested flag stays latched after the end)
        int score = me.Team == Team.Chaos ? match.ChaosScore : me.Team == Team.SpaceMarines ? match.MarineScore : 0;
        if (LogSound("match") && _connectedFor >= _voiceLogAt)
        {
            _voiceLogAt = _connectedFor + 5.0;
            GD.Print($"MATCH VOICES t {_connectedFor:F1} {_sound.Summary(6)}");   // test aid: the live voice count must stay flat while nothing is posted
        }
        var events = _seizeSounds.Step(points, inside, me.Team, score, _connectedFor, SeizeSounds.MovingHoldFor(layout.CaptureTime, layout.NeutraliseTime));   // a buffer reused by the next step; review-1 F3: the hold follows the layout's times
        bool friendlySounded = false;   // review 2026-12-08: the objective noise gives way only to a friendly stinger that actually played (event and media present)
        // survey-extras (2026-12-08): the capture stingers play_mp_point_captured_friendly / _enemy when a point changes hands (MusicCues; --no-capture-stingers restores the sounds before).
        if (CaptureStingers)
        {
            if (_stingerOwners.Length != points.Count) _stingerOwners = new Team[points.Count];
            for (int i = 0; i < points.Count; i++) _stingerOwners[i] = points[i].Owner;
            var stingers = _pointStingers.Step(_stingerOwners, me.Team);
            for (int i = 0; i < stingers.Count; i++)
            {
                bool friendly = stingers[i] == MusicCues.PointCapturedFriendly;
                var play = PostUiEvent(stingers[i], friendly ? "capture stinger friendly" : "capture stinger enemy", once: true);
                if (friendly && _audio is { } audio && _sound is { } sound && MusicCues.Sounded(play, audio.HasMedia, sound.Playable)) friendlySounded = true;   // batch 8: media decoded and playable too
            }
        }
        for (int i = 0; i < events.Count; i++)
        {
            var ev = events[i];
            if (!SeizeSounds.Plays(ev.Kind, CaptureTickOn, SeizeTicks)) continue;   // capture-feedback-1220 (owner 2026-12-20): the capture tick on in Classic (--no-capture-tick: off); the score tick still off unless --sound-seize-ticks (sound hunt, 2026-10-31)
            if (ev.Kind == SeizeSoundKind.ObjectiveComplete && MusicCues.SuppressObjectiveNoise(CaptureStingers, SeizeObjectiveNoise, friendlySounded)) continue;   // survey-extras: the friendly capture stinger stands for the point passing to the own side (never silent: only when it played)
            PostUiEvent(SeizeSounds.EventOf(ev.Kind), ev.Kind switch
            {
                SeizeSoundKind.CaptureTick => "seize capture tick",
                SeizeSoundKind.CaptureStop => "seize capture stop",
                SeizeSoundKind.ObjectiveComplete => "seize objective complete",
                _ => "seize score tick",
            }, SeizeSounds.SingleShot(ev.Kind));
        }
    }

    /// <summary>Decodes ahead the Seize Ground events (a tick must not be late).</summary>
    void PrefetchMatchSounds()
    {
        if (_audio is null || _sound is null) return;
        var wems = new[] { SeizeSounds.CaptureTickEvent, SeizeSounds.ObjectiveCompleteEvent, SeizeSounds.PointsTotalEvent, MusicCues.PointCapturedFriendly, MusicCues.PointCapturedEnemy }
            .SelectMany(_audio.WemsOf).Distinct().ToList();   // survey-extras: the capture stingers' streamed music too (a voice later than 0.35 s is dropped); Warfront's level-up stinger is prefetched by its own extras
        _sound.Prefetch(wems);
    }
}
