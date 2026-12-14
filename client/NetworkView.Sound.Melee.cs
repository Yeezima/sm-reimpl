using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmClient.ImpactRules;
using SmContent;
using SmNet;
using SmSim;

namespace SmClient;

/// <summary>
/// fx/melee-presentation (the owner's reports of 2026-10-30; client presentation only, no simulation or protocol change):
/// <list type="bullet">
/// <item><b>Others' melee hits</b> were silent: only the own player's hit report posted the weapon's hit sound. A hit between two other players, or on the local player, is now
/// <b>inferred</b> (interpretation) from what the snapshots show, by the gate the stomp and sword effects use (<see cref="MeleeHitGate"/>, <c>NetworkView.MeleeFx.cs</c>): the attacker's
/// melee step crosses its hit time with an enemy in reach, and the victim <b>reacts</b> in the same window (health plus shield falls, or it dies: <see cref="MeleeHitConfirm"/>); then the
/// attacker's weapon's hit sound (<see cref="SoundTriggers.MeleeHitSound"/>) is posted at the victim, as for the own player's hits. The gate fires once per attack and never on a
/// reconcile rewind; an evaded or missed swing gets none.</item>
/// <item><b>Charges.</b> A bull rush or a dash attack that connects plays the data's own charge impact (<see cref="SoundTriggers.ChargeHitSound"/>: the <c>body_smash</c> container's
/// <c>play_sm_bull_rush_smash</c>; the wargear's other command there, <c>play_sm_sk01_bodyslam</c>, is in no bank of this install) instead of the weapon's hit sound: the own player's from its
/// hit report while the prediction shows a charge (or just did), the others' from the phase change into the collision / hit state (<see cref="ChargeConnect"/>) with the same reaction check.</item>
/// <item><b>Idle hum.</b> A melee weapon in hand hums with the wargear's own idle events (<see cref="MeleeIdleSounds"/>): the thunder hammer, the daemon maul and the power axe; the power sword
/// quietly with the axe's hum (the Space Marine sword's own <c>on_deploy_actions</c> names it; the Chaos sword uses it as a substitute, <b>ours</b>); the chain axe's only hum is the missing
/// <c>play_sm_power_sword_idle</c> (not reproducible). Started when the weapon comes into hand, stopped when it leaves, the player dies or leaves.</item>
/// </list>
/// Test aids: <c>--no-melee-sounds</c> (before / after), <c>--log-sound melee</c> (every post).
/// </summary>
public partial class NetworkView
{
    /// <summary><c>--weapon-hums</c> (test aid): plays the held power weapons' idle hums again. **Owner decision 57b (2026-10-30)**: the power sword, power axe, thunder hammer and
    /// daemon maul make no idle noise by default; they sound only when a hit lands on an enemy (<see cref="SoundTriggers.MeleeHitSound"/>).</summary>
    bool WeaponHums => _weaponHums ??= CmdFlag("weapon-hums");
    bool? _weaponHums;
    bool _meleeTableLogged;
    bool NoMeleeSounds => _noMeleeSounds ??= CmdFlag("no-melee-sounds");
    bool? _noMeleeSounds;

    /// <summary>The own player's charge, remembered for the hit report that arrives a frame or two after the prediction's charge ends: the last time the prediction showed one and its phase.</summary>
    double _ownRushAt = double.NegativeInfinity;
    RushPhase _ownRushPhase;
    /// <summary>A hit report within this many seconds after the prediction last showed a charge is the charge's (ours; short, so a normal swing right after a charge is not taken for it; the collision phase itself is shown, so the report normally arrives while it is on).</summary>
    const double OwnChargeMemory = 0.15;

    int _meleeHitPosts, _chargeHitPosts, _humsStarted;
    readonly Dictionary<string, MeleeIdleSounds.Hum?> _humCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Per frame for the own player (from <see cref="SoundPlayer"/>): remembers a charge in progress.</summary>
    void SoundNoteOwnCharge(PlayerState s)
    {
        if (s.Rush == RushPhase.None) return;
        _ownRushAt = _connectedFor;
        _ownRushPhase = s.Rush;
    }

    /// <summary>Whether the own player's hit report is a charge's: the prediction shows a charge, or showed one a moment ago.</summary>
    bool OwnHitIsCharge(PlayerState me, out bool dash)
    {
        dash = SmSim.Rush.IsDash(me.Rush != RushPhase.None ? me.Rush : _ownRushPhase);
        return me.Rush != RushPhase.None || _connectedFor - _ownRushAt <= OwnChargeMemory;
    }

    /// <summary>The wargear file whose container a charge hit's sound comes from: the jump pack's for the dash attack, else the melee weapon's.</summary>
    string? ChargeWargear(PlayerState s, bool dash) => dash ? Loadouts.JumpPack(_config!, s)?.Name : MeleeWargear(s);

    /// <summary>
    /// A charge hit's sound event: the data's charge impact container of the charging wargear, else (a file without one) its weapon's hit sound; null when there is none.
    /// </summary>
    string? ChargeHitEvent(PlayerState attacker, bool dash)
    {
        if (_soundTriggers is null) return null;
        return _soundTriggers.ChargeHitSound(ChargeWargear(attacker, dash)) ?? (MeleeWargear(attacker) is { } m ? _soundTriggers.MeleeHitSound(m) : null);
    }

    /// <summary>
    /// Posts a melee or charge hit sound at a victim (the armour and flesh layers together, as for a bullet: <see cref="PostPlayerHitSound"/>). Returns the event posted or null.
    /// </summary>
    /// <remarks>hit-signatures part S: <paramref name="struck"/> (the Classic call sites) posts by what the hit struck; null keeps the old rule (Musou, Warfront, <c>--old-hit-sound-state</c>).</remarks>
    string? PostMeleeHit(PlayerState attacker, int victimId, System.Numerics.Vector3 victimPosition, bool charge, bool dash, string source, bool heavy = false, int step = 0, bool secondary = false, HitStruck? struck = null)
    {
        if (_soundTriggers is null || _sound is null || _config is null || NoMeleeSounds) return null;
        var where = victimPosition + new System.Numerics.Vector3(0f, 0f, 1.2f);
        using var call = HitCall(HitCallClass.Melee, source, $"P{victimId}");   // sound-reliability-1209 (a data hit's own call nests in this one)
        var placed = ToGodot(where);
        using var ownHit = OwnVictimHit(null, victimId, attacker.PlayerId, ref placed);   // sounds-bubble-1213 (Fable B2): a hit on the own player is heard toward the attacker
        string path = attacker.PlayerId == _client?.PlayerId ? (charge ? "M3" : "M2") : charge ? "M6" : "M5";
        // sound/original-hits: a swing's hit is the data's event for its ability and rank (no synth, no layer).
        if (!charge && ProceduralHitSound(attacker, charge, dash) is null)
        {
            var data = PostDataMeleeHit(attacker, heavy, step, secondary, $"P{victimId}", placed, source, struck: struck, path: path);
            if (data is not null || OldSilentStrikes) return data;
            // sounds-bubble-1213 (ours): a strike whose ability has no hit sound in the data (the chainsword's Y4, the power sword's and axe's Y,Y finishers) plays its weapon's own hit sound below.
        }
        // fx/melee-hit-sound (--generated-melee-hit-sound): the generated sound replaces the original of its weapons (none of the layers below then).
        if (ProceduralHitSound(attacker, charge, dash) is { } synth)
        {
            string played = PlayProceduralHit(synth, ToGodot(where), $"{(charge ? "charge" : "melee")} hit on P{victimId}");
            CountSound(charge ? "charge hit" : "melee hit");
            if (charge) _chargeHitPosts++; else _meleeHitPosts++;
            if (LogSound("melee")) GD.Print($"MELEE HIT SOUND t {_connectedFor:F3} P{attacker.PlayerId} {(charge ? (dash ? "dash attack" : "charge") : "melee")} on P{victimId} ({source}) wargear {(charge ? ChargeWargear(attacker, dash) : MeleeWargear(attacker)) ?? "-"} event {played}");
            return played;
        }
        // sounds-bubble-1213 (lead ruling 2026-12-13, ours): a stomp strike (a step with a stomp blast) plays the data's stomp impact on a body (StompHitEvent), and any strike left without a
        // sound falls back to it too; --old-stomp-hit (or --old-silent-strikes) restores the silence.
        bool stompFallback = !charge && !OldSilentStrikes && !OldStompHit && _audio is not null && _audio.HasEvent(StompHitEvent);
        bool stompStrike = stompFallback && Combat.MeleeStepOf(_config, attacker) is { Stomp: not null };
        string? evt = charge ? ChargeHitEvent(attacker, dash) : stompStrike ? StompHitEvent : MeleeWargear(attacker) is { } m ? _soundTriggers.MeleeHitSound(m) : null;
        if (evt is null && stompFallback) evt = StompHitEvent;
        if (evt is null) return null;
        var hitAt = new SoundEmitter { Position = placed, Label = $"{(charge ? "charge" : "melee")} hit on P{victimId}", OneShot = true };
        if (struck is { } s) PostStruckSound(evt, hitAt, VoiceOffset.None, s, melee: true, path, VictimLabel(victimId), source);   // hit-signatures part S
        else PostPlayerHitSound(evt, hitAt);   // HIT-PATH-W: unknown = both (Musou, Warfront, --old-hit-sound-state)
        // anim/melee-interaction (ours; --charge-hit-layer): a charge hit layers the charging weapon's own hit sound under the body smash (the data's two impacts together: crunchier). Off by default since sound/original-hits.
        if (charge && !dash && ChargeHitLayer && !NoChargeImpact && MeleeWargear(attacker) is { } layer && _soundTriggers.MeleeHitSound(layer) is { } weaponHit && weaponHit != evt)
        {
            var layerAt = new SoundEmitter { Position = placed, Label = $"charge hit layer on P{victimId}", OneShot = true };
            if (struck is { } ls) PostStruckSound(weaponHit, layerAt, VoiceOffset.None, ls, melee: true, "M4", VictimLabel(victimId), source);   // hit-signatures M4: the same class as the smash
            else PostPlayerHitSound(weaponHit, layerAt);   // HIT-PATH-W
            CountSound("charge hit layer");
        }
        CountSound(charge ? "charge hit" : "melee hit");
        if (charge) _chargeHitPosts++; else _meleeHitPosts++;
        if (LogSound("melee")) GD.Print($"MELEE HIT SOUND t {_connectedFor:F3} P{attacker.PlayerId} {(charge ? (dash ? "dash attack" : "charge") : "melee")} on P{victimId} ({source}) wargear {(charge ? ChargeWargear(attacker, dash) : MeleeWargear(attacker)) ?? "-"} event {evt}");
        return evt;
    }

    // ---- others' hits (inferred) ----

    /// <summary>The same once-per-attack gate the stomp and sword effects use (<c>NetworkView.MeleeFx.cs</c>), kept apart so the sounds work with the effects off.</summary>
    readonly MeleeHitGate _meleeSoundGate = new();
    readonly MeleeHitConfirm _meleeConfirm = new();
    readonly List<MeleeHitConfirm.Hit> _meleeConfirmed = new();
    /// <summary>sound/original-hits: the strike (heavy, step) of each pending inferred hit by (attacker, victim), noted when the hit time passed: the attacker may be in another strike when the victim's reaction confirms it.</summary>
    readonly Dictionary<(int Attacker, int Victim), (bool Heavy, int Step)> _meleeHitStrikes = new();
    readonly List<PlayerState> _meleeSoundAll = new(), _meleeSoundPool = new();
    readonly HashSet<int> _meleeSoundPresent = new();
    readonly Dictionary<int, RushPhase> _meleeRushPrev = new();
    /// <summary>The last living state of each player and when it died (-1: alive): a victim killed by the blow that crosses the attacker's hit time is already dead in the same snapshot.</summary>
    readonly Dictionary<int, (PlayerState State, double DiedAt)> _meleeLastAlive = new();
    /// <summary>A player who died this long ago still counts as in reach for a hit candidate (ours; the candidate window is <see cref="MeleeHitConfirm.After"/>).</summary>
    const double RecentDeath = 0.4;

    /// <summary>
    /// Per frame (from <see cref="UpdateSound"/>): the melee and charge hits of the players other than the local one, and on it, inferred from the snapshots (see the class summary). Candidates:
    /// an attacker whose melee step passes its hit time (<see cref="MeleeHitGate"/>) or whose charge changes into its connected phase (<see cref="ChargeConnect"/>) with an enemy in reach
    /// (<see cref="MeleePresentation.Victim"/>, the rule the sword's flare uses); a candidate is posted when its victim reacts (<see cref="MeleeHitConfirm"/>).
    /// </summary>
    void SoundMeleeOthers(PlayerState me, IReadOnlyList<PlayerState> others)
    {
        // Hit reactions (2026-11-11): the inferred hits also start the victims' light-melee flinch (NetworkView.UpperBody.cs RandomFlinch), so they are found with the sounds off too.
        bool sound = _soundTriggers is not null && _sound is not null && !NoMeleeSounds;
        ArmourBookFrame();   // hit-signatures: the armour book, also when the effects are off (once a frame)
        if (_client is null || _config is null || (!sound && (NoFlinch || OldHitReactions || Lean))) return;
        double now = _connectedFor;
        int ownId = _client.PlayerId;
        var all = _meleeSoundAll;
        all.Clear();
        all.Add(me);
        for (int i = 0; i < others.Count; i++) all.Add(others[i]);
        _meleeSoundPresent.Clear();
        var pool = _meleeSoundPool;
        pool.Clear();
        for (int i = 0; i < all.Count; i++)
        {
            var p = all[i];
            _meleeSoundPresent.Add(p.PlayerId);
            _meleeConfirm.Observe(p.PlayerId, p.Alive, p.Health + p.Shield, now);
            if (p.PlayerId != ownId && PartS)
            {
                // hit-signatures (owner "Include, with a clip"): another player's record carries no shield or health (0 + 0 above), so his damage mark confirms the hit (protocol 71)
                bool markKnown = _meleeMarkSeen.TryGetValue(p.PlayerId, out byte wasMark);
                _meleeMarkSeen[p.PlayerId] = p.DamageCount;
                // sounds-bubble-1213 (Fable S6): a mark a shot or blast call already explains does not confirm a swing (--old-melee-inference keeps every mark)
                bool changed = markKnown && p.Alive && PlayerHitFxRules.DamageMarkChanged(wasMark, p.DamageCount);
                if (changed && !OldMeleeInference && _sound is not null && _sound.ShotExplains(p.PlayerId, _sound.Now)) changed = false;
                _meleeConfirm.ObserveMark(p.PlayerId, changed, now);
            }
            if (p.Alive) { _meleeLastAlive[p.PlayerId] = (p, -1); pool.Add(p); }
            else if (_meleeLastAlive.TryGetValue(p.PlayerId, out var last))
            {
                double diedAt = last.DiedAt < 0 ? now : last.DiedAt;
                _meleeLastAlive[p.PlayerId] = (last.State, diedAt);
                if (now - diedAt <= RecentDeath) pool.Add(last.State);
            }
        }
        for (int i = 0; i < all.Count; i++)
        {
            var p = all[i];
            if (p.PlayerId == ownId) continue;   // the own player's hits come from its hit reports (SoundHits)
            if (p.Alive && p.MeleeStep > 0 && Combat.MeleeStepOf(_config, p) is { } step)
            {
                long start = MeleeHitGate.StartTick(_client.LatestSnapshotTick, p.MeleeTime, _config.TickSeconds);
                if (_meleeSoundGate.Passed(p.PlayerId, p.MeleeStep, p.MeleeHeavy, GateTime(p, step), FxTime(step), start))
                {
                    // sounds-bubble-1213 A4: every enemy the strike's own reach, lock reach and stomp could have struck (the own player by its recent places too); --old-melee-inference: the nearest in the fixed reach.
                    StepVictims(p, pool, step, ownId);
                    foreach (int victim in _meleeStepVictims)
                    {
                        _meleeConfirm.Add(p.PlayerId, victim, charge: false, dash: false, now);
                        NoteMeleeCandidate(victim, now);
                        if (_meleeHitStrikes.Count > 64) _meleeHitStrikes.Clear();
                        _meleeHitStrikes[(p.PlayerId, victim)] = (p.MeleeHeavy, p.MeleeStep);   // the strike it was, for the ability when the victim's reaction confirms it
                    }
                }
            }
            else _meleeSoundGate.Idle(p.PlayerId);
            _meleeRushPrev.TryGetValue(p.PlayerId, out var before);
            _meleeRushPrev[p.PlayerId] = p.Rush;
            if (p.Alive && ChargeConnect.Connected(before, p.Rush) && MeleePresentation.Victim(p, pool, _config) is var struck && struck > 0)
            {
                _meleeConfirm.Add(p.PlayerId, struck, charge: true, dash: p.Rush == RushPhase.DashHit, now);
                NoteMeleeCandidate(struck, now);
            }
        }
        _meleeConfirmed.Clear();
        int pendingBefore = _meleeConfirm.Pending;
        _meleeConfirm.Drain(now, _meleeConfirmed);
        if (_sound?.Coverage is { } coverage) { coverage.MeleeConfirmed += _meleeConfirmed.Count; coverage.MeleeExpired += Math.Max(0, pendingBefore - _meleeConfirmed.Count - _meleeConfirm.Pending); }   // sounds-bubble-1213 A0
        foreach (var hit in _meleeConfirmed)
        {
            int a = all.FindIndex(x => x.PlayerId == hit.Attacker);
            int v = pool.FindIndex(x => x.PlayerId == hit.Victim);
            if (a < 0 || v < 0) continue;
            var strike = _meleeHitStrikes.GetValueOrDefault((hit.Attacker, hit.Victim), (Heavy: all[a].MeleeHeavy, Step: all[a].MeleeStep));
            _meleeHitStrikes.Remove((hit.Attacker, hit.Victim));
            if (sound) PostMeleeHit(all[a], hit.Victim, pool[v].Position, hit.Charge, hit.Dash, "inferred from the snapshots", strike.Heavy, strike.Step, struck: PartS ? OthersMeleeStruck(pool[v]) : null);   // hit-signatures M5 / M6: the confirming mark, or the own state
            if (!strike.Heavy && !hit.Charge) RandomFlinch(hit.Victim, $"light melee hit by P{hit.Attacker}, inferred from the snapshots");   // a strike that reacts (stun, stagger) shows its reaction instead
        }
        _meleeSoundGate.Prune(_meleeSoundPresent.Contains);
        _meleeConfirm.Prune(_meleeSoundPresent.Contains);
        _meleeRushGone.Clear();
        foreach (var id in _meleeRushPrev.Keys) if (!_meleeSoundPresent.Contains(id)) _meleeRushGone.Add(id);
        foreach (var id in _meleeRushGone) { _meleeRushPrev.Remove(id); _meleeLastAlive.Remove(id); _meleeMarkSeen.Remove(id); }
    }
    readonly Dictionary<int, byte> _meleeMarkSeen = new();

    /// <summary><c>--old-silent-strikes</c> (restore switch, sounds-bubble-1213): a melee hit whose strike has no hit sound in the data stays silent, as before (default: the weapon's own hit sound plays).</summary>
    bool OldSilentStrikes => _oldSilentStrikes ??= CmdFlag("old-silent-strikes");
    bool? _oldSilentStrikes;

    /// <summary>sounds-bubble-1213: the heavy classes' kick hit (In_Game_Default; switched by armour and flesh), the stomp strikes' hit sound (lead ruling 2026-12-13, round 2: "the stomp victim plays the heavy's kick hit").</summary>
    const string StompHitEvent = "play_sm_kick_hit";
    /// <summary><c>--old-stomp-hit</c> (restore switch): a stomp strike and any strike without a hit sound stay silent (their weapon's own hit sound still plays where it has one).</summary>
    bool OldStompHit => _oldStompHit ??= CmdFlag("old-stomp-hit");
    bool? _oldStompHit;

    /// <summary><c>--old-melee-inference</c> (restore switch, sounds-bubble-1213 A4): others' melee hits are inferred on the nearest enemy in the fixed reach (<see cref="MeleePresentation.Victim"/>), as before.</summary>
    bool OldMeleeInference => _oldMeleeInference ??= CmdFlag("old-melee-inference");
    bool? _oldMeleeInference;
    readonly List<int> _meleeStepVictims = new();
    readonly List<System.Numerics.Vector3> _meleeOwnTrail = new();
    /// <summary>sounds-bubble-1213 A0: when each victim last had an inferred-melee candidate (for the coverage audit's unexplained marks).</summary>
    readonly Dictionary<int, double> _meleeCandidateAt = new();

    /// <summary>The victims of a strike whose hit time just passed into <see cref="_meleeStepVictims"/> (sounds-bubble-1213 A4).</summary>
    void StepVictims(PlayerState attacker, List<PlayerState> pool, MeleeStep step, int ownId)
    {
        _meleeStepVictims.Clear();
        if (OldMeleeInference)
        {
            if (MeleePresentation.Victim(attacker, pool, _config!) is var victim && victim > 0) _meleeStepVictims.Add(victim);
            return;
        }
        _meleeOwnTrail.Clear();
        foreach (var past in _shieldTrail) if (_connectedFor - past.T <= 0.4) _meleeOwnTrail.Add(past.Position);   // as VictimAt: the own player's places of the last 0.4 s
        MeleePresentation.VictimsForStep(attacker, pool, _config!, step, _meleeStepVictims, ownId, _meleeOwnTrail);
    }

    void NoteMeleeCandidate(int victim, double now)
    {
        _meleeCandidateAt[victim] = now;
        if (_sound?.Coverage is { } coverage) coverage.MeleeCandidates++;
    }
    readonly List<int> _meleeRushGone = new();

    /// <summary>The hum a melee wargear gives (cached; null when it has none that resolves).</summary>
    MeleeIdleSounds.Hum? HumOf(string? wargear)
    {
        if (wargear is null || _soundTriggers is null || _audio is null) return null;
        if (_humCache.TryGetValue(wargear, out var known)) return known;
        var hum = MeleeIdleSounds.For(PresentedAs(wargear), _soundTriggers.File, _audio.HasEvent);   // W0b: an added weapon's hum by its source's name (the claw: the sword's, quieter)
        _humCache[wargear] = hum;
        if (LogSound("melee"))
            GD.Print($"MELEE HUM {wargear}: {(hum is null ? "none (the file names no idle event that is in a bank: not reproducible)" : $"{hum.Start} / stop '{hum.Stop}', {hum.GainDb:+0.#;-0.#;0} dB{(hum.Substitute ? ", substitute (ours)" : "")}")}");
        return hum;
    }

    /// <summary>
    /// Per frame per player (from <see cref="SoundPlayer"/>): the melee weapon's idle hum while the weapon is in hand and the player alive; started once, stopped when the weapon leaves
    /// the hand (stowed, another weapon), the player dies or the melee choice changes. A player who leaves is silenced with its emitter (<see cref="SoundSystem.StopEmitter"/>).
    /// </summary>
    void SoundMeleeIdle(SoundTrack t, CharacterViewer character, PlayerState s)
    {
        if (_sound is null || _soundTriggers is null) return;
        if (!_meleeTableLogged && LogSound("melee"))
        {
            _meleeTableLogged = true;
            foreach (var f in _soundTriggers.Files.Keys.Where(k => k.Contains("melee", StringComparison.OrdinalIgnoreCase)).OrderBy(k => k, StringComparer.Ordinal))
                GD.Print($"MELEE TABLE {f}: hit '{_soundTriggers.MeleeHitSound(f) ?? "-"}', hum '{HumOf(f)?.Start ?? "-"}', hit_audio bindings {_soundTriggers.File(f)?.Of("hit_audio").Count() ?? 0}, ability hit events {string.Join(" ", _soundTriggers.MeleeAbilityContainers.Keys.Where(k => string.Equals(k.Wargear, f, StringComparison.OrdinalIgnoreCase)).OrderBy(k => k.Ability, StringComparer.Ordinal).ThenBy(k => k.Secondary).Select(k => $"{k.Ability}{(k.Secondary ? "(2nd)" : "")}={string.Join("+", _soundTriggers.MeleeHitEvents(f, k.Ability, k.Secondary))}"))}");
        }
        string? wargear = WeaponHums && MeleeIdleGuard.Allows(IsOrkVoice(s)) && s.Alive && !NoMeleeSounds && character.Weapons?.MeleeMeshInHand is not null ? MeleeWargear(s) : null;
        var want = HumOf(wargear);
        if (t.HumFile is not null && (want is null || !string.Equals(wargear, t.HumFile, StringComparison.OrdinalIgnoreCase))) StopMeleeHum(t);
        if (want is null || t.HumFile is not null) return;
        _sound.Post(want.Start, t.Emitter, offset: new VoiceOffset(want.GainDb));
        t.HumFile = wargear; t.HumStop = want.Stop;
        _humsStarted++;
        CountSound("melee hum");
        if (LogSound("melee")) GD.Print($"MELEE HUM t {_connectedFor:F3} P{s.PlayerId} start {want.Start} ({wargear}{(want.Substitute ? ", substitute" : "")}, {want.GainDb:+0.#;-0.#;0} dB)");
    }

    void StopMeleeHum(SoundTrack t)
    {
        if (t.HumFile is null) return;
        if (t.HumStop is { Length: > 0 } stop && _sound is not null) _sound.Post(stop, t.Emitter);
        if (LogSound("melee")) GD.Print($"MELEE HUM t {_connectedFor:F3} {t.Emitter.Label} stop {t.HumStop ?? "-"} ({t.HumFile})");
        t.HumFile = null; t.HumStop = null;
    }

    /// <summary>The sound system's summary for the log line.</summary>
    string MeleeSoundLog() => $"melee sounds: hits {_meleeHitPosts}, charge hits {_chargeHitPosts}, hums started {_humsStarted}; {HitSignatureLog()}";
}
