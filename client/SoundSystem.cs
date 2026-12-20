using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using SmContent;

namespace SmClient;

/// <summary>
/// Where a sound plays from (M26b): a fixed position, or a node it follows (a player, a projectile); its switch values
/// (<see cref="SoundSwitches"/>: the surface, the local-player group) and an ID for container histories and stops.
/// </summary>
public sealed class SoundEmitter
{
    static long _next = 1;
    public ulong Id { get; } = (ulong)Interlocked.Increment(ref _next);
    public Vector3 Position;
    public Func<Vector3?>? Follow;
    public SoundSwitches Switches = new();
    /// <summary>The local player's own emitter: its 3D sounds are kept at least <see cref="SoundSystem.OwnMinDistance"/> close.</summary>
    public bool Own;
    public string Label = "";
    /// <summary>sound/editor-roll-hop: how the player last evaded (<see cref="SoundMixCatalog.EvadeKindRoll"/> or <see cref="SoundMixCatalog.EvadeKindHop"/>); null: not yet or a jump-pack dash. Read by the mix editor entries.</summary>
    public string? EvadeKind;
    /// <summary>A crowd's sounds counted together (<see cref="SoundSystem.GroupVoices"/>) and kept off the others' voices (a full pool costs them nothing); null: none.</summary>
    public string? Group;
    /// <summary>A one-shot place (an impact, a launch, a detonation): its container histories are dropped once its voices end.</summary>
    public bool OneShot;
    /// <summary>
    /// Game parameters (RTPC ID → value) the emitter provides, e.g. <see cref="VoiceMixer.Speed"/> (m/s) for a player. A voice reads them
    /// once when it starts (interpretation: a landing's speed must not fall to 0 while its sound plays); <c>distance</c> is the listener's
    /// distance and is read every frame.
    /// </summary>
    public Dictionary<uint, float> Parameters = new();
    /// <summary>
    /// Replaces the distance curves (dry volume and low-pass) of this emitter's positioned voices; null keeps each voice's own. Musou's Orks (2026-11-07, the owner: "muffled, similar to weapons
    /// fire"): their voices take the weapon-fire curve (<see cref="SoundSystem.AttenuationOf"/>), so they carry and grow duller with distance instead of vanishing past 10 m.
    /// </summary>
    public SmFormats.Audio.WwiseAttenuation? AttenuationOverride;
    /// <summary>
    /// musou/audio-pass (Musou Mode only, <see cref="MusouAudioRules"/>): this emitter's character voice lines (speech) are the player's own and must be heard in full: no Set/Reset action of
    /// the data (an explosion's low-pass or volume cut) touches them, no instance limit kills them, no other voice steals their player, they play at the loudest point of their curve and
    /// on a bus without the reverb and limiter of <see cref="SoundSystem.BusName"/>. False everywhere else: the sound system behaves exactly as before.
    /// </summary>
    public bool ProtectSpeech;
    /// <summary>
    /// musou/audio-pass (Musou Mode only): the extra layers of the player's own bolter shot sit on an emitter of their own with this set: not stolen at the voice cap, not cut by a Stop action,
    /// not ducked by the data's Set/Reset actions, no instance limit. Same bus as any sound. False everywhere else.
    /// </summary>
    public bool ProtectGun;
    /// <summary>musou/audio-pass (Musou Mode only): the listener distance this emitter's voices read their curves at is multiplied by this (1.2 = the curves end at 1/1.2 of their distance: 20 % more falloff). 1 everywhere else.</summary>
    public float DistanceScale = 1f;
    /// <summary>musou/npc-voices-only (Musou Mode only): extra multiplier of the listener distance for this emitter's character speech only (a player's voice lines carry farther). 1 everywhere else.</summary>
    public float VoiceDistanceScale = 1f;
    /// <summary>musou/audio-pass (Musou Mode only): the emitter's voices are positioned even when the event's own are not (a 2D confirm sound), reading <see cref="AttenuationOverride"/>. False everywhere else.</summary>
    public bool Positioned;
    /// <summary>
    /// musou/soundscape-tuning (Musou Mode only): a threat cue close to or aimed at the player. Its voices are never stolen by another sound, never ducked by the data's Set/Reset actions, and take any
    /// other voice's player at the cap (use it with <see cref="Group"/> null). False everywhere else.
    /// </summary>
    public bool Threat;
    /// <summary>
    /// grenade-reliability-1214 (every mode): a grenade's own loop (<c>NetworkView.SoundProjectiles</c>; rules in <see cref="KeptLoopRules"/>). Its voices are never stolen by another sound, take no part in the
    /// instance limits (neither as a newcomer nor as a victim of another sound's limit) and wait up to <see cref="KeptLoopRules.MaxLate"/> for their decode; at the cap
    /// it takes a player from the lowest-priority voice whatever its own priority. Under Classic PvP's always-start pool (every new sound starts) it is never the voice cut at a full pool
    /// (<see cref="EndingVictim"/> passes over it). Its range is the data's as for every voice: an infinite loop (loop count 0) waits virtual past its attenuation, any other voice (the frag trails' one-shot
    /// picks of their continuous containers) is culled when it starts out of range, reported <see cref="KeptVoiceFate.OutOfRange"/>, and the container's next pick tries again. False everywhere else (and with
    /// <c>--old-grenade-reliability</c>).
    /// </summary>
    public bool KeepLoop;
    /// <summary>musou/soundscape-tuning (Musou Mode only): the far war's emitters; their voices take <see cref="SoundSystem.BackgroundDb"/> (the duck under close combat). False everywhere else.</summary>
    public bool Background;
    /// <summary>weather W5 (Warfront only): a live extra gain (dB, 0 or negative) and low-pass (Wwise 0..100 units, 0 or more) added to this emitter's voices every frame: the battle's wind bed under a roof. 0 everywhere else, so nothing else changes.</summary>
    public float LiveDb, LiveLpf;
    /// <summary>sounds-bubble-1213 (Fable B2): no behind cue for this emitter's voices (a hit on the own player placed toward its shooter). False everywhere else.</summary>
    public bool NoRearCue;

    public Vector3 Current => Follow?.Invoke() ?? Position;
}

/// <summary>
/// The two behaviours of the footsteps fix and which posts get them (<c>--sound-limits</c>): the nodes' "limit sound instances" (<see cref="InstanceLimiter"/>) and the volume
/// threshold on non-positioned voices (<see cref="VoiceAudibility"/>). <c>None</c>: neither, exactly the behaviour before the fix. <c>Footsteps</c> (default): both, for the posts of
/// <c>is_footstep_sound</c> commands (footsteps and landings) only. <c>All</c>: both, for every post.
/// </summary>
public enum InstanceLimits { None, Footsteps, All }

/// <summary>What <see cref="SoundSystem.PostSpeech"/> did: started a line, dropped it (the character was still speaking), found no line in the dialogue tree, or has no speech bank.</summary>
public enum SpeechResult { Started, Busy, NoLine, NoSpeech }

/// <summary>
/// Plays the catalogue's voices in Godot (M26b): decoded Ogg (<see cref="AudioCatalog.Ogg"/>, on worker threads) loaded with
/// <c>AudioStreamOggVorbis.LoadFromBuffer</c> into pooled <see cref="AudioStreamPlayer3D"/>s (positioned voices) and
/// <see cref="AudioStreamPlayer"/>s (non-positioned), with the data's volume, pitch and distance attenuation (the dry volume
/// curve applied each frame from the listener's distance; Godot's own attenuation off), a voice cap that steals the lowest
/// priority, then the quietest, then the oldest voice, continuous containers continued on time, Stop actions per emitter, and
/// a bus "SmSfx" (reverb send for the map's environment regions, then a hard limiter) into Master.
/// M33: the live mix of each voice (<see cref="VoiceMixer"/>: volume, pitch and low-pass from its parent chain, the output buses incl.
/// the master, RTPC curves for distance and speed, the attenuation's volume and low-pass curves, and Set/Reset pitch, volume, LPF and
/// mute actions with fades), low-pass through twenty filter buses, SetSwitch actions, and one-at-a-time character voices (barks).
/// **Provisional**: <see cref="GlobalGainDb"/> (ours), the reverb's settings, the LPF value → cutoff mapping and its filter (ours), Wwise
/// curve and fade shapes drawn as lines; relative volumes are the data's.
/// </summary>
public partial class SoundSystem : Node
{
    public const int Max3D = 48, Max2D = 16;
    /// <summary>Metres: own 3D voices are attenuated as if no farther than this (the camera sits behind the player).</summary>
    public const float OwnMinDistance = 1.5f;
    /// <summary>Seconds a voice may wait for its decode before it is dropped as late.</summary>
    public const double MaxLate = 0.35;
    public const string BusName = "SmSfx";

    /// <summary>Global gain on every voice (dB; ours: 0, i.e. none; the data's master bus volume, -7 dB, is part of each voice's mix).</summary>
    public float GlobalGainDb { get; set; } = 0f;

    /// <summary>
    /// audio-1220 W2: the data's bus Set/Reset actions are shaped for Classic PvP (<see cref="SoundLoudness.ClassicBusActions"/>: half as deep, reset after at most 1.5 s) while no other shaping
    /// (<see cref="ShapeBusActions"/>, Musou Mode's) is set. Set per frame by the view: a Classic match without <c>--old-classic-loudness</c>.
    /// </summary>
    public bool ClassicBusShaping { get; set; }

    /// <summary>audio-1220 W2: Classic PvP's make-up gain on every voice but the raw ones (dB; <see cref="SoundLoudness.ClassicMakeUpDb"/> in a Classic match, 0 elsewhere and with <c>--old-classic-loudness</c>). Set per frame by the view.</summary>
    public float ClassicGainDb { get; set; }

    /// <summary>
    /// audio-1220 W2 g3: the own player's flat, unfiltered voices take <see cref="SoundLoudness.OwnBusName"/> (its own reverb and hard limiter, into Master) so their peaks no longer limit every
    /// other sound (<see cref="SoundLoudness.OnOwnBus"/>). Set per frame by the view with <see cref="ClassicBusShaping"/>: a Classic match without <c>--old-classic-loudness</c>. A voice keeps the
    /// bus it was given until its low-pass level changes.
    /// </summary>
    public bool OwnBusOn { get; set; }

    /// <summary>
    /// <c>--sound-limits none|footsteps|all</c> (<see cref="InstanceLimits"/>): which posts get the instance limits and the 2D volume threshold. The footsteps' layers hold limits of 1 to
    /// 4 (a footstep cuts the tail of the last one); 2,945 nodes in all set them (the footsteps' among them; bolter shots 1 and 2, blasts, melee hits). Default since the polish pass P1:
    /// every post (<c>all</c>; the owner, 2026-11-10, after the A/B clips: "yes lets apply the cap to all for sound A/B"); <c>--sound-limits footsteps</c> restores the footstep posts only (the
    /// default from the footsteps fix to P1). The flag bytes' order stays an interpretation (low confidence) and the -60 dB cut ours, so a misread would reach hit confirms, speech and the
    /// match-end stingers: testers are asked to report any hit, kill or voice sound that goes missing; <see cref="LimitNodesReport"/> lists the nodes that fired with their flags.
    /// </summary>
    public InstanceLimits Limits { get; set; } = InstanceLimits.All;

    /// <summary>
    /// <c>--footstep-gain &lt;dB&gt;</c> (ours; 0 by default): added to every footstep and landing voice, a listening aid on top of the owner's footstep level (<see cref="FootstepLevel"/>) and
    /// the RTPC volume ceiling (<see cref="RtpcCap"/>): docs/discovery.md, "Footsteps, second pass".
    /// </summary>
    public float FootstepGainDb { get; set; }

    /// <summary>
    /// <c>--rtpc-volume-cap peak|node|voice|off</c> (sound/footsteps-2): how positive RTPC volume offsets are bounded (<see cref="RtpcVolumeCap"/>; default peak,
    /// interpretation; <c>off</c> = the behaviour before the branch, the listening comparison).
    /// </summary>
    public RtpcVolumeCap RtpcCap { get; set; } = RtpcVolumeCaps.Default;

    /// <summary>
    /// sound/louder-farther (owner, 2026-11-08; ours): every voice louder and every distance curve read as if the source were nearer (<see cref="SoundLoudness"/>; both modes).
    /// <c>--loudness-gain</c>, <c>--loudness-range</c>, <c>--loudness-original</c>.
    /// </summary>
    public SoundLoudness Loudness { get; set; } = SoundLoudness.Default;

    /// <summary>Seconds a voice killed by an instance limit fades out over (ours: Wwise kills with a short fade, its length is not in the data).</summary>
    public const double KillFade = 0.03;

    /// <summary>Test aid: called with a line for every voice an instance limit kills or drops (<c>--log-sound footstep</c>).</summary>
    public Action<string>? LimitLog { get; set; }

    // ---- musou/sound-ab (test aid, owner 2026-11-10): A/B switches the Musou hook sets (NetworkView.MusouSoundAb.cs, Musou Mode only); every default is the behaviour as it was. ----

    /// <summary>The data's Set/Reset actions aimed at a bus (the explosions' "deafening" low-pass and volume cuts on every sound) are dropped. False: as before.</summary>
    public bool IgnoreBusActions { get; set; }
    /// <summary>
    /// musou/soundscape-tuning (Musou Mode only): how the data's Set/Reset actions on buses (an explosion's deafening) are shaped: null (the default) applies them as the data has them; else the policy drops
    /// the ones from a blast beyond its radius and makes the rest shallower and shorter (<see cref="MusouSoundscape.ShapeDuck"/>).
    /// </summary>
    public Func<SoundPropertyAction, float, SoundPropertyAction?>? ShapeBusActions { get; set; }
    /// <summary>musou/soundscape-tuning (Musou Mode only): dB added to the voices of <see cref="SoundEmitter.Background"/> emitters (the far war's duck under close combat); 0 everywhere else.</summary>
    public float BackgroundDb { get; set; }
    /// <summary>
    /// sound/classic-soundscape (Classic PvP only; the owner's interview 2026-11-13, <see cref="ClassicSoundscape"/>): how other players' sounds posted with a <see cref="VoiceOffset.Scape"/> class are
    /// ranged, protected and panned. <see cref="ScapeMode.Old"/> (the default here: Musou Mode, the menus and <c>--old-classic-mix</c>) leaves every voice exactly as before.
    /// </summary>
    public ScapeMode Scape { get; set; } = ScapeMode.Old;

    // ---- sounds-bubble-1213 (owner 2026-12-13): precise direction, instance limits by audibility, hit groups (SoundDirection, InstanceLimiter) ----

    /// <summary>
    /// How the listener and the direction cues are set (<see cref="SoundDirection"/>): <see cref="DirectionMode.Old"/> (the default here: Musou Mode, Warfront, the menus and
    /// <c>--old-sound-direction</c>) leaves every voice as before; the network view sets <see cref="DirectionMode.Precise"/> in Classic PvP.
    /// </summary>
    public DirectionMode Direction { get; set; } = DirectionMode.Old;
    /// <summary>The panning strength of positioned voices that are not the own player's in <see cref="DirectionMode.Precise"/> (<c>--sound-pan-strength</c>; default <see cref="SoundDirection.PanningStrength"/>).</summary>
    public float PanStrength { get; set; } = SoundDirection.PanningStrength;
    /// <summary>Where the listener stands in <see cref="DirectionMode.Precise"/> (the own character's sound point, Godot space); null (or no anchor): the camera's place.</summary>
    public Func<Vector3?>? ListenerAnchor { get; set; }
    /// <summary>Whether the world hides <c>to</c> from <c>from</c> (both Godot space) for the occlusion cue; null: no occlusion.</summary>
    public Func<Vector3, Vector3, bool>? Occluded { get; set; }
    /// <summary><c>--old-instance-limits</c> (restore switch, sounds-bubble-1213 A1): the data's instance limits by age alone (oldest killed, or the new one dropped), as before.</summary>
    public static readonly bool OldInstanceLimits = OS.GetCmdlineUserArgs().Contains("--old-instance-limits");
    /// <summary><c>--old-hit-groups</c> (restore switch, sounds-bubble-1213 A3): a voice of an on-hit call takes its mixer group by its event's name, as before (not always "Melee and bullet impacts").</summary>
    public static readonly bool OldHitGroups = OS.GetCmdlineUserArgs().Contains("--old-hit-groups");
    /// <summary>sounds-bubble-1213: flat (2D) voices of others and of one-shot places played positioned (<see cref="SoundDirection.Positions"/>), by event, for the log.</summary>
    public readonly Dictionary<string, int> PositionedFlat = new(StringComparer.OrdinalIgnoreCase);
    AudioListener3D? _listener;
    Vector3 _heading = new(0f, 0f, -1f);
    bool _listenerOn;
    readonly Dictionary<ulong, (float Occlusion, double CheckAt, bool Hidden)> _occlusion = new();
    readonly HashSet<ulong> _occlusionSeen = new();
    double _occlusionAt;
    /// <summary>sounds-bubble-1213 (Fable B2): while set, every emitter posted gets <see cref="SoundEmitter.NoRearCue"/> (the network view's scope around a hit on the own player).</summary>
    public bool PostsNoRearCue { get; set; }
    /// <summary>Occlusion rays cast and emitters found hidden (the log line).</summary>
    public long OcclusionRays, OcclusionHidden;
    /// <summary>No low-pass is rendered (every voice on the unfiltered buses). False: as before.</summary>
    public bool NoLowPass { get; set; }
    /// <summary>The on-hit high-pass buses are not used (hits play on the plain buses). False: as before.</summary>
    public bool NoHitFilter { get; set; }
    /// <summary>The data's instance limits are not applied to any post. False: as before.</summary>
    public bool NoInstanceLimits { get; set; }
    /// <summary>The voice cap (positioned, flat) at which a new voice steals one. Default: <see cref="Max3D"/>, <see cref="Max2D"/>.</summary>
    public int Cap3D { get; set; } = Max3D;
    public int Cap2D { get; set; } = Max2D;
    /// <summary>Test aid: called with a line for each bus Set/Reset action, voice steal and instance-limit kill (<c>--log-sound mixab</c>).</summary>
    public Action<string>? MixLog { get; set; }
    /// <summary>Bus Set/Reset actions applied and dropped (<see cref="IgnoreBusActions"/>).</summary>
    public int BusActions, BusActionsDropped;
    /// <summary>Test aid (<c>--log-sound mixab</c>): the stolen voices are tallied for <see cref="MixLine"/> (by event, loud ones, cut young).</summary>
    public bool MixStats { get; set; }
    readonly Dictionary<string, int> _stolen = new();
    int _stolenLoud, _stolenLoudYoung;
    bool _limitersBypassed;
    readonly Dictionary<uint, bool> _isBus = new();

    /// <summary>Whether a Set/Reset target is a bus (every sound routed through it, not the event's own sound).</summary>
    bool IsBus(uint target)
    {
        if (_catalog is null) return false;
        if (!_isBus.TryGetValue(target, out bool bus)) _isBus[target] = bus = _catalog.Library.Find(target)?.Type == SmFormats.Audio.HircType.Bus;
        return bus;
    }

    /// <summary>Bypasses (true) or restores the hard limiters on <see cref="BusName"/> and Master (musou/sound-ab). The buses outlive this node, so <see cref="_ExitTree"/> restores them.</summary>
    public void SetLimitersBypassed(bool bypass)
    {
        if (bypass == _limitersBypassed) return;
        _limitersBypassed = bypass;
        foreach (int bus in new[] { AudioServer.GetBusIndex(BusName), AudioServer.GetBusIndex(SoundLoudness.OwnBusName), 0 })   // audio-1220 g3: the own bus's limiter too
            if (bus >= 0)
                for (int i = 0; i < AudioServer.GetBusEffectCount(bus); i++)
                    if (AudioServer.GetBusEffect(bus, i) is AudioEffectHardLimiter) AudioServer.SetBusEffectEnabled(bus, i, !bypass);
    }

    AudioEffectLimiter? _softLimiter;
    bool _clipGuard;

    /// <summary>
    /// musou/soundscape-tuning (Musou Mode only): the clip guard on Master. On, a soft limiter (<see cref="MusouSoundscape.SoftThresholdDb"/>) sits ahead of Master's hard limiter and the hard limiter's ceiling
    /// is lowered by the master boost (<see cref="MusouSoundscape.GuardMasterCeilingDb"/>: Godot applies the bus volume after the effects, so the old ceiling left peaks over full scale). Off puts both back.
    /// The soft limiter stays on the bus, disabled, until this node leaves the tree.
    /// </summary>
    public void SetClipGuard(bool on)
    {
        if (on == _clipGuard) return;
        _clipGuard = on;
        s_clipGuardOn = on;
        int hard = -1;
        for (int i = 0; i < AudioServer.GetBusEffectCount(0); i++)
            if (AudioServer.GetBusEffect(0, i) is AudioEffectHardLimiter) { hard = i; break; }
        if (hard < 0) return;   // --sound-mix-classic: no limiter on Master, nothing to guard
        if (on && _softLimiter is null)
        {
            _softLimiter = new AudioEffectLimiter { ThresholdDb = MusouSoundscape.SoftThresholdDb, CeilingDb = MusouSoundscape.SoftCeilingDb, SoftClipDb = MusouSoundscape.SoftClipDb, SoftClipRatio = MusouSoundscape.SoftClipRatio };
            AudioServer.AddBusEffect(0, _softLimiter, hard);
            hard++;
        }
        for (int i = 0; i < AudioServer.GetBusEffectCount(0); i++)
        {
            var e = AudioServer.GetBusEffect(0, i);
            if (e == _softLimiter) AudioServer.SetBusEffectEnabled(0, i, on);
            else if (e is AudioEffectHardLimiter limiter) limiter.CeilingDb = MasterLimiterCeiling(on);   // on: the guard's; off: the master volume's own ceiling (hit-signatures P7)
        }
    }

    public override void _ExitTree()
    {
        SetClipGuard(false);
        if (_softLimiter is not null)
        {
            for (int i = AudioServer.GetBusEffectCount(0) - 1; i >= 0; i--)
                if (AudioServer.GetBusEffect(0, i) == _softLimiter) AudioServer.RemoveBusEffect(0, i);
            _softLimiter = null;
        }
        SetLimitersBypassed(false);
        if (_setClassicLoudness) SetClassicLoudness(false);   // audio-1220 g3: the menus and the next match start from the old ceilings
        RemoveMeters();
        if (SoundUpdateVerify) GD.Print(SoundUpdateVerifyLine() + " (end)");   // perf-fx-sound S1
        if (StealCount) GD.Print(StealLine() + " (end)");   // perf-fx-sound S2
        if (Audit is not null) { Audit.Sweep(_now + HitSoundAudit.CloseAfter + 1); foreach (var line in Audit.Lines(_now)) GD.Print(line + " (end)"); }   // sound-reliability-1209
        if (Coverage is not null) { FlushUnstarted(force: true); Coverage.Sweep(_now + DamageCoverage.After + 1); foreach (var line in Coverage.Lines(_now)) GD.Print(line + " (end)"); GD.Print(DirectionLine() + " (end)"); GD.Print(PoolLine() + " (end)"); }   // sounds-bubble-1213 A0
    }

    // ---- musou/sound-ab measurement (test aid): taps before the limiters measure the peaks they would cut ----

    sealed class Meter
    {
        public required string Bus;
        public required AudioEffectCapture Tap;
        public float Ceiling;
        /// <summary>The hard limiter the tap sits before (null when the bus has none): its ceiling is re-read at every read (review F9: the master slider moves it).</summary>
        public AudioEffectHardLimiter? Limiter;
        public float PeakDb = -200f, MaxReduction;
        public long Frames, Over, Over3;
    }
    readonly List<Meter> _meters = new();

    /// <summary>Puts a capture tap just before the hard limiter of <see cref="BusName"/> and of Master (or last when none), so <see cref="MeterLine"/> can say how far the mix goes over each ceiling.</summary>
    public void AddMeters()
    {
        if (_meters.Count > 0) return;
        foreach (var (name, fallback) in new[] { (BusName, -0.5f), (SoundLoudness.OwnBusName, -0.5f), ("Master", SoundMixPass.MasterCeilingDb) })   // audio-1220 g3: the own bus's meter
        {
            float ceiling = fallback;
            AudioEffectHardLimiter? hard = null;
            int bus = AudioServer.GetBusIndex(name);
            if (bus < 0) continue;
            int at = AudioServer.GetBusEffectCount(bus);
            for (int i = 0; i < AudioServer.GetBusEffectCount(bus); i++)
                if (AudioServer.GetBusEffect(bus, i) is AudioEffectHardLimiter limiter) { at = i; ceiling = limiter.CeilingDb; hard = limiter; break; }
            var tap = new AudioEffectCapture { BufferLength = 1f };
            AudioServer.AddBusEffect(bus, tap, at);
            _meters.Add(new Meter { Bus = name, Tap = tap, Ceiling = ceiling, Limiter = hard });
        }
    }

    void RemoveMeters()
    {
        foreach (var m in _meters)
        {
            int bus = AudioServer.GetBusIndex(m.Bus);
            if (bus < 0) continue;
            for (int i = AudioServer.GetBusEffectCount(bus) - 1; i >= 0; i--)
                if (AudioServer.GetBusEffect(bus, i) == m.Tap) AudioServer.RemoveBusEffect(bus, i);
        }
        _meters.Clear();
    }

    void ReadMeters()
    {
        foreach (var m in _meters)
        {
            int n = m.Tap.GetFramesAvailable();
            if (n <= 0) continue;
            if (m.Limiter is { } limiter) m.Ceiling = limiter.CeilingDb;   // review F9: the ceiling after a slider change or the clip guard
            var frames = m.Tap.GetBuffer(n);
            foreach (var f in frames)
            {
                float peak = MathF.Max(MathF.Abs(f.X), MathF.Abs(f.Y));
                float db = peak > 1e-9f ? 20f * MathF.Log10(peak) : -200f;
                m.Frames++;
                if (db > m.PeakDb) m.PeakDb = db;
                float over = db - m.Ceiling;
                if (over > 0f) { m.Over++; if (over > 3f) m.Over3++; if (over > m.MaxReduction) m.MaxReduction = over; }
            }
        }
    }

    /// <summary>
    /// The window since the last call, per tapped bus: the peak before the limiter (dBFS), the most the limiter had to take off (dB: the peak over its ceiling; a hard limiter takes
    /// that much at once and lets go over its release), and the share of samples over the ceiling and over it by more than 3 dB. Resets the window.
    /// </summary>
    public string MeterLine()
    {
        if (_meters.Count == 0) return "meters off";
        var parts = new List<string>();
        foreach (var m in _meters)
        {
            parts.Add($"{m.Bus} peak {m.PeakDb:0.0} dBFS limiter {(m.MaxReduction > 0f ? $"-{m.MaxReduction:0.0}" : "0")} dB over {100.0 * m.Over / Math.Max(1, m.Frames):0.0}% over3 {100.0 * m.Over3 / Math.Max(1, m.Frames):0.0}%");
            m.PeakDb = -200f; m.MaxReduction = 0f; m.Frames = m.Over = m.Over3 = 0;
        }
        return string.Join("; ", parts) + (_limitersBypassed ? " (limiters bypassed)" : "");
    }

    /// <summary>
    /// The mix now (musou/sound-ab log): voices playing (positioned, flat, of the caps), on a low-pass bus (and the highest level), on the hit buses; the live bus Set/Reset changes
    /// (target, property, value x weight); and the playing voices by source (group, else the emitter's label without digits) with their summed level (dB, voices' own levels added as amplitudes).
    /// </summary>
    public string MixLine()
    {
        int p3 = 0, p2 = 0, filtered = 0, top = 0, hit = 0;
        var bySource = new Dictionary<string, (int Voices, double Amp)>();
        foreach (var a in _active)
        {
            if (a.Player is null) continue;
            if (a.Voice.Is3D) p3++; else p2++;
            if (a.LpfLevel > 0) { filtered++; top = Math.Max(top, a.LpfLevel); }
            if (a.Offset.HighPass && !NoHitFilter) hit++;
            string source = a.Emitter.Group ?? new string(a.Emitter.Label.Where(ch => !char.IsDigit(ch)).ToArray()).Trim();
            var (v, amp) = bySource.GetValueOrDefault(source);
            bySource[source] = (v + 1, amp + Math.Pow(10, a.Effective / 20.0));
        }
        var live = _mods.Live(_now).Where(e => IsBus(e.Target)).Select(e => $"{e.Target:x8} {e.Property} {e.Value:0.#}x{e.Weight:0.00}");
        string sources = string.Join(", ", bySource.OrderByDescending(kv => kv.Value.Amp).Take(6).Select(kv => $"{kv.Key} {kv.Value.Voices} ({20 * Math.Log10(Math.Max(1e-9, kv.Value.Amp)):0} dB)"));
        string stolen = $"stolen loud (>= -20 dB) {_stolenLoud} (cut under 0.3 s old {_stolenLoudYoung}), top stolen: {(_stolen.Count == 0 ? "none" : string.Join(", ", _stolen.OrderByDescending(kv => kv.Value).Take(4).Select(kv => $"{kv.Key} {kv.Value}")))}";
        _stolen.Clear(); _stolenLoud = _stolenLoudYoung = 0;
        string Cap(bool positioned) => PoolCap(positioned) == int.MaxValue ? "uncapped" : PoolCap(positioned).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return $"voices {p3}/{Cap(true)}+{p2}/{Cap(false)} virtual {_active.Count - p3 - p2}, low-passed {filtered} (top level {top} = {CutoffHz(top * LpfStep):0} Hz), hit-filtered {hit}; bus changes live: {(live.Any() ? string.Join(", ", live) : "none")}; by source: {sources}; {stolen}";
    }

    /// <summary>One filter bus per this many LPF units (0 = no filter, the bus <see cref="BusName"/>): 20 buses; ours.</summary>
    public const float LpfStep = 5f;
    public const int LpfBuses = 20;
    static readonly string[] LpfNames = Enumerable.Range(0, LpfBuses + 1).Select(i => $"SmLpf{i}").ToArray();
    public static string LpfBusName(int level) => LpfNames[Math.Clamp(level, 0, LpfBuses)];

    /// <summary>
    /// sound/mix-and-reloads: the on-hit buses (<see cref="VoiceOffset.HighPass"/>): a high-pass at <see cref="SoundMixPass.HitHighPassHz"/> (24 dB per octave) into <see cref="BusName"/>;
    /// level k of them also holds the low-pass of <see cref="LpfBusName"/>(k).
    /// </summary>
    public const string HitBusName = "SmHit";
    static readonly string[] HitNames = Enumerable.Range(0, LpfBuses + 1).Select(i => i == 0 ? HitBusName : $"SmHitLpf{i}").ToArray();
    public static string HitBusOf(int level) => HitNames[Math.Clamp(level, 0, LpfBuses)];

    /// <summary>
    /// musou/audio-pass: the buses of the protected voices (only <see cref="SoundEmitter.ProtectSpeech"/> emitters use it, so no other sound is routed
    /// differently): <see cref="VoiceBusName"/> straight into Master (the own character's lines).
    /// </summary>
    public const string VoiceBusName = "SmVoice";

    /// <summary>sound/mix-expand: the bus of raw voices (<see cref="SoundMixEffect.Raw"/>): straight into Master, no reverb, no limiter, no filters.</summary>
    public const string RawBusName = "SmRaw";

    /// <summary>The <see cref="Active.LpfLevel"/> of a voice on the raw bus (the filter levels are 0..<see cref="LpfBuses"/>, -1 = not set yet).</summary>
    const int RawLevel = -2;

    /// <summary><c>--sound-mix-classic</c> (test aid): the mix before sound/mix-and-reloads (no fire and hit gains, no hit high-pass, master as set, no jump pack tail fade).</summary>
    public static readonly bool MixClassic = OS.GetCmdlineUserArgs().Contains("--sound-mix-classic");

    /// <summary>The master bus at the options' master level with the pass's 10 % boost (<see cref="SoundMixPass.MasterBusDb"/>), and a limiter on it so the boost does not clip.</summary>
    /// <remarks>hit-signatures P7 (2026-12-01): the limiter's ceiling follows the bus volume (<see cref="SoundMixPass.MasterLimiterCeilingDb"/>), because Godot applies the volume after the
    /// bus's effects: the output leaves at -0.3 dBFS at most (it reached +0.53 with the ceiling at -0.3 and the slider full). <c>--old-master-ceiling</c> keeps -0.3 before the volume;
    /// Musou Mode's clip guard, while on, keeps its own ceiling. Classic PvP and the menus only: Musou Mode and Warfront keep -0.3 before the volume (<see cref="SetClassicMatch"/>).</remarks>
    public static void ApplyMasterVolume(float linear)
    {
        AudioServer.SetBusVolumeDb(0, SoundMixPass.MasterBusDb(linear, MixClassic));
        AudioEffectHardLimiter? existing = null;
        for (int i = 0; i < AudioServer.GetBusEffectCount(0) && existing is null; i++)
            existing = AudioServer.GetBusEffect(0, i) as AudioEffectHardLimiter;
        switch (SoundMixPass.MasterLimiterPlan(MixClassic, existing is not null))   // review F8: the steps and the ceiling are pinned engine-free (SoundMixPassTests)
        {
            case SoundMixPass.MasterLimiterStep.Update: existing!.CeilingDb = MasterLimiterCeiling(s_clipGuardOn); break;
            case SoundMixPass.MasterLimiterStep.Add: AudioServer.AddBusEffect(0, new AudioEffectHardLimiter { CeilingDb = MasterLimiterCeiling(s_clipGuardOn), PreGainDb = 0f }); break;
        }
    }

    /// <summary><c>--old-master-ceiling</c> (restore switch, hit-signatures P7): Master's limiter at -0.3 dB ahead of the bus volume, as before.</summary>
    public static readonly bool OldMasterCeiling = OS.GetCmdlineUserArgs().Contains("--old-master-ceiling");

    /// <summary>Master's hard limiter ceiling for the bus's current volume, or the clip guard's while <paramref name="clipGuardOn"/> (<see cref="SoundMixPass.MasterLimiterCeilingFor"/>).</summary>
    static float MasterLimiterCeiling(bool clipGuardOn) => SoundLoudness.MasterCeilingDb(
        SoundMixPass.MasterLimiterCeilingFor(AudioServer.GetBusVolumeDb(0), clipGuardOn, MusouSoundscape.GuardMasterCeilingDb, OldMasterCeiling, s_classicMatch),
        AudioServer.GetBusVolumeDb(0), s_classicLoudness && !clipGuardOn);   // audio-1220 g3: Classic's -1.5 dB ceiling

    /// <summary>audio-1220 W2 g3: Classic PvP's loudness pass is on (the hard limiters at <see cref="SoundLoudness.ClassicCeilingDb"/>); the buses are shared, so it is a static like <see cref="s_classicMatch"/>.</summary>
    static bool s_classicLoudness;

    /// <summary>Whether this sound system turned <see cref="s_classicLoudness"/> on (it turns it off when it leaves the tree).</summary>
    bool _setClassicLoudness;

    /// <summary>
    /// audio-1220 W2 g3: turns Classic's limiter ceilings on or off (the sound bus's and the own bus's <see cref="SoundLoudness.SfxCeilingDb"/>, Master's <see cref="SoundLoudness.MasterCeilingDb"/>)
    /// and updates the limiters at once. No change: nothing done. Called per frame by the view through <see cref="ApplyClassicLoudness"/>.
    /// </summary>
    public static void SetClassicLoudness(bool on)
    {
        if (on == s_classicLoudness) return;
        s_classicLoudness = on;
        foreach (string name in new[] { BusName, SoundLoudness.OwnBusName })
        {
            int bus = AudioServer.GetBusIndex(name);
            if (bus < 0) continue;
            for (int i = 0; i < AudioServer.GetBusEffectCount(bus); i++)
                if (AudioServer.GetBusEffect(bus, i) is AudioEffectHardLimiter limiter) limiter.CeilingDb = SoundLoudness.SfxCeilingDb(on);
        }
        for (int i = 0; i < AudioServer.GetBusEffectCount(0); i++)
            if (AudioServer.GetBusEffect(0, i) is AudioEffectHardLimiter limiter) { limiter.CeilingDb = MasterLimiterCeiling(s_clipGuardOn); break; }
    }

    /// <summary>The view's per-frame call (audio-1220 g3): the own bus routing and Classic's ceilings, both on in a Classic match without <c>--old-classic-loudness</c>.</summary>
    public void ApplyClassicLoudness(bool on)
    {
        OwnBusOn = on;
        if (on) _setClassicLoudness = true;
        SetClassicLoudness(on);
    }

    /// <summary>Musou Mode's clip guard is on (it owns Master's ceiling meanwhile; the buses are shared by every sound system).</summary>
    static bool s_clipGuardOn;

    /// <summary>Review finding 2 (2026-12-02): the match is Classic PvP, or no match runs (the menus); false in Musou Mode and Warfront, which keep the old ceiling.</summary>
    static bool s_classicMatch = true;

    /// <summary>
    /// Review finding 2: the network view tells the sound which kind of match plays (every frame; false for Musou Mode and Warfront, true again when it leaves), and Master's hard limiter
    /// takes that kind's ceiling at once (unless the clip guard owns it). No change: nothing done.
    /// </summary>
    public static void SetClassicMatch(bool classic)
    {
        if (classic == s_classicMatch) return;
        s_classicMatch = classic;
        for (int i = 0; i < AudioServer.GetBusEffectCount(0); i++)
            if (AudioServer.GetBusEffect(0, i) is AudioEffectHardLimiter limiter) { limiter.CeilingDb = MasterLimiterCeiling(s_clipGuardOn); break; }
    }

    /// <summary>
    /// The cutoff (Hz) a Wwise LPF value stands for: exponential from 20 kHz at 0 to 150 Hz at 100. **Provisional approximation**
    /// (ours): the engine's mapping is not in the data.
    /// </summary>
    public static float CutoffHz(float lpf) => 20000f * MathF.Pow(150f / 20000f, Math.Clamp(lpf, 0f, 100f) / 100f);

    readonly AudioCatalog _catalog;
    readonly Dictionary<uint, AudioStreamOggVorbis?> _streams = new();
    readonly HashSet<uint> _decoding = new();
    readonly ConcurrentQueue<(uint Wem, byte[]? Ogg, double Ms)> _decoded = new();
    readonly SemaphoreSlim _workers = new(2, 2);
    readonly List<Pending> _pending = new();
    readonly List<Active> _active = new();
    readonly List<(SoundRepeat Repeat, SoundEmitter Emitter, double Due, string Event)> _repeats = new();
    readonly List<(uint Target, SoundEmitter Emitter, double Due)> _stops = new();
    readonly HashSet<SoundEmitter> _oneShots = new();
    readonly SoundModifiers _mods = new();
    readonly List<(double Due, SoundPropertyAction Action, ulong Emitter, string Event)> _properties = new();
    /// <summary>Emitter → time its current character voice ends: a new bark before then is dropped (the speech containers allow one instance).</summary>
    readonly Dictionary<ulong, double> _speechUntil = new();
    double _pruneAt;
    float _masterDb;
    double _forgetAt;
    readonly Stack<AudioStreamPlayer3D> _free3D = new();
    readonly Stack<AudioStreamPlayer> _free2D = new();
    int _created3D, _created2D;
    double _now;
    AudioEffectReverb? _reverb;
    /// <summary>audio-1220 g3: the own bus's reverb (<see cref="SoundLoudness.OwnBusName"/>), set to the sound bus's every frame.</summary>
    AudioEffectReverb? _ownReverb;
    float _reverbTarget;

    // Statistics for the log.
    public readonly Dictionary<string, (int Posts, int Voices)> ByEvent = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, int> Misses = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, int> ContByEvent = new();
    readonly Dictionary<string, Census> _census = new(StringComparer.OrdinalIgnoreCase);
    sealed class Census { public int Started, TwoD, Loops; public double SumDb; public HashSet<string> Labels = new(); }
    void Tally(Active a)
    {
        var c = _census.TryGetValue(a.Event, out var e) ? e : _census[a.Event] = new Census();
        c.Started++; if (!a.Voice.Is3D) c.TwoD++; if (a.Voice.LoopCount == 0) c.Loops++;
        c.SumDb += MixOf(a).VolumeDb;
        if (c.Labels.Count < 4) c.Labels.Add(a.Emitter.Label);
    }
    /// <summary>--log-sound census: one line per event (posts, voices started, 2D voices, looping voices, mean volume dB, continuations, emitter labels).</summary>
    public IEnumerable<string> CensusLines() => _census.OrderByDescending(kv => kv.Value.Started).Take(25).Concat(_census.Where(kv => ContByEvent.GetValueOrDefault(kv.Key) > 0)).Distinct().Select(kv =>
        $"CENSUS {kv.Key} posts {ByEvent.GetValueOrDefault(kv.Key).Posts} started {kv.Value.Started} 2D {kv.Value.TwoD} loopvoices {kv.Value.Loops} meandb {kv.Value.SumDb / Math.Max(1, kv.Value.Started):F1} cont {ContByEvent.GetValueOrDefault(kv.Key)} labels {string.Join('|', kv.Value.Labels)}");
    public int Posts, VoicesStarted, Steals, Late, PeakActive, Virtual, Culled, Revived, StreamsLoaded, UnsupportedActions, MissingMedia, Continuations;
    /// <summary>polish pass P1: revived loops that went on from their running position instead of their start.</summary>
    public int LoopsResumed;
    /// <summary>M33 counters: property actions applied, switch actions, bark posts, barks dropped (one at a time per character), barks with no line, voices started on a filter bus, bus changes.</summary>
    public int PropertyActions, SwitchActions, Barks, BarksDropped, BarksSilent, FilteredStarts, FilterChanges;
    /// <summary>Footsteps-fix counters: voices killed and dropped by instance limits, voices not started because they are under the volume threshold.</summary>
    public int LimitKills, LimitDrops, ThresholdCulls;
    /// <summary>polish pass P1: per limiting node, its limit and flags as read from the bank and how often it killed an older instance or dropped the new voice (for the owner's A/B).</summary>
    readonly Dictionary<uint, (InstanceLimit Limit, byte Below, int Kills, int Drops)> _limitNodes = new();
    public double DecodeMsTotal, DecodeMsMax;
    public int DecodesDone;

    sealed record Pending(SoundVoice Voice, SoundEmitter Emitter, double Due, string Event, long PostId, bool Limited, bool Footstep, VoiceOffset Offset, long Call = 0, HitCallClass? Hit = null);

    sealed class Active
    {
        public required SoundVoice Voice;
        public required SoundEmitter Emitter;
        /// <summary>sound/classic-soundscape: the voice's mix at 0 m, computed at most once per <see cref="_now"/> (a class's target is relative to it).</summary>
        public VoiceMix Mix0;
        public double Mix0At = double.NaN;
        public Node? Player;
        public required AudioStreamOggVorbis Stream;
        public required double Started;
        public required string Event;
        public float Effective;
        /// <summary>The emitter's game parameters at the start (read once).</summary>
        public Dictionary<uint, float>? Params;
        public int LpfLevel;
        public float AppliedPitch = 1f;
        /// <summary>The post that made the voice, and a unique handle for the limiter.</summary>
        public long PostId;
        public int Handle;
        /// <summary>The post asked for the instance limits and the 2D volume threshold (<c>--sound-limits</c>).</summary>
        public bool Limited;
        /// <summary>Posted for a footstep or landing (<see cref="FootstepGainDb"/> applies).</summary>
        public bool Footstep;
        /// <summary>What the post asked for on top of the data's mix (the owner's footstep level, <see cref="FootstepLevel"/>; the deeper impacts and the soft hit confirm, sound/impacts).</summary>
        public VoiceOffset Offset;
        /// <summary>Set when an instance limit killed the voice: it fades out and is released at this time.</summary>
        public double FadeUntil;
        /// <summary>sound/tuning-tool: the voice's <see cref="SoundTuningGroups"/> index (set at its start; -1 = none).</summary>
        public int Group = -1;
        /// <summary>sound/mix-expand: what the F7 mix editor does to this voice (null: nothing), resolved when the voice starts and again after any change of <see cref="SoundMixConfig.Version"/>.</summary>
        public SoundMixEffect? Fx;
        /// <summary>sound/editor-roll-hop: the editor entry this voice also answers to (<see cref="SoundMixCatalog.AliasOf"/>), set at its start.</summary>
        public string? Alias;
        public int FxVersion = -1;
        /// <summary>sound-reliability-1209: the on-hit sound call the voice belongs to (0: none) and its class (null: not an on-hit sound).</summary>
        public long Call;
        public HitCallClass? Hit;
        /// <summary>sound-reliability-1209: its player's <c>Play()</c> ran (false while a deferred start waits for <see cref="FlushStarts"/>), and the audit has its fate.</summary>
        public bool Sounded, Resolved;
        /// <summary>sound-reliability-1209: why the voice is being released early (the audit's fate of a young cut; default: stolen).</summary>
        public VoiceFate CutAs = VoiceFate.CutYoung;
        /// <summary>sounds-bubble-1213 A0: when the first voice of a call is read again (0: not probed) and its level when it took a player.</summary>
        public double ProbeAt;
        public float ProbeStart;
        /// <summary>sounds-bubble-1213: the listener distance at the voice's last mix (m; the steal's near-hit protection and the near field); far until first mixed.</summary>
        public float LastDistance = float.PositiveInfinity;
        public float AppliedPan = -1f;
        /// <summary>perf-fx-sound S1: the voice's mix memoised for one <see cref="_Process"/> (<see cref="_soundFrame"/>), valid while <see cref="Voice"/> is the same record.</summary>
        public int MixFrame = -1;
        public SoundVoice? MixVoice;
        public VoiceMix MixMemo;
        /// <summary>perf-fx-sound S1: the position and volume last given to the voice's player (set again only when they change; cleared when it takes a player).</summary>
        public Vector3 AppliedPos;
        public float AppliedVolume;
        public bool PosSet, VolumeSet;
    }

    // ---- perf-fx-sound S1 (2026-11-30, identical output): the per-frame voice update reads the camera once, mixes each voice once and calls the setters only on change ----

    /// <summary><c>--old-sound-update</c>: every voice looks the camera up and mixes anew for each question, and its position and volume are set every frame, as before.</summary>
    static readonly bool OldSoundUpdate = OS.GetCmdlineUserArgs().Contains("--old-sound-update");
    /// <summary><c>--sound-update-verify</c> (test aid): every cached value is compared with the value the old path computes, and every skipped setter with what the player holds; a line every 10 s.</summary>
    static readonly bool SoundUpdateVerify = OS.GetCmdlineUserArgs().Contains("--sound-update-verify");
    /// <summary>True for the whole of <see cref="_Process"/> (begun at its top, ended in its <c>finally</c>, after <see cref="UpdateActive"/>): the frame's camera is cached only there (the networked view reads the camera live elsewhere in the frame).</summary>
    bool _soundFrameOn;
    int _soundFrame;
    Camera3D? _frameCam;
    Vector3 _frameCamPos;
    long _verifyChecks, _verifyMismatches;
    double _verifyPrintAt;

    /// <summary>perf-fx-sound S1: starts the frame's caches (top of <see cref="_Process"/>; nothing with <c>--old-sound-update</c>).</summary>
    void BeginSoundFrame()
    {
        _soundFrame++;
        UpdateListener();   // sounds-bubble-1213: the listener at the own character (Precise), before anything reads its place
        if (OldSoundUpdate) return;
        _frameCam = GetViewport()?.GetCamera3D();
        _frameCamPos = _frameCam is null ? default : ListenerPosition(_frameCam);
        _soundFrameOn = true;
    }

    /// <summary>
    /// sounds-bubble-1213 (<see cref="SoundDirection"/>): in <see cref="DirectionMode.Precise"/> an <see cref="AudioListener3D"/> stands at <see cref="ListenerAnchor"/> (else the camera) turned to the
    /// camera's heading (yaw only) and is the viewport's listener; otherwise the camera hears, as before (the listener, if made, is released).
    /// </summary>
    void UpdateListener()
    {
        var camera = GetViewport()?.GetCamera3D();
        if (Direction != DirectionMode.Precise || camera is null)
        {
            if (_listenerOn && _listener is not null && IsInstanceValid(_listener)) _listener.ClearCurrent();
            _listenerOn = false;
            return;
        }
        if (_listener is null)
        {
            _listener = new AudioListener3D { Name = "DirectionListener", TopLevel = true };
            AddChild(_listener);
        }
        var forward = -camera.GlobalTransform.Basis.Z;
        if (SoundDirection.Heading(forward.X, forward.Z) is var (hx, hz)) _heading = new Vector3(hx, 0f, hz);   // straight up or down: the last heading holds (Fable N3)
        var heading = _heading;
        var at = ListenerAnchor?.Invoke() ?? camera.GlobalPosition;
        _listener.GlobalTransform = new Transform3D(Basis.LookingAt(heading, Vector3.Up), at);
        if (!_listener.IsCurrent()) _listener.MakeCurrent();
        _listenerOn = true;
    }

    /// <summary>
    /// Round 3 (controlled pan run): where the panner is told a non-own positioned voice is in <see cref="DirectionMode.Precise"/>: the true place with its side component held to
    /// <see cref="SoundDirection.SideMax"/> in the listener's axes (same distance; the mix's distance and cues use the true place). The true place elsewhere.
    /// </summary>
    Vector3 PanPlace(Vector3 pos, bool own)
    {
        if (Direction != DirectionMode.Precise || own || !_listenerOn || _listener is null || !IsInstanceValid(_listener)) return pos;
        var t = _listener.GlobalTransform;
        var local = t.Basis.Transposed() * (pos - t.Origin);
        var (x, y, z) = SoundDirection.LimitSide(local.X, local.Y, local.Z);
        return t.Origin + t.Basis * new Vector3(x, y, z);
    }

    /// <summary>Test aid (the direction tour, round 3): the playing voices of emitters labelled <paramref name="label"/>: event, effective level, positioned or flat, pan strength, distance, low-pass step.</summary>
    public IEnumerable<string> DescribeVoices(string label)
    {
        foreach (var a in _active)
            if (a.Emitter.Label == label && a.Player is not null)
                yield return $"{a.Event} {a.Effective:0.0} dB {(a.Player is AudioStreamPlayer3D p3 ? $"3D pan {p3.PanningStrength:0.##}" : "flat")} {DistanceNow(a.Emitter):0.0} m lpf step {a.LpfLevel}";
    }

    /// <summary>The emitter's distance from the listener (m) as the mix reads it; far without a camera.</summary>
    float DistanceNow(SoundEmitter e) => Distance(e) is var (_, d) ? d : float.PositiveInfinity;

    /// <summary>Where the sound is heard from: the direction listener's place while it is on, else the camera's.</summary>
    Vector3 ListenerPosition(Camera3D camera) => _listenerOn && _listener is not null ? _listener.GlobalPosition : camera.GlobalPosition;

    /// <summary>The listener's place and horizontal facing (Godot space) for the test aid and the cues: the direction listener's while it is on, else the camera's. Null without a camera.</summary>
    public (Vector3 Position, Vector3 Forward)? ListenerPose()
    {
        if (_listenerOn && _listener is not null) return (_listener.GlobalPosition, -_listener.GlobalTransform.Basis.Z);
        var camera = GetViewport()?.GetCamera3D();
        return camera is null ? null : (camera.GlobalPosition, -camera.GlobalTransform.Basis.Z);
    }

    /// <summary>The panning strength a positioned voice of an emitter gets (the test aid uses it too).</summary>
    public float PanningOf(bool own) => Direction == DirectionMode.Precise ? SoundDirection.PanningFor(Direction, own, 1f, PanStrength) : ClassicSoundscape.PanningStrength(Scape, own);

    /// <summary>
    /// The direction cues (low-pass units, dB) for a source at <paramref name="pos"/> of an emitter that is not the own player's: the behind cue and, with <paramref name="occlusion"/>, the occlusion's.
    /// <see cref="DirectionMode.Old"/>: the soundscape's behind low-pass only (Clear), as before.
    /// </summary>
    public (float Lpf, float Db) CuesAt(Vector3 pos, float occlusion = 0f, bool rear = true)
    {
        if (ListenerPose() is not var (from, forward)) return (0f, 0f);
        var to = pos - from;
        if (to.LengthSquared() <= 1e-4f) return (0f, 0f);
        float dot = forward.Dot(to.Normalized());
        if (Direction != DirectionMode.Precise) return (ClassicSoundscape.RearLpfFor(Scape, false, dot), 0f);
        var (rl, rd) = rear ? SoundDirection.Rear(Direction, false, dot, soft: !OldClassicLoudness) : (0f, 0f);   // audio-1220 W2: the softened cues (Precise is Classic PvP's)
        var (ol, od) = SoundDirection.Occlusion(occlusion, soft: !OldClassicLoudness);
        return (rl + ol, rd + od);
    }

    /// <summary>
    /// sounds-bubble-1213: each frame before any voice mixes, the occlusion of the emitters of the playing non-own positioned voices is eased toward what a ray from the listener says (cast at most
    /// every <see cref="SoundDirection.OcclusionRecheck"/> s per emitter); a new emitter takes its first ray's answer at once (<see cref="OcclusionOf"/>).
    /// </summary>
    void UpdateOcclusion(float delta)
    {
        if (Direction != DirectionMode.Precise || Occluded is null) return;
        _occlusionSeen.Clear();
        foreach (var a in _active)
        {
            if (a.Emitter.Own || !a.Voice.Is3D || !_occlusionSeen.Add(a.Emitter.Id)) continue;
            if (!_occlusion.TryGetValue(a.Emitter.Id, out var o)) continue;   // made at its first mix
            if (_now >= o.CheckAt) { o.Hidden = Hidden(a.Emitter); o.CheckAt = _now + SoundDirection.OcclusionRecheck; }
            o.Occlusion = SoundDirection.EaseOcclusion(o.Occlusion, o.Hidden, delta);
            _occlusion[a.Emitter.Id] = o;
        }
        if (_now >= _occlusionAt)
        {
            _occlusionAt = _now + 2.0;
            foreach (var id in _occlusion.Keys.Where(id => !_occlusionSeen.Contains(id) && !_pending.Any(p => p.Emitter.Id == id)).ToList()) _occlusion.Remove(id);
        }
    }

    bool Hidden(SoundEmitter e)
    {
        if (Occluded is null || ListenerPose() is not var (from, _)) return false;
        OcclusionRays++;
        bool hidden = Occluded(from, e.Current);
        if (hidden) OcclusionHidden++;
        return hidden;
    }

    /// <summary>The occlusion amount of an emitter (0..1); a new one takes its first ray's answer at once.</summary>
    float OcclusionOf(SoundEmitter e)
    {
        if (Direction != DirectionMode.Precise || Occluded is null || e.Own) return 0f;
        if (_occlusion.TryGetValue(e.Id, out var o)) return o.Occlusion;
        bool hidden = Hidden(e);
        _occlusion[e.Id] = (hidden ? 1f : 0f, _now + SoundDirection.OcclusionRecheck, hidden);
        return hidden ? 1f : 0f;
    }

    /// <summary>perf-fx-sound S1: ends the frame's caches (the <c>finally</c> of <see cref="_Process"/>, after <see cref="UpdateActive"/>) and prints the verify line every 10 s.</summary>
    void EndSoundFrame()
    {
        _soundFrameOn = false;
        _frameCam = null;
        if (SoundUpdateVerify && _now >= _verifyPrintAt) { _verifyPrintAt = _now + 10.0; GD.Print(SoundUpdateVerifyLine()); }
    }

    string SoundUpdateVerifyLine() => $"SOUND-UPDATE-VERIFY t {_now:F1} checks {_verifyChecks} mismatches {_verifyMismatches}{(OldSoundUpdate ? " (--old-sound-update: nothing cached, nothing to check)" : "")}";

    static bool SameBits(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);
    static bool SameBits(Vector3 a, Vector3 b) => SameBits(a.X, b.X) && SameBits(a.Y, b.Y) && SameBits(a.Z, b.Z);
    static bool SameBits(VoiceMix a, VoiceMix b) => SameBits(a.VolumeDb, b.VolumeDb) && SameBits(a.PitchCents, b.PitchCents) && SameBits(a.Lpf, b.Lpf);

    void VerifyNote(bool same, string what)
    {
        _verifyChecks++;
        if (same) return;
        _verifyMismatches++;
        if (_verifyMismatches <= 20) GD.Print($"SOUND-UPDATE-VERIFY mismatch t {_now:F3}: {what}");
    }

    static int _handles;
    long _posts;

    public SoundSystem(AudioCatalog catalog) { _catalog = catalog; Name = "SoundSystem"; _masterDb = catalog?.MasterBusVolume ?? 0f; }
    public SoundSystem() : this(null!) { }

    /// <summary>The sound system's clock, seconds (the live list stamps its rows with it).</summary>
    public double Now => _now;

    /// <summary>Test aid (<c>--sound-mix-proof</c>): the player settings of the playing voices of an event: "volume dB / pitch / bus" each, so a run can show what the mix editor did.</summary>
    public string Probe(string evt) => string.Join("; ", _active.Where(a => a.Player is not null && string.Equals(a.Event, evt, StringComparison.OrdinalIgnoreCase)).Select(a => a.Player switch
    {
        AudioStreamPlayer3D p3 => $"{p3.VolumeDb:0.0} dB / x{p3.PitchScale:0.000} / {p3.Bus}",
        AudioStreamPlayer p2 => $"{p2.VolumeDb:0.0} dB / x{p2.PitchScale:0.000} / {p2.Bus}",
        _ => "?",
    }));

    public int ActiveCount => _active.Count(a => a.Player is not null);
    public int PendingCount => _pending.Count;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        int bus = AudioServer.GetBusIndex(BusName);
        if (bus < 0)
        {
            AudioServer.AddBus();
            bus = AudioServer.BusCount - 1;
            AudioServer.SetBusName(bus, BusName);
            AudioServer.SetBusSend(bus, "Master");
            _reverb = new AudioEffectReverb { RoomSize = 0.6f, Damping = 0.5f, Spread = 1f, Dry = 1f, Wet = 0f, PredelayMsec = 20f };
            AudioServer.AddBusEffect(bus, _reverb);
            AudioServer.AddBusEffect(bus, new AudioEffectHardLimiter { CeilingDb = SoundLoudness.SfxCeilingDb(s_classicLoudness), PreGainDb = 0f });
        }
        else
        {
            // The bus was made by another SoundSystem (the menus' one, UiSounds, before a match): take its reverb so the map's environment regions still shape this one's sounds.
            for (int i = 0; i < AudioServer.GetBusEffectCount(bus) && _reverb is null; i++)
                if (AudioServer.GetBusEffect(bus, i) is AudioEffectReverb existing) _reverb = existing;
        }
        // The filter buses (M33): level k holds a low-pass at CutoffHz(k * LpfStep), sending to the reverb/limiter bus.
        for (int level = 1; level <= LpfBuses; level++)
        {
            string name = LpfBusName(level);
            if (AudioServer.GetBusIndex(name) >= 0) continue;
            AudioServer.AddBus();
            int index = AudioServer.BusCount - 1;
            AudioServer.SetBusName(index, name);
            AudioServer.SetBusSend(index, BusName);
            AudioServer.AddBusEffect(index, new AudioEffectLowPassFilter { CutoffHz = CutoffHz(level * LpfStep), Resonance = 0.5f, Db = AudioEffectFilter.FilterDB.Filter12Db });
        }
        // sound/mix-and-reloads: the on-hit buses, the high-pass (and at level k the same low-pass), into the reverb/limiter bus.
        for (int level = 0; level <= LpfBuses; level++)
        {
            string name = HitBusOf(level);
            if (AudioServer.GetBusIndex(name) >= 0) continue;
            AudioServer.AddBus();
            int index = AudioServer.BusCount - 1;
            AudioServer.SetBusName(index, name);
            AudioServer.SetBusSend(index, BusName);
            if (level > 0) AudioServer.AddBusEffect(index, new AudioEffectLowPassFilter { CutoffHz = CutoffHz(level * LpfStep), Resonance = 0.5f, Db = AudioEffectFilter.FilterDB.Filter12Db });
            AudioServer.AddBusEffect(index, new AudioEffectHighPassFilter { CutoffHz = SoundMixPass.HitHighPassHz, Resonance = 0.5f, Db = AudioEffectFilter.FilterDB.Filter24Db });
        }
        // audio-1220 g3: the own player's flat voices' bus (unused unless OwnBusOn): a reverb that follows the sound bus's and its own hard limiter, into Master.
        int own = AudioServer.GetBusIndex(SoundLoudness.OwnBusName);
        if (own < 0)
        {
            AudioServer.AddBus();
            own = AudioServer.BusCount - 1;
            AudioServer.SetBusName(own, SoundLoudness.OwnBusName);
            AudioServer.SetBusSend(own, "Master");
            AudioServer.AddBusEffect(own, new AudioEffectReverb { RoomSize = 0.6f, Damping = 0.5f, Spread = 1f, Dry = 1f, Wet = 0f, PredelayMsec = 20f });
            AudioServer.AddBusEffect(own, new AudioEffectHardLimiter { CeilingDb = SoundLoudness.SfxCeilingDb(s_classicLoudness), PreGainDb = 0f });
        }
        for (int i = 0; i < AudioServer.GetBusEffectCount(own) && _ownReverb is null; i++)
            if (AudioServer.GetBusEffect(own, i) is AudioEffectReverb existingOwn) _ownReverb = existingOwn;
        // musou/audio-pass: the protected voices' buses (unused unless a Musou emitter asks for them).
        if (AudioServer.GetBusIndex(VoiceBusName) < 0)
        {
            AudioServer.AddBus();
            int index = AudioServer.BusCount - 1;
            AudioServer.SetBusName(index, VoiceBusName);
            AudioServer.SetBusSend(index, "Master");
        }
        // sound/mix-expand: the raw bus (unused unless the owner turns on raw in the F7 mix editor).
        if (AudioServer.GetBusIndex(RawBusName) < 0)
        {
            AudioServer.AddBus();
            int index = AudioServer.BusCount - 1;
            AudioServer.SetBusName(index, RawBusName);
            AudioServer.SetBusSend(index, "Master");
        }
        ApplyMasterVolume(SmClient.Customizer.Model.LiveOptions.Current.MasterVolume);
    }

    /// <summary>The reverb send for the listener's environment region (0 none; the map's amount, e.g. 0.3), eased over ~0.5 s.</summary>
    public void SetReverb(float amount, float roomSize)
    {
        _reverbTarget = Math.Clamp(amount, 0f, 1f);
        if (_reverb is not null && amount > 0f) _reverb.RoomSize = Math.Clamp(roomSize, 0f, 1f);
    }

    /// <summary>survey-extras (the menu music): whether a .wem's decode has finished (a stream, or a failure that will not play).</summary>
    public bool Decoded(uint wem) => _streams.ContainsKey(wem);

    /// <summary>survey-extras (review 2026-12-08): whether a .wem decoded to a stream that can play (false while decoding and after a failed decode).</summary>
    public bool Playable(uint wem) => _streams.TryGetValue(wem, out var stream) && stream is not null;

    /// <summary>Starts decoding these .wems in the background (prefetch, so a first shot is not late).</summary>
    public void Prefetch(IEnumerable<uint> wems)
    {
        foreach (var w in wems) Request(w);
    }

    void Request(uint wem)
    {
        if (_streams.ContainsKey(wem) || !_decoding.Add(wem)) return;
        Task.Run(async () =>
        {
            await _workers.WaitAsync().ConfigureAwait(false);
            try
            {
                var ogg = _catalog.Ogg(wem, out double ms);
                _decoded.Enqueue((wem, ogg, ms));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _decoded.Enqueue((wem, null, 0));
            }
            finally { _workers.Release(); }
        });
    }

    /// <summary>
    /// Posts an event for an emitter now; returns the catalogue's answer (null when the name is empty). <paramref name="footstep"/>: an <c>is_footstep_sound</c>
    /// post (instance limits, <see cref="FootstepGainDb"/>); <paramref name="offset"/>: added to every voice of the post (volume, pitch, low-pass: the owner's
    /// footstep level, the deeper impacts and the soft hit confirm). <paramref name="once"/>: play the first pick only and drop the container's continuation (BR-03).
    /// <paramref name="limited"/>: the data's instance limits and the 2D threshold apply whatever <see cref="Limits"/> says (a crowd's posts).
    /// </summary>
    public SoundPlay? Post(string eventName, SoundEmitter emitter, float extraDelay = 0f, bool footstep = false, VoiceOffset offset = default, bool once = false, bool limited = false)
    {
        if (string.IsNullOrEmpty(eventName) || _catalog is null) return null;
        Posts++;
        if (PostsNoRearCue) emitter.NoRearCue = true;   // sounds-bubble-1213: a hit on the own player (its layers' emitters too)
        var play = _catalog.Post(ClassicAutocannonSound.Resolve(Scape != ScapeMode.Old, eventName), ClassicAutocannonSound.ShotSwitches(Scape != ScapeMode.Old, eventName, emitter.Switches), emitter.Id);   // sound/classic-autocannon-turret: the Classic autocannon plays the campaign turret's event (the own shot as the default case)
        var (p, v) = ByEvent.GetValueOrDefault(eventName);
        ByEvent[eventName] = (p + 1, v + play.Voices.Count);
        if (NetworkView.LogSoundKinds.Contains("post")) GD.Print($"POST {eventName} label '{emitter.Label}' at {emitter.Current.X:F1},{emitter.Current.Y:F1},{emitter.Current.Z:F1} found {play.Found} voices {play.Voices.Count}");   // --log-sound post (map-silence test aid)
        if (!play.Found) { Misses[eventName] = Misses.GetValueOrDefault(eventName) + 1; return play; }
        if (once) play.Repeats.Clear();   // BR-03: a trigger-rate container asks to be continued for ever; a one-shot post plays its first pick only
        Schedule(play, emitter, extraDelay, eventName, footstep, offset, limited);
        if (emitter.OneShot) _oneShots.Add(emitter);
        return play;
    }

    /// <summary>
    /// Posts a character voice line (a bark, M33) for an emitter: the speech bank's dialogue event for the binding's kind with the
    /// character and the binding's arguments (<c>autodetect</c> threat reads as <c>high</c>: interpretation). One line at a time per
    /// emitter (the speech containers allow one instance; a line posted while the last plays is dropped, interpretation).
    /// </summary>
    public SpeechResult PostSpeech(SpeechBinding b, string character, SoundEmitter emitter, float extraDelay = 0f, VoiceOffset offset = default, bool limited = false)
    {
        if (_catalog is null || character.Length == 0) return SpeechResult.NoSpeech;
        Posts++;
        string label = $"speech/{b.Kind}/{(b.Type.Length > 0 ? b.Type : b.State)}";
        if (_speechUntil.TryGetValue(emitter.Id, out double until) && _now + extraDelay < until)
        {
            BarksDropped++;
            return SpeechResult.Busy;
        }
        string threat = b.Threat.Length == 0 || b.Threat.Equals("autodetect", StringComparison.OrdinalIgnoreCase) ? "high" : b.Threat;
        var play = _catalog.PostSpeech(b.Kind, character, b.Type, b.State, threat, emitter.Switches, emitter.Id);
        Barks++;
        var (p, v) = ByEvent.GetValueOrDefault(label);
        ByEvent[label] = (p + 1, v + play.Voices.Count);
        if (!play.Found) return SpeechResult.NoSpeech;
        if (play.Voices.Count == 0) { BarksSilent++; return SpeechResult.NoLine; }
        double end = _now + extraDelay + play.Voices.Max(x => x.Delay + _catalog.Duration(x.WemId) / Math.Max(0.05f, x.PitchScale));
        _speechUntil[emitter.Id] = end;   // armed at the post; Start re-arms it from the real start and frees it when the voice is culled or late
        Schedule(play, emitter, extraDelay, label, offset: offset, force: limited);
        if (emitter.OneShot) _oneShots.Add(emitter);
        return SpeechResult.Started;
    }

    /// <summary>
    /// musou/battle-ambience: posts one line of a dialogue event (an audio node from <see cref="AudioCatalog.DialogueLeaves"/>) as a character voice: one line at a time per emitter, as
    /// <see cref="PostSpeech"/>. <paramref name="label"/> names it in the statistics (prefixed <c>speech/</c>).
    /// </summary>
    public SpeechResult PostLine(uint node, string label, SoundEmitter emitter, VoiceOffset offset = default)
    {
        if (_catalog is null || node == 0) return SpeechResult.NoSpeech;
        Posts++;
        label = "speech/" + label;
        if (_speechUntil.TryGetValue(emitter.Id, out double until) && _now < until) { BarksDropped++; return SpeechResult.Busy; }
        var play = _catalog.PostNode(node, emitter.Switches, emitter.Id);
        Barks++;
        var (p, v) = ByEvent.GetValueOrDefault(label);
        ByEvent[label] = (p + 1, v + play.Voices.Count);
        if (!play.Found) return SpeechResult.NoSpeech;
        if (play.Voices.Count == 0) { BarksSilent++; return SpeechResult.NoLine; }
        _speechUntil[emitter.Id] = _now + play.Voices.Max(x => x.Delay + _catalog.Duration(x.WemId) / Math.Max(0.05f, x.PitchScale));
        Schedule(play, emitter, 0f, label, offset: offset);
        if (emitter.OneShot) _oneShots.Add(emitter);
        return SpeechResult.Started;
    }

    /// <summary>The distance curves of an event's first positioned voice (null: no catalogue, no such event or no curve). Resolved through a post that plays nothing.</summary>
    public SmFormats.Audio.WwiseAttenuation? AttenuationOf(string eventName)
    {
        if (_catalog is null || string.IsNullOrEmpty(eventName)) return null;
        var play = _catalog.Post(eventName, new SoundSwitches());
        foreach (var v in play.Voices) if (v.Is3D && v.Attenuation is not null) return v.Attenuation;
        return null;
    }

    static bool IsSpeech(string evt) => evt.StartsWith("speech/", StringComparison.Ordinal);

    /// <summary>The voices of an emitter group playing or about to (<see cref="SoundEmitter.Group"/>): all of them, and the character lines among them. Virtual voices do not count.</summary>
    public (int Voices, int Speech) GroupVoices(string group)
    {
        int voices = 0, speech = 0;
        foreach (var a in _active) if (a.Player is not null && a.Emitter.Group == group) { voices++; if (IsSpeech(a.Event)) speech++; }
        foreach (var p in _pending) if (p.Emitter.Group == group) { voices++; if (IsSpeech(p.Event)) speech++; }
        return (voices, speech);
    }

    /// <summary>Whether a character voice line (<see cref="PostSpeech"/>) of the emitter is playing or about to (a line posted now would be dropped as busy).</summary>
    public bool SpeechBusy(SoundEmitter emitter) => _speechUntil.TryGetValue(emitter.Id, out double until) && _now < until;

    /// <summary>A bark that never sounded (culled, late) frees its character's slot, unless another voice of the emitter is still pending or playing.</summary>
    void FreeSpeech(string evt, SoundEmitter emitter)
    {
        if (!IsSpeech(evt)) return;
        if (_pending.Any(x => x.Emitter == emitter && IsSpeech(x.Event)) || _active.Any(x => x.Emitter == emitter && IsSpeech(x.Event))) return;
        _speechUntil.Remove(emitter.Id);
    }

    void Schedule(SoundPlay play, SoundEmitter emitter, float extraDelay, string evt, bool footstep = false, VoiceOffset offset = default, bool force = false)
    {
        // Fable S4: every post of one on-hit call is one instance for the limits (the clang-only crunch posts the hit's event twice; one hit must not count, or kill itself, twice).
        long post = _call != 0 && _call == _postCall && !OldInstanceLimits ? _postCallId : ++_posts;
        if (_call != 0) { _postCall = _call; _postCallId = post; }
        bool limited = force || Limits == InstanceLimits.All || (Limits == InstanceLimits.Footsteps && footstep);
        UnsupportedActions += play.UnsupportedActions;
        MissingMedia += play.MissingMedia;
        if (!emitter.ProtectGun) foreach (var (target, delay) in play.Stops) _stops.Add((target, emitter, _now + extraDelay + delay));   // musou/audio-pass: the own gun's layers are never cut by a Stop action
        foreach (var a in play.Properties)
        {
            if (IgnoreBusActions && IsBus(a.Target)) { BusActionsDropped++; MixLog?.Invoke($"DUCK t {_now:F3} dropped {evt} '{emitter.Label}': {(a.Reset ? "Reset" : "Set")}{a.Property} bus {a.Target:x8}"); continue; }   // musou/sound-ab: duck off
            var action = a;
            if (ShapeBusActions is { } shape && IsBus(a.Target))   // musou/soundscape-tuning: close blasts only, softer and shorter
            {
                if (shape(a, Distance(emitter)?.Distance ?? 0f) is not { } shaped) { BusActionsDropped++; MixLog?.Invoke($"DUCK t {_now:F3} too far {evt} '{emitter.Label}': {(a.Reset ? "Reset" : "Set")}{a.Property} bus {a.Target:x8}"); continue; }
                action = shaped;
            }
            else if (ClassicBusShaping && IsBus(a.Target))   // audio-1220 W2: Classic PvP's bus actions half as deep and held at most SoundLoudness.ClassicBusHoldSeconds
            {
                foreach (var classic in SoundLoudness.ClassicBusActions(a)) _properties.Add((_now + extraDelay + classic.Delay, classic, emitter.Id, evt));
                continue;
            }
            _properties.Add((_now + extraDelay + action.Delay, action, emitter.Id, evt));
        }
        SwitchActions += play.SwitchSets.Count;
        ApplyStops();   // stops due now act before this event's own voices start
        foreach (var voice in play.Voices)
        {
            Request(voice.WemId);
            _pending.Add(new Pending(voice, emitter, _now + extraDelay + voice.Delay, evt, post, limited, footstep, offset, _call, _callClass));
            if (_call != 0) { Audit?.Queued(_call); _callQueued++; }
        }
        foreach (var r in play.Repeats) _repeats.Add((r, emitter, _now + extraDelay + r.Delay + r.After, evt));
    }

    /// <summary>One-shot emitters with nothing pending, playing or continuing: their container histories are dropped.</summary>
    void ForgetIdleOneShots()
    {
        if (_oneShots.Count == 0) return;
        var busy = new HashSet<SoundEmitter>(_pending.Select(p => p.Emitter).Concat(_active.Select(a => a.Emitter)).Concat(_repeats.Select(r => r.Emitter)));
        _oneShots.RemoveWhere(e =>
        {
            if (busy.Contains(e)) return false;
            _catalog.ForgetEmitter(e.Id);
            _mods.ForgetEmitter(e.Id);
            _properties.RemoveAll(x => x.Emitter == e.Id && x.Action.EmitterScope);   // a global Set/Reset outlives the emitter
            return true;
        });
    }

    /// <summary>True while the emitter has a voice pending, playing or continuing (weather fix 5: the weather's one-shots are forgotten when their voices end).</summary>
    public bool HasVoices(SoundEmitter emitter) => _pending.Any(p => p.Emitter == emitter) || _active.Any(a => a.Emitter == emitter) || _repeats.Any(r => r.Emitter == emitter);

    /// <summary>Stops every voice and continuation of an emitter (a projectile gone, a player left).</summary>
    public void StopEmitter(SoundEmitter emitter)
    {
        _pending.RemoveAll(p => p.Emitter == emitter);
        _repeats.RemoveAll(r => r.Emitter == emitter);
        foreach (var a in _active.Where(a => a.Emitter == emitter).ToList()) { if (a.FadeUntil <= 0) a.CutAs = VoiceFate.Stopped; Release(a); }
        _oneShots.Remove(emitter);
        _catalog.ForgetEmitter(emitter.Id);
        _mods.ForgetEmitter(emitter.Id);
        _properties.RemoveAll(x => x.Emitter == emitter.Id && x.Action.EmitterScope);
        _speechUntil.Remove(emitter.Id);
    }

    /// <summary>
    /// Ends an emitter's endless sounds (sound/shield-regen): its continuous containers' next picks (e.g. the broken-shield warning, a trigger-rate pick every
    /// 0.7 s) and its looping voices; one-shots already playing finish. For a player who died: the character's looping sounds end with it, as when the game's
    /// entity goes away (interpretation), so no loop outlives the life that started it. Returns how many were ended.
    /// </summary>
    public int StopLoops(SoundEmitter emitter)
    {
        int n = _repeats.RemoveAll(r => r.Emitter == emitter);
        foreach (var a in _active.Where(a => a.Emitter == emitter && a.Voice.LoopCount == 0).ToList()) { Release(a); n++; }
        n += _pending.RemoveAll(p => p.Emitter == emitter && p.Voice.LoopCount == 0);
        return n;
    }

    /// <summary>
    /// Cuts off the character voice line an emitter is speaking or about to speak, so the next line is not dropped as busy (Ork O8: a death yell takes the place of the grunt
    /// that was still playing; the emitter's other sounds go on).
    /// </summary>
    public void StopSpeech(SoundEmitter emitter)
    {
        _pending.RemoveAll(p => p.Emitter == emitter && IsSpeech(p.Event));
        foreach (var a in _active.Where(a => a.Emitter == emitter && IsSpeech(a.Event)).ToList()) Release(a);
        _speechUntil.Remove(emitter.Id);
    }

    void ApplyProperties()
    {
        for (int i = 0; i < _properties.Count; i++)
        {
            var (due, action, emitter, evt) = _properties[i];
            if (due > _now + 1e-6) continue;
            _properties.RemoveAt(i--);
            _mods.Apply(action, emitter, due);                 // a late frame does not shorten a fade
            PropertyActions++;
            if (IsBus(action.Target))
            {
                BusActions++;
                MixLog?.Invoke($"DUCK t {_now:F3} {evt}: {(action.Reset ? "Reset" : "Set")}{action.Property} bus {action.Target:x8}{(action.Reset ? "" : $" {action.Value:0.#}{(action.Offset ? " (offset)" : "")}")} fade {action.Fade:0.##} s{(action.EmitterScope ? " (emitter)" : "")}");
            }
        }
    }

    void ApplyStops()
    {
        for (int i = _stops.Count - 1; i >= 0; i--)
        {
            var (target, emitter, due) = _stops[i];
            if (due > _now + 1e-6) continue;
            _stops.RemoveAt(i);
            _pending.RemoveAll(p => p.Emitter == emitter && p.Due <= due && p.Voice.Path.Contains(target));
            _repeats.RemoveAll(r => r.Emitter == emitter && r.Repeat.Path.Contains(target));
            foreach (var a in _active.Where(a => a.Emitter == emitter && a.Voice.Path.Contains(target)).ToList()) { if (a.FadeUntil <= 0) a.CutAs = VoiceFate.Stopped; Release(a); }
        }
    }

    public override void _Process(double delta)
    {
        BeginSoundFrame();   // perf-fx-sound S1: the frame's camera, read once
        try { ProcessSoundFrame(delta); }
        finally
        {
            FlushStarts();     // perf-fx-sound S2: nothing left after a normal frame (UpdateActive flushed); after an exception the starts still play this frame
            EndSoundFrame();   // perf-fx-sound S1
        }
    }

    /// <summary>
    /// perf-fx-sound: the sound frame's body (the <see cref="_Process"/> before perf-fx-sound, which now only wraps it). Four invariants hold the identical-output fixes (S1, S2); keep them when editing anything this frame calls:
    /// <list type="number">
    /// <item>Mix memo (S1, <see cref="MixOf"/>): no input of a voice's mix (clock, modifiers <c>_mods</c>, the camera, the emitter's place and parameters, the tuning and mix-editor
    /// configs, the voice record) may change between the first <see cref="MixOf"/> of the frame and the end of <see cref="UpdateActive"/>; a new modifier change belongs in
    /// <see cref="ApplyProperties"/> (or earlier in the frame), never after the first start.</item>
    /// <item>Setter skip (S1, <see cref="Volume"/>): nothing but <see cref="Volume"/> sets a pooled player's <c>GlobalPosition</c> or <c>VolumeDb</c>, and a player taken by
    /// <see cref="Acquire"/> clears <c>PosSet</c> / <c>VolumeSet</c>; this node stays a plain <see cref="Node"/> (its players are top level).</item>
    /// <item>Deferred start (S2, <see cref="DeferStart"/>): <see cref="Start"/> runs only from the pending loop here, and <see cref="FlushStarts"/> runs before any voice's
    /// <c>Playing</c> is read (the top of <see cref="UpdateActive"/>); revives and 2D starts call <c>Play()</c> at once.</item>
    /// <item>Frame scope (S1, S2): no early return in <see cref="ProcessSoundFrame"/> before <see cref="UpdateActive"/>; <see cref="BeginSoundFrame"/> and
    /// <see cref="EndSoundFrame"/> pair in <see cref="_Process"/>, and an exception still flushes the deferred starts and closes the frame (its <c>finally</c>).</item>
    /// </list>
    /// </summary>
    void ProcessSoundFrame(double delta)
    {
        _now += delta;
        while (_decoded.TryDequeue(out var d))
        {
            _decoding.Remove(d.Wem);
            AudioStreamOggVorbis? stream = null;
            if (d.Ogg is not null)
            {
                stream = AudioStreamOggVorbis.LoadFromBuffer(d.Ogg);
                if (stream is not null) StreamsLoaded++;
                else _catalog.Discard(d.Wem);   // a bad cached file is decoded again next session
            }
            // Fable review M4: a stream decoded again replaces the old one; its shared looping copy goes with it (the voices playing it keep their own reference).
            if (_streams.TryGetValue(d.Wem, out var replaced) && replaced is not null && !ReferenceEquals(replaced, stream)) _loopStreams.Remove(replaced);
            _streams[d.Wem] = stream;
            DecodesDone++;
            DecodeMsTotal += d.Ms;
            DecodeMsMax = Math.Max(DecodeMsMax, d.Ms);
        }
        ApplyStops();
        ApplyProperties();
        UpdateOcclusion((float)delta);   // sounds-bubble-1213: before any voice mixes this frame (the mix memo's invariant 1)
        if (_meters.Count > 0) ReadMeters();   // musou/sound-ab: --log-sound mixab
        if (_now >= _pruneAt)
        {
            _pruneAt = _now + 1.0;
            _mods.Prune(_now);
            foreach (var id in _speechUntil.Where(kv => kv.Value < _now - 5.0).Select(kv => kv.Key).ToList()) _speechUntil.Remove(id);
        }
        if (_now >= _forgetAt) { _forgetAt = _now + 2.0; ForgetIdleOneShots(); }
        // Continuous containers due now pick their next child.
        for (int i = _repeats.Count - 1; i >= 0; i--)
        {
            var (repeat, emitter, due, evt) = _repeats[i];
            if (due > _now) continue;
            _repeats.RemoveAt(i);
            Continuations++;
            ContByEvent[evt] = ContByEvent.GetValueOrDefault(evt) + 1;
            Schedule(_catalog.Continue(repeat, emitter.Switches), emitter, 0f, evt);
        }
        // Voices whose time has come and whose stream is ready.
        for (int i = 0; i < _pending.Count; i++)
        {
            var p = _pending[i];
            if (p.Due > _now) continue;
            if (!_streams.TryGetValue(p.Voice.WemId, out var stream))
            {
                if (_now - p.Due > KeptLoopRules.LateLimit(p.Emitter.KeepLoop, MaxLate)) { Late++; _pending.RemoveAt(i--); FreeSpeech(p.Event, p.Emitter); Audit?.Resolve(p.Call, VoiceFate.Late, _now, p.Event); if (p.Emitter.KeepLoop) KeptLoopNote?.Invoke(p.Emitter, p.Event, KeptVoiceFate.Late); }   // grenade-reliability-1214: a kept loop waits longer
                continue;
            }
            _pending.RemoveAt(i--);
            if (stream is null) { Audit?.Resolve(p.Call, VoiceFate.Dropped, _now, p.Event); continue; }   // did not convert (counted by the catalogue)
            Start(p, stream);
        }
        UpdateActive((float)delta);
    }

    /// <summary>
    /// Starts a voice: positioned voices beyond their attenuation's end are virtual (a loop waits without a player until the
    /// listener comes in range; a one-shot is culled), as Wwise's "below threshold" handling does (interpretation). Otherwise
    /// it takes a player, stealing one when the cap is reached.
    /// </summary>
    void Start(Pending p, AudioStreamOggVorbis stream)
    {
        var v = p.Voice;
        if (SoundMixLive.Enabled)   // sound/mix-expand: the F7 panel's live list (only while the panel is open; no allocation)
            SoundMixLive.Note(p.Event, p.Emitter.Own ? SoundSource.Own : p.Emitter.Follow is not null ? SoundSource.Other : SoundSource.World, Distance(p.Emitter, IsSpeech(p.Event)) is var (_, liveD) ? liveD : 0f, _now);
        if (p.Emitter.AttenuationOverride is { } curve && ((v.Is3D && v.Attenuation is not null) || p.Emitter.Positioned)) v = v with { Attenuation = curve, Is3D = true };
        if (SoundDirection.Positions(Direction, p.Emitter.Own, v.Is3D, p.Emitter.Follow is not null || p.Emitter.OneShot) && DistanceNow(p.Emitter) > SoundDirection.FlatNearM)
        {
            v = v with { Is3D = true };   // sounds-bubble-1213: a flat voice that comes from somewhere is panned (its level stays the data's: no distance curve is added)
            PositionedFlat[p.Event] = PositionedFlat.GetValueOrDefault(p.Event) + 1;
        }
        if (v.LoopCount == 0)
        {
            // perf-fx-sound S2: one looping copy per stream, shared by its voices (each player makes its own playback of it; nothing changes the copy after this).
            if (OldSoundStart || !_loopStreams.TryGetValue(stream, out var looped))
            {
                looped = (AudioStreamOggVorbis)stream.Duplicate();   // the cached stream stays one-shot
                looped.Loop = true;
                if (!OldSoundStart) _loopStreams[stream] = looped;
            }
            stream = looped;
        }
        var a = new Active
        {
            Voice = v, Emitter = p.Emitter, Player = null, Started = _now, Event = p.Event, Stream = stream, Alias = SoundMixCatalog.AliasOf(p.Event, p.Emitter.EvadeKind),
            Params = p.Emitter.Parameters.Count > 0 ? new Dictionary<uint, float>(p.Emitter.Parameters) : null,
            PostId = p.PostId, Handle = ++_handles, Footstep = p.Footstep, Limited = p.Limited, Offset = p.Offset, Call = p.Call, Hit = p.Hit,
            LastDistance = DistanceNow(p.Emitter),
            Group = SoundTuningGroups.IndexOf(p.Hit is not null && !OldHitGroups ? SoundTuningGroups.MeleeImpacts   // sounds-bubble-1213 A3: every voice of an on-hit call is a hit sound, whatever its event's name
                : SoundTuningGroups.Resolve(p.Event, p.Emitter.Own, p.Footstep, p.Emitter.Background, p.Emitter.Threat, p.Emitter.Label)),
        };
        if (!Audible(a))
        {
            if (v.LoopCount == 0) { _active.Add(a); Virtual++; } else { Culled++; if (!v.Is3D) ThresholdCulls++; FreeSpeech(p.Event, p.Emitter); Fate(a, VoiceFate.OutOfRange); }
            if (p.Emitter.KeepLoop) KeptLoopNote?.Invoke(p.Emitter, p.Event, KeptLoopRules.Unstarted(v.LoopCount == 0, audible: false));   // review N2: a far start is out of range, not failed
            return;
        }
        // Only a voice that will really start takes part in the instance limits (an inaudible one must not evict an audible one).
        if (p.Limited && !NoInstanceLimits && !AlwaysStart && !ApplyInstanceLimits(a)) { FreeSpeech(p.Event, p.Emitter); Fate(a, VoiceFate.LimitDrop); return; }   // musou/sound-ab: instlimit off
        if (!Acquire(a))
        {
            if (v.LoopCount == 0) { _active.Add(a); Virtual++; } else { Culled++; FreeSpeech(p.Event, p.Emitter); Fate(a, VoiceFate.StealFail); }
            if (p.Emitter.KeepLoop) KeptLoopNote?.Invoke(p.Emitter, p.Event, KeptLoopRules.Unstarted(v.LoopCount == 0, audible: true));
            return;
        }
        _active.Add(a);
        VoicesStarted++;
        Tally(a);
        if (p.Emitter.KeepLoop) KeptLoopNote?.Invoke(p.Emitter, p.Event, KeptVoiceFate.Started);   // grenade-reliability-1214: the per-loop log
        if (Coverage is not null) _unstarted.Remove(a.Call);   // Fable recheck 2 R4: the call got a voice
        if (Coverage is not null && a.Call > _lastProbedCall) { _lastProbedCall = a.Call; a.ProbeAt = _now + DamageCoverage.ProbeAfter; a.ProbeStart = a.Effective; }   // sounds-bubble-1213 A0: the call's first voice
        if (IsSpeech(p.Event)) _speechUntil[p.Emitter.Id] = _now + _catalog.Duration(v.WemId) / Math.Max(0.05f, v.PitchScale);   // the line is heard from now
        PeakActive = Math.Max(PeakActive, OldSoundStart ? _active.Count(x => x.Player is not null) : CountPlayers(null));   // perf-fx-sound S2: a loop, no LINQ
        if (a.Voice.Is3D) _peak3D = Math.Max(_peak3D, CountPlayers(true)); else _peak2D = Math.Max(_peak2D, CountPlayers(false));   // audio-1220 W2: the concurrency by kind
        NoteRecentStart(a);
    }

    // ---- perf-fx-sound S2 (2026-11-30, identical output): voice starts without the wasted engine Play() of a voice stolen in the same frame, and without LINQ ----

    /// <summary>
    /// <c>--old-sound-start</c>: as before: every start calls the player's <c>Play()</c> at once (also for a 3D voice whose player is taken again later in the same frame), each looping voice
    /// duplicates its stream and the voice cap, the steal and the instance limits use LINQ. Default: a positioned voice started from the pending loop calls <c>Play()</c> at the end of that loop
    /// (the top of <see cref="UpdateActive"/>), and not at all when its player went to another voice meanwhile. Godot 4.7.2: a 3D player's <c>Play()</c> makes its playback at once (the Vorbis
    /// header parse) but starts it on the audio server at its next physics tick, and a <c>Stop()</c> before that leaves nothing; no tick runs inside this frame, and the players' properties are
    /// all set before either call. 2D voices start at once, as before (their <c>Play()</c> reaches the audio server immediately).
    /// </summary>
    static readonly bool OldSoundStart = OS.GetCmdlineUserArgs().Contains("--old-sound-start");
    /// <summary>
    /// <c>--sound-steal-count</c> (harness aid, off by default): counts the positioned voices started in a frame whose player was taken by another start of the same frame (the <c>Play()</c> calls
    /// the default skips; with <c>--old-sound-start</c> the ones it wasted), with a <c>SOUND-STEALS</c> line every 10 s and at the end.
    /// </summary>
    public static readonly bool StealCount = OS.GetCmdlineUserArgs().Contains("--sound-steal-count");
    readonly List<(Active A, AudioStreamPlayer3D Player)> _deferred = new();
    readonly Dictionary<AudioStreamOggVorbis, AudioStreamOggVorbis> _loopStreams = new(ReferenceEqualityComparer.Instance);
    readonly List<InstanceLimiter.Playing> _limitPlaying = new();
    /// <summary>perf-fx-sound S2 counters (with <see cref="StealCount"/>): positioned starts from the pending loop, those stolen in the same frame, frames with such starts.</summary>
    public long SameFrameSteals { get; private set; }
    public long StartsCounted { get; private set; }
    public long StartFrames { get; private set; }
    double _stealPrintAt;

    public string StealLine() => $"SOUND-STEALS t {_now:F1} positioned starts {StartsCounted} in {StartFrames} frames, stolen in the same frame {SameFrameSteals}{(OldSoundStart ? " (--old-sound-start: their Play() ran)" : " (their Play() skipped)")}";

    /// <summary>A positioned voice started from the pending loop: its <c>Play()</c> waits for <see cref="FlushStarts"/> (true), or runs now with <c>--old-sound-start</c> (false; noted for the count).</summary>
    bool DeferStart(Active a, AudioStreamPlayer3D player)
    {
        if (OldSoundStart && !StealCount) return false;
        _deferred.Add((a, player));
        return !OldSoundStart;
    }

    /// <summary>The pending loop's positioned starts: <c>Play()</c> for each voice that still holds its player and is the last start on it this frame.</summary>
    void FlushStarts()
    {
        if (_deferred.Count == 0) return;
        int stolen = 0;
        for (int i = 0; i < _deferred.Count; i++)
        {
            var (a, player) = _deferred[i];
            // Fable review M3: the last-holder rule is engine-free and tested (src/SmContent/PerfRules.cs).
            if (!SoundStartRules.PlaysNow(_deferred, i, ReferenceEquals(a.Player, player), static d => d.Player)) { stolen++; continue; }
            if (!OldSoundStart) player.Play(0f);
            a.Sounded = true;
        }
        if (StealCount) { SameFrameSteals += stolen; StartsCounted += _deferred.Count; StartFrames++; }
        _deferred.Clear();
    }

    static bool NoLimits(IReadOnlyList<VoiceNode> chain)
    {
        for (int i = 0; i < chain.Count; i++) if (chain[i].Limit is not null) return false;
        return true;
    }

    Active? ByHandle(int handle)
    {
        foreach (var x in _active) if (x.Handle == handle) return x;
        return null;
    }

    /// <summary>perf-fx-sound S2: the protected voices of a kind holding a player (the LINQ count's loop).</summary>
    int CountHeld(bool positioned)
    {
        int n = 0;
        foreach (var x in _active) if (x.Player is not null && x.Voice.Is3D == positioned && ScapeProtected(x)) n++;
        return n;
    }

    /// <summary>
    /// perf-fx-sound S2: the steal's victim as the LINQ query picked it: among the stealable voices of the kind, the lowest priority, then the quietest, then the oldest (each compared as
    /// <see cref="Comparer{T}.Default"/> compares, so a NaN level sorts first), and of equal keys the first in the list (OrderBy is stable).
    /// </summary>
    Active? StealVictim(Active a, bool positioned, int heldNow, int heldHits = 0)
    {
        // sound-reliability-1209: an on-hit thief first passes over the voices not sounded yet (HitVoiceRules.PassOver); a second round takes them when nothing else is left.
        bool passOver = HitVoiceRules.PassOver(HitGuard, a.Hit is not null, false);
        bool canOverride = HitVoiceRules.Overrides(HitGuard, a.Hit is not null, heldHits, positioned);
        for (int round = passOver ? 0 : 1; round < 2; round++)
        {
            Active? best = null;
            var pick = new SoundStealPick();   // Fable review M3: the comparison is engine-free and tested against the query (src/SmContent/PerfRules.cs)
            foreach (var x in _active)
            {
                if (!(x.Player is not null && x.Voice.Is3D == positioned && !Unstealable(x) && !ClassicSoundscape.Holds(Scape, x.Emitter.Own, x.Offset.Scape, heldNow) && (a.Emitter.Group is null || x.Emitter.Group == a.Emitter.Group))) continue;
                if (HitVoiceRules.Protects(HitGuard, x.Hit is not null, a.Hit is not null, heldHits, positioned)   // sound-reliability-1209 (kept: Fable recheck 2 R2, far hits keep main's protection)
                    || (!OldHitProtect && ClassicSteal && HitGuard && HitVoiceRules.ProtectsNear(x.Hit is not null, x.LastDistance, a.Hit is not null, a.LastDistance))) continue;   // sounds-bubble-1213: near hits also by distance
                if (round == 0 && (HitVoiceRules.PassOver(HitGuard, a.Hit is not null, x.Sounded, x.Hit is not null) || (x.Voice.Priority > a.Voice.Priority && !canOverride))) continue;   // a first-round pick the thief could not take must not hide a second-round one it can
                if (pick.Offer(x.Voice.Priority, x.Effective, x.Started)) best = x;
            }
            if (best is not null || round == 1) return best;
        }
        return null;
    }

    /// <summary>sound-reliability-1209: the on-hit voices of a kind holding a player.</summary>
    int CountHits(bool positioned)
    {
        int n = 0;
        foreach (var x in _active) if (x.Player is not null && x.Hit is not null && x.Voice.Is3D == positioned) n++;
        return n;
    }

    /// <summary><c>--old-hit-steal</c> (restore switch, sound-reliability-1209): on-hit voices are stolen and steal by priority, quietness and age alone, as before (<see cref="HitVoiceRules"/>).</summary>
    public static readonly bool OldHitSteal = OS.GetCmdlineUserArgs().Contains("--old-hit-steal");
    static bool HitGuard => !OldHitSteal;
    /// <summary><c>--old-hit-protect</c> (restore switch, sounds-bubble-1213): on-hit voices protected by the first 16 (6 flat) holding players, as before, not by distance.</summary>
    public static readonly bool OldHitProtect = OS.GetCmdlineUserArgs().Contains("--old-hit-protect");
    /// <summary>
    /// sounds-bubble-1213 (Fable recheck F5): the new steal rules (near hits protected by distance, the quieter-newcomer rule at the pool) apply in Classic PvP only, where they were measured;
    /// Musou Mode and Warfront keep the old steal. Set per frame by the view.
    /// </summary>
    public bool ClassicSteal { get; set; }

    /// <summary>
    /// sounds-bubble-1213, owner 2026-12-14 ("i just want all sounds to play always in classic pvp"; card "Yes + bigger pool"): in Classic PvP every new sound starts: no instance limits from the
    /// data, no level rules; when the pool is full the voice closest to its end is cut (<see cref="EndingVictim"/>), and the pool is <see cref="SoundPool.Classic3D"/> positioned plus
    /// <see cref="SoundPool.Classic2D"/> flat voices. Set per frame by the view; <c>--old-sound-pool</c> (the round-3 rules) and <c>--main-sound-pool</c> (main's) turn it off.
    /// </summary>
    public bool AlwaysStart { get; set; }
    /// <summary>grenade-reliability-1214: told what became of each voice of a kept grenade loop (<see cref="SoundEmitter.KeepLoop"/>): the per-loop log of the counted runs. Null: nothing.</summary>
    public Action<SoundEmitter, string, KeptVoiceFate>? KeptLoopNote { get; set; }
    /// <summary><c>--old-sound-pool</c> (restore switch): Classic PvP keeps the 48-voice pool, the data's instance limits with the audibility ranking and young shield, and the round-3 steal rules (candidate ec64365f).</summary>
    public static readonly bool OldSoundPool = OS.GetCmdlineUserArgs().Contains("--old-sound-pool");
    /// <summary><c>--main-sound-pool</c> (restore switch): Classic PvP takes main's pool rules (48 voices, the data's instance limits by age, main's steal; none of this batch's limit or steal rules).</summary>
    public static readonly bool MainSoundPool = OS.GetCmdlineUserArgs().Contains("--main-sound-pool");

    /// <summary>Always-start cuts at a full pool: how long the cut voice had left (s): under 0.1, 0.1-0.5, 0.5-2, 2 or more; loops demoted; none stealable.</summary>
    readonly int[] _poolCutLeft = new int[4];
    int _poolLoopsDemoted, _poolNoVictim;

    /// <summary>The voice cap in force: Classic PvP's always-start pool (<see cref="SoundPool"/>), else <see cref="Cap3D"/> / <see cref="Cap2D"/> (the Musou A/B sets those every frame in every mode, so the Classic pool is not stored there).</summary>
    int PoolCap(bool positioned) => AlwaysStart ? SoundPool.Cap(PoolPolicy, positioned) : positioned ? Cap3D : Cap2D;

    /// <summary>
    /// audio-1220 W2 (owner 2026-12-20, brief classic-pvp-audio-v1): the always-start pool's policy in Classic PvP: <see cref="ClassicPoolPolicy.Uncapped"/> by default (no voice is cut, demoted or
    /// refused for capacity; players are made as needed and reused only once idle), <see cref="ClassicPoolPolicy.Capped"/> with <c>--classic-sound-cap</c> (128 + 32 with replacement, as before).
    /// </summary>
    public static readonly ClassicPoolPolicy PoolPolicy = SoundPool.PolicyFrom(OS.GetCmdlineUserArgs());

    /// <summary>Peak voices holding a player at once, by kind (positioned, flat): the uncapped pool's concurrency evidence in <see cref="PoolLine"/>.</summary>
    int _peak3D, _peak2D;

    /// <summary>Voices holding a player now, of one kind (the <c>--sound-voice-burst</c> test aid).</summary>
    public int Holding(bool positioned) => CountPlayers(positioned);

    /// <summary>Capacity losses so far: voices cut or demoted for a newcomer at a full pool (<see cref="Steals"/>) and newcomers refused for capacity (no voice to take, or the steal rules said no).</summary>
    public int CapacityRefused { get; private set; }

    /// <summary>
    /// <c>--sound-mix-audit</c> (audio-1220 W2 test aid, off by default; Classic PvP): every 10 s a <c>SOUND-MIX</c> line (pool, mix, meters), each bus Set/Reset action as a <c>DUCK</c> line, and at
    /// each death of the own player a <c>SOUND-DEATH</c> line (the voices started in the last 1.5 s, the live bus changes, the meters), each with the uptime (ms) the <c>--record-mix</c> capture is lined up by.
    /// </summary>
    public static readonly bool MixAuditOn = OS.GetCmdlineUserArgs().Contains("--sound-mix-audit");

    /// <summary>
    /// <c>--sound-mix-audit</c>'s start (called once by the view): the limiter meters (<see cref="AddMeters"/>) and, unless a log is already set, each bus action as a <c>DUCK</c> line with the
    /// uptime (ms). Kept here so only this file and musou's set the sound system's test-aid switches.
    /// </summary>
    public void StartMixAudit()
    {
        AddMeters();
        MixLog ??= line => { if (line.StartsWith("DUCK", StringComparison.Ordinal)) GD.Print($"{line} ms {Time.GetTicksMsec()}"); };
    }
    readonly Queue<(double At, string Event, string Label, float Db, bool Own, bool Flat)> _recentStarts = new();

    void NoteRecentStart(Active a)
    {
        if (!MixAuditOn) return;
        _recentStarts.Enqueue((_now, a.Event, a.Emitter.Label, a.Effective, a.Emitter.Own, !a.Voice.Is3D));
        while (_recentStarts.Count > 0 && _now - _recentStarts.Peek().At > 5.0) _recentStarts.Dequeue();
    }

    /// <summary>The voices started in the last <paramref name="seconds"/> (with <see cref="MixAuditOn"/>): how many, the own player's, the loudest five with their level, and the live bus changes.</summary>
    public string RecentLine(double seconds)
    {
        var recent = _recentStarts.Where(r => _now - r.At <= seconds).ToList();
        string loud = string.Join(", ", recent.OrderByDescending(r => r.Db).Take(5).Select(r => $"{r.Event} '{r.Label}' {r.Db:0} dB{(r.Flat ? " flat" : "")}"));
        var live = _mods.Live(_now).Where(e => IsBus(e.Target)).Select(e => $"{e.Target:x8} {e.Property} {e.Value:0.#}x{e.Weight:0.00}").ToList();
        return $"started in the last {seconds:0.#} s {recent.Count} (own {recent.Count(r => r.Own)}), loudest {(recent.Count == 0 ? "none" : loud)}; holding {CountPlayers(true)}+{CountPlayers(false)}; bus changes live: {(live.Count > 0 ? string.Join(", ", live) : "none")}";
    }

    /// <summary>A playing voice's time left (s) at its pitch; infinite for a loop.</summary>
    float TimeLeft(Active x) => x.Voice.LoopCount == 0 ? float.PositiveInfinity
        : SoundPool.TimeLeft(_catalog.Duration(x.Voice.WemId), x.AppliedPitch > 0f ? x.AppliedPitch : x.Voice.PitchScale, _now - x.Started);   // Fable recheck 4: the pitch the player really plays at (the mix's pitch effects included)

    /// <summary>
    /// The voice an always-start newcomer takes at a full pool (owner 2026-12-14): among the voices of its kind holding a player, the one closest to its end (one-shots first; a loop only when no
    /// one-shot plays, the oldest loop then); ties by start; a voice younger than <see cref="SoundPool.FreshSeconds"/> only when all are. Shielded voices (the protected own lines) are taken only when nothing else is left.
    /// </summary>
    Active? EndingVictim(bool positioned)
    {
        var pick = new EndingPick();   // grenade-reliability-1214: engine-free and tested (src/SmContent/KeptLoopRules.cs); a kept grenade loop is never the one cut
        for (int i = 0; i < _active.Count; i++)
        {
            var x = _active[i];
            if (x.Player is null || x.Voice.Is3D != positioned) continue;
            pick.Offer(i, x.Emitter.KeepLoop, Shielded(x), TimeLeft(x), x.Started, _now);
        }
        return pick.Best >= 0 ? _active[pick.Best] : null;
    }

    /// <summary>The always-start pool line (with <c>--sound-hit-audit</c>).</summary>
    public string PoolLine() => $"SOUND-POOL t {_now:F1} {(AlwaysStart ? $"always start, {SoundPool.Describe(PoolPolicy)}" : $"rules {(MainSoundPool ? "main" : OldSoundPool ? "round 3" : "as the mode")}, {PoolCap(true)}+{PoolCap(false)} voices")}; peak holding {_peak3D} positioned + {_peak2D} flat (players made {_created3D}+{_created2D}); cuts at a full pool by time left: under 0.1 s {_poolCutLeft[0]}, 0.1-0.5 s {_poolCutLeft[1]}, 0.5-2 s {_poolCutLeft[2]}, 2 s or more {_poolCutLeft[3]}; loops demoted {_poolLoopsDemoted}; nothing to take {_poolNoVictim}; peak voices {PeakActive}";
    /// <summary>
    /// <c>--old-classic-loudness</c> (restore switch, audio-1220 W2): Classic PvP's mix before the measured loudness pass: the direction cues at their old strength (<see cref="SoundDirection.RearLpf"/>,
    /// <see cref="SoundDirection.OcclusionLpf"/>), no Classic make-up gain (<see cref="SoundLoudness.ClassicMakeUpDb"/>) and the data's bus actions unshaped (<see cref="SoundLoudness.ShapeClassicBusAction"/>).
    /// </summary>
    public static readonly bool OldClassicLoudness = OS.GetCmdlineUserArgs().Contains("--old-classic-loudness");
    /// <summary><c>--old-steal-level</c> (restore switch, sounds-bubble-1213): a quieter newcomer steals as before.</summary>
    public static readonly bool OldStealLevel = OS.GetCmdlineUserArgs().Contains("--old-steal-level");
    /// <summary><c>--old-hit-cues</c> (restore switch, sounds-bubble-1213 review B1): the direction cues' low-pass on hits uncapped.</summary>
    public static readonly bool OldHitCues = OS.GetCmdlineUserArgs().Contains("--old-hit-cues");

    /// <summary>Voices holding a player (of one kind: <paramref name="positioned"/>; null: both), counted in a loop.</summary>
    int CountPlayers(bool? positioned)
    {
        int n = 0;
        foreach (var x in _active) if (x.Player is not null && (positioned is not { } p || x.Voice.Is3D == p)) n++;
        return n;
    }

    /// <summary>Below this level (dB, not counting the master bus) a voice is inaudible (ours: <see cref="VoiceAudibility.VolumeThreshold"/>).</summary>
    public const float VolumeThreshold = VoiceAudibility.VolumeThreshold;

    /// <summary>
    /// The rule is <see cref="VoiceAudibility.IsAudible"/>: positioned voices as before the footsteps fix; non-positioned ones are also culled under the threshold only
    /// for posts that asked for it (<see cref="Active.Limited"/>: <c>--sound-limits footsteps</c> the footstep posts, <c>all</c> every post, <c>none</c> no 2D culling at all).
    /// </summary>
    bool Audible(Active a)
    {
        var v = a.Voice;
        float? distance = null;
        var fx = FxOf(a);
        if (v.Is3D && v.Attenuation is not null && Distance(a.Emitter, IsSpeech(a.Event), fx) is var (_, d)) distance = Loudness.CurveDistance(d);   // the curve's end read as the mix reads it
        bool tuned = a.Group >= 0 && SoundTuning.Live[a.Group].CustomFalloff;   // sound/tuning-tool: the group's own curve ends where the owner set it (silent past it), not at the data's end
        return VoiceAudibility.IsAudible(v.Is3D, v.Attenuation is not null, tuned ? 0f : Loudness.MaxDistanceOf(v.Attenuation), distance, MixOf(a).VolumeDb + SoundTuning.Live.GainDb(a.Group) + SoundMixEffect.Gain(fx), _masterDb,
            v.Chain.Count > 0 ? v.Chain[0].BelowThreshold : (byte)1, v.Chain.Count > 0, a.Limited);
    }

    /// <summary>
    /// The nodes' instance limits for a starting voice (<see cref="InstanceLimiter"/>): kills the oldest instances (fading them out over <see cref="KillFade"/>)
    /// or, with kill-newest, drops the new voice (returns false).
    /// </summary>
    bool ApplyInstanceLimits(Active a)
    {
        if ((OldSoundStart ? a.Voice.Chain.All(n => n.Limit is null) : NoLimits(a.Voice.Chain)) || !KeptLoopRules.Limited(true, Shielded(a), a.Emitter.KeepLoop)) return true;   // musou/audio-pass: protected voices take no part in the instance limits
        // sound/classic-soundscape: another source's limit does not kill a protected movement voice (only the same emitter's own next step cuts its previous tail, as in the data).
        List<InstanceLimiter.Playing> playing;
        if (OldSoundStart) playing = _active.Where(x => x.FadeUntil <= 0 && KeptLoopRules.OnLimitList(x.Emitter.KeepLoop) && !(ScapeProtected(x) && !(ScapeProtected(a) && x.Emitter.Id == a.Emitter.Id))).Select(x => new InstanceLimiter.Playing(x.Handle, x.Emitter.Id, x.PostId, x.Voice.Chain, LimitLevel(x), (float)(_now - x.Started))).ToList();
        else
        {
            // perf-fx-sound S2: the same list in the same order, in one reused list (Decide reads it and keeps nothing of it).
            playing = _limitPlaying;
            playing.Clear();
            foreach (var x in _active)
                if (x.FadeUntil <= 0 && KeptLoopRules.OnLimitList(x.Emitter.KeepLoop) && !(ScapeProtected(x) && !(ScapeProtected(a) && x.Emitter.Id == a.Emitter.Id))) playing.Add(new InstanceLimiter.Playing(x.Handle, x.Emitter.Id, x.PostId, x.Voice.Chain, LimitLevel(x), (float)(_now - x.Started)));
        }
        // sounds-bubble-1213 A1: ranked by audibility at the listener (the quietest goes), the data's age rule for ties; --old-instance-limits: by age alone.
        var decision = InstanceLimiter.Decide(a.Voice.Chain, a.Emitter.Id, a.PostId, playing, OldInstanceLimits || !ClassicSteal ? null : NewcomerLevel(a));   // Fable recheck 2 R3: the audibility ranking in Classic PvP only
        foreach (int handle in decision.Kill)
            if ((OldSoundStart ? _active.FirstOrDefault(x => x.Handle == handle) : ByHandle(handle)) is { } victim)
            {
                victim.FadeUntil = _now + KillFade;
                victim.CutAs = VoiceFate.LimitKilled;
                LimitKills++;
                NoteLimitNode(a, decision.Reason, drop: false);
                LimitLog?.Invoke($"LIMIT t {_now:F3} {a.Emitter.Label}: {decision.Reason}: wem {victim.Voice.WemId} (post {victim.PostId}, {_now - victim.Started:F2}s old) fades out; new wem {a.Voice.WemId} (post {a.PostId})");
                MixLog?.Invoke($"LIMIT t {_now:F3} kill {victim.Event} '{victim.Emitter.Label}' {_now - victim.Started:F2}s old for {a.Event}");
            }
        // The killed instances' delayed voices (not started yet) are cancelled too.
        foreach (var (post, node) in decision.Instances)
            _pending.RemoveAll(q => q.PostId == post &&q.Voice.Chain.Any(n => n.Id == node));
        if (decision.DropNew)
        {
            LimitDrops++;
            NoteLimitNode(a, decision.Reason, drop: true);
            LimitLog?.Invoke($"LIMIT t {_now:F3} {a.Emitter.Label}: {decision.Reason}: wem {a.Voice.WemId} (post {a.PostId})");
            MixLog?.Invoke($"LIMIT t {_now:F3} drop {a.Event} '{a.Emitter.Label}'");
            return false;
        }
        return true;
    }

    /// <summary>
    /// A starting voice's level as <see cref="Volume"/> will give it (Fable S3: the same terms as the playing voices' <see cref="Active.Effective"/>: the Options volumes, the post's gain, the
    /// footstep gain, the emitter's live gain and the background duck), so the ranking does not depend on a slider.
    /// </summary>
    float NewcomerLevel(Active a) => EffectiveNow(a) + a.Offset.GainDb + (a.Footstep ? FootstepGainDb : 0f)
        + SmClient.Customizer.Model.LiveOptions.GainDb(SmClient.Customizer.Model.GameOptions.CategoryOf(a.Event)) + a.Emitter.LiveDb + (a.Emitter.Background ? BackgroundDb : 0f);

    /// <summary>A playing voice's level for the audibility ranking: its last effective level, or far under the floor while it waits as a virtual voice (it is heard by no one).</summary>
    static float LimitLevel(Active x) => x.Player is null ? -200f : x.Effective;

    /// <summary>Counts the node a limit decision named (its id is in the reason) with the flags of that node in the new voice's chain.</summary>
    void NoteLimitNode(Active a, string reason, bool drop)
    {
        int at = reason.IndexOf("of node ", StringComparison.Ordinal);
        if (at < 0 || at + 16 > reason.Length || !uint.TryParse(reason.AsSpan(at + 8, 8), System.Globalization.NumberStyles.HexNumber, null, out uint id)) return;
        var node = a.Voice.Chain.FirstOrDefault(n => n.Id == id);
        if (node?.Limit is not { } limit) return;
        (InstanceLimit Limit, byte Below, int Kills, int Drops) row = _limitNodes.TryGetValue(id, out var r) ? r : (limit, node.BelowThreshold, 0, 0);
        _limitNodes[id] = drop ? (row.Limit, row.Below, row.Kills, row.Drops + 1) : (row.Limit, row.Below, row.Kills + 1, row.Drops);
    }

    /// <summary>
    /// polish pass P1: one line per node that limited a voice this run: id, the limit and its flags as read from the bank (kill newest, global, ignore parent; the below-threshold byte),
    /// kills and drops; most first. Empty when none fired.
    /// </summary>
    public string LimitNodesReport(int top = 40) => string.Join("\n", _limitNodes.OrderByDescending(kv => kv.Value.Kills + kv.Value.Drops).Take(top)
        .Select(kv => $"LIMITNODE {kv.Key:x8}: limit {kv.Value.Limit.Max}{(kv.Value.Limit.KillNewest ? " kill-newest" : " kill-oldest")}{(kv.Value.Limit.Global ? " global" : " per-emitter")}{(kv.Value.Limit.IgnoreParent ? " ignore-parent" : "")} below-threshold {kv.Value.Below}: kills {kv.Value.Kills}, drops {kv.Value.Drops}"));

    /// <summary>Gives a voice a player (stealing the lowest priority, then quietest, then oldest one of its kind at the cap) and plays it.</summary>
    bool Acquire(Active a, bool revive = false)
    {
        bool positioned = a.Voice.Is3D;
        if ((OldSoundStart ? _active.Count(x => x.Player is not null && x.Voice.Is3D == positioned) : CountPlayers(positioned)) >= PoolCap(positioned))   // musou/sound-ab: steal off lifts the cap
        {
            // A crowd's voice (SoundEmitter.Group) takes a player only from its own crowd: it never cuts a player's sounds.
            // sound/classic-soundscape: others' footsteps and movement actions are not stolen while at most ClassicSoundscape.ProtectedVoiceCap of them hold voices (15 others cannot starve the pool);
            // such a voice takes a player whatever the priority (as the protected own lines do) from the quietest unprotected one.
            if (AlwaysStart && !revive)
            {
                // owner 2026-12-14: every new sound starts; the voice closest to its end gives up its player.
                var ending = EndingVictim(positioned);
                if (ending is null) { _poolNoVictim++; CapacityRefused++; return false; }
                float left = TimeLeft(ending);
                if (float.IsPositiveInfinity(left)) _poolLoopsDemoted++; else _poolCutLeft[left < 0.1f ? 0 : left < 0.5f ? 1 : left < 2f ? 2 : 3]++;
                Steals++;
                MixLog?.Invoke($"STEAL t {_now:F3} {(ending.Voice.LoopCount == 0 ? "demote loop" : "cut")} {ending.Event} '{ending.Emitter.Label}' {(float.IsPositiveInfinity(left) ? "loop" : $"{left:F2}s left")} for {a.Event} '{a.Emitter.Label}' (always start)");
                if (ending.Voice.LoopCount == 0) Demote(ending); else Release(ending);
                goto acquired;
            }
            int heldNow = Scape == ScapeMode.Old ? 0 : OldSoundStart ? _active.Count(x => x.Player is not null && x.Voice.Is3D == positioned && ScapeProtected(x)) : CountHeld(positioned);
            bool holding = heldNow <= ClassicSoundscape.ProtectedVoiceCap;
            int heldHits = HitGuard ? CountHits(positioned) : 0;   // sound-reliability-1209
            bool hitRules = HitGuard && (a.Hit is not null || heldHits > 0);   // the old LINQ query (--old-sound-start) knows nothing of the on-hit rules: the loop picks then
            var victim = OldSoundStart && !hitRules
                ? _active.Where(x => x.Player is not null && x.Voice.Is3D == positioned && !Unstealable(x) && !ClassicSoundscape.Holds(Scape, x.Emitter.Own, x.Offset.Scape, heldNow) && (a.Emitter.Group is null || x.Emitter.Group == a.Emitter.Group))
                    .OrderBy(x => x.Voice.Priority).ThenBy(x => x.Effective).ThenBy(x => x.Started).FirstOrDefault()
                : StealVictim(a, positioned, heldNow, heldHits);   // perf-fx-sound S2: the same pick in one loop
            if (SoundUpdateVerify && !OldSoundStart && !hitRules)   // perf-fx-sound S2 verify (with --sound-update-verify): the loop's pick is the query's
                VerifyNote(ReferenceEquals(victim, _active.Where(x => x.Player is not null && x.Voice.Is3D == positioned && !Unstealable(x) && !ClassicSoundscape.Holds(Scape, x.Emitter.Own, x.Offset.Scape, heldNow) && (a.Emitter.Group is null || x.Emitter.Group == a.Emitter.Group))
                    .OrderBy(x => x.Voice.Priority).ThenBy(x => x.Effective).ThenBy(x => x.Started).FirstOrDefault()), $"steal victim for {a.Event}");
            if (victim is null || victim.Voice.Priority > a.Voice.Priority && !Unstealable(a) && !(holding && ScapeProtected(a)) && !HitVoiceRules.Overrides(HitGuard, a.Hit is not null, heldHits, positioned)) { CapacityRefused++; return false; }   // musou/audio-pass: a protected voice takes a player whatever the priority; sound-reliability-1209: so does an on-hit voice within its bound
            // sounds-bubble-1213 (Fable): a newcomer clearly quieter than the voice it would take does not steal it (it fails, as a far voice under a full pool should); protected voices excepted.
            if (!revive && ClassicSteal && !OldStealLevel && !a.Emitter.Own && !Unstealable(a) && !(holding && ScapeProtected(a)) && !HitVoiceRules.StealsWhateverLevel(HitGuard, a.Hit is not null) && victim.Player is not null && victim.Effective > NewcomerLevel(a) + InstanceLimiter.TieDb) { CapacityRefused++; return false; }
            // A waiting loop takes over only from a voice at least 6 dB quieter than it would be (no swapping back and forth).
            if (revive && (victim.Voice.Priority == a.Voice.Priority && victim.Effective > EffectiveNow(a) - 6f)) return false;
            Steals++;
            if (MixStats)
            {
                _stolen[victim.Event] = _stolen.GetValueOrDefault(victim.Event) + 1;
                if (victim.Effective >= -20f) { _stolenLoud++; if (_now - victim.Started < 0.3) _stolenLoudYoung++; }
            }
            MixLog?.Invoke($"STEAL t {_now:F3} {(victim.Voice.LoopCount == 0 ? "demote loop" : "cut")} {victim.Event} '{victim.Emitter.Label}' {_now - victim.Started:F2}s old at {victim.Effective:0} dB for {a.Event} '{a.Emitter.Label}'");
            if (victim.Voice.LoopCount == 0) Demote(victim); else Release(victim);
        }
    acquired:
        if (positioned)
        {
            var p3 = _free3D.Count > 0 ? _free3D.Pop() : New3D();
            p3.Stream = a.Stream;
            p3.PanningStrength = PanningOf(a.Emitter.Own);   // sound/classic-soundscape: clear direction pans others' voices wider; sounds-bubble-1213: Precise pans every non-own voice at SoundDirection.PanningStrength; 1 (Godot's own) everywhere else
            a.Player = p3;
        }
        else
        {
            var p2 = _free2D.Count > 0 ? _free2D.Pop() : New2D();
            p2.Stream = a.Stream;
            a.Player = p2;
        }
        a.AppliedPitch = -1f;       // Volume sets the pitch and the filter bus of the pooled player
        a.LpfLevel = -1;
        a.PosSet = a.VolumeSet = false;   // perf-fx-sound S1: and its position and volume
        a.AppliedPan = -1f;   // sounds-bubble-1213: the near-field pan is set again (Volume)
        Volume(a);
        if (!revive && a.Player is AudioStreamPlayer3D d3 && DeferStart(a, d3)) return true;   // perf-fx-sound S2: a pending start's 3D Play() at the end of the loop (FlushStarts)
        // polish pass P1 (review): a looping voice revived from its virtual wait goes on where it would be, not from its start (the loop's length from the stream; a non-loop starts at 0 as before).
        float from = 0f;
        if (revive && a.Voice.LoopCount == 0 && a.Stream.GetLength() is var length && length > 0.01)
        {
            from = (float)((_now - a.Started) % length);
            LoopsResumed++;
        }
        if (a.Player is AudioStreamPlayer3D a3) a3.Play(from); else ((AudioStreamPlayer)a.Player).Play(from);
        a.Sounded = true;
        return true;
    }

    /// <summary>A looping voice gives its player back and waits as a virtual voice.</summary>
    void Demote(Active a)
    {
        FreePlayer(a);
        Virtual++;
    }

    AudioStreamPlayer3D New3D()
    {
        _created3D++;
        var p = new AudioStreamPlayer3D
        {
            Name = $"Voice3D_{_created3D}", Bus = BusName, AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.Disabled, MaxDistance = 0f,
            AttenuationFilterCutoffHz = 20500f, AttenuationFilterDb = 0f, DopplerTracking = AudioStreamPlayer3D.DopplerTrackingEnum.Disabled,
        };
        AddChild(p);
        return p;
    }

    AudioStreamPlayer New2D()
    {
        _created2D++;
        var p = new AudioStreamPlayer { Name = $"Voice2D_{_created2D}", Bus = BusName };
        AddChild(p);
        return p;
    }

    /// <summary>sound/mix-expand: the voice's mix-editor effect, looked up again only when the config changed (an empty config costs one int compare).</summary>
    SoundMixEffect? FxOf(Active a)
    {
        var config = SoundMixConfig.Live;
        if (a.FxVersion != config.Version) { a.Fx = config.Resolve(a.Event, a.Alias, a.Emitter.Own); a.FxVersion = config.Version; }
        return a.Fx;
    }

    /// <summary>The emitter's position and its distance from the listener (the current camera), or null without a camera. <paramref name="fx"/>: the mix editor's hearing distance divides the result.</summary>
    (Vector3 Position, float Distance)? Distance(SoundEmitter e, bool speech = false, SoundMixEffect? fx = null)
    {
        // perf-fx-sound S1: inside the sound frame the camera and its place come from the frame's cache (read once at its top); elsewhere live, as before.
        bool cached = _soundFrameOn;
        var camera = cached ? _frameCam : GetViewport()?.GetCamera3D();
        if (cached && SoundUpdateVerify)
        {
            var live = GetViewport()?.GetCamera3D();
            VerifyNote(live == camera && (live is null || SameBits(ListenerPosition(live), _frameCamPos)), "frame camera");
        }
        var pos = e.Current;
        if (camera is null) return (pos, 0f);
        float d = (cached ? _frameCamPos : ListenerPosition(camera)).DistanceTo(pos);   // sounds-bubble-1213: from the direction listener while it is on
        if (e.Own) d = Direction == DirectionMode.Precise ? OwnMinDistance : Math.Min(d, OwnMinDistance);   // sounds-bubble-1213 (Fable N4): the listener is at the own character, so own sounds keep the 1.5 m they had behind the camera
        return (pos, SoundMixEffect.Distance(fx, d * e.DistanceScale * (speech ? e.VoiceDistanceScale : 1f)));
    }

    /// <summary>The voice's live mix: parent chain, buses, RTPCs (distance now, the emitter's parameters as at the start), attenuation, modifiers, and the loudness rule (<see cref="Loudness"/>).</summary>
    VoiceMix MixOf(Active a)
    {
        // perf-fx-sound S1: one mix per voice per sound frame (its inputs, the clock, the modifiers, the camera and the emitter's place, do not change inside it).
        if (!_soundFrameOn) return MixNow(a);
        if (a.MixFrame == _soundFrame && ReferenceEquals(a.MixVoice, a.Voice))
        {
            if (SoundUpdateVerify) VerifyNote(SameBits(a.MixMemo, MixUncached(a)), $"mix of {a.Event} '{a.Emitter.Label}'");
            return a.MixMemo;
        }
        var mix = MixNow(a);
        if (SoundUpdateVerify) VerifyNote(SameBits(mix, MixUncached(a)), $"mix (frame camera) of {a.Event} '{a.Emitter.Label}'");
        a.MixFrame = _soundFrame; a.MixVoice = a.Voice; a.MixMemo = mix;
        return mix;
    }

    /// <summary>perf-fx-sound S1 verify: the mix as the old path computes it (camera looked up live, nothing memoised).</summary>
    VoiceMix MixUncached(Active a)
    {
        bool on = _soundFrameOn;
        _soundFrameOn = false;
        try { return MixNow(a); }
        finally { _soundFrameOn = on; }
    }

    /// <summary>The mix computed now (the body of <see cref="MixOf"/> before perf-fx-sound S1).</summary>
    VoiceMix MixNow(Active a)
    {
        var fx = FxOf(a);
        float? distance = Distance(a.Emitter, IsSpeech(a.Event), fx) is var (_, d) ? d : null;
        if (fx is { Raw: true }) return new VoiceMix(distance is float rd && a.Voice.Is3D && a.Voice.Attenuation is { } curve ? curve.VolumeAt(Loudness.CurveDistance(rd)) : 0f, 0f, 0f);   // sound/mix-expand: raw = the sample as authored: only the data's distance volume curve (SoundMixEffect remarks)
        var mix = Loudness.Evaluate(a.Voice, Shielded(a) ? null : _mods, a.Emitter.Id, _now, distance, a.Params, RtpcCap);   // protected voices ignore the data's Set/Reset ducking   // the data's mix with the loudness rule (gain included)
        if (Scape != ScapeMode.Old && !a.Emitter.Own && a.Voice.Is3D && distance is float far)
        {
            // sound/classic-soundscape: another player's sound of a class is raised to its range target over its own level at 0 m, and (clear direction) darkened behind the listener.
            if (a.Offset.Scape != ScapeClass.None)
            {
                if (a.Mix0At != _now) { a.Mix0 = Loudness.Evaluate(a.Voice, Shielded(a) ? null : _mods, a.Emitter.Id, _now, 0f, a.Params, RtpcCap); a.Mix0At = _now; }
                mix = ClassicSoundscape.Apply(a.Offset.Scape, mix, a.Mix0, far);
            }
            if (Direction == DirectionMode.Old && Scape == ScapeMode.Clear && ListenerCamera() is { } cam && a.Emitter.Current - cam.GlobalPosition is var to && to.LengthSquared() > 1e-4f)
                mix = mix with { Lpf = mix.Lpf + ClassicSoundscape.RearLpfFor(Scape, false, (-cam.GlobalTransform.Basis.Z).Dot(to.Normalized())) };
        }
        if (Direction == DirectionMode.Precise && !a.Emitter.Own && a.Voice.Is3D && distance is not null)
        {
            // sounds-bubble-1213: the behind cue and the occlusion cue (SoundDirection), every non-own positioned voice.
            var (cueLpf, cueDb) = CuesAt(a.Emitter.Current, OcclusionOf(a.Emitter), rear: !a.Emitter.NoRearCue);
            float near = SoundDirection.NearWeight(DistanceNow(a.Emitter));   // Fable B2: the cues fade out inside the near field
            cueLpf *= near; cueDb *= near;
            if (a.Hit is not null && !OldHitCues) cueLpf = SoundDirection.CapHitCue(mix.Lpf + a.Offset.Lpf, cueLpf);   // Fable B1: a hit is never dulled past main's worst case by the cues
            if (cueLpf != 0f || cueDb != 0f) mix = mix with { Lpf = mix.Lpf + cueLpf, VolumeDb = mix.VolumeDb + cueDb };
        }
        if (a.Group >= 0 && SoundTuning.Live[a.Group] is { CustomFalloff: true } tuned && a.Voice.Is3D && distance is float dist)
        {
            // sound/tuning-tool: the owner's own distance curve for the group replaces the data's: the voice's level at 0 m, then the group's fall-off (the low-pass stays the data's at this distance).
            if (a.Mix0At != _now) { a.Mix0 = Loudness.Evaluate(a.Voice, Shielded(a) ? null : _mods, a.Emitter.Id, _now, 0f, a.Params, RtpcCap); a.Mix0At = _now; }
            mix = mix with { VolumeDb = a.Mix0.VolumeDb + tuned.FalloffDb(dist) };
        }
        return mix;
    }

    Camera3D? _listenerCam;
    double _listenerCamAt = double.NaN;

    /// <summary>The current camera, looked up once per <see cref="_now"/> (many voices ask each frame).</summary>
    Camera3D? ListenerCamera()
    {
        if (_listenerCamAt != _now) { _listenerCam = GetViewport()?.GetCamera3D(); _listenerCamAt = _now; }
        return _listenerCam;
    }

    float EffectiveNow(Active a) => MixOf(a).VolumeDb + GlobalGainDb + ClassicGainDb + SoundTuning.Live.GainDb(a.Group) + SoundMixEffect.Gain(FxOf(a));

    void Volume(Active a)
    {
        var fx = FxOf(a);
        bool raw = fx is { Raw: true };   // sound/mix-expand: raw skips our passes, filters and effects (SoundMixEffect remarks)
        var mix = raw ? MixOf(a) : MixOf(a).With(a.Offset);
        // ui/menu-rebuild: the Options menu's music, effects and voice volumes (0 dB at the default).
        float db = mix.VolumeDb + (raw ? 0f : GlobalGainDb + ClassicGainDb + (a.Footstep ? FootstepGainDb : 0f)) + SmClient.Customizer.Model.LiveOptions.GainDb(SmClient.Customizer.Model.GameOptions.CategoryOf(a.Event)) + SoundTuning.Live.GainDb(a.Group);   // sound/tuning-tool: the owner's group volume
        if (!raw) db += SoundMixPass.TailGainDb(a.Offset.TailDb, _now - a.Started, a.Offset.TailHold, a.Offset.TailFade);   // sound/mix-and-reloads: the jump pack launch's tail; hit-signatures: a post's own hold and fade (the Extended armour crunch; review F6: lands with the a2 default)
        if (!raw && (a.Emitter.LiveDb != 0f || a.Emitter.LiveLpf != 0f)) { db += a.Emitter.LiveDb; mix = mix with { Lpf = Math.Clamp(mix.Lpf + a.Emitter.LiveLpf, 0f, 100f) }; }   // weather W5: the Warfront wind bed's sheltered mix
        if (a.Emitter.Background && !raw) db += BackgroundDb;   // musou/soundscape-tuning: the far war ducks under close combat (0 outside Musou Mode)
        db += SoundMixEffect.Gain(fx);   // sound/mix-expand: the owner's per-sound volume (silenced: far under the floor)
        if (a.FadeUntil > 0) db += 20f * MathF.Log10(Math.Max(0.001f, (float)Math.Clamp((a.FadeUntil - _now) / KillFade, 0.0, 1.0)));   // killed by an instance limit: linear fade out
        if (a.Player is AudioStreamPlayer3D p3 && Distance(a.Emitter) is var (pos, _))
        {
            // perf-fx-sound S1: the position is given again only when it changed (bit for bit); the player is top level (this node is no Node3D), so it holds exactly what was set.
            pos = PanPlace(pos, a.Emitter.Own);   // round 3: the panner's place, the side held to SoundDirection.SideMax (a side source stays faint in the far ear)
            if (OldSoundUpdate || !a.PosSet || !SameBits(a.AppliedPos, pos)) { p3.GlobalPosition = pos; a.AppliedPos = pos; a.PosSet = true; }
            else if (SoundUpdateVerify) VerifyNote(SameBits(p3.GlobalPosition, pos), $"position of {a.Event} '{a.Emitter.Label}' not set again");
        }
        a.Effective = db;
        a.LastDistance = DistanceNow(a.Emitter);
        if (a.Player is AudioStreamPlayer3D panned && Direction == DirectionMode.Precise && !a.Emitter.Own)
        {
            // Fable B2: the pan fades out inside the near field (a sound on the listener is centred); set only on a change.
            float pan = PanningOf(false) * SoundDirection.NearWeight(a.LastDistance);
            if (MathF.Abs(pan - a.AppliedPan) > 0.02f) { panned.PanningStrength = pan; a.AppliedPan = pan; }
        }
        float clamped = Math.Clamp(db, -80f, 24f);
        float pitch = Math.Clamp(SoundMixEffect.Pitch(fx, mix.PitchScale), 0.05f, 16f);
        int level = raw ? RawLevel : NoLowPass ? 0 : Math.Clamp((int)MathF.Round(mix.Lpf / LpfStep), 0, LpfBuses);   // musou/sound-ab: lowpass off
        bool pitchChanged = MathF.Abs(pitch - a.AppliedPitch) > 1e-3f, busChanged = level != a.LpfLevel;
        if (pitchChanged) a.AppliedPitch = pitch;
        if (busChanged)
        {
            if (a.LpfLevel == -1) { if (level > 0) FilteredStarts++; }
            else FilterChanges++;
            a.LpfLevel = level;
        }
        StringName? bus = busChanged ? new StringName(BusOf(a, level, NoHitFilter, OwnBusOn)) : null;
        // perf-fx-sound S1: the volume is given again only when it changed (bit for bit).
        bool volumeChanged = OldSoundUpdate || !a.VolumeSet || !SameBits(a.AppliedVolume, clamped);
        if (volumeChanged) { a.AppliedVolume = clamped; a.VolumeSet = true; }
        if (a.Player is AudioStreamPlayer3D q)
        {
            if (volumeChanged) q.VolumeDb = clamped;
            else if (SoundUpdateVerify) VerifyNote(SameBits(q.VolumeDb, clamped), $"volume of {a.Event} '{a.Emitter.Label}' not set again");
            if (pitchChanged) q.PitchScale = pitch;
            if (bus is not null) q.Bus = bus;
        }
        else if (a.Player is AudioStreamPlayer q2)
        {
            if (volumeChanged) q2.VolumeDb = clamped;
            else if (SoundUpdateVerify) VerifyNote(SameBits(q2.VolumeDb, clamped), $"volume of {a.Event} '{a.Emitter.Label}' not set again");
            if (pitchChanged) q2.PitchScale = pitch;
            if (bus is not null) q2.Bus = bus;
        }
    }

    /// <summary>Whether a voice is protected (musou/audio-pass): the own gun's layers of a <see cref="SoundEmitter.ProtectGun"/> emitter, or the own character's line of a <see cref="SoundEmitter.ProtectSpeech"/> one.</summary>
    static bool Shielded(Active a) => a.Emitter.ProtectGun || a.Emitter.Threat || FullVoice(a);

    /// <summary>The own character's line (musou/audio-pass).</summary>
    static bool Unstealable(Active a) => KeptLoopRules.Unstealable(Shielded(a), a.Emitter.KeepLoop);   // grenade-reliability-1214: a kept grenade loop

    /// <summary>sound/classic-soundscape: another player's footstep or movement action (<see cref="ClassicSoundscape.IsProtected"/>) is held against stealing and other sources' instance limits.</summary>
    bool ScapeProtected(Active a) => ClassicSoundscape.Holds(Scape, a.Emitter.Own, a.Offset.Scape, 0);

    static bool FullVoice(Active a) => a.Emitter.ProtectSpeech && IsSpeech(a.Event);

    /// <summary>The bus of a voice at a low-pass level: the protected voices' own (only when asked for), else as before.</summary>
    static string BusOf(Active a, int level, bool noHitFilter, bool ownBus)
    {
        if (level == RawLevel) return RawBusName;   // sound/mix-expand
        if (FullVoice(a) && level == 0) return VoiceBusName;
        if (SoundLoudness.OnOwnBus(ownBus, a.Emitter.Own, a.Voice.Is3D, level, a.Offset.HighPass && !noHitFilter)) return SoundLoudness.OwnBusName;   // audio-1220 g3
        return a.Offset.HighPass && !noHitFilter ? HitBusOf(level) : level == 0 ? BusName : LpfBusName(level);   // musou/sound-ab: hitfilter off
    }

    void UpdateActive(float delta)
    {
        FlushStarts();   // perf-fx-sound S2: the pending loop's 3D Play() calls, before any voice's Playing is read
        FlushUnstarted();   // Fable recheck 2 R4
        AuditFrame();   // sound-reliability-1209: --sound-hit-audit
        if (StealCount && _now >= _stealPrintAt) { _stealPrintAt = _now + 10.0; GD.Print(StealLine()); }
        if (_reverb is not null) _reverb.Wet = Mathf.MoveToward(_reverb.Wet, Math.Clamp(_reverbTarget * SoundTuning.Live.ReverbScale, 0f, 1f), delta * 2f);
        if (_reverb is not null && _ownReverb is not null) { _ownReverb.Wet = _reverb.Wet; _ownReverb.RoomSize = _reverb.RoomSize; _ownReverb.Damping = _reverb.Damping; }   // audio-1220 g3: the own bus hears the same room
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            var a = _active[i];
            if (a.FadeUntil > 0 && _now >= a.FadeUntil) { Release(a); continue; }
            if (a.Player is null)
            {
                if (a.FadeUntil > 0) { Release(a); continue; }
                if (Audible(a) && Acquire(a, revive: true)) { Revived++; if (a.Emitter.KeepLoop) KeptLoopNote?.Invoke(a.Emitter, a.Event, KeptVoiceFate.Revived); }
                continue;
            }
            bool playing = a.Player is AudioStreamPlayer3D p3 ? p3.Playing : ((AudioStreamPlayer)a.Player).Playing;
            // A finite loop count above 1 replays the stream (Wwise loop count; interpretation).
            if (!playing && a.Voice.LoopCount > 1 && _now - a.Started < 600)
            {
                a.Voice = a.Voice with { LoopCount = a.Voice.LoopCount - 1 };
                if (a.Player is AudioStreamPlayer3D r3) r3.Play(); else ((AudioStreamPlayer)a.Player).Play();
                playing = true;
            }
            if (!playing) { Release(a, natural: true); continue; }
            if (a.Voice.LoopCount == 0 && !Audible(a)) { Demote(a); continue; }
            Volume(a);
            if (a.ProbeAt > 0 && _now >= a.ProbeAt) { Coverage?.NoteLevel(a.ProbeStart, a.Effective, false, a.Event, "", Distance(a.Emitter)?.Distance ?? 0f); a.ProbeAt = 0; }   // sounds-bubble-1213 A0
        }
    }

    void FreePlayer(Active a)
    {
        if (a.Player is AudioStreamPlayer3D p3) { p3.Stop(); p3.Stream = null; _free3D.Push(p3); }
        else if (a.Player is AudioStreamPlayer p2) { p2.Stop(); p2.Stream = null; _free2D.Push(p2); }
        a.Player = null;
    }

    void Release(Active a, bool natural = false)
    {
        _active.Remove(a);
        if (a.ProbeAt > 0) { Coverage?.NoteLevel(a.ProbeStart, null, cut: !natural, a.Event, a.FadeUntil > 0 ? "limit" : a.CutAs.ToString(), Distance(a.Emitter)?.Distance ?? 0f); a.ProbeAt = 0; }   // sounds-bubble-1213 A0: ended before its second reading
        if (Audit is not null && !a.Resolved && a.Player is not null)   // sound-reliability-1209: a voice that held a player ends: heard, cut young, or never sounded (stolen in its start frame)
            Fate(a, !a.Sounded ? VoiceFate.SameFrameStolen : natural || _now - a.Started >= HitSoundAudit.HeardAfter ? VoiceFate.Heard : a.CutAs);
        FreePlayer(a);
    }

    // ---- sound-reliability-1209: on-hit sound calls (the audit's logical requests; the steal protection's class) ----

    /// <summary><c>--sound-hit-audit</c> (test aid, off by default): counts every on-hit call as played, out of range, missed (by reason) or doubled; <c>HIT-AUDIT</c> lines every 10 s and at the end.</summary>
    public static readonly bool HitAuditOn = OS.GetCmdlineUserArgs().Contains("--sound-hit-audit");
    public HitSoundAudit? Audit { get; } = HitAuditOn ? new HitSoundAudit() : null;
    /// <summary>sounds-bubble-1213 A0: the damage coverage half of <c>--sound-hit-audit</c> (the network view reports the damages; the calls and levels come from here).</summary>
    public DamageCoverage? Coverage { get; } = HitAuditOn ? new DamageCoverage() : null;
    long _lastProbedCall, _postCall, _postCallId;
    int _callQueued;
    long _call;
    HitCallClass? _callClass;
    long _callSeq;
    int _callDepth;
    double _auditPrintAt = 10.0;

    /// <summary>
    /// Opens an on-hit sound call: every voice posted until <see cref="EndHitCall"/> is an on-hit voice of <paramref name="cls"/> (one logical request of the game, whatever its posts and
    /// layers). Nested calls belong to the outer one. Returns a token for <see cref="EndHitCall"/>.
    /// </summary>
    public long BeginHitCall(HitCallClass cls, string source, string subject)
    {
        if (_callDepth++ > 0) return 0;
        _callClass = cls;
        _call = Audit?.BeginCall(cls, source, subject, _now) ?? --_callSeq;   // without the audit a negative id still marks the voices as on-hit
        Coverage?.NoteCall(cls, subject, _now);   // sounds-bubble-1213 A0
        _callQueued = 0;
        NoteVictimCall(cls, subject);   // sounds-bubble-1213 (Fable S6): what last explained each victim's damage
        return _call;
    }

    readonly Dictionary<int, double> _shotCallAt = new(), _meleeCallAt = new();

    void NoteVictimCall(HitCallClass cls, string subject)
    {
        int victim = DamageCoverage.VictimOf(subject);
        if (victim < 0) return;
        if (cls is HitCallClass.BodyImpact or HitCallClass.Confirm or HitCallClass.Blast) _shotCallAt[victim] = _now;   // Fable recheck F4: a blast explains only the victim it names (the grenade's call is per victim in its radius), not every damage map-wide
        else if (cls == HitCallClass.Melee) _meleeCallAt[victim] = _now;
    }

    /// <summary>
    /// sounds-bubble-1213 (Fable S6): whether a shot or blast call explains damage to <paramref name="victim"/> at the sound clock's <paramref name="at"/> (a call within -0.4..+0.3 s of it).
    /// </summary>
    public bool ShotExplains(int victim, double at) => _shotCallAt.TryGetValue(victim, out double s) && s - at >= -0.4 && s - at <= 0.3;

    /// <summary>sounds-bubble-1213: whether a melee call named <paramref name="victim"/> within <paramref name="window"/> s before the sound clock's now.</summary>
    public bool MeleeCalledSince(int victim, double window) => _meleeCallAt.TryGetValue(victim, out double m) && _now - m <= window;

    /// <summary>A <c>using</c> scope for <see cref="BeginHitCall"/> / <see cref="EndHitCall"/>.</summary>
    public HitCallScope HitCall(HitCallClass cls, string source, string subject) => new(this, BeginHitCall(cls, source, subject));

    /// <summary>Closes the call <see cref="BeginHitCall"/> opened (0: a nested one, nothing to close).</summary>
    public void EndHitCall(long token)
    {
        if (_callDepth > 0) _callDepth--;
        if (_callDepth > 0 || token == 0) return;
        if (token > 0) Audit?.EndCall(token, _now);
        Coverage?.CloseCall(_callQueued > 0);   // sounds-bubble-1213 A0: a call that queued no voice covers nothing audible
        _call = 0;
        _callClass = null;
    }

    void Fate(Active a, VoiceFate fate)
    {
        if (a.Resolved) return;
        a.Resolved = true;
        Audit?.Resolve(a.Call > 0 ? a.Call : 0, fate, _now, a.Event);
        if (Coverage is not null && a.Hit is not null && fate is VoiceFate.LimitDrop or VoiceFate.StealFail)   // sounds-bubble-1213 round 3: where the refused hit voices were and how loud
        {
            Coverage.NoteRefused(DistanceNow(a.Emitter), NewcomerLevel(a), fate == VoiceFate.LimitDrop);
            if (a.Call != 0 && a.Call > _lastProbedCall && !_unstarted.ContainsKey(a.Call)) _unstarted[a.Call] = (_now, DistanceNow(a.Emitter));   // Fable recheck 2 R4: a call none of whose voices may start
        }
    }

    readonly Dictionary<long, (double At, float Distance)> _unstarted = new();

    /// <summary>Fable recheck 2 R4: hit calls whose voices were all refused (none started within 0.5 s of the first refusal) go to the coverage audit's near bar as calls with no voice.</summary>
    void FlushUnstarted(bool force = false)
    {
        if (Coverage is null || _unstarted.Count == 0) return;
        List<long>? done = null;
        foreach (var (call, (at, dist)) in _unstarted)
            if (force || _now - at > 0.5) { Coverage.NoteUnstarted(dist); (done ??= []).Add(call); }
        if (done is not null) foreach (long c in done) _unstarted.Remove(c);
    }

    void AuditFrame()
    {
        if (Audit is null || _now < _auditPrintAt) return;
        _auditPrintAt = _now + 10.0;
        Audit.Sweep(_now);
        foreach (var line in Audit.Lines(_now)) GD.Print(line);
        if (Coverage is not null) { Coverage.Sweep(_now); foreach (var line in Coverage.Lines(_now)) GD.Print(line); GD.Print(DirectionLine()); GD.Print(PoolLine()); }   // sounds-bubble-1213 A0
    }

    /// <summary>sounds-bubble-1213: the direction state for the log (mode, listener, panning, occlusion rays, flat voices played positioned).</summary>
    public string DirectionLine() => $"SOUND-DIRECTION-STATE t {_now:F1} mode {Direction} listener {(_listenerOn ? "own character, camera heading" : "camera")} panning others {PanningOf(false):0.##} own {PanningOf(true):0.##}; " +
        $"occlusion rays {OcclusionRays} hidden {OcclusionHidden}; flat voices played positioned {PositionedFlat.Values.Sum()} ({string.Join(", ", PositionedFlat.OrderByDescending(kv => kv.Value).Take(6).Select(kv => $"{kv.Key} x{kv.Value}"))}); limits {(OldInstanceLimits ? "by age (--old-instance-limits)" : "by audibility")}";

    /// <summary>One log line: posts, voices, decode times, top events and misses.</summary>
    public string Summary(int top = 12)
    {
        string events = string.Join(", ", ByEvent.OrderByDescending(kv => kv.Value.Posts).Take(top).Select(kv => $"{kv.Key} {kv.Value.Posts}/{kv.Value.Voices}"));
        string misses = Misses.Count == 0 ? "none" : string.Join(", ", Misses.OrderByDescending(kv => kv.Value).Take(top).Select(kv => $"{kv.Key} x{kv.Value}"));
        return $"posts {Posts}, voices started {VoicesStarted}, playing {ActiveCount} (peak {PeakActive}; players 3D {_created3D}, 2D {_created2D}), virtual {_active.Count - ActiveCount} (made virtual {Virtual}, revived {Revived}), culled {Culled}, pending {_pending.Count}, steals {Steals}, late {Late}, " +
               $"continuations {Continuations} ({string.Join(", ", ContByEvent.OrderByDescending(kv => kv.Value).Take(4).Select(kv => kv.Key + " " + kv.Value))}), decodes {DecodesDone} (avg {(DecodesDone > 0 ? DecodeMsTotal / DecodesDone : 0):F1} ms, max {DecodeMsMax:F1} ms; converted {_catalog?.Decoded}, disk hits {_catalog?.DiskHits}, failures {_catalog?.DecodeFailures}), " +
               $"streams {StreamsLoaded}, unsupported actions {UnsupportedActions}, sounds without media {MissingMedia}; " +
               $"M33: property actions {PropertyActions} (live {_mods.Count}), switch actions {SwitchActions}, voices on a filter bus {FilteredStarts} (bus changes {FilterChanges}), master {_masterDb:0.#} dB, loudness {Loudness}, " +
               $"barks {Barks} (dropped {BarksDropped}, no line {BarksSilent}), footsteps fix: instance-limit kills {LimitKills} drops {LimitDrops}, culled under the threshold (2D) {ThresholdCulls}, loops resumed {LoopsResumed}; events (posts/voices): {events}; events not in the banks: {misses}";
    }
}

/// <summary>sound-reliability-1209: the scope of an on-hit sound call (<see cref="SoundSystem.HitCall"/>); default: no sound system, nothing to close.</summary>
public readonly struct HitCallScope : IDisposable
{
    readonly SoundSystem? _sound;
    readonly long _token;
    public HitCallScope(SoundSystem sound, long token) { _sound = sound; _token = token; }
    public void Dispose() => _sound?.EndHitCall(_token);
}
