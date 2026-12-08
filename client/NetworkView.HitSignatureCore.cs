using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmClient.ImpactRules;
using SmContent;
using SmFormats.Audio;
using SmNet;
using SmSim;
using Num = System.Numerics;

namespace SmClient;

/// <summary>
/// hit-signatures (owner 2026-11-30; client presentation only: no simulation, wire, config-hash or protocol change).
/// <list type="bullet">
/// <item><b>Part S, what a hit struck</b> (both Classic profiles, always on; <c>--old-hit-sound-state</c> restores): every Classic hit sound on a player is chosen from what the hit struck
/// (<see cref="HitStruck"/>): the armour case while armour took it, the flesh case once it is gone, both on the hit that breaks it (<see cref="PostStruckSound"/>). No path falls back to
/// "unknown: play both / the armour case" any more. The state comes from the server's armour bit of a shot, the own hit report, the damage mark of every record, the own predicted state, or
/// the client's book of other players' armour (<see cref="VictimArmourBook"/>). Others' melee hits on a player are confirmed by his damage mark too (they were confirmed only by a death).
/// Musou Mode and Warfront keep their own call sites and the old rule (<see cref="PartS"/> is Classic only).</item>
/// <item><b>Treatment A, the original signature</b> (<c>--hit-signature a</c>, both Classic profiles): the data's own armour contact effect at the contact (<see cref="HitContactFx"/>), the
/// generic sparks of that victim held back for <see cref="ContactDedupeSeconds"/>. Treatment B and the Extended armour crunch are added content (<c>client/Extras/HitSignature/</c>).</item>
/// </list>
/// Test aids: <c>--log-hit-signature</c> (a <c>HITSIG</c> line per cue), <c>--hit-flesh-switched-only</c> (a flesh hit without the event's common layers, comparison only).
/// </summary>
public partial class NetworkView
{
    bool OldHitSoundState => _oldHitSoundState ??= CmdFlag("old-hit-sound-state") || !HitStruckRules.DefaultOn;
    bool? _oldHitSoundState;

    /// <summary>Part S plays in this match: Classic PvP (Faithful and Extended), not with <c>--old-hit-sound-state</c>; Musou Mode and Warfront never.</summary>
    bool PartS => !OldHitSoundState && PlayerHitFxRules.Classic(MatchExtras);

    bool LogHitSignature => _logHitSignature ??= CmdFlag("log-hit-signature");
    bool? _logHitSignature;
    bool HitFleshSwitchedOnly => _hitFleshSwitchedOnly ??= CmdFlag("hit-flesh-switched-only");
    bool? _hitFleshSwitchedOnly;

    /// <summary>
    /// <c>--hit-signature a|b|off</c>; <c>--old-hit-signature</c> = off (the behaviour before the owner's pick). With neither, the default: added content's in Classic Extended (<see cref="ExtrasHitSignatureDefault"/>), else
    /// <see cref="HitStruckRules.DefaultTreatment"/>: both off since the owner's 2026-12-06 "old look default" (the 2026-12-02 pick was B and A). B is added content (Extended); elsewhere it plays as A. The default
    /// is read each time (the match's profile can be known after the first ask); the flags once.
    /// </summary>
    string HitSignatureArg
    {
        get
        {
            _hitSignatureArg ??= CmdFlag("old-hit-signature") ? "off"
                : (CmdArg("hit-signature")?.Trim().ToLowerInvariant()) is "a" or "b" or "off" ? CmdArg("hit-signature")!.Trim().ToLowerInvariant() : "";
            if (_hitSignatureArg.Length > 0) return _hitSignatureArg;
            string treatment = HitStruckRules.DefaultTreatment;
            ExtrasHitSignatureDefault(ref treatment);   // EXTRAS-HOOK: hit-signatures, Classic Extended's default treatment (Extras/HitSignature)
            return treatment;
        }
    }
    string? _hitSignatureArg;

    /// <summary>Added content: the default treatment when no flag picks one (Classic Extended: off since the owner's 2026-12-06 "old look default"; B from 2026-12-02).</summary>
    partial void ExtrasHitSignatureDefault(ref string treatment);

    /// <summary>Treatment A draws in this match (A, or B which includes it): Classic PvP only.</summary>
    bool TreatmentA => HitSignatureArg != "off" && PlayerHitFxRules.Classic(MatchExtras);

    /// <summary>Added content: whether the readable treatment (B) and an armour crunch are live in this match, for the one start line (Extras/HitSignature).</summary>
    partial void ExtrasHitSignatureOn(ref bool readable, ref string crunch);

    // ---- the armour book ----

    readonly VictimArmourBook _armourBook = new();
    readonly Dictionary<int, byte> _bookMarkSeen = new();
    bool _hitSigAnnounced;
    ulong _bookFrame = ulong.MaxValue;

    /// <summary>Per frame, before the damage-mark glows (<see cref="DamageMarkGlows"/>): every other player's sight, respawn, death and damage mark into the book.</summary>
    void ArmourBookFrame()
    {
        if (_client is null || _config is null) return;
        ulong frame = Engine.GetProcessFrames();
        if (frame == _bookFrame) return;   // once a frame: called from the effects (DamageMarkGlows) and the sound (SoundMeleeOthers), either of which may be off
        _bookFrame = frame;
        AnnounceHitSignature();
        double now = _connectedFor;
        foreach (var o in _lastOthers)
        {
            var body = HitBars.BodyOf(_config, o.Class);
            bool known = _bookMarkSeen.TryGetValue(o.PlayerId, out byte was);
            _bookMarkSeen[o.PlayerId] = o.DamageCount;
            _armourBook.Seen(o.PlayerId, o.Alive, now, body.ShieldMax, VictimArmourBook.RegenDelayOf(body.ShieldRegenDelay, body.ShieldRegenRate));
            if (known && o.Alive && PlayerHitFxRules.DamageMarkChanged(was, o.DamageCount))
                _armourBook.Mark(o.PlayerId, now, o.DamageShield, o.DamageHealth, VictimArmourBook.RegenDelayOf(body.ShieldRegenDelay, body.ShieldRegenRate));
        }
        if (_bookMarkSeen.Count > _lastOthers.Count || _armourBook.Count > _lastOthers.Count)   // a player who left is forgotten at once (a rejoin with his id is a first sight)
        {
            var present = new HashSet<int>(_lastOthers.Select(o => o.PlayerId));
            foreach (var id in _bookMarkSeen.Keys.Where(id => !present.Contains(id)).ToList()) _bookMarkSeen.Remove(id);
            _armourBook.Prune(present.Contains);
        }
    }

    /// <summary>The own hit report into the book (from <see cref="OwnHitReportGlow"/>, before the report's sounds).</summary>
    void ArmourBookReport(HitReport hits)
    {
        if (_client is null || _config is null || hits.LastVictim <= 0 || hits.Hits <= 0) return;
        var victim = _lastOthers.FirstOrDefault(o => o.PlayerId == hits.LastVictim);
        var victimBody = victim.PlayerId == hits.LastVictim ? HitBars.BodyOf(_config, victim.Class) : null;
        float regen = victimBody is null ? 0f : VictimArmourBook.RegenDelayOf(victimBody.ShieldRegenDelay, victimBody.ShieldRegenRate);
        int key = hits.LastMelee ? (_client.Predicted.MeleeHeavy ? VictimArmourBook.HeavyMeleeKey : VictimArmourBook.LightMeleeKey) : Loadouts.WeaponIndex(_config, _client.Predicted, _client.Predicted.Slot);
        bool wasUp = _armourBook.Up(hits.LastVictim, _connectedFor) != false;
        _armourBook.Report(hits.LastVictim, _connectedFor, hits.Hits, hits.ShieldDamage, hits.HealthDamage, hits.VictimShield, regen, key);
        if (PartS && wasUp && hits.ShieldDamage > HitFeedbackRules.DamageEpsilon && hits.VictimShield <= HitFeedbackRules.DamageEpsilon && !OwnBreakAnnounced(hits.LastVictim))
            HitBroke(hits.LastVictim, own: true, "report");
    }

    /// <summary>The one start line of the hit signatures (switches as this match plays them).</summary>
    void AnnounceHitSignature()
    {
        if (_hitSigAnnounced || _config is null) return;
        _hitSigAnnounced = true;
        bool readable = false; string crunch = "off";
        ExtrasHitSignatureOn(ref readable, ref crunch);   // EXTRAS-HOOK: hit-signatures, the readable treatment and the armour crunch (Extras/HitSignature)
        string treatment = !PlayerHitFxRules.Classic(MatchExtras) ? "off (not Classic PvP)" : HitSignatureArg == "b" && !readable ? "a (b is added content: Classic Extended only; plays as a)" : HitSignatureArg;
        GD.Print($"hit signature: part S {(PartS ? "on" : OldHitSoundState ? "off (--old-hit-sound-state)" : "off (not Classic PvP)")}, treatment {treatment}, armour crunch {crunch}{(HitFleshSwitchedOnly ? ", flesh hits switched actions only" : "")}");
    }

    // ---- own predicted hits: one prediction per shot or strike ----

    (int Victim, ulong Frame, HitStruck Struck) _ownShotStruck = (0, ulong.MaxValue, HitStruck.Unknown);
    readonly Dictionary<int, double> _ownBreakAt = new();

    /// <summary>
    /// What an own predicted ranged shot on <paramref name="victim"/> strikes: booked once per shot (the sound, the effects and the predicted confirm of one shot all run in the same
    /// frame and ask the same). <c>--hit-armour</c> forces it. Unknown victim: armour (the never-seen case).
    /// </summary>
    HitStruck OwnShotStruck(int victim)
    {
        if (HitStruckRules.Forced(ForcedArmour) is { } forced) return forced;
        if (victim <= 0 || _client is null || _config is null) return HitStruck.Armour;
        ulong frame = Engine.GetProcessFrames();
        if (_ownShotStruck.Victim == victim && _ownShotStruck.Frame == frame) return _ownShotStruck.Struck;
        var me = _client.Predicted;
        var struck = _armourBook.Predict(victim, _connectedFor, Loadouts.WeaponIndex(_config, me, me.Slot));
        _ownShotStruck = (victim, frame, struck);
        if (struck == HitStruck.Breaking) HitBroke(victim, own: true, "predicted shot");
        return struck;
    }

    /// <summary>
    /// Review F2 (2026-12-02): the armour look of an own shot that does not book (a projectile or cone shot, <see cref="HitStruckRules.OwnShotBooks"/>): this frame's booked class when a hit-scan
    /// shot on him already booked one, else the book's word (never seen: armour). <c>--hit-armour</c> forces it.
    /// </summary>
    bool OwnShotLook(int victim)
    {
        if (HitStruckRules.Forced(ForcedArmour) is { } forced) return HitStruckRules.ArmourVisual(forced);
        if (_ownShotStruck.Victim == victim && _ownShotStruck.Frame == Engine.GetProcessFrames()) return HitStruckRules.ArmourVisual(_ownShotStruck.Struck);
        return _armourBook.Up(victim, _connectedFor) != false;
    }

    /// <summary>What the own melee strike on <paramref name="victim"/> strikes at its predicted hit time (booked).</summary>
    HitStruck OwnStrikeStruck(int victim, bool heavy)
    {
        if (HitStruckRules.Forced(ForcedArmour) is { } forced) return forced;
        if (victim <= 0) return HitStruck.Armour;
        var struck = _armourBook.Predict(victim, _connectedFor, heavy ? VictimArmourBook.HeavyMeleeKey : VictimArmourBook.LightMeleeKey);
        if (struck == HitStruck.Breaking) HitBroke(victim, own: true, "predicted strike");
        return struck;
    }

    /// <summary>
    /// What the own hit report's last hit struck (melee M2 / M3, the late body impact R3b): that hit's own fields (<see cref="HitStruckRules.OfReport"/>: its armour bit, the victim's shield
    /// after it, the report's health damage), not the frame's summed split, which can mix several victims (review finding 1, 2026-12-02).
    /// </summary>
    HitStruck ReportStruck(HitReport hits)
    {
        if (HitStruckRules.Forced(ForcedArmour) is { } forced) return forced;
        return HitStruckRules.OfReport(hits.LastArmoured, hits.VictimShield, hits.HealthDamage);
    }

    /// <summary>The own fall the last breaking class on the own player was given for (<see cref="HitStruckRules.OfOwnTrail"/>: one fall breaks once).</summary>
    double _ownVictimBrokenFall = double.NaN;

    /// <summary>
    /// The own player as the victim: <paramref name="armouredBefore"/> (a shot's server bit) when known, else his own state, classed from the last fall of his shield or health within 0.25 s
    /// with the trail sample just before it as "before" (review F1, 2026-12-02: a health hit within 0.25 s of the hit that broke his armour is flesh). A shot on raised armour whose fall left
    /// no shield and took health is the breaking hit, once per fall.
    /// </summary>
    HitStruck OwnVictimStruck(bool? armouredBefore)
    {
        if (HitStruckRules.Forced(ForcedArmour) is { } forced) return forced;
        var me = _client?.Predicted ?? default;
        var (struck, fallAt) = HitStruckRules.OfOwnTrail(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_shieldTrail), _connectedFor, me.Shield, me.Health, armouredBefore,
            brokenFallAt: _ownVictimBrokenFall);
        if (struck == HitStruck.Breaking) _ownVictimBrokenFall = fallAt;
        return struck;
    }

    /// <summary>Another player's shot on <paramref name="victim"/> (R4): the own player by his own state; another by the shot's armour bit (it cannot tell the breaking hit: a limit).</summary>
    HitStruck RemoteShotStruck(ShotView shot, int victim)
    {
        if (HitStruckRules.Forced(ForcedArmour) is { } forced) return forced;
        if (_client is { } c && victim == c.PlayerId) return OwnVictimStruck(shot.Armoured);
        if (!shot.Armoured && victim > 0 && _config is not null)
        {
            // the server's bit says his armour was already gone before this hit: the book has him down at once (sooner than his damage mark, which the interpolation delay holds back)
            var body = HitBars.BodyOf(_config, _lastOthers.FirstOrDefault(o => o.PlayerId == victim).Class);
            _armourBook.Mark(victim, _connectedFor, shield: false, health: true, VictimArmourBook.RegenDelayOf(body.ShieldRegenDelay, body.ShieldRegenRate));
        }
        return HitStruckRules.OfBit(shot.Armoured);
    }

    /// <summary>Another player's inferred melee hit on <paramref name="victim"/> (M5 / M6): the own player by his own state, another by the damage mark that confirmed it.</summary>
    HitStruck OthersMeleeStruck(PlayerState victim)
    {
        if (HitStruckRules.Forced(ForcedArmour) is { } forced) return forced;
        if (_client is { } c && victim.PlayerId == c.PlayerId) return OwnVictimStruck(null);
        return HitStruckRules.Resolve(HitStruckRules.OfMark(victim.DamageShield, victim.DamageHealth), _armourBook.Up(victim.PlayerId, _connectedFor));
    }

    bool OwnBreakAnnounced(int victim) => _ownBreakAt.TryGetValue(victim, out double at) && _connectedFor - at < VictimArmourBook.PredictedExpiry + 0.5;

    /// <summary>Added content: an own predicted or reported hit broke <paramref name="victim"/>'s armour (once per break; treatment B's break tick).</summary>
    partial void ExtrasHitBroke(int victim, bool own);

    void HitBroke(int victim, bool own, string source)
    {
        if (OwnBreakAnnounced(victim)) return;
        _ownBreakAt[victim] = _connectedFor;
        if (_ownBreakAt.Count > 32) foreach (var gone in _ownBreakAt.Where(kv => _connectedFor - kv.Value > 5).Select(kv => kv.Key).ToList()) _ownBreakAt.Remove(gone);
        ExtrasHitBroke(victim, own);   // EXTRAS-HOOK: hit-signatures, the readable treatment's break tick (Extras/HitSignature)
        if (LogHitSignature) GD.Print($"HITSIG t {_connectedFor:F3} ms {Time.GetTicksMsec()} frame {Engine.GetProcessFrames()} tick {_client?.Tick ?? 0} break P{victim} ({source})");
    }

    // ---- the late body impact (R3b) ----

    /// <summary>The own ranged body impacts posted at the prediction (R1), matched by the reports like the predicted hits: a report with hits no impact sounded gets one late impact.</summary>
    readonly PredictedHitLedger _ownImpacts = new();
    int _lateImpacts;

    /// <summary>From <see cref="SoundHits"/>: one late body impact for an own ranged hit the prediction did not sound (4.4).</summary>
    void LateBodyImpact(HitReport hits)
    {
        if (!PartS || _client is null || _config is null || _soundTriggers is null || hits.LastMelee || hits.LastSplash || hits.Hits <= 0) return;
        var feedback = _ownImpacts.Confirm(hits.Hits, hits.LastVictim, hits.LastHead, false, false, false, _connectedFor);
        var victim = _lastOthers.FirstOrDefault(o => o.PlayerId == hits.LastVictim);
        bool known = hits.LastVictim > 0 && victim.PlayerId == hits.LastVictim;
        if (!LateImpactRules.Plays(feedback.Sound, hits.LastMelee, hits.LastSplash, known)) return;
        var me = _client.Predicted;
        if (Loadouts.InHand(_config, me) is not { Delivery: DeliveryKind.Raycast } weapon || _soundTriggers.HitSound(weapon.Name) is not { } hitSound) return;
        var at = new SoundEmitter { Position = ToGodot(victim.Position + new Num.Vector3(0f, 0f, 1.3f)), Label = $"late impact of P{_client.PlayerId}", OneShot = true };
        var offset = ImpactSounds.ImpactOffset(ImpactTreatmentArg, hitSound, hitScan: true);
        _lateImpacts++;
        using var call = HitCall(HitCallClass.BodyImpact, "late impact", $"P{hits.LastVictim}");   // sound-reliability-1209
        PostStruckSound(hitSound, at, offset, ReportStruck(hits), melee: false, "R3b", VictimLabel(hits.LastVictim), "late (unpredicted)");
        CountSound("body hit");
    }

    // ---- posting what was struck ----

    /// <summary>
    /// Added content (Extras/HitSignature, the Extended armour crunch): the armour post's shape (<paramref name="shape"/>, added to the chain), an alternative original layer
    /// (<paramref name="layerEvent"/> at <paramref name="layerOffset"/>), and whether the weapon's own armour case still plays (<paramref name="originalSwitched"/>; false: only its common layers).
    /// </summary>
    partial void ExtrasArmourHitSound(string hitEvent, bool melee, ref VoiceOffset shape, ref string? layerEvent, ref VoiceOffset layerOffset, ref bool originalSwitched);

    int _struckPosts, _struckArmour, _struckBreaking, _struckFlesh;

    /// <summary>
    /// Posts a hit sound on a player by what it struck (part S, 4.3): armour = the event's <c>ceramite_armour</c> case and the armour impact state; flesh = the <c>flesh</c> case and the
    /// broken-armour state; the breaking hit = the armour post plus a flesh post of the event's switched actions only (on its own one-shot emitter at the same place: the common layers play
    /// once). Unknown is resolved first (armour: the never-seen case); never both in one post. <c>--combined-hit-sounds</c> keeps its meaning (both, every hit; test aid).
    /// </summary>
    void PostStruckSound(string hitSound, SoundEmitter at, VoiceOffset offset, HitStruck struck, bool melee, string path, string victim, string note = "")
    {
        if (_audio is null || _sound is null) return;
        using var call = HitCall(melee ? HitCallClass.Melee : HitCallClass.BodyImpact, path, victim);   // sound-reliability-1209 (nested in the caller's call when there is one)
        if (CombinedHitSounds) { PostPlayerHitSound(hitSound, at, offset, null); return; }   // HIT-PATH-W: the test aid's old "both" for every hit
        struck = HitStruckRules.Resolve(struck, null);
        _struckPosts++;
        if (struck == HitStruck.Armour) _struckArmour++; else if (struck == HitStruck.Breaking) _struckBreaking++; else _struckFlesh++;
        var posts = HitStruckRules.Posts(struck, HitFleshSwitchedOnly);
        bool log = LogHitSignature;
        string crunchNote = "";   // review F7: the log text is built only with --log-hit-signature
        for (int i = 0; i < posts.Count; i++)
        {
            var post = posts[i];
            var e = i == 0 ? at : new SoundEmitter { Position = at.Position, Follow = at.Follow, Label = at.Label + " (flesh layer)", OneShot = true };
            e.Switches.Set(AudioCatalog.MaterialType, post.Armour ? CeramiteArmourSwitch : FleshSwitch);
            var o = offset;
            string? layerEvent = null;
            var layerOffset = VoiceOffset.None;
            if (post.Armour)
            {
                var shape = VoiceOffset.None;
                bool originalSwitched = true;
                ExtrasArmourHitSound(hitSound, melee, ref shape, ref layerEvent, ref layerOffset, ref originalSwitched);   // EXTRAS-HOOK: hit-signatures, the Extended armour crunch (Extras/HitSignature)
                o = o.Plus(shape);
                if (!originalSwitched) e.Switches.Set(AudioCatalog.ActionFilterGroup, AudioCatalog.UnswitchedOnly);
                if (log && (!shape.IsNone || layerEvent is not null)) crunchNote = $" crunch {shape}{(layerEvent is null ? "" : $" layer {layerEvent} {layerOffset}")}";
            }
            if (post.SwitchedOnly) e.Switches.Set(AudioCatalog.ActionFilterGroup, AudioCatalog.SwitchedOnly);
            var before = BeginImpactState(flesh: !post.Armour);
            o = o.Plus(SoundMixPass.Hit(SoundSystem.MixClassic));   // sound/mix-and-reloads: on-hit sounds louder, no bass
            var play = _sound.Post(hitSound, e, offset: o);
            if (layerEvent is not null)
            {
                var le = new SoundEmitter { Position = at.Position, Follow = at.Follow, Label = at.Label + " (crunch layer)", OneShot = true };
                le.Switches.Set(AudioCatalog.MaterialType, CeramiteArmourSwitch);
                le.Switches.Set(AudioCatalog.ActionFilterGroup, AudioCatalog.SwitchedOnly);   // only the candidate's armour case: it replaces the clang, the weapon's own common layers stay
                _sound.Post(layerEvent, le, offset: offset.Plus(layerOffset).Plus(SoundMixPass.Hit(SoundSystem.MixClassic)));
            }
            EndImpactState(before);
            LogImpact(post.Armour ? "body hit (armour)" : post.SwitchedOnly ? "body hit (flesh(switched))" : "body hit (flesh)", hitSound, e, o, play);
        }
        if (log)
            GD.Print($"HITSIG t {_connectedFor:F3} ms {Time.GetTicksMsec()} frame {Engine.GetProcessFrames()} tick {_client?.Tick ?? 0} path {path} victim {victim} struck {HitStruckRules.Name(struck)} layers {StruckLayers(posts)} event {hitSound}{crunchNote}{(note.Length > 0 ? " " + note : "")}");
    }

    static readonly uint CeramiteArmourSwitch = Fnv.Hash32("ceramite_armour"), FleshSwitch = Fnv.Hash32("flesh");

    /// <summary>The <c>HITSIG</c> line's layers (armour, flesh, flesh(switched), joined by +); built only for the log.</summary>
    static string StruckLayers(IReadOnlyList<StruckPost> posts)
    {
        var names = new string[posts.Count];
        for (int i = 0; i < posts.Count; i++) names[i] = posts[i].Armour ? "armour" : posts[i].SwitchedOnly ? "flesh(switched)" : "flesh";
        return string.Join("+", names);
    }

    readonly Dictionary<int, string> _victimLabels = new();

    /// <summary>"P&lt;id&gt;", the victim of a <c>HITSIG</c> line, made once per id (review F7: no string per hit).</summary>
    string VictimLabel(int id)
    {
        if (!_victimLabels.TryGetValue(id, out var label)) _victimLabels[id] = label = $"P{id}";
        return label;
    }

    // ---- treatment A: the original armour contact effect ----

    /// <summary>A contact effect drawn on a victim holds back the generic sparks of the report and the mark for him this long (s; ours).</summary>
    const double ContactDedupeSeconds = HitContactLedger.Window;
    readonly HitContactLedger _contactAt = new();
    int _contactFx;
    bool _contactFxBuilt;

    /// <summary>
    /// Whether a contact effect was drawn on <paramref name="victim"/> by <paramref name="attacker"/> (at or under 0: unknown, any attacker) with a hit of this kind within
    /// <see cref="ContactDedupeSeconds"/> (the generic sparks are then not drawn: one contact effect per hit). Review F5: another attacker's or another kind's sparks are not held back.
    /// </summary>
    bool HitContactFresh(int victim, int attacker, bool melee) => _contactAt.Fresh(victim, attacker, melee, _connectedFor);

    /// <summary>Added content: a hit's contact (world, Godot space), its direction and class, for treatment B's contact flash (Extras/HitSignature).</summary>
    partial void ExtrasHitContact(int victim, int attacker, Vector3 contact, Vector3 dir, HitStruck struck, bool melee, bool own, double delay);

    readonly Dictionary<string, string?> _shotContactSystem = new(StringComparer.OrdinalIgnoreCase);
    (int Victim, ulong Frame) _ownContactFrame = (0, ulong.MaxValue);

    /// <summary>The contact effect of a ranged weapon's body hit: the bolter family's armour contact for a weapon whose player hit container draws <see cref="HitContactFx.BolterSource"/>; none otherwise.</summary>
    string? ShotSystemFor(string? wargear)
    {
        if (wargear is null || _catalogue is null) return null;
        if (_shotContactSystem.TryGetValue(wargear, out var known)) return known;
        bool bolter = _catalogue.Impact(wargear, ShotHit.Body, 0, false).Concat(_catalogue.Impact(wargear, ShotHit.Body, 0, true)).Any(p => p.Name.Equals(HitContactFx.BolterSource, StringComparison.OrdinalIgnoreCase));
        return _shotContactSystem[wargear] = bolter ? HitContactFx.BolterName : null;
    }

    /// <summary>The derived contact systems, built once from the loaded effects (none when the sources are missing).</summary>
    void HitContactBuild()
    {
        if (_fx is null || !_fx.IsReady) return;
        bool meleeIn = _meleeFx is not null;   // the melee effects load later than the weapons': build their part once they are in
        if (_contactFxBuilt && (_contactMeleeBuilt || !meleeIn)) return;
        var built = new Dictionary<string, CSystem>(StringComparer.Ordinal);
        if (!_contactFxBuilt && _fx.System(HitContactFx.BolterSource) is { } bolter && HitContactFx.BolterArmour(bolter) is { } b) built[b.Name] = b;
        _contactFxBuilt = true;
        if (meleeIn && !_contactMeleeBuilt)
        {
            _contactMeleeBuilt = true;
            int missing = 0, empty = 0;
            if (_meleeContactNote.Length > 0) GD.Print($"hit signature: {_meleeContactNote}");
            List<string> sources;
            lock (_contactMeleeSources) sources = _contactMeleeSources.ToList();
            foreach (var name in sources)
            {
                if (_fx.System(name) is not { } src) { missing++; continue; }
                if (HitContactFx.SparkOnly(src) is { } s) built[s.Name] = s; else empty++;
            }
            if (missing + empty > 0) GD.Print($"hit signature: of {sources.Count} melee contact sources {missing} not loaded, {empty} with nothing but smoke or hidden elements");
        }
        if (built.Count > 0) _fx.Preload(built, new Dictionary<string, byte[]>());
        GD.Print($"hit signature: {built.Count} contact effects built ({string.Join(", ", built.Keys.Order(StringComparer.Ordinal))}){(meleeIn ? "" : "; melee effects not loaded yet")}");
    }
    bool _contactMeleeBuilt;

    /// <summary>The melee hit containers' armour effects (compiled with the melee effects, <see cref="LoadMeleeFx"/>), by (wargear, ability) once they are known.</summary>
    readonly List<string> _contactMeleeSources = new();

    /// <summary>The melee hit containers (path: table), read on the melee effects' worker (<see cref="LoadMeleeFx"/>) and published when its task completes.</summary>
    volatile IReadOnlyDictionary<string, MaterialEffectTable>? _meleeContactTables;
    string _meleeContactNote = "";

    /// <summary>
    /// On the melee effects' worker (<see cref="LoadMeleeFx"/>): the melee hit containers of the classes' melee wargear (<see cref="EffectCatalogue.LoadMeleeHitContainers"/>, a lookup
    /// of their own, not the per-match <see cref="EffectCatalogue.Containers"/>), and the names of their armour entries, compiled with the melee effects only.
    /// </summary>
    List<string> HitContactMeleeLoad(EffectCatalogue catalogue, string gameDir, IReadOnlyList<string> wargear)
    {
        var notes = new List<string>();
        var tables = EffectCatalogue.LoadMeleeHitContainers(gameDir, wargear, notes);
        var names = tables.Keys.SelectMany(c => catalogue.ResolveMelee(tables, c, true)).Select(p => p.Name).Where(n => n.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        lock (_contactMeleeSources) { _contactMeleeSources.Clear(); _contactMeleeSources.AddRange(names); }
        _meleeContactNote = $"{names.Count} melee armour contact sources from {tables.Count} melee hit containers of {wargear.Count} wargear files ({string.Join(", ", names.Take(8))}{(names.Count > 8 ? ", ..." : "")}){(notes.Count > 0 ? $"; {notes.Count} notes, first: {notes[0]}" : "")}";
        _meleeContactTables = tables;
        return names;
    }

    /// <summary>
    /// Review finding 5 (2026-12-02): <see cref="HitContactMeleeLoad"/> inside its own try, so a failure there costs only the melee contact effects (an empty list and a note on the
    /// start line), never the stomp, sword and charge effects it shares the worker with (Faithful too). The contact effects then fall back to the generic sparks.
    /// </summary>
    List<string> HitContactMeleeLoadSafe(EffectCatalogue catalogue, string gameDir, IReadOnlyList<string> wargear)
    {
        try { return HitContactMeleeLoad(catalogue, gameDir, wargear); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _meleeContactTables = null;
            lock (_contactMeleeSources) _contactMeleeSources.Clear();
            _meleeContactNote = $"melee armour contact sources not read ({ex.GetType().Name}: {ex.Message}); melee hits keep the generic sparks";
            return new List<string>();
        }
    }

    /// <summary>The contact effect of a melee strike's armour entry: the first armour effect of the strike's primary hit container that has a spark-only derivative.</summary>
    /// <remarks>Added content (Classic Extended, owner 2026-12-02): a step with none borrows a later combo step's of the same weapon (<see cref="ExtrasMeleeContactBorrow"/>; the chainsword's
    /// first strike). Fix 6 (QA 2026-12-02): the contact effects are built here first. The callers pass this result into <see cref="HitContact"/>, which built them only after it was
    /// evaluated, so the first melee contact after the melee effects loaded found no step's contact (and the borrow kept that "none" for the match). Review finding 3: they are built at
    /// load now (<see cref="FxReady"/>, <see cref="LoadMeleeFx"/>); the call here stays as a guard.</remarks>
    string? MeleeContactSystem(PlayerState attacker, bool heavy, int step)
    {
        if (MeleeWargear(attacker) is not { } wargear) return null;
        if (TreatmentA) HitContactBuild();   // guard: the spark-only derivatives MeleeContactSystemOf looks for (built at load; a no-op once built)
        var system = MeleeContactSystemOf(wargear, heavy, step);
        if (system is null) ExtrasMeleeContactBorrow(wargear, heavy, step, ref system);   // EXTRAS-HOOK: hit-signatures, borrowed sparks for a step with no armour contact (Extras/HitSignature)
        return system;
    }

    /// <summary>The contact effect of one strike of <paramref name="wargear"/> (<paramref name="step"/> as <c>PlayerState.MeleeStep</c>), or null when its hit container has no armour spark entry.</summary>
    string? MeleeContactSystemOf(string wargear, bool heavy, int step)
    {
        // review finding 10: not before the derivatives are built (each probe of an unbuilt name would be listed as a missing effect on the effects line)
        if (!_contactMeleeBuilt || _catalogue is null || _soundTriggers is null || _fx is null || _meleeContactTables is not { } tables) return null;
        string ability = _soundTriggers.MeleeHitAbility(wargear, heavy, step);
        if (!_soundTriggers.MeleeAbilityContainers.TryGetValue((wargear, ability, false), out var containers)) return null;
        foreach (var c in containers)
            foreach (var p in _catalogue.ResolveMelee(tables, c, true))
                if (_fx.System(HitContactFx.SparkName(p.Name)) is not null) return HitContactFx.SparkName(p.Name);
        return null;
    }

    /// <summary>Added content: a melee contact effect for a strike whose own hit container has none (<paramref name="system"/> null on entry; Classic Extended borrows a later step's).</summary>
    partial void ExtrasMeleeContactBorrow(string wargear, bool heavy, int step, ref string? system);

    /// <summary>
    /// Draws treatment A's contact effect (armour or the breaking hit only; a health hit keeps each profile's own look) and hands the contact to treatment B. Returns true when an
    /// effect was drawn (the caller then leaves out its generic sparks).
    /// </summary>
    bool HitContact(int victim, int attacker, Vector3 contact, Vector3 dir, HitStruck struck, bool melee, bool own, double delay, string? system, string path)
    {
        if (!TreatmentA || _fx is null || _client is null) return false;
        HitContactBuild();
        bool drawn = false;
        string fx = "-";
        if (HitStruckRules.ArmourVisual(struck) && struck != HitStruck.Unknown && system is not null && _fx.System(system) is not null)
        {
            int priority = own ? FxPriority.Own : victim == _client.PlayerId || NearOwn(contact) ? FxPriority.Hit : FxPriority.Crowd;
            var axes = AxesFromY(dir.LengthSquared() > 1e-6f ? -dir.Normalized() : Vector3.Up);   // the effect's axis back toward the attacker, as the armour-hit effects
            float scale = (melee ? 1f : HitContactFx.BolterScale) * HitFxParticleScale(contact);
            if (_fx.Play(system, contact, axes, scale, null, null, melee ? 0f : HitContactFx.BolterLifetime, delay, false, priority) is { } e)
            {
                e.ReachCap = SparkReachCap;
                drawn = true; fx = system; _contactFx++;
                _contactAt.Drawn(victim, attacker, melee, _connectedFor + delay);
            }
        }
        ExtrasHitContact(victim, attacker, contact, dir, struck, melee, own, delay);   // EXTRAS-HOOK: hit-signatures, the readable treatment's contact flash (Extras/HitSignature)
        if (LogHitSignature) GD.Print($"HITSIG t {_connectedFor:F3} ms {Time.GetTicksMsec()} frame {Engine.GetProcessFrames()} tick {_client.Tick} contact {path} victim P{victim} struck {HitStruckRules.Name(struck)} effect {fx} delay {delay * 1000:F0} ms at {contact.X:F2},{contact.Y:F2},{contact.Z:F2}");
        return drawn;
    }

    /// <summary>Within 15 m of the own player (a remote contact near the player is a hit tier effect).</summary>
    bool NearOwn(Vector3 at) => _client is { } c && ToGodot(c.Predicted.Position).DistanceTo(at) <= 15f;

    /// <summary>
    /// Treatment A for a shot on a player (from <see cref="NoteShotContact"/>, every body and head hit <c>FxImpact</c> draws): the bolter family's armour contact. The own shot's class is the
    /// one its sound used (the same frame's booking), another's by the server's armour bit.
    /// </summary>
    void HitContactShot(int victim, int shooter, Vector3 contact, Vector3 dir, bool? armourUp, bool own, double delay, string? wargear)
    {
        if (!TreatmentA || victim <= 0) return;
        // one contact per victim and frame from the own shots (the effects can draw one own shot's impact twice in a frame: seen in the Extended sweep 2026-11-30)
        ulong frame = Engine.GetProcessFrames();
        if (own && _ownContactFrame == (victim, frame)) return;
        if (own) _ownContactFrame = (victim, frame);
        var struck = own && _ownShotStruck.Victim == victim && _ownShotStruck.Frame == Engine.GetProcessFrames() ? _ownShotStruck.Struck
            : armourUp is { } up ? HitStruckRules.OfBit(up) : HitStruck.Armour;
        if (HitStruckRules.Forced(ForcedArmour) is { } forced) struck = forced;
        HitContact(victim, shooter, contact, dir, struck, melee: false, own, delay, ShotSystemFor(wargear), own ? "R1v" : "R4v");
    }

    /// <summary>
    /// Treatment A for the own strike at its predicted hit (from <see cref="MeleeFxFor"/>, the frame its sound plays): at the latest own weapon point when it is within reach of the victim's
    /// body axis, else on his chest toward the attacker.
    /// </summary>
    void HitContactOwnStrike(PlayerState me, int victim, PlayerState v, HitStruck struck)
    {
        if (!TreatmentA || victim <= 0 || _client is null) return;
        var toward = new Num.Vector3(me.Position.X - v.Position.X, me.Position.Y - v.Position.Y, 0f);
        toward = toward.LengthSquared() > 1e-6f ? Num.Vector3.Normalize(toward) : new Num.Vector3(0f, 0f, 1f);
        var contact = ToGodot(v.Position + new Num.Vector3(0f, 0f, 1.3f) + toward * 0.3f);
        if (BladePoint(_client.PlayerId) is { } blade)
        {
            var g = ToGame(blade);
            float horizontal = MathF.Sqrt((g.X - v.Position.X) * (g.X - v.Position.X) + (g.Y - v.Position.Y) * (g.Y - v.Position.Y));
            if (horizontal <= 0.6f && g.Z > v.Position.Z + 0.5f && g.Z < v.Position.Z + 2.1f) contact = blade;
        }
        var dir = -DirToGodot(toward);
        HitContact(victim, _client.PlayerId, contact, dir, struck, melee: true, own: true, 0.0, MeleeContactSystem(me, me.MeleeHeavy, me.MeleeStep), "M1v");
    }

    /// <summary>The <c>effects</c> part of the hit signature's log line.</summary>
    string HitSignatureLog() => $"hit signature: posts {_struckPosts} (armour {_struckArmour}, breaking {_struckBreaking}, flesh {_struckFlesh}), late impacts {_lateImpacts}, contact effects {_contactFx}, book ghosts {_armourBook.Ghosts}";
}
