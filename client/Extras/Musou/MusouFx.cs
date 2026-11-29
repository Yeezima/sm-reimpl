using System;
using System.Collections.Generic;
using Godot;
using SmContent;
using SmNet;
using SmNet.Extras.Musou;
using SmSim;
using SmSim.Extras.Musou;
using Num = System.Numerics;

namespace SmClient;

/// <summary>
/// Added content "Musou", MU3 on the client: the HUD (<see cref="MusouHud"/>), the hit feedback and the attack telegraphs, driven by the crowd
/// state's new events each frame (<see cref="MusouPresent"/>, from <c>NetworkView.Musou.cs</c>; only on a client that draws: never headless or on a lean bot).
/// <list type="bullet">
/// <item>Hit feedback: the match HUD's hit marker for the own hits on enemies (a head hit in its warm colour) and the kill marker for an own KO; at enemy hits
/// within <see cref="FxRange"/> the red splash of a body hit (<see cref="BloodSplashAt"/>) and, for an own shot, the weapon's own impact on broken armour (the
/// flesh-penetrating variant, <see cref="EffectCatalogue.Impact"/>), within the gore budget by source (<see cref="MusouGoreBudget"/>, NetworkView.MusouGoreBudget.cs; 16 a second shared before musou-net-budget).</item>
/// <item>Telegraphs (<see cref="MusouTelegraphs"/>): a faint wedge on the ground in front of an enemy winding up a melee blow (its reach and cone, filling over the
/// wind-up); the Warboss's Ground Slam as a ring of its radius filling over its wind-up, its Charge as a lane of its width to its end point; Waaagh! and the
/// enrage as call-outs with a screen flash. Their sounds are <c>NetworkView.MusouSounds.cs</c>.</item>
/// <item>The run's own score: the KOs and the points with the server's chain rule (<see cref="MusouRules.ChainSeconds"/>, <see cref="MusouRules.ChainStep"/>,
/// <see cref="MusouRules.ChainMax"/>) counted from the own KOs' death events (the points are not on the wire: an estimate that matches the server's while no
/// death event is lost); the KOs never fall below the scoreboard's kills.</item>
/// </list>
/// Test aid: <c>--musou-hud-demo [wave|break|boss|won|lost]</c> shows the HUD and the telegraphs with made-up values (the phase held, or a 20 s cycle;
/// a made-up enemy winds up beside the own player throughout).
/// All sizes, colours, limits and timings here are ours (kind: ours) except the boss's radius, width and wind-ups (design section B).
/// </summary>
public partial class NetworkView
{
    /// <summary>Enemy hits farther than this from the camera get no blood or impact (m, ours).</summary>
    const float FxRange = 30f;
    MusouHud? _musouHud;
    int _musouLivesMax;
    uint _musouRunTick;
    MusouTelegraphs? _musouTelegraphs;
    MusouDirectorView? _musouPrevDirector;
    double _musouDirectorAt;
    bool _musouEnraged;
    ushort _musouBossId;
    int _musouHitFx, _musouHitMarkers;
    readonly MusouScoreTracker _musouScore = new();
    string? _musouDemo;
    bool _musouDemoRead;

    /// <summary>
    /// The run's KOs, chain and points of the own player as the client counts them (the server's rule, <see cref="MusouDirector.OnKill"/>): a KO within
    /// <see cref="MusouRules.ChainSeconds"/> of the last (in server ticks) chains, the multiplier rises by <see cref="MusouRules.ChainStep"/> a chained KO up to
    /// <see cref="MusouRules.ChainMax"/>, and a KO earns its type's points times the multiplier.
    /// </summary>
    sealed class MusouScoreTracker
    {
        public int Kos, Points, Chain;
        public float Multiplier = 1f;
        public double LastAt = double.NegativeInfinity;
        uint _lastTick;

        public void Reset() { Kos = Points = Chain = 0; Multiplier = 1f; LastAt = double.NegativeInfinity; _lastTick = 0; }

        public void Ko(MusouEnemyType type, uint tick, double now, MusouRules rules, int tickRate)
        {
            long gap = Math.Abs((long)tick - _lastTick);
            bool chained = Kos > 0 && gap <= (long)MathF.Round(rules.ChainSeconds * tickRate);
            Chain = chained ? Chain + 1 : 0;
            Multiplier = MathF.Min(rules.ChainMax, 1f + rules.ChainStep * Chain);
            int index = (int)type;
            int points = index >= 0 && index < rules.Types.Count ? rules.Types[index].Points : 0;
            Points += (int)MathF.Round(points * Multiplier);
            Kos++;
            if (tick >= _lastTick) _lastTick = tick;
            LastAt = now;
        }

        /// <summary>The chain window's fraction left (0..1).</summary>
        public float Left(double now, MusouRules rules) => rules.ChainSeconds <= 0f ? 0f : (float)Math.Clamp(1.0 - (now - LastAt) / rules.ChainSeconds, 0.0, 1.0);
    }

    /// <summary>
    /// This frame's HUD, hit feedback and telegraphs (a client that draws only; before the crowd state's new events are taken). The view is single-use
    /// for Musou: its config (so <see cref="MusouActive"/>) is set once per connection; a new run on the same server is found from the director (back to
    /// waiting, out of a won or lost run, or the wave counting back; a late or repeated director is ignored by the crowd state) and forgets the crowd's enemies,
    /// the run's own counts and the telegraphs, keeping the new director and this frame's events. The events of a frame
    /// are always read (the KOs count even before the HUD or the game space exist); the effects only once both exist.
    /// </summary>
    void MusouPresent(PlayerState me, IReadOnlyList<MusouShown> shown, float delta)
    {
        if (_client is not { } client || _config is null) return;
        if (!_musouDemoRead) { _musouDemoRead = true; _musouDemo = CmdFlag("musou-hud-demo") ? CmdArg("musou-hud-demo") ?? "" : null; }
        if (_musouHud is null && _hudView is not null && _gameSpace is not null)
        {
            _musouHud = new MusouHud();
            _hudView.AddChild(_musouHud);
            _musouTelegraphs = new MusouTelegraphs { Name = "MusouTelegraphs" };
            _gameSpace.AddChild(_musouTelegraphs);
            GD.Print("musou: HUD and telegraphs added");
        }
        double now = _connectedFor;
        var rules = _config.MusouRules ?? MusouRules.Default;
        var boss = rules.Boss;
        int ownId = client.PlayerId;
        var camera = _camera is null ? Num.Vector3.Zero : new Num.Vector3(_camera.GlobalPosition.X, -_camera.GlobalPosition.Z, _camera.GlobalPosition.Y);   // Godot to game space
        _musouGore.Refill((float)delta);   // musou-net-budget: the gore budget by source (NetworkView.MusouGoreBudget.cs)
        MusouGoreBudgetLog();
        MusouContactFrame(delta);   // combat feel: budgets, expiry, the log (NetworkView.MusouContact.cs)
        bool present = _musouHud is not null && _musouTelegraphs is not null;

        // The director: a new run forgets the crowd's enemies, the run's own counts and the telegraphs.
        var d = _musouState.Director;
        if (d is { } dir && !Nullable.Equals(dir, _musouPrevDirector))
        {
            if (_musouPrevDirector is { } prev && MusouNewRun(prev, dir))
            {
                _musouScore.Reset();
                _musouLivesMax = 0;
                _musouEnraged = false;
                _musouRunTick = _musouState.NewestTick;   // a scoreboard older than this still counts the last run's kills
                _musouTelegraphs?.Clear();
                _musouState.ForgetEnemies();   // the server cleared its pool without deaths: no enemy of the last run lingers for the silence time
            }
            if (dir.BossId != _musouBossId) { _musouBossId = dir.BossId; _musouEnraged = false; }
            _musouPrevDirector = dir;
            _musouDirectorAt = now;
        }

        // Events: the score always; the hit marker, the effects and the telegraphs once the HUD is there.
        var events = _musouState.NewEvents;
        for (int k = 0; k < shown.Count; k++) _musouTypeOf[shown[k].Id] = shown[k].Type;   // the type of an enemy the blow that killed it can still name
        for (int i = 0; i < events.Count; i++)
        {
            var e = events[i];
            switch (e.Kind)
            {
                case MusouEventKind.Hit:
                    if (e.Player == ownId && e.Player != 0 && _musouHud is { } own && own.IsBoss(e.Enemy)) own.Data.HitAt[e.Enemy] = now;   // the boss column's priority: the own player's hits on bosses only (MusouHud.BossColumn.cs)
                    if (!present) break;
                    if (e.Player == ownId) { _hudView?.ShowHitMarker(false, e.Value == 2); _musouHitMarkers++; }
                    if (MusouWeirdboyShieldHit(e, shown)) break;   // the Weirdboy's shield took it: its pulse, no blood (NetworkView.MusouWeirdboy.cs)
                    GoreCueBeforeWarfrontHit(e.Player == ownId);   // DIAG diag/gore-cues-1129 (counting only)
                    MusouHitFx(e, shown, camera, own: e.Player == ownId, me);
                    GoreCueAfterWarfrontHit(e.Player == ownId, e.Value);   // DIAG
                    MusouRecoil(e, shown, me);   // combat feel: the rank and file pushed back from the blow (NetworkView.MusouContact.cs)
                    MusouOrkFlinchHit(e, shown, me);   // Ork hit reactions (owner 2026-11-13): the Ork flinches away from the hit (NetworkView.MusouOrkFlinch.cs)
                    break;
                case MusouEventKind.Death:
                    var (_, type) = MusouDeathOf(e);
                    if (e.Player == ownId && e.Player != 0)
                    {
                        if (present) _hudView?.ShowHitMarker(true);
                        _musouScore.Ko(type, e.Tick, now, rules, _config.TickRate);
                    }
                    break;
                case MusouEventKind.Telegraph:
                    if (present) MusouTelegraph(e, shown, camera, boss);
                    break;
            }
        }
        if (_musouHud is null || _musouTelegraphs is null) return;
        _musouHud.Fed();
        _musouHud.Visible = _endPhase == MatchEndPhase.Splash;   // the match's own end screens after the splash (count-up, record, scoreboard) cover the screen

        // The match HUD's score box: Musou has no team scores (the owner, 2026-11-01: removed; the KOs and points are in the run panel).
        if (_hudView is not null) _hudView.Data.NoScorePanel = true;
        // The owner, 2026-11-10 ("Bottom left, approve"): the own armour and health bar bottom left, over the Boss Ork bars (MusouHudLayout); --musou-old-hud: the original's top centre.
        if (_hudView is not null) _hudView.Data.VitalsCorner = MusouHudLayout.Old ? null : MusouHudLayout.VitalsCorner;
        // The owner, 2026-11-12: the weapon and equipment panel in the bottom right corner, the same distance from the edges as the own bar's from the bottom left (MusouHudLayout.CornerMargin);
        // --musou-old-hud-layout and --musou-old-hud: the match HUD's place.
        if (_hudView is not null) _hudView.Data.WeaponBoxCorner = MusouHudLayout.WeaponBoxCorner;

        // The HUD's frame.
        var f = _musouHud.Data;
        f.Now = now;
        f.Director = d;
        f.Alive = me.Alive;
        float rate = Math.Max(1, _config.TickRate);
        f.BreakLeft = d is { } b ? (float)Math.Max(0.0, b.BreakTicksLeft / rate - (now - _musouDirectorAt)) : 0f;
        // The scoreboard's kills are the server's KOs (reset when a run's round starts: World.StartRound); one from before this run's start is stale.
        int boardKills = 0;
        if (client.Scoreboard is { } board && board.ServerTick >= _musouRunTick)
            foreach (var entry in board.Players) if (entry.PlayerId == ownId) boardKills = entry.Kills;
        f.Kos = Math.Max(_musouScore.Kos, boardKills);
        f.Points = _musouScore.Points;
        f.Chain = _musouScore.Chain;
        f.Multiplier = _musouScore.Multiplier;
        f.ChainLeft = _musouScore.Left(now, rules);
        f.BossEnraged = _musouEnraged || d is { BossId: > 0, BossMaxHealth: > 0f } bb && bb.BossHealth < boss.EnrageBelow * bb.BossMaxHealth;
        if (d is { } l) _musouLivesMax = Math.Max(_musouLivesMax, l.Lives);
        f.LivesMax = _musouLivesMax;
        // After a won or lost run the match has ended: the server starts the next run when the match's restart time runs out (World.Musou: Ended, then warm-up).
        f.NextRunIn = client.Match.State == MatchState.Ended ? (float)SecondsLeft(client.Match) : -1f;
        if (_musouDemo is not null)
        {
            MusouDemo(f, me, rules, now);
            // A made-up Boy winding up beside the own player, again and again (its wedge on the ground).
            _musouDemoShown.Clear();
            _musouDemoShown.AddRange(shown);
            var beside = me.Position + new Num.Vector3(MathF.Cos(me.Yaw), MathF.Sin(me.Yaw), 0f) * 2.5f;
            _musouDemoShown.Add(new MusouShown(ushort.MaxValue, beside, me.Yaw + MathF.PI / 2f, MusouEnemyType.Boy, MusouEnemyState.WindUp, (float)(now % 0.6)));
            shown = _musouDemoShown;
        }

        _musouTelegraphs.Wedges = _tfwState.War is null;   // the owner, 2026-11-06: no melee wedges under the Orks in Musou Mode (the 5-wave run keeps them; the boss's rings and lanes stay)
        _musouTelegraphs.Frame(shown, camera, rules, delta);
        MusouWeirdboyFrame(shown);   // his shield and his coming (NetworkView.MusouWeirdboy.cs)
        MusouS2Frame(shown, delta);   // the rockets, the warning, the fuses (NetworkView.MusouSquigRokkit.cs)
        MusouStormboyFrame(shown);   // expansion S3: the Stormboys' packs and thrust (NetworkView.MusouStormboy.cs)
        MusouMekFrame(shown, delta);   // expansion S4: the Meks' wrenches and their contraptions (Meks/NetworkView.MusouMeks.cs)
    }

    /// <summary>Whether the director went from <paramref name="prev"/> into a new run: back to waiting, out of a won or lost run, or the wave counting back.</summary>
    static bool MusouNewRun(in MusouDirectorView prev, in MusouDirectorView dir) =>
        dir.Phase == MusouPhase.Waiting && prev.Phase != MusouPhase.Waiting
        || prev.Phase is MusouPhase.Won or MusouPhase.Lost && dir.Phase is not (MusouPhase.Won or MusouPhase.Lost)
        || dir.Wave < prev.Wave;

    /// <summary>
    /// A death's place and type: where and what the crowd last showed (its body this frame); for an enemy this client never saw, far away (no voice) and a Boy
    /// (its points an estimate).
    /// </summary>
    (Num.Vector3 Place, MusouEnemyType Type) MusouDeathOf(in MusouEvent e)
    {
        var deaths = _musouState.NewDeaths;
        for (int i = 0; i < deaths.Count; i++)
            if (deaths[i].Id == e.Enemy && deaths[i].Tick == e.Tick) return (deaths[i].Position, deaths[i].Type);
        return (new Num.Vector3(float.MaxValue), MusouEnemyType.Boy);
    }

    static int MusouFind(IReadOnlyList<MusouShown> shown, ushort id)
    {
        int lo = 0, hi = shown.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            int c = shown[mid].Id.CompareTo(id);
            if (c == 0) return mid;
            if (c < 0) lo = mid + 1; else hi = mid - 1;
        }
        return -1;
    }

    /// <summary>The blood and the own weapon's flesh impact at an enemy hit (within <see cref="FxRange"/>, within the budget).</summary>
    void MusouHitFx(in MusouEvent e, IReadOnlyList<MusouShown> shown, Num.Vector3 camera, bool own, PlayerState me)
    {
        var at = e.Vector;
        int i = MusouFind(shown, e.Enemy);
        // A hit reported at the feet (the enemy's place) is raised to the chest; a real hit point higher up stays.
        if (i >= 0 && at.Z < shown[i].Position.Z + 0.5f) at = new Num.Vector3(at.X, at.Y, shown[i].Position.Z + 1.1f);
        else if (i < 0 && own) at = new Num.Vector3(at.X, at.Y, at.Z + 1.1f);
        bool? material = _musouTypeOf.TryGetValue(e.Enemy, out var hitType) ? MusouFleshRule.Material(hitType) : null;   // owner 2026-11-04: an unarmoured Ork's hit is always the flesh case
        bool predicted = own && MusouContactShown(e);
        _cuePredicted = predicted;   // DIAG   // combat feel (2026-11-09): this contact was shown at the prediction (NetworkView.MusouContact.cs): no second slash, flash, shake, impact or sound
        if (e.Value == 3 && !predicted) MusouMeleeSlash(e, at, camera, own, me);   // the red / blue slash and the small own-hit shake (NetworkView.MusouSlash.cs)
        if (e.Value == 3 && !predicted) { MusouPowerFlash(e, at, camera, me); MusouMeleeHitSound(e, at, camera, me, material); }   // fx/power-flash: a power weapon's cleave (the swing's budget caps the bursts)
        // The own weapon's hit sound on the enemy (hit-scan weapons; the killing blow included): the flesh case for an unarmoured Ork, the usual armour rule otherwise (owner 2026-11-04).
        // Combat feel: one sound a shot and a budget a second (a piercing shot or a burst no longer stacks identical sounds), none for a contact already sounded.
        if (own && !predicted && e.Value is 1 or 2 && !NoSound && Loadouts.InHand(_config!, me) is { Delivery: DeliveryKind.Raycast } gun && _soundTriggers?.HitSound(gun.Name) is { } gunHit
            && (MusouOldContact || MusouGunSoundTake(e.Tick)))
        {
            var emitter = new SoundEmitter { Position = ToGodot(at), Label = "musou enemy hit", OneShot = true };
            PostPlayerHitSound(gunHit, emitter, ImpactSounds.ImpactOffset(ImpactTreatmentArg, gunHit, hitScan: true), material);
            CountSound("body hit");
            MusouStalkerConfirm(gun.Name, material == true);   // sound/stalker-hit-confirm: the stalker's confirm on the shooter
            MusouBolterFirstHit(gun.Name, emitter.Position);   // musou/audio-pass: a bolter rifle's wet smack, then the explosion, on the first Ork the shot hits (once a shot, as the hit sound)
        }
        StreakWarfrontHit(e, at, own, me, shown, camera);   // gore-streak: Warfront's blood streak on every health hit (Extras/Gore/NetworkView.WarfrontStreak.cs; nothing in Musou Mode alone)
        if (predicted && e.Value is 1 or 2) { _cueBlood = CueBlood.Predicted; return; }   // DIAG: _cueBlood; the shot's impact was drawn at the shot (a kill's gore is the death's, elsewhere)
        var source = MusouGoreSourceOf(e.Player);
        _musouGoreHits[(int)source]++;
        float reach = MusouOldGoreBudget ? FxRange : MusouGorePriority.HitMetres(source);   // musou-net-budget: the own hits reach 60 m, the allies' 40 (30 for all before)
        if (Num.Vector3.DistanceSquared(at, camera) > reach * reach) { _musouGoreHitsFar[(int)source]++; _cueBlood = CueBlood.Far; return; }
        if (StreakWarfrontTokenKept(e, source)) { _cueBlood = CueBlood.NoToken; return; }   // DIAG: _cueBlood   // gore-cues (owner 2026-11-30): an own or allied hit that plays no Ork blood takes no token (Extras/Gore/NetworkView.WarfrontCuePriority.cs; Warfront only)
        if (!_musouGore.TakeHit(source)) { _cueBlood = CueBlood.Budget; return; }   // DIAG: _cueBlood   // musou-net-budget: the own hits first, then the allies', then the rest (one shared bucket of 16 a second before)
        _musouHitFx++;
        var end = ToGodot(at);
        var from = _camera?.GlobalPosition ?? end + Vector3.Up;
        var dir = (end - from).Normalized();
        if (GoreOff) BloodSplashAt(end, dir, 0.0);   // the gore draws the blood (dark, from the same hit); the faithful red glow only when the gore is off
        if (OrkBloodOn)   // gore-original: every shooter's hit plays its weapon's own impact for the Ork's flesh (NetworkView.OrkBlood.cs)
        {
            if (e.Value is 1 or 2 && e.Player != 0) _cueBlood = CueBlood.Played;   // DIAG
            if (e.Value is 1 or 2 && e.Player != 0) OrkBloodHit(own ? me : MusouPlayerState(e.Player), e.Value == 2, _musouTypeOf.TryGetValue(e.Enemy, out var shotType) && !GoreOrk(shotType), end, dir, at, MusouGoreFxPriority(source));
            return;
        }
        if (!own || e.Value == 3 || _fx is null || _catalogue is null || Loadouts.InHand(_config!, me) is not { } weapon) return;
        var plays = _catalogue.Impact(weapon.Name, e.Value == 2 ? ShotHit.Head : ShotHit.Body, 0, armourUp: false);
        if (plays.Count > 0) _cueBlood = CueBlood.Played;   // DIAG
        for (int k = 0; k < plays.Count; k++)
            if (plays[k] is var p) _fx.Play(p.Name, end - dir * 0.05f, AxesFromY(-dir), p.Scale <= 0f ? 1f : p.Scale, null, null, p.Lifetime, 0.0, false, 0);
    }

    /// <summary>fx/power-flash: the flash of a melee hit (marker 3) by a player holding a power weapon, on the enemy at <paramref name="at"/> (game space); within <see cref="FxRange"/> only.</summary>
    void MusouPowerFlash(in MusouEvent e, Num.Vector3 at, Num.Vector3 camera, PlayerState me)
    {
        if (e.Player == 0 || _client is null || Num.Vector3.DistanceSquared(at, camera) > FxRange * FxRange) return;
        PlayerState? attacker = e.Player == _client.PlayerId ? me : null;
        if (attacker is null) for (int k = 0; k < _lastOthers.Count; k++) if (_lastOthers[k].PlayerId == e.Player) { attacker = _lastOthers[k]; break; }
        if (attacker is not { } who || MeleeWargear(who) is not { } wargear) return;
        var contact = ToGodot(at);
        var toward = ToGodot(who.Position) - contact; toward.Y = 0f;
        PowerHit(e.Player, wargear, contact, (toward.LengthSquared() > 1e-6f ? toward.Normalized() : Vector3.Up) + Vector3.Up * 0.3f, "musou hit");
    }

    /// <summary>
    /// sound/original-hits: the hit sound of a melee hit (marker 3) on a Musou enemy at <paramref name="at"/> (game space): the data's event for the attacker's strike, the first hit of a swing as the
    /// primary target and the further ones as secondary targets; one swing sounds at most three times (ours). The own player's primary hit was sounded at the strike (OwnStrikeHitSound).
    /// With <c>--generated-melee-hit-sound</c> the generated sound instead (fx/melee-hit-sound).
    /// </summary>
    readonly SmClient.ImpactRules.PowerFlashRules.Budget _musouHitSoundSwing = new();
    void MusouMeleeHitSound(in MusouEvent e, Num.Vector3 at, Num.Vector3 camera, PlayerState me, bool? material)
    {
        if (e.Player == 0 || _client is null || Num.Vector3.DistanceSquared(at, camera) > FxRange * FxRange) return;
        bool own = e.Player == _client.PlayerId;
        PlayerState? attacker = own ? me : null;
        if (attacker is null) for (int k = 0; k < _lastOthers.Count; k++) if (_lastOthers[k].PlayerId == e.Player) { attacker = _lastOthers[k]; break; }
        if (attacker is not { } who) return;
        var synth = ProceduralHitSound(who, charge: false, dash: false);
        if (synth is not null && own && OwnStrikeSounded) return;   // already played at the strike (OwnStrikeHitSound)
        if (synth is null && NoMeleeSounds) return;
        var burst = _musouHitSoundSwing.Take(e.Player, _connectedFor);
        bool secondary = burst != SmClient.ImpactRules.PowerBurst.Lead;
        if (!secondary) { _musouHitSoundsThisSwing = 0; if (synth is null && own && OwnStrikeSounded) return; }
        else if (burst != SmClient.ImpactRules.PowerBurst.Small || ++_musouHitSoundsThisSwing > 2) return;
        if (synth is { } s)
        {
            string played = PlayProceduralHit(s, ToGodot(at), $"musou melee hit by P{e.Player}");
            CountSound("melee hit");
            if (LogSound("melee")) GD.Print($"MELEE HIT SOUND t {_connectedFor:F3} P{e.Player} musou hit event {played}");
        }
        else PostDataMeleeHit(who, who.MeleeHeavy, who.MeleeStep, secondary, "a Musou enemy", ToGodot(at), "musou hit", material);
    }
    int _musouHitSoundsThisSwing;
    /// <summary>The type of each enemy last shown by id (ids are reused within the pool's capacity).</summary>
    readonly Dictionary<ushort, MusouEnemyType> _musouTypeOf = new();

    /// <summary>
    /// Another player's ranged hit on a Musou enemy (the core <c>SoundShot</c> path; the server's shot record says unarmoured for every enemy): the shown enemy the hit's end lies in (the core's
    /// <c>VictimAt</c> reach) names the material by <see cref="MusouFleshRule"/>, so an observer hears what the shooter does. A player victim keeps the core's answer.
    /// </summary>
    void MusouShotMaterial(ShotView shot, int victim, ref bool? armoured)
    {
        if (!MusouActive || victim >= 0 || shot.Hit is not (ShotHit.Body or ShotHit.Head)) return;
        float best = 1f; MusouEnemyType? type = null;
        for (int i = 0; i < _tfwShown.Count; i++)
        {
            var e = _tfwShown[i];
            float dz = shot.End.Z - e.Position.Z, dx = shot.End.X - e.Position.X, dy = shot.End.Y - e.Position.Y;
            if (dz < -0.3f || dz > 2.4f) continue;
            float score = MathF.Sqrt(dx * dx + dy * dy) / 1.3f;
            if (score < best) { best = score; type = e.Type; }
        }
        if (type is { } t) armoured = MusouFleshRule.Material(t);
    }

    /// <summary>The nearest shown enemy the own strike should reach (game space, its chest): the cleave's rule (<see cref="MusouCombatRules"/>), for the hit sound at the strike.</summary>
    void MusouMeleeTarget(PlayerState me, MeleeStep step, ref Num.Vector3? at, ref bool? armoured)
    {
        if (!MusouActive || _config is null) return;
        var rules = MusouCombatRules.Default;
        float reach = rules.CleaveRange(_config.MeleeRange, step.TrackToHit);
        float minCos = MathF.Cos(MathF.Min(180f, _config.MeleeConeDegrees * rules.CleaveConeScale) * MathF.PI / 180f);
        if (_tfwState.War is not null) { reach *= SmSim.Extras.Musou.Campaign.TfwCombatRules.Default.CleaveReachScale * SmSim.Extras.Musou.Campaign.TfwCombatRules.Default.PlayerCleaveReachScale; minCos = SmSim.Extras.Musou.Campaign.TfwCombatRules.Default.CleaveMinCos; }   // owner 2026-11-09; x0.6, owner 2026-11-11
        var forward = new Num.Vector2(-MathF.Sin(me.Yaw), MathF.Cos(me.Yaw));
        float best = float.PositiveInfinity;
        for (int i = 0; i < _tfwShown.Count; i++)
        {
            var e = _tfwShown[i];
            var offset = e.Position - me.Position;
            float distance = new Num.Vector2(offset.X, offset.Y).Length();
            if (distance > reach || distance >= best || MathF.Abs(offset.Z) > _config.MeleeVerticalReach) continue;
            if (distance > 1e-4f && Num.Vector2.Dot(new Num.Vector2(offset.X, offset.Y) / distance, forward) < minCos) continue;
            var chest = new Num.Vector3(e.Position.X, e.Position.Y, e.Position.Z + GoreChestHeight(e.Type));
            if (_client?.Collision is { } world)   // as the cleave: no hit through a wall
            {
                var eye = me.Position + new Num.Vector3(0f, 0f, _config.EyeHeight);
                float length = Num.Vector3.Distance(eye, chest);
                if (length > 1e-4f && world.Weapons.Raycast(eye, (chest - eye) / length, length) is { } wall && wall.Distance < length) continue;
            }
            best = distance;
            at = chest;
            armoured = MusouFleshRule.Material(e.Type);
        }
    }

    /// <summary>A telegraph: the boss's ring, lane and call-outs.</summary>
    void MusouTelegraph(in MusouEvent e, IReadOnlyList<MusouShown> shown, Num.Vector3 camera, MusouBossRules boss)
    {
        if (e.Value == MusouGunBurst.Cue || e.Value == MusouBigShoota.BurstCue) return;   // a gun Ork's burst begins: its rounds are built in NetworkView.MusouGuns.cs
        if (MusouWeirdboyCue(e, shown)) return;   // the Weirdboy's bolts, shield, teleport and summons (NetworkView.MusouWeirdboy.cs)
        if (MusouS2Cue(e, shown)) return;   // expansion S2: the Bomb Squig's and the Rokkit Boy's cues (NetworkView.MusouSquigRokkit.cs)
        if (MusouStormboyCue(e, shown)) return;
        if (MusouMekCue(e, shown)) return;   // expansion S4: the Scrap Meks' contraptions (Meks/NetworkView.MusouMeks.cs)   // expansion S3: the Stormboys' hops and crashes, the Big Shoota's steam (NetworkView.MusouStormboy.cs)
        int i = MusouFind(shown, e.Enemy);
        var from = i >= 0 ? shown[i].Position : e.Vector;
        switch ((MusouBossAbility)e.Value)
        {
            case MusouBossAbility.GroundSlam:
                _musouTelegraphs?.Ring(e.Vector, boss.SlamRadius, boss.SlamWindUp);
                break;
            case MusouBossAbility.Charge:
                _musouTelegraphs?.Lane(from, e.Vector, boss.ChargeWidth, boss.ChargeWindUp);
                break;
            case MusouBossAbility.Waaagh:
                _musouHud?.Waaagh();
                break;
            case MusouBossAbility.Enrage:
                _musouEnraged = true;
                _musouHud?.Enraged();
                break;
            default:   // MusouSim.MeleeWindUpTelegraph: the wedge comes from the enemy's state (MusouTelegraphs)
                break;
        }
    }

    /// <summary>The note for the 10 s log line.</summary>
    string MusouPresentNote() => (_musouHud is null ? "hud none" : $"hud on, hit markers {_musouHitMarkers}, hit fx {_musouHitFx}, " +
                                                                  $"telegraphs {_musouTelegraphs?.Shown ?? 0}, KOs {_musouScore.Kos} pts {_musouScore.Points}") + "; " + MusouStormboyNote() + "; " + MusouMekNote() + "; " + MusouPowerupsInfoLine();

    /// <summary><c>--musou-hud-demo</c>: made-up values for screenshots (the phase held, or wave, break, boss, won, lost in turn every 4 s).</summary>
    void MusouDemo(MusouHud.Frame f, PlayerState me, MusouRules rules, double now)
    {
        int cycle = (int)(now / 4.0);
        string phase = _musouDemo is { Length: > 0 } held ? held : DemoPhases[cycle % DemoPhases.Length];
        bool fresh = _musouDemoPhase != phase || cycle != _musouDemoCycle;   // a held boss phase replays its telegraphs every 4 s
        _musouDemoPhase = phase;
        _musouDemoCycle = cycle;
        var box = f.Director?.Box ?? new MusouBox(new Num.Vector3(-100f), new Num.Vector3(100f));
        if (phase == "campaign")
        {
            // Musou Mode's battle with every element of its HUD on (2026-11-10, the edge layout's screenshots): the real director with a made-up commander, the chain and a
            // call-out every 4 s; the Boss Orks, the on-point bar and the drop prompt are the war's (MusouHudDemoCampaign, Tfw/NetworkView.Tfw.cs).
            if (f.Director is { } real) f.Director = real with { BossId = 77, BossHealth = 2480f, BossMaxHealth = 4000f };
            f.Kos = 214; f.Points = 3120;
            f.Chain = 6; f.Multiplier = MathF.Min(rules.ChainMax, 1f + rules.ChainStep * 6); f.ChainLeft = 0.65f;
            if (fresh) _musouHud?.CallOut(cycle % 2 == 0 ? "BOSS ORK INCOMING" : "WAAAGH!", new Color(1f, 0.45f, 0.05f), 3.8);
            return;
        }
        f.Director = phase switch
        {
            "break" => new MusouDirectorView(2, 5, MusouPhase.Break, (ushort)(12 * _config!.TickRate), 0, 0, 0, 0f, 0f, 5, box),
            "boss" => new MusouDirectorView(5, 5, MusouPhase.Boss, 0, 41, 41, 77, 2480f, 4000f, 3, box),
            "won" => new MusouDirectorView(5, 5, MusouPhase.Won, 0, 0, 0, 0, 0f, 4000f, 2, box),
            "lost" => new MusouDirectorView(4, 5, MusouPhase.Lost, 0, 112, 112, 0, 0f, 0f, 0, box),
            _ => new MusouDirectorView(3, 5, MusouPhase.Wave, 0, 87, 64, 0, 0f, 0f, 4, box),
        };
        f.LivesMax = 5;
        f.NextRunIn = phase is "won" or "lost" ? 15f - (float)(now % 4.0) : -1f;
        f.BreakLeft = 12f - (float)(now % 4.0);
        f.Kos = 214; f.Points = 3120;
        f.Chain = 6; f.Multiplier = MathF.Min(rules.ChainMax, 1f + rules.ChainStep * 6); f.ChainLeft = 0.65f;
        f.BossEnraged = false;
        if (phase == "boss" && fresh)
        {
            _musouHud?.Waaagh();
            float yaw = me.Yaw;
            var ahead = new Num.Vector3(-MathF.Sin(yaw), MathF.Cos(yaw), 0f);
            var side = new Num.Vector3(ahead.Y, -ahead.X, 0f);
            _musouTelegraphs?.Ring(me.Position + ahead * 9f, rules.Boss.SlamRadius, 3.5f);
            _musouTelegraphs?.Lane(me.Position + ahead * 6f + side * 7f, me.Position + ahead * 10f - side * 8f, rules.Boss.ChargeWidth, 3.5f);
        }
    }

    static readonly string[] DemoPhases = ["wave", "break", "boss", "won", "lost"];
    string? _musouDemoPhase;
    int _musouDemoCycle = -1;
    readonly List<MusouShown> _musouDemoShown = new();
}

/// <summary>
/// Added content "Musou": the attack telegraphs on the ground (in game space, a child of the view's game space): rings (the Warboss's Ground Slam), lanes (its
/// Charge) and the faint wedges of the enemies' melee wind-ups (from their shown state: reach and cone of their type, at most <see cref="MaxWedges"/> within
/// <see cref="WedgeRange"/>). Each is a flat quad with a small shader of its own (a fill grows over the wind-up; it fades after). Ours.
/// </summary>
public sealed partial class MusouTelegraphs : Node3D
{
    public const int MaxWedges = 24, MaxMarks = 6;
    public const float WedgeRange = 25f;
    /// <summary>How long a ring or lane stays after its wind-up (s), and how high above the floor marks lie (m).</summary>
    const double After = 0.3;
    const float Lift = 0.06f;

    const string ShaderCode = @"shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled, fog_disabled;
uniform vec4 tint : source_color = vec4(1.0, 0.25, 0.05, 1.0);
uniform float fill = 0.0;
uniform float shape = 0.0;
uniform float half_angle = 0.5;
uniform float fade = 1.0;
void fragment() {
	vec2 p = vec2(UV.x * 2.0 - 1.0, 1.0 - UV.y * 2.0);
	float a = 0.0;
	if (shape < 0.5) {
		float r = length(p);
		if (r > 1.0) discard;
		float rim = smoothstep(0.9, 0.96, r);
		float front = 1.0 - smoothstep(0.0, 0.025, abs(r - fill));
		a = max(rim * 0.95, max(r < fill ? 0.28 : 0.1, front * 0.85));
	} else if (shape < 1.5) {
		float t = (p.y + 1.0) * 0.5;
		float rim = smoothstep(0.78, 0.9, abs(p.x));
		float chevron = step(0.6, fract(p.y * 3.0 - abs(p.x) * 0.6 - TIME * 2.5)) * 0.14;
		a = max(rim * 0.9, (t < fill ? 0.34 : 0.1) + chevron);
	} else {
		float r = length(p);
		float ang = abs(atan(p.x, p.y));
		if (r > 1.0 || r < 0.15 || ang > half_angle) discard;
		float rim = smoothstep(0.86, 0.97, r);
		a = max(rim * 0.6, r < fill ? 0.26 : 0.07);
	}
	ALBEDO = tint.rgb;
	ALPHA = clamp(a, 0.0, 1.0) * tint.a * fade;
}";

    sealed class Mark
    {
        public required MeshInstance3D Node;
        public required ShaderMaterial Material;
        public double Start, WindUp;
        public bool Used;
    }

    static Shader? _shader;
    static QuadMesh? _quad;
    // The shader's parameter names, made once (a string would be turned into a StringName at every call).
    static readonly StringName FillName = "fill", FadeName = "fade", ShapeName = "shape", TintName = "tint", HalfAngleName = "half_angle";
    static readonly Color MarkTint = new(1f, 0.22f, 0.04f, 1f), WedgeTint = new(1f, 0.3f, 0.06f, 1f);
    readonly List<Mark> _marks = new(), _wedges = new();
    double _time;
    ulong _fedFrame;

    /// <summary>Marks drawn in the last frame (rings, lanes and wedges).</summary>
    public int Shown { get; private set; }

    /// <summary>Whether the melee wind-ups' wedges show (false in Musou Mode: the owner, 2026-11-06, "remove the small red attack incoming indicators that appear under them when they are melee attacking").</summary>
    public bool Wedges { get; set; } = true;

    Mark NewMark(float shape, Color tint)
    {
        _shader ??= new Shader { Code = ShaderCode };
        _quad ??= new QuadMesh { Size = new Vector2(2f, 2f) };
        var material = new ShaderMaterial { Shader = _shader };
        material.SetShaderParameter(ShapeName, shape);
        material.SetShaderParameter(TintName, tint);
        var node = new MeshInstance3D { Mesh = _quad, MaterialOverride = material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
        AddChild(node);
        return new Mark { Node = node, Material = material };
    }

    Mark FreeMark(float shape, Color tint)
    {
        foreach (var m in _marks) if (!m.Used) { m.Material.SetShaderParameter(ShapeName, shape); m.Material.SetShaderParameter(TintName, tint); return m; }
        if (_marks.Count < MaxMarks) { var m = NewMark(shape, tint); _marks.Add(m); return m; }
        Mark oldest = _marks[0];
        foreach (var m in _marks) if (m.Start < oldest.Start) oldest = m;
        oldest.Material.SetShaderParameter(ShapeName, shape); oldest.Material.SetShaderParameter(TintName, tint);
        return oldest;
    }

    static Basis Flat(float yaw, float sx, float sy) => new Basis(new Vector3(0, 0, 1), yaw) * Basis.FromScale(new Vector3(sx, sy, 1f));

    static Vector3 V(Num.Vector3 v) => new(v.X, v.Y, v.Z);

    /// <summary>A ring of <paramref name="radius"/> around <paramref name="centre"/> (game space) that fills over <paramref name="windUp"/> s.</summary>
    public void Ring(Num.Vector3 centre, float radius, double windUp)
    {
        var m = FreeMark(0f, MarkTint);
        m.Used = true; m.Start = _time; m.WindUp = Math.Max(0.05, windUp);
        m.Node.Transform = new Transform3D(Flat(0f, radius, radius), V(centre) + new Vector3(0, 0, Lift));
        m.Node.Visible = true;
    }

    /// <summary>A lane <paramref name="width"/> wide from <paramref name="from"/> to <paramref name="to"/> (game space) that fills over <paramref name="windUp"/> s.</summary>
    public void Lane(Num.Vector3 from, Num.Vector3 to, float width, double windUp)
    {
        var d = new Vector2(to.X - from.X, to.Y - from.Y);
        float length = d.Length();
        if (length < 0.1f) return;
        var m = FreeMark(1f, MarkTint);
        m.Used = true; m.Start = _time; m.WindUp = Math.Max(0.05, windUp);
        float yaw = MathF.Atan2(-d.X, d.Y);   // the simulation's facing: local +Y toward the end
        var mid = (V(from) + V(to)) / 2f;
        m.Node.Transform = new Transform3D(Flat(yaw, width / 2f, length / 2f), mid + new Vector3(0, 0, Lift));
        m.Node.Visible = true;
    }

    /// <summary>Hides every mark at once (a new run).</summary>
    public void Clear()
    {
        foreach (var m in _marks) { m.Used = false; m.Node.Visible = false; }
        foreach (var m in _wedges) m.Node.Visible = false;
        Shown = 0;
    }

    /// <summary>
    /// The view stops calling <see cref="Frame"/> while it is not connected (its frame returns before the added content's hook): the marks hide themselves
    /// after two frames without one, and show again with the next.
    /// </summary>
    public override void _Process(double delta) => Visible = Engine.GetProcessFrames() - _fedFrame <= 2;

    /// <summary>Per frame: the rings and lanes fill and fade; the wedges follow the enemies winding up a melee blow (not the Warboss's while a ring or lane of its own shows).</summary>
    public void Frame(IReadOnlyList<MusouShown> shown, Num.Vector3 camera, MusouRules rules, float delta)
    {
        _fedFrame = Engine.GetProcessFrames();
        _time += delta;
        int count = 0;
        foreach (var m in _marks)
        {
            if (!m.Used) continue;
            double since = _time - m.Start;
            if (since > m.WindUp + After) { m.Used = false; m.Node.Visible = false; continue; }
            m.Material.SetShaderParameter(FillName, (float)Math.Clamp(since / m.WindUp, 0.0, 1.0));
            m.Material.SetShaderParameter(FadeName, since <= m.WindUp ? 1f : (float)(1.0 - (since - m.WindUp) / After));
            count++;
        }
        int w = 0;
        for (int i = 0; i < shown.Count && w < MaxWedges && Wedges; i++)
        {
            var e = shown[i];
            if (e.State != MusouEnemyState.WindUp || (int)e.Type >= rules.Types.Count || e.Type == MusouEnemyType.Warboss && count > 0) continue;
            var spec = rules.Types[(int)e.Type];
            if (!spec.Melee || e.StateSeconds > spec.MeleeWindUp + 0.05f || Num.Vector3.DistanceSquared(e.Position, camera) > WedgeRange * WedgeRange) continue;
            if (w >= _wedges.Count) _wedges.Add(NewMark(2f, WedgeTint));
            var m = _wedges[w++];
            float reach = spec.MeleeRange;
            m.Node.Transform = new Transform3D(Flat(e.Yaw, reach, reach), V(e.Position) + new Vector3(0, 0, Lift));
            m.Material.SetShaderParameter(HalfAngleName, Mathf.DegToRad(spec.MeleeConeDegrees / 2f));
            m.Material.SetShaderParameter(FillName, Math.Clamp(e.StateSeconds / MathF.Max(0.05f, spec.MeleeWindUp), 0f, 1f));
            m.Node.Visible = true;
        }
        for (int i = w; i < _wedges.Count; i++) _wedges[i].Node.Visible = false;
        Shown = count + w;
    }
}
