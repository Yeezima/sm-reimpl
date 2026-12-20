using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using SmClient.ImpactRules;
using SmContent;
using SmSim;
using Num = System.Numerics;

namespace SmClient;

/// <summary>
/// sounds-bubble-1213 (owner, 2026-12-13): the network view's half of the sound fixes.
/// <list type="bullet">
/// <item><b>Precise direction</b> (<see cref="SoundDirection"/>; Classic PvP only, <c>--old-sound-direction</c> restores the camera listener and the old cues): the sound system's listener
/// anchor (the own character's sound point), its occlusion ray (the world's weapon collision, from the listener to the source) and its panning strength (<c>--sound-pan-strength f</c>, 0..2).</item>
/// <item><b>Damage coverage</b> (A0, with <c>--sound-hit-audit</c>): every damage mark change of another player and every fall of the own shield plus health is reported to
/// <see cref="SoundSystem.Coverage"/> with its distance from the listener; a mark with no inferred-melee candidate while an enemy within 4 m was in a melee step is counted apart.</item>
/// <item><b>Direction test aid</b> <c>--sound-direction-table</c> (needs a full load: give it with <c>--sound-hit-audit</c> or <c>--bot-full-load</c> on a bot): ten seconds into the match a noise
/// burst plays at each of twelve bearings 6 m around the listener through a player set as the voices are (panning, behind and occlusion cues) on a private silent bus whose tap measures the left and
/// right levels; one <c>SOUND-DIRECTION</c> line per bearing (measured pan beside the model's, <see cref="SoundDirection.PanDb"/>) and a summary.</item>
/// </list>
/// </summary>
public partial class NetworkView
{
    static readonly bool OldSoundDirection = OS.GetCmdlineUserArgs().Contains("--old-sound-direction");
    bool _directionSet;
    readonly Dictionary<int, byte> _coverageMarks = new();
    float _coverageOwnTotal = -1f;
    bool _coverageOwnAlive;

    /// <summary>Per frame from <see cref="UpdateSound"/>: the direction settings (once the sound runs) and the damage coverage.</summary>
    void SoundCoverageFrame(PlayerState me, IReadOnlyList<PlayerState> others)
    {
        if (_sound is null || _client is null) return;
        // Fable S5: only the default Clear soundscape takes the new direction; --sound-natural-position and --old-classic-mix keep the old one, as they say.
        bool classic = PlayerHitFxRules.Classic(MatchExtras);
        _sound.ClassicSteal = classic && !SoundSystem.MainSoundPool;   // Fable recheck F5: the new steal rules in Classic PvP only (--main-sound-pool: main's)
        bool always = classic && !SoundSystem.OldSoundPool && !SoundSystem.MainSoundPool;   // owner 2026-12-14: every new sound starts in Classic PvP
        _sound.AlwaysStart = always;   // the pool size follows it (SoundSystem.PoolCap)
        bool loud = classic && !SoundSystem.OldClassicLoudness;   // audio-1220 W2: the measured loudness pass, Classic PvP only (--old-classic-loudness: as before)
        _sound.ClassicGainDb = loud ? SoundLoudness.ClassicMakeUpDb : 0f;
        _sound.ClassicBusShaping = loud;
        _sound.ApplyClassicLoudness(loud);   // audio-1220 g3: the own player's flat voices on their own limiter, Classic's -1.5 dB ceilings
        var mode = !OldSoundDirection && PlayerHitFxRules.Classic(MatchExtras) && ClassicScape == ScapeMode.Clear ? DirectionMode.Precise : DirectionMode.Old;
        if (!_directionSet || _sound.Direction != mode)
        {
            _directionSet = true;
            _sound.Direction = mode;
            if (FloatArg("sound-pan-strength") is float pan && float.IsFinite(pan)) _sound.PanStrength = Math.Clamp(pan, 0f, SoundDirection.MaxPanningStrength);
            int ownId = _client.PlayerId;
            _sound.ListenerAnchor = () => PlayerSoundPoint(ownId);
            _sound.Occluded = SoundOccluded;
            GD.Print($"sound: direction {mode} (sounds-bubble-1213: listener at the own character facing the camera's way, panning {_sound.PanStrength:0.##}, behind and occlusion cues; --old-sound-direction: the camera listener as before)");
            if (CmdFlag("sound-direction-table")) _ = RunDirectionTable();
            if (CmdFlag("sound-direction-tour")) _ = RunDirectionTour();
        }
        if (always && !_poolPolicySaid) { _poolPolicySaid = true; GD.Print($"sound: Classic PvP voice pool {SoundPool.Describe(SoundSystem.PoolPolicy)} (audio-1220; {SoundPool.CapFlag} restores the 128+32 cap)"); }
        OwnDeathTrack(me);   // audio-1220 W2: the own player's last death (the killing shot's placement, the death audit)
        SoundMixAuditFrame(me);   // --sound-mix-audit (test aid)
        if (VoiceBurstArg is int burst && !_voiceBurstStarted && classic) { _voiceBurstStarted = true; _ = RunVoiceBurst(burst); }   // --sound-voice-burst (test aid)
        OwnDamageMelee(me, others);   // Fable coverage item 3: melee hits on the own player inferred from his damage
        if (_sound.Coverage is not { } coverage) return;
        coverage.MissLog ??= GD.Print;
        double now = _sound.Now;
        var ear = _sound.ListenerPose() is var (lp, _) ? ToGame(lp) : me.Position;   // the listener's place (an observer has no body of its own)
        foreach (var p in others)
        {
            bool known = _coverageMarks.TryGetValue(p.PlayerId, out byte was);
            _coverageMarks[p.PlayerId] = p.DamageCount;
            if (!known || !p.Alive || !PlayerHitFxRules.DamageMarkChanged(was, p.DamageCount)) continue;
            float distance = Num.Vector3.Distance(ear, p.Position);
            coverage.NoteDamage(p.PlayerId, now, distance, own: false, distance <= DamageCoverage.Bands[1] ? CoverageNote(p, others, me) : "");
            if (_meleeCandidateAt.TryGetValue(p.PlayerId, out double at) && _connectedFor - at <= 0.6) continue;
            foreach (var q in others.Append(me))
                if (q.PlayerId != p.PlayerId && q.Alive && q.MeleeStep > 0 && MeleeLock.IsEnemy(q, p) && Num.Vector3.Distance(q.Position, p.Position) <= 4f) { coverage.MeleeUnexplained++; break; }
        }
        float total = me.Health + me.Shield;
        if (_coverageOwnTotal >= 0f && _coverageOwnAlive && me.Alive && total < _coverageOwnTotal - 0.5f) coverage.NoteDamage(me.PlayerId, now, 0f, own: true, CoverageNote(me, others, me));
        _coverageOwnTotal = total;
        _coverageOwnAlive = me.Alive;
    }

    /// <summary>The coverage audit's context of a damage (for its miss line): the nearest enemies of the victim within 8 m, each with its melee step or charge.</summary>
    static string CoverageNote(PlayerState victim, IReadOnlyList<PlayerState> others, PlayerState me)
    {
        var near = others.Append(me).Where(q => q.PlayerId != victim.PlayerId && q.Alive && MeleeLock.IsEnemy(q, victim))
            .Select(q => (q, d: Num.Vector3.Distance(q.Position, victim.Position))).Where(t => t.d <= 8f).OrderBy(t => t.d).Take(3)
            .Select(t => $"P{t.q.PlayerId} {t.d:0.0} m{(t.q.MeleeStep > 0 ? $" melee {(t.q.MeleeHeavy ? "heavy" : "light")} {t.q.MeleeStep}" : "")}{(t.q.Rush != RushPhase.None ? $" {t.q.Rush}" : "")}");
        return $"health {victim.Health:0} shield {victim.Shield:0}; enemies near: {string.Join(", ", near.DefaultIfEmpty("none"))}";
    }

    // ---- audio-1220 W2: the pool policy line, the own death, the mix audit and the voice burst (test aids) ----

    bool _poolPolicySaid;
    bool _ownWasAlive;
    /// <summary>The connection time the own player last died at (negative infinity: not in this connection).</summary>
    double _ownDiedAt = double.NegativeInfinity;
    double _mixAuditAt;
    int _mixAuditDeaths;

    void OwnDeathTrack(PlayerState me)
    {
        if (_ownWasAlive && !me.Alive)
        {
            _ownDiedAt = _connectedFor;
            if (SoundSystem.MixAuditOn && _sound is not null)
                GD.Print(string.Create(CultureInfo.InvariantCulture, $"SOUND-DEATH {++_mixAuditDeaths} ms {Time.GetTicksMsec()} frame {Engine.GetFramesDrawn()} t {_connectedFor:F2}: {_sound.RecentLine(1.5)}; {_sound.MeterLine()}"));
        }
        _ownWasAlive = me.Alive;
    }

    /// <summary><c>--sound-mix-audit</c> (<see cref="SoundSystem.MixAuditOn"/>): the bus actions as <c>DUCK</c> lines with the uptime, and a <c>SOUND-MIX</c> line every 10 s.</summary>
    void SoundMixAuditFrame(PlayerState me)
    {
        if (!SoundSystem.MixAuditOn || _sound is null) return;
        if (_mixAuditAt == 0)
        {
            _sound.StartMixAudit();   // audio-1220 g2: the meters and the DUCK log are set up by the sound system (MusouSoundAbTests: only musou's files and SoundSystem.cs set those switches)
            _mixAuditAt = _connectedFor + 10;
        }
        if (_connectedFor < _mixAuditAt) return;
        _mixAuditAt = _connectedFor + 10;
        GD.Print(string.Create(CultureInfo.InvariantCulture, $"SOUND-MIX ms {Time.GetTicksMsec()} t {_connectedFor:F1} alive {me.Alive}: capacity refused {_sound.CapacityRefused}, steals {_sound.Steals}; {_sound.PoolLine()}; {_sound.MixLine()}; {_sound.MeterLine()}"));
    }

    /// <summary><c>--sound-voice-burst &lt;n&gt;</c> (audio-1220 W2 test aid; Classic PvP): the dense fight in one go (see <see cref="RunVoiceBurst"/>).</summary>
    static readonly int? VoiceBurstArg = CmdArg("sound-voice-burst") is { } burstText && int.TryParse(burstText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int burstN) && burstN > 0 ? Math.Min(burstN, 2000) : null;
    bool _voiceBurstStarted;

    /// <summary>
    /// <c>--sound-voice-burst &lt;n&gt;</c>: ten seconds into the match, <paramref name="n"/> positioned one-shots (another player's bolter shot) at places 4 to 20 m around the listener and n / 8 flat
    /// ones (the own hit confirm) are posted over 0.4 s, all through the sound system like any sound; 0.15 s after the last post one <c>SOUND-BURST</c> line gives the voices holding a player by kind,
    /// the voices started, the capacity losses (cuts and refusals) and the pool line; the run goes on. Logs only.
    /// </summary>
    async System.Threading.Tasks.Task RunVoiceBurst(int n)
    {
        async System.Threading.Tasks.Task Wait(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
        await Wait(10);
        if (_sound is null || _audio is null || !IsInstanceValid(this) || _sound.ListenerPose() is not var (ear, _)) return;
        string shot = new[] { "play_sm_bolter_fire", "play_ch_bolter_fire" }.FirstOrDefault(_audio.HasEvent) ?? "";
        string flat = new[] { "play_bolter_smack", "play_stalker_smack" }.FirstOrDefault(_audio.HasEvent) ?? "";
        if (shot.Length == 0) { GD.Print("SOUND-BURST no shot event in the banks"); return; }
        int started = _sound.VoicesStarted, steals = _sound.Steals, refused = _sound.CapacityRefused;
        var rng = new Random(1220);
        int flats = n / 8, posts = 0, peak3 = 0, peak2 = 0;
        for (int step = 0; step < 4 && IsInstanceValid(this); step++)
        {
            for (int i = step * n / 4; i < (step + 1) * n / 4; i++)
            {
                float angle = (float)(rng.NextDouble() * Math.PI * 2), metres = 4f + (float)rng.NextDouble() * 16f;
                var at = ear + new Vector3(MathF.Cos(angle) * metres, 0f, MathF.Sin(angle) * metres);
                _sound.Post(shot, new SoundEmitter { Position = at, Label = "burst shot", OneShot = true });
                posts++;
            }
            if (flat.Length > 0) for (int i = step * flats / 4; i < (step + 1) * flats / 4; i++) { _sound.Post(flat, new SoundEmitter { Position = ear, Own = true, Label = "burst flat", OneShot = true }); posts++; }
            await Wait(0.1);
            peak3 = Math.Max(peak3, _sound.Holding(true)); peak2 = Math.Max(peak2, _sound.Holding(false));
        }
        await Wait(0.15);
        if (_sound is null || !IsInstanceValid(this)) return;
        peak3 = Math.Max(peak3, _sound.Holding(true)); peak2 = Math.Max(peak2, _sound.Holding(false));
        GD.Print(string.Create(CultureInfo.InvariantCulture, $"SOUND-BURST ms {Time.GetTicksMsec()} posts {posts} ({n} positioned '{shot}', {flats} flat '{flat}'): holding now {_sound.Holding(true)} positioned + {_sound.Holding(false)} flat, peak seen {peak3} + {peak2}; voices started +{_sound.VoicesStarted - started}, cut or demoted for capacity +{_sound.Steals - steals}, refused for capacity +{_sound.CapacityRefused - refused}; {_sound.PoolLine()}"));
    }

    // ---- the own player as victim (Fable B2 and coverage item 3) ----

    /// <summary>
    /// A hit on the own player (Fable B2): in the precise direction its sound is placed <see cref="SoundDirection.OwnHitDistanceM"/> from the listener toward the attacker (where he is shown), not at the
    /// lag-compensated contact, and every emitter posted inside the returned scope takes no behind cue. Nothing for another victim or the old direction.
    /// </summary>
    OwnHitScope OwnVictimHit(SoundEmitter? at, int victim, int attacker, ref Vector3 where)
    {
        if (_sound is null || _client is null || victim != _client.PlayerId || _sound.Direction != DirectionMode.Precise || _sound.ListenerPose() is not var (ear, _)) return default;
        if (PlayerSoundPoint(attacker) is { } from && (from - ear) is var to && to.LengthSquared() > 1e-4f)
        {
            where = ear + to.Normalized() * SoundDirection.OwnHitDistanceM;
            if (at is not null) at.Position = where;
        }
        _sound.PostsNoRearCue = true;
        return new OwnHitScope(_sound);
    }

    /// <summary>Ends <see cref="OwnVictimHit"/>'s scope.</summary>
    readonly struct OwnHitScope : IDisposable
    {
        readonly SoundSystem? _s;
        public OwnHitScope(SoundSystem s) => _s = s;
        public void Dispose() { if (_s is not null) _s.PostsNoRearCue = false; }
    }

    /// <summary>The own player's shot impact (one line in <c>SoundShot</c>): placed toward the shooter in the precise direction.</summary>
    OwnHitScope OwnShotPlacement(SoundEmitter at, int victim, int shooter)
    {
        var where = at.Position;
        return OwnVictimHit(at, victim, shooter, ref where);
    }

    readonly List<(double At, double SoundAt, PlayerState Attacker)> _ownMeleeDamage = new();
    readonly Dictionary<int, (double At, PlayerState State)> _lastStepOf = new();
    float _ownMeleeTotal = -1f;
    bool _ownMeleeAlive;
    int _ownDamageMeleePosts;
    /// <summary><c>--old-own-melee</c> (restore switch, sounds-bubble-1213): no melee hit sound inferred from the own player's damage (only the strike-based inference, as before).</summary>
    bool OldOwnMelee => _oldOwnMelee ??= CmdFlag("old-own-melee");
    bool? _oldOwnMelee;

    /// <summary>
    /// Fable coverage item 3 (ours): when the own shield plus health falls and an enemy within the melee range + 1.5 m is in a melee step (or left one under 0.3 s ago), and 0.4 s later neither a melee call
    /// on the own player nor a shot or blast call explains the damage, that attacker's hit sound plays on the own player (the strike he was in). Catches the swings the strike-based inference misses
    /// (an attacker drawn behind where the server had him).
    /// </summary>
    void OwnDamageMelee(PlayerState me, IReadOnlyList<PlayerState> others)
    {
        if (_sound is null || _config is null || NoMeleeSounds || OldOwnMelee) return;
        foreach (var q in others) if (q.Alive && q.MeleeStep > 0) _lastStepOf[q.PlayerId] = (_connectedFor, q);
        float total = me.Health + me.Shield;
        if (_ownMeleeTotal >= 0f && _ownMeleeAlive && me.Alive && total < _ownMeleeTotal - 0.5f)
        {
            float reach = _config.MeleeRange + 1.5f;
            (double At, PlayerState State)? best = null;
            foreach (var (id, seen) in _lastStepOf)
                if (_connectedFor - seen.At <= 0.3 && MeleeLock.IsEnemy(seen.State, me) && Num.Vector3.Distance(seen.State.Position, me.Position) <= reach
                    && (best is null || Num.Vector3.Distance(seen.State.Position, me.Position) < Num.Vector3.Distance(best.Value.State.Position, me.Position))) best = seen;
            if (best is { } b) _ownMeleeDamage.Add((_connectedFor, _sound.Now, b.State));
        }
        _ownMeleeTotal = total;
        _ownMeleeAlive = me.Alive;
        for (int i = _ownMeleeDamage.Count - 1; i >= 0; i--)
        {
            var d = _ownMeleeDamage[i];
            if (_connectedFor - d.At < 0.4) continue;
            _ownMeleeDamage.RemoveAt(i);
            if (_sound.MeleeCalledSince(me.PlayerId, 0.8) || _sound.ShotExplains(me.PlayerId, d.SoundAt) || !me.Alive) continue;
            _ownDamageMeleePosts++;
            PostMeleeHit(d.Attacker, me.PlayerId, me.Position, charge: false, dash: false, "inferred from the own damage", d.Attacker.MeleeHeavy, d.Attacker.MeleeStep, struck: PartS ? OthersMeleeStruck(me) : null);
        }
        if (_lastStepOf.Count > 64) _lastStepOf.Clear();
    }

    /// <summary>Whether the world's weapon collision hides <paramref name="to"/> from <paramref name="from"/> (Godot space): a hit short of the source by more than 0.3 m (a source on a wall's face is not hidden by it).</summary>
    bool SoundOccluded(Vector3 from, Vector3 to)
    {
        if (_client?.Collision is not { } world) return false;
        var a = ToGame(from);
        var b = ToGame(to);
        var d = b - a;
        float length = d.Length();
        if (length < 0.5f) return false;
        return world.Weapons.Raycast(a, d / length, length) is { } wall && wall.Distance < length - 0.3f;
    }

    /// <summary>
    /// <c>--sound-direction-table</c>: the direction test aid (class summary). The burst is white noise (fixed seed), 0.3 s, at the listener's height; the tap sits on a bus of its own after a low-pass at
    /// the cue's cutoff, and the bus's volume (applied after its effects) keeps it silent. Quits nothing: the run goes on.
    /// </summary>
    async System.Threading.Tasks.Task RunDirectionTable()
    {
        async System.Threading.Tasks.Task Wait(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
        await Wait(10);
        if (_sound is null || !IsInstanceValid(this)) return;
        const string busName = "SmDirProbe";
        int bus = AudioServer.GetBusIndex(busName);
        if (bus < 0)
        {
            AudioServer.AddBus();
            bus = AudioServer.BusCount - 1;
            AudioServer.SetBusName(bus, busName);
            AudioServer.SetBusSend(bus, "Master");
            AudioServer.SetBusVolumeDb(bus, -80f);
        }
        var lowPass = new AudioEffectLowPassFilter { CutoffHz = 20000f, Resonance = 0.5f, Db = AudioEffectFilter.FilterDB.Filter12Db };
        var tap = new AudioEffectCapture { BufferLength = 1f };
        AudioServer.AddBusEffect(bus, lowPass);
        AudioServer.AddBusEffect(bus, tap);
        const int rate = 44100;
        var rng = new Random(1213);
        var pcm = new byte[rate * 3 / 10 * 2];
        for (int i = 0; i < pcm.Length / 2; i++) { short v = (short)rng.Next(-12000, 12000); pcm[2 * i] = (byte)(v & 0xff); pcm[2 * i + 1] = (byte)((v >> 8) & 0xff); }
        var noise = new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = rate, Stereo = false, Data = pcm };
        var player = new AudioStreamPlayer3D { Name = "DirectionProbe", Bus = busName, AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.Disabled, MaxDistance = 0f,
            AttenuationFilterCutoffHz = 20500f, AttenuationFilterDb = 0f, DopplerTracking = AudioStreamPlayer3D.DopplerTrackingEnum.Disabled, TopLevel = true, Stream = noise };
        AddChild(player);
        float strength = _sound.PanningOf(own: false), tightness = SoundDirection.Tightness(strength);
        GD.Print($"SOUND-DIRECTION start mode {_sound.Direction} panning {strength:0.##} (tightness {tightness:0.##}); 12 bearings at 6 m, 0 = ahead, 90 = right");
        double worst = 0;
        int measured = 0;
        // The twelve bearings at the voices' strength, then a sweep of the strength itself (1, 2, 3) at 30° and 60° (Godot's panning saturates where global x strength reaches 1).
        var steps = Enumerable.Range(0, 12).Select(i => (Az: i * 30, Strength: strength, Sweep: false))
            .Concat(new[] { 1f, 2f, 3f }.SelectMany(st => new[] { 30, 60 }.Select(a => (Az: a, Strength: st, Sweep: true)))).ToList();
        foreach (var (az, stepStrength, sweep) in steps)
        {
            if (!IsInstanceValid(this) || _sound.ListenerPose() is not var (from, forward)) break;
            Vector3 At()
            {
                var pose = _sound.ListenerPose() ?? (from, forward);
                var f = SoundDirection.Heading(pose.Forward.X, pose.Forward.Z) is var (fx, fz) ? new Vector3(fx, 0f, fz) : new Vector3(0f, 0f, -1f);
                var right = f.Cross(Vector3.Up);
                float r = az * MathF.PI / 180f;
                return pose.Position + (f * MathF.Cos(r) + right * MathF.Sin(r)) * 6f;
            }
            var at = At();
            bool hidden = SoundOccluded(from, at);
            var (cueLpf, cueDb) = _sound.CuesAt(at, hidden ? 1f : 0f);
            lowPass.CutoffHz = cueLpf > 0f ? SoundSystem.CutoffHz(cueLpf) : 20000f;
            player.PanningStrength = stepStrength;
            player.VolumeDb = cueDb;
            player.GlobalPosition = at;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            tap.ClearBuffer();
            player.Play();
            double sumL = 0, sumR = 0, diff = 0, sum = 0;
            float prevL = 0f, prevR = 0f;
            long frames = 0;
            double end = Time.GetTicksMsec() + 400;
            while (Time.GetTicksMsec() < end && IsInstanceValid(this))
            {
                player.GlobalPosition = At();
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                int n = tap.GetFramesAvailable();
                if (n <= 0) continue;
                foreach (var f in tap.GetBuffer(n))
                {
                    sumL += f.X * f.X; sumR += f.Y * f.Y; frames++;
                    diff += (f.X - prevL) * (f.X - prevL) + (f.Y - prevR) * (f.Y - prevR);
                    sum += f.X * f.X + f.Y * f.Y;
                    prevL = f.X; prevR = f.Y;
                }
            }
            player.Stop();
            int signedAz = az > 180 ? az - 360 : az;
            float model = SoundDirection.PanDb(signedAz, SoundDirection.Tightness(stepStrength));
            if (frames == 0 || sumL + sumR <= 0)
            {
                GD.Print($"SOUND-DIRECTION az {az} no signal captured (the audio server did not mix: a headless run without a mixing driver?) model pan {model:+0.0;-0.0;0.0} dB");
                continue;
            }
            double l = 10 * Math.Log10(Math.Max(1e-12, sumL / frames)), r = 10 * Math.Log10(Math.Max(1e-12, sumR / frames));
            double pan = Math.Clamp(r - l, -60, 60), brightness = sum > 0 ? Math.Sqrt(diff / sum) : 0;
            measured++;
            if (!sweep && Math.Abs(model) < 30) worst = Math.Max(worst, Math.Abs(pan - model));   // near the sides the model's pan runs to the clamp while a turning listener smears the measurement
            GD.Print(string.Create(CultureInfo.InvariantCulture, $"SOUND-DIRECTION {(sweep ? $"sweep strength {stepStrength:0.#} " : "")}az {az} measured L {l:0.0} dB R {r:0.0} dB pan {pan:+0.0;-0.0;0.0} dB (model {model:+0.0;-0.0;0.0}) level {10 * Math.Log10(Math.Max(1e-12, (sumL + sumR) / (2 * frames))):0.0} dB brightness {brightness:0.000} cue lpf {cueLpf:0} ({(cueLpf > 0 ? SoundSystem.CutoffHz(cueLpf) : 20000f):0} Hz) {cueDb:+0.0;-0.0;0.0} dB occluded {(hidden ? "yes" : "no")}"));
        }
        GD.Print($"SOUND-DIRECTION end: {measured} bearings measured, largest gap between measured and model pan where the model is under 30 dB {worst:0.0} dB");
        player.QueueFree();
        for (int i = AudioServer.GetBusEffectCount(bus) - 1; i >= 0; i--)
            if (AudioServer.GetBusEffect(bus, i) == tap || AudioServer.GetBusEffect(bus, i) == lowPass) AudioServer.RemoveBusEffect(bus, i);
    }
    /// <summary>
    /// <c>--sound-direction-tour</c> (listening aid for the owner's clips, sounds-bubble-1213; give it to a windowed client recorded with the movie maker): ten seconds in, for each of eight
    /// bearings around the listener (front, front-right, right, back-right, back, back-left, left, front-left) a large label names the bearing, then another player's bolter shot plays 8 m away
    /// and a chainsword hit on armour 3 m away, through the sound system like any sound (so <c>--old-sound-direction</c> gives the old model); the client quits after the last one.
    /// <c>--sound-direction-tour-m &lt;m&gt;</c> (round 3, the controlled pan re-measure) puts both at that distance; each post logs <c>SOUND-DIRECTION-TOUR post</c> with its uptime (ms) to line up a
    /// <c>--record-mix</c> capture (its <c>MIXSTART ms</c>).
    /// </summary>
    async System.Threading.Tasks.Task RunDirectionTour()
    {
        async System.Threading.Tasks.Task Wait(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
        await Wait(10);
        if (_sound is null || _audio is null || !IsInstanceValid(this)) return;
        var layer = new CanvasLayer { Layer = 120 };
        var label = new Label { HorizontalAlignment = HorizontalAlignment.Center, Position = new Vector2(0, 120), Size = new Vector2(GetViewport().GetVisibleRect().Size.X, 120) };
        label.AddThemeFontSizeOverride("font_size", 64);
        label.AddThemeColorOverride("font_outline_color", Colors.Black);
        label.AddThemeConstantOverride("outline_size", 12);
        layer.AddChild(label);
        AddChild(layer);
        string mode = _sound.Direction == DirectionMode.Precise ? "NEW direction" : "OLD direction";
        string shot = new[] { "play_sm_bolter_fire", "play_ch_bolter_fire" }.FirstOrDefault(_audio.HasEvent) ?? "";
        string hit = new[] { "play_sm_chain_sword_hit", "play_sm_power_sword_hit", "play_bolter_hits" }.FirstOrDefault(_audio.HasEvent) ?? "";
        label.Text = mode;
        GD.Print($"SOUND-DIRECTION-TOUR start {mode}: shot {shot}, hit {hit}; movie frame {Engine.GetFramesDrawn()}");
        await Wait(2.0);
        var names = new[] { "FRONT", "FRONT-RIGHT", "RIGHT", "BACK-RIGHT", "BACK", "BACK-LEFT", "LEFT", "FRONT-LEFT" };
        for (int i = 0; i < names.Length && IsInstanceValid(this); i++)
        {
            float bearing = i * 45f;
            Vector3? Around(float metres)
            {
                if (_sound?.ListenerPose() is not var (at, forward)) return null;
                var f = SoundDirection.Heading(forward.X, forward.Z) is var (fx, fz) ? new Vector3(fx, 0f, fz) : new Vector3(0f, 0f, -1f);
                float r = bearing * MathF.PI / 180f;
                return at + (f * MathF.Cos(r) + f.Cross(Vector3.Up) * MathF.Sin(r)) * metres;
            }
            label.Text = $"{mode}\n{names[i]}";
            GD.Print($"SOUND-DIRECTION-TOUR {names[i]} ({bearing:0} deg) ms {Time.GetTicksMsec()}");
            await Wait(0.6);
            float shotM = FloatArg("sound-direction-tour-m") ?? 8f, hitM = FloatArg("sound-direction-tour-m") ?? 3f;
            if (_sound.ListenerPose() is var (tourFrom, _) && Around(shotM) is Vector3 cueAt)
            {
                bool hidden = SoundOccluded(tourFrom, cueAt);
                var (cueLpf, cueDb) = _sound.CuesAt(cueAt, hidden ? 1f : 0f);
                GD.Print($"SOUND-DIRECTION-TOUR cues {names[i]}: occluded {(hidden ? "yes" : "no")} lpf {cueLpf:0} level {cueDb:+0.0;-0.0;0.0} dB");
            }
            if (shot.Length > 0) { GD.Print($"SOUND-DIRECTION-TOUR post shot {names[i]} {bearing:0} deg {shotM:0.#} m ms {Time.GetTicksMsec()}"); _sound.Post(shot, new SoundEmitter { Follow = () => Around(shotM), Label = "tour shot", OneShot = true }, offset: SoundMixPass.Fire(SoundSystem.MixClassic)); }
            await Wait(0.15);
            foreach (var v in _sound.DescribeVoices("tour shot")) GD.Print($"SOUND-DIRECTION-TOUR voice shot {names[i]}: {v}");
            await Wait(0.75);
            if (hit.Length > 0)
            {
                var e = new SoundEmitter { Follow = () => Around(hitM), Label = "tour hit", OneShot = true };
                GD.Print($"SOUND-DIRECTION-TOUR post hit {names[i]} {bearing:0} deg {hitM:0.#} m ms {Time.GetTicksMsec()}");
                e.Switches.Set(AudioCatalog.MaterialType, SmFormats.Audio.Fnv.Hash32("ceramite_armour"));
                using (HitCall(HitCallClass.Melee, "tour", "P0")) _sound.Post(hit, e, offset: SoundMixPass.Hit(SoundSystem.MixClassic));
                await Wait(0.15);
                foreach (var v in _sound.DescribeVoices("tour hit")) GD.Print($"SOUND-DIRECTION-TOUR voice hit {names[i]}: {v}");
                await Wait(1.15);
            }
            else await Wait(1.3);
        }
        label.Text = "";
        await Wait(1.0);
        GD.Print("SOUND-DIRECTION-TOUR end");
        GetTree().Quit(0);
    }
}
