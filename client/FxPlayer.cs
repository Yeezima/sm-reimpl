using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.IO;
using Godot;
using SmContent;
using SmFormats.Fx;
using SmClient.Bullets;

namespace SmClient;

/// <summary>One playing effect: a compiled system at a place, with its own clock.</summary>
public sealed class FxEffect
{
    public required CSystem System { get; init; }
    public Vector3 Origin;
    public Basis Axes = Basis.Identity;
    public float Scale = 1f;
    /// <summary>hit-sparks-flashes (ours): when above 0, no particle of this effect ends farther than this many metres from <see cref="Origin"/> (<c>HitFxScaleRules.LimitReach</c>); 0: no cap.</summary>
    public float ReachCap;
    /// <summary>plasma-soft-visuals (owner 2026-11-14, ours): when above 0, a spray's spawn offset (its emit offset and volume, after the effect's scale) is cut to this many metres, so the plasma chambers' crawling arcs (the data lets them wander up to 2.5 m up) stay on the gun; 0: no cut.</summary>
    public float SprayLeash;
    /// <summary>plasma-soft-visuals (ours): a plasma effect: its beam and streamer quads fade out across the width and a ribbon fades out at its tail (<c>PlasmaSoftEdges</c>).</summary>
    public bool SoftEdges;
    /// <summary>plasma-cannon-shots: one of the plasma cannon's effects (<c>PlasmaSoftEdges.CannonLook</c>): squared fades, the soft ribbon head and the rim card blur.</summary>
    public bool CannonLook;
    /// <summary>Where a beam-type effect ends (tracers, the melta blast); beams whose axis is the effect's axis span the distance to it.</summary>
    public Vector3? Target;
    /// <summary>Called each frame for an attached effect: the marker's world place, or null when it is gone (the effect then stays where it was).</summary>
    public Func<(Vector3 Position, Basis Axes)?>? Follow;
    /// <summary>Seconds since it started (negative while a delay runs).</summary>
    public double Age;
    public double Life = 5.0;
    public bool Repeat;
    public uint Seed;
    public bool Dead;
    public int Priority;
    /// <summary>Samples of the root's place for streamers (time, position), newest last.</summary>
    internal FxHistory<(double T, Vector3 P)>? History;
    /// <summary>Decal elements of this effect already placed (a decal is placed once, then lives on its own: <see cref="FxPlayer"/> decals, M38).</summary>
    internal HashSet<CDecal>? PlacedDecals;
    internal int QuadsThisFrame;
    public string Name = "";
    public float DistanceFade = 1f;
    public bool Ambient;
    /// <summary>Draws no lights (a distant backdrop effect whose data lights, scaled up, would reach across the whole arena).</summary>
    public bool NoLights;
    /// <summary>The longest reach (m) of this effect's lights (ours; <see cref="FxPlayer.LightCaps"/>): a scaled-up effect's data light would otherwise tint the whole view (the Dreadnought's x12 power-up glow, his x1.75 muzzle flash).</summary>
    public float LightCap = float.PositiveInfinity;
    /// <summary>Stops soon after <see cref="Follow"/> is lost (a projectile's trail when it is gone).</summary>
    public bool StopOnLost;
    /// <summary>M40-T13 (ours): recolours the effect's sprites, beams and streamers to this hue at their own brightness (plasma); null: the data's colours.</summary>
    public Color? Tint;
    /// <summary>plasma-gas-1210 repair 2 (ours): every sprite, beam and streamer is drawn without its texture's own hue (its brightest channel as grey), so the colour keys and <see cref="Tint"/> decide the hue; the Chaos cannon's post-fire stand-in gas, whose "cool" textures drew it blue under a purple tint (<c>PlasmaGasFollow.StopFireTint</c>).</summary>
    public bool NeutralHue;
    /// <summary>Metres per second of a clamped beam's bright head, replacing the element's <c>USpeed</c> (0: the element's own); set for tracers whose flight is capped.</summary>
    public float HeadSpeed;
    /// <summary>fx/visuals-2 (ours): scales the width of a clamped bright-head beam (a bolt tracer's streak) and the length of the streak's trail (metres per U); 1: the data's. Other beams are untouched.</summary>
    public float TracerWidthScale = 1f, TracerTrailScale = 1f;
    /// <summary>fix/plasma-trail-slab (owner, 2026-11-09: "too blocky"; then "the original data look, softened"): this effect's streamers keep the data's look but their head is rounded and faded in over its first <see cref="SoftHeadShare"/> of the length instead of starting as a hard-edged rectangle (a plasma ball's trail).</summary>
    public bool SoftHead;
    public const float SoftHeadShare = 0.4f;
    /// <summary>plasma-original-fx (interpretation): this effect's streamers read their width keys along the ribbon, head to tail, like their colour keys (<see cref="SmClient.Bullets.PlasmaOriginalLook.StreamerWidth"/>), instead of over the element's loop time with our 0.3 taper.</summary>
    public bool WidthAlongTrail;
    /// <summary>plasma-cannon-shots test aid (effects view <c>--fx-skip a,b</c>): element names not drawn.</summary>
    public static HashSet<string>? DebugSkip = ReadSkip();
    static HashSet<string>? ReadSkip()
    {
        var a = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(a, "--fx-skip");
        return i >= 0 && i + 1 < a.Length ? new HashSet<string>(a[i + 1].Split(',', StringSplitOptions.RemoveEmptyEntries)) : null;
    }
    /// <summary>M41: run the collision descriptions (<see cref="CNode.OnCollision"/>): a "dropper" particle touches the level where it starts and starts what it holds (the ground pound's impact). The effect must be placed on the ground, its +Y along the surface normal.</summary>
    public bool Collisions;
    /// <summary>
    /// M44: draw only the system's roots that hold a dropper (with <see cref="Collisions"/>: what the dropper starts on the ground; the jump pack's thrust
    /// then shows only its ground burst where it is placed, not its flames).
    /// </summary>
    public bool GroundOnly;
    /// <summary>fx/jump-flash (the owner, 2026-11-02): draw only the jump pack thrust's <c>quick flash</c>, no flame or trail.</summary>
    public bool FlashOnly;
    /// <summary>
    /// musou/autocannon-flash (owner 2026-11-15: "leave only the bright yellow explosive flash"): only the effect's short additive flash sprites are drawn (a sprite named flash or streaks, <see cref="SmContent.BrightFlash"/>);
    /// its fire, fireball, smoke, dust and debris sprites are not (lights and decals stay). Musou's autocannon hit and blast.
    /// </summary>
    public bool BrightFlash;
    /// <summary>With <see cref="BrightFlash"/>: false draws none of its sprites at all (its lights and decals stay): the hit container's flash when the blast's flash is played at the same point (one flash, not two).</summary>
    public bool BrightSprites = true;
    /// <summary>fx-cap-priority (owner 2026-11-15): alpha sprites that are dust or grit (<see cref="SmContent.BrightFlash.IsGrit"/>) are not drawn; blood stays. A bolt weapon's and the autocannon's hit on an Ork.</summary>
    public bool NoGrit;
    /// <summary>fx/bolt-smoke (owner 2026-11-15, "Thin the dark mist"): the blood effect's big dark-red mist cards (<see cref="SmContent.BrightFlash.IsMistSprite"/>: the alpha <c>blood_breakup</c>, <c>blood_beam_breakup</c> and <c>blood_exit_beam_soft</c> cards, and the additive <c>fire_anim</c> puff) are not drawn; the red drops, hard spikes, gibs and streamers stay. CPU (<c>DrawNode</c>) and GPU (<c>GpuShown</c>, plan mask bit 128) apply it alike. A bolt weapon's and the autocannon's hit and kill on a Musou Ork.</summary>
    public bool NoMist;
    /// <summary>fx/jumppack-jets (ours): 0..1, scales every sprite, beam, streamer and light colour of the effect (a smooth fade in or out while it keeps playing); 1: the data's.</summary>
    public float Opacity = 1f;
    /// <summary>
    /// With <see cref="Opacity"/> below 1: every sprite, beam and streamer ends at exactly that share of its strength (its alpha only: an additive sprite adds colour x alpha, a blended one
    /// covers by alpha), and lights at that share of their colour, instead of colour and alpha both (which left sprites at Opacity squared). Off: as before (the jump-pack jets' fade).
    /// The power weapons' hit flash (gore visibility repair, 2026-11-25).
    /// </summary>
    public bool OpacityOnce;
    /// <summary>fx/air-slash-landing: the effect's decals (crater, cracks) are not placed (the air slash's flash is the pound's burst without its ground marks).</summary>
    public bool NoDecals;
    /// <summary>feel/muzzle-smoke (owner's change of 2026-10-29, ours): 1 plays the data's look; below 1 a weapon's smoke elements (smoke trail beams and streamers, smoke puffs, sprays that emit them) keep this fraction of their width, radius and sideways speed. Set by the networked view for weapon fire, tracer and stop-fire effects only.</summary>
    public float SmokeRein = 1f;
    /// <summary>feel/scope-lascannon: seconds after its start that <see cref="Follow"/> keeps moving the effect (an effect a shot attaches to the weapon follows its marker for the first frames only); infinity: as long as it lives.</summary>
    public float FollowFor = float.PositiveInfinity;
    /// <summary>feel/jump-pack: a ground effect whose dust and smoke must not show hard lines where the scene cuts them (<see cref="FxBatch.GroundSoftScale"/>).</summary>
    public bool SoftGround;
    /// <summary>feel/camera-hitstop: not drawn while set (the own jump pack's thrust and idle glow while the camera hides the own character); the effect keeps its clock.</summary>
    public bool Hidden;
    /// <summary>
    /// fx/impact-pass (the owner's request of 2026-10-29, "shorten the trail by a lot"; ours): above 0, a streamer that follows the effect's own path (not a particle's) is laid along the
    /// last <c>Length x scale x TrailScale</c> metres of that path (measured along it, from where the effect is now) instead of the data's length read as seconds of travel at 4 m/s
    /// (<see cref="FxPlayer"/>'s streamer rule), which drew a jump pack's thrust trail back to the take-off point. 0: the old reading.
    /// </summary>
    public float TrailScale;
    /// <summary>fx/impact-pass (ours): scales the length of the effect's beams that have no target (a jump pack thrust's <c>rocket</c> flame); 1: the data's length.</summary>
    public float BeamScale = 1f;
    /// <summary>
    /// classic-ui-1210 M5 (owner 2026-12-08 item 17: "keep the tall light glow"; board 08-point-near's lit column): a Seize Ground point's own effect (<c>mp_neutral</c>, <c>mp_defend</c>,
    /// <c>mp_captured</c>). Its light shaft is a duration-0 beam in a duration-0 looping spray; this renderer's general reading of duration 0 (a 1 ms cycle of 20 ms particles turned at random,
    /// each beam shown <see cref="FxPlayer.MinShow"/> at its last colour key, black) never drew it, and the beam's additive colour keys carry alpha 0. For these effects only (interpretation, ours):
    /// such a spray draws its beam children once, upright in the effect's frame, steady at the colour curve's middle key (its peak), an additive colour with alpha 0 at full alpha. Every other
    /// effect is read as before. <c>--old-point-beams</c> (restore switch) leaves it off.
    /// </summary>
    public bool PointColumn;
    /// <summary>
    /// classic-ui-1210 M5f (owner 2026-12-12: "Brighter red shaft", readable like the gold one): a factor on the light shaft's colour for this effect (1: the data's). Set on the enemy-held point
    /// effect only (<c>mp_defend</c>, key 72,14,7), so its shaft has the gold one's luminance (<c>mp_captured</c>, 72,55,2); ours.
    /// </summary>
    public float ColumnBoost = 1f;
    /// <summary>
    /// fog-glow-1218 T3 (owner 2026-12-18, Mapmaker maps only; ours): when set, the light shaft (<see cref="PointColumn"/>) is drawn exactly over this span, in metres along the effect's up axis from
    /// <see cref="Origin"/> (the data's offset along that axis and its length are not used; its sideways offset and width are). Null: the data's start and length (imported maps,
    /// <c>--old-point-shaft</c>). Set by the Seize Ground point beams only (<c>PointShaft.SpanFor</c>).
    /// </summary>
    public (float From, float To)? ColumnSpan;
    /// <summary>
    /// gore-original (Musou Mode, the owner's 1.5x; ours): above 1, every spray that throws alpha-blended sprites (the blood, not the additive flashes) draws this many copies of each
    /// particle on average (<see cref="SmContent.FxAmount.Copies"/>: the whole part always, the rest by a seeded roll), each copy on its own seed. 1: the data's count (every
    /// effect but Musou's blood).
    /// </summary>
    public float Amount = 1f;
    /// <summary>gore-original (Musou Mode's blood mist): the effect's smoke-classed sprites are drawn even with the owner's no-smoke rule on (the blood cloud is no smoke).</summary>
    public bool KeepSmoke;
    /// <summary>grenade-effects (owner 2026-11-17, Classic PvP and Musou): a frag blast draws its smoke and dust (the no-smoke rule is lifted for it) at <paramref name="share"/> of the data's amount (<see cref="SmContent.GrenadeFx.SmokeShare"/>).</summary>
    public void KeepGrenadeSmoke(float share) { KeepSmoke = true; DustShare *= share; }
    /// <summary>
    /// musou/autocannon-dust (ours; the owner, 2026-11-12: "kick up 50% less dust"): the share of the effect's dust and debris that is drawn. Below 1 each particle of a spray that throws alpha-blended
    /// sprites is kept by a seeded roll (<see cref="SmContent.FxAmount.Kept"/>) and each alpha-blended sprite outside a spray (a debris beam or ring) has its alpha scaled by it; additive sprites (flash, fire,
    /// sparks), decals and lights stay. 1: the data's look (every effect but Musou's autocannon).
    /// </summary>
    public float DustShare = 1f;
    /// <summary>
    /// gore-original (Musou Mode's blood; ours): the data's colours are read as display (sRGB) values, as the original's gamma-space blending showed them, and turned linear
    /// before they tint the sprite (the batch's pipeline is linear, so the raw values showed lighter: the blood mist's (98, 21, 17) as a salmon pink). False: the raw values
    /// as before (every other effect, classic PvP's included).
    /// </summary>
    public bool GammaColours;
}

/// <summary>
/// M25b: the effect player. Plays the original particle systems (<see cref="FxSystem"/> trees read from <c>master_fx.oppc</c>) as camera-facing
/// and axis-facing sprites out of the original atlas (<see cref="FxBatch"/>), lights (a few pooled omni lights) and decals (Godot <see cref="Decal"/>s with
/// the original decal textures). It evaluates each effect as a pure function of its age (no per-particle state), so a frame costs only what is visible.
/// <para>
/// What each element is taken to mean (the data names the fields; the renderer's semantics are not documented, so every rule here is an
/// **interpretation**, said in the F1 line): curve keys are fractions of the element's duration; a leaf shows for its duration (at least
/// <see cref="MinShow"/> s, so one-frame flashes are seen); combos pass time through, scale and offset their children and turn them by their start angle;
/// the effect's local +Y is its axis (muzzle: out of the barrel; tracer: toward the target; impact: the surface normal); a ring is a quad of
/// half-size <c>FrameRadius</c> (camera-facing, or flat across the axis), a beam a quad along the axis of length <c>FrameLength</c> (times the span to the
/// target when the effect has one) and width <c>FrameWidth</c>, tapered by <c>WidthOverLength</c>; a beam's texture runs along it every <c>MeterPerU</c> metres and
/// scrolls at <c>USpeed</c> metres per second (a clamped one, such as the bolt tracer, is a bright streak whose head flies at that speed); a spray emits
/// <c>rate</c> particles over its duration (and its bursts) along a cone of <c>EmitFrameDeviation</c> at <c>EmitFrameInitialSpeed</c> with its environment's drag and gravity, each showing the spray's children
/// in the particle's frame (+Y along its flight); a streamer is a ribbon through the recent places of its owner (a particle: its own earlier path).
/// Not drawn: distortion materials, soft-particle fading, sound, mesh elements, the beam's noise and arcs.
/// </para>
/// </summary>
public sealed partial class FxPlayer : Node3D
{
    public const int MaxParticles = 64;
    /// <summary>A leaf shorter than this still shows this long (one frame of a 0.001 s flash would be missed at 30 fps).</summary>
    public const float MinShow = 0.045f;
    /// <summary>Effects alive at once (shots, hits, explosions); the map's ambient ones are counted apart (<see cref="MaxAmbient"/>).</summary>
    static readonly int MaxEffects = FxCapArg() ?? 160;
    /// <summary><c>--fx-cap N</c> (measurement aid, 2026-11-09): the live-effect cap for this run instead of 160 (16 to 20000).</summary>
    static int? FxCapArg()
    {
        var a = OS.GetCmdlineUserArgs();
        int k = Array.IndexOf(a, "--fx-cap");
        return k >= 0 && k + 1 < a.Length && int.TryParse(a[k + 1], out int n) ? Math.Clamp(n, 16, 20000) : null;
    }
    const int MaxAmbient = 200;
    const int MaxLights = 6;
    /// <summary>Alpha decals (Godot Decal boxes) and additive glows (flat quads) alive at once; the oldest fade out when more come (M38: 36 shared before).</summary>
    const int MaxDecals = 48, MaxGlowDecals = 24;
    const int MaxDepth = 14;

    readonly Dictionary<string, CSystem?> _systems = new(StringComparer.Ordinal);
    FxLibrary? _library;
    FxBatch? _batch;
    readonly List<FxEffect> _effects = new();
    Camera3D? _camera;
    Vector3 _camPos;
    Basis _camBasis = Basis.Identity;
    uint _nextSeed = 1;
    Vector3 _victimEye;
    Func<FxEffect, (bool Ambient, int Priority, float Metres, double Age)>? _readVictim;
    int _ambientCount;
    /// <summary>Live shot, hit and explosion effects (not the ambient map ones): what the <c>MaxEffects</c> cap counts.</summary>
    public int ShotEffectCount => _effects.Count - _ambientCount;
    readonly List<LightRequest> _lights = new();
    /// <summary>When set, a flash at a place this says the camera cannot see draws no light (Godot space; the map's lamps are not asked). The lights cast no shadows, so a blast behind a wall would light the room in front of it.</summary>
    public Func<Vector3, bool>? LightFilter;
    readonly OmniLight3D[] _lightNodes = new OmniLight3D[MaxLights];
    readonly Dictionary<string, Texture2D?> _decalTextures = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _missing = new(StringComparer.Ordinal);
    readonly Vector3[] _scratch = new Vector3[32];   // plasma-original-fx: 31 segments for a ribbon whose width runs along it
    int _frameQuads;

    /// <summary>
    /// fx/no-smoke (the owner, 2026-10-29, a deliberate change from the original): smoke, dust, mist and haze sprites (<see cref="CNode.Smoke"/>, <see cref="SmContent.SmokeRules"/>) are not
    /// drawn; impacts keep their flash, sparks, debris and decal, explosions their fireball and flash. <c>--smoke on</c> (test aid, before / after) draws them as the data has them.
    /// </summary>
    /// <summary><c>--old-plasma-edges</c> (plasma-soft-visuals): the plasma ribbons keep their hard edges and the chambers' arcs their 2.5 m reach.</summary>
    /// <summary><c>--log-fx-plays</c> (test aid): one <c>FXPLAY</c> line for every effect started (name, scale, priority, place), to find which effect draws what is on the screen.</summary>
    static readonly bool LogPlays = Array.IndexOf(OS.GetCmdlineUserArgs(), "--log-fx-plays") >= 0;

    /// <summary><c>--fx-skip name,name</c> (test aid, bolt-smoke proof 2026-11-15): the named effects are not played at all, to isolate which effect draws a cloud on the screen (with <c>--log-fx-plays</c>).</summary>
    static readonly string[] SkipPlays = FxSkipNames();
    static string[] FxSkipNames()
    {
        var args = OS.GetCmdlineUserArgs();
        int at = Array.IndexOf(args, "--fx-skip");
        return at >= 0 && at + 1 < args.Length ? args[at + 1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];
    }
    /// <summary><c>--fx-tree name,name</c> (test aid, bolt-smoke proof 2026-11-15): prints each named effect's node tree (kind, name, material, blend, duration) once, on its first play.</summary>
    static readonly string[] TreeNames = FxTreeNames();
    static string[] FxTreeNames()
    {
        var args = OS.GetCmdlineUserArgs();
        int at = Array.IndexOf(args, "--fx-tree");
        return at >= 0 && at + 1 < args.Length ? args[at + 1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];
    }
    readonly HashSet<string> _treeDumped = new();
    void DumpTree(string name, CSystem system)
    {
        if (TreeNames.Length == 0 || Array.IndexOf(TreeNames, name) < 0 || !_treeDumped.Add(name)) return;
        GD.Print($"FXTREE {name}");
        void Walk(CNode n, int depth, string tag)
        {
            string mat = n is CSprite s ? $" mat {s.Material.Name} {(s.Additive ? "ADD" : s.Distortion ? "DIST" : "ALPHA")}" : "";
            GD.Print($"FXTREE {new string(' ', depth * 2)}{tag}{n.GetType().Name} '{n.Name}' dur {n.Duration:F2} smoke {n.Smoke}/{n.SmokeOnly} hide {n.Hide}{mat}");
            foreach (var c in n.Children) Walk(c, depth + 1, "");
            foreach (var c in n.OnCollision) Walk(c, depth + 1, "[collision] ");
        }
        foreach (var r in system.Roots) Walk(r, 1, "");
    }
    public static bool OldPlasmaEdges { get; set; } =Array.IndexOf(OS.GetCmdlineUserArgs(), "--old-plasma-edges") >= 0;
    public static bool ShowSmoke { get; set; } = SmokeRules.SwitchOn(OS.GetCmdlineUserArgs());

    /// <summary>
    /// fx/impact-pass (the owner, 2026-10-29: "remove all god rays from Manufactorum", a deliberate change from the original): the map's light-shaft beams (a beam with the data's
    /// <c>GodRayFade</c>: <c>amb_god_ray_thick</c>'s <c>sky_beam</c> shafts, the fake spotlights' cones, <c>light_steamy</c>'s shaft) are not drawn in its ambient effects; the rest of those
    /// effects (lamp glows, flares) stays. <c>--god-rays</c> (test aid, before / after) draws them as the data has them.
    /// </summary>
    public static bool ShowGodRays { get; set; } = OS.GetCmdlineUserArgs().Contains("--god-rays");

    /// <summary>fx/impact-pass: whether a system draws nothing but god-ray beams (<see cref="ShowGodRays"/>), so that a map object playing it need not be started at all.</summary>
    public static bool OnlyGodRays(CSystem system)
    {
        bool any = false;
        foreach (var node in system.Roots.SelectMany(r => r.AllNodes()))
        {
            if (node.Hide) continue;
            if (node is CBeam { GodRayFade: true }) { any = true; continue; }
            if (node is CSprite or CLight or CDecal or CMesh) return false;
        }
        return any;
    }

    /// <summary>Sprite quads drawn (all, alpha-blended) summed over the frames since the last reset, and the most in one frame (fx/no-smoke measurements).</summary>
    public long QuadSum, AlphaQuadSum;
    public int QuadMax;

    public bool IsReady { get; private set; }
    /// <summary>Test aid: called each frame between the sprite batch's begin and end (draws extra quads).</summary>
    public Action<FxBatch>? DebugDraw { get; set; }
    public FxLibrary? Library => _library;
    public string Status { get; private set; } = "not loaded";
    public int Live => _effects.Count;
    /// <summary>
    /// Effects dropped from a full player by their priority, and new effects refused by theirs (nothing lower or as low to drop); since the start. Slots by <see cref="FxEviction.Slot"/>:
    /// priority -1 to 4, lower counted as -1 and higher as 4 (fx-cap-priority: -1 to 3 before; fix/fx-hud-leaks: 0 to 3 before that, the weight pass's -1 puffs counted as 0).
    /// </summary>
    public readonly long[] Evicted = new long[FxEviction.Slots], Refused = new long[FxEviction.Slots];
    public long Spawned { get; private set; }
    public long Culled { get; private set; }
    public int LastQuads => _frameQuads;
    public int LastLights { get; private set; }
    public int LiveDecals => _decalRecs.Count;
    public int Dropped => _batch?.DroppedLastFrame ?? 0;
    public long DroppedTotal => _batch?.DroppedTotal ?? 0;
    public int AdditiveQuads => _batch?.AdditiveLastFrame ?? 0;
    public int AlphaQuads => _batch?.AlphaLastFrame ?? 0;
    // Update cost (ms): sum, max and frames since the last reset.
    public double CostSum, CostMax;
    public int CostFrames;
    public IReadOnlyCollection<string> Missing => _missing;
    readonly Stopwatch _watch = new();

    struct LightRequest { public Vector3 Pos; public Color Colour; public float Energy, Range, Priority; }

    /// <summary>Builds the renderer from the effects library (atlas texture, rect table); <paramref name="casing"/> (or the <paramref name="casingError"/> of reading it) comes from a background read, else it is read here. False, with <see cref="Status"/>, when the atlas cannot be used.</summary>
    public bool Initialize(FxLibrary library, string gameDir = "", Image? atlasImage = null, StaticModel? casing = null, string? casingError = null)
    {
        _library = library;
        try
        {
            var dds = atlasImage is null ? library.Texture(library.Page.AtlasTexture) : null;
            if (dds is null && atlasImage is null) { Status = $"atlas '{library.Page.AtlasTexture}' not in the effects package"; return false; }
            _batch = new FxBatch { Name = "Sprites" };
            AddChild(_batch);
            if (!_batch.Initialize(library.Page, dds, atlasImage, out string error)) { Status = error; return false; }
            for (int i = 0; i < MaxLights; i++)
            {
                _lightNodes[i] = new OmniLight3D { Name = "FxLight" + i, Visible = false, ShadowEnabled = false, OmniAttenuation = 1.2f };
                AddChild(_lightNodes[i]);
            }
            if (gameDir.Length > 0) LoadCasing(gameDir, casing, casingError);
            IsReady = true;
            Status = $"atlas {library.Page.Rects.Count} sprites, {library.SystemNames.Count} systems";
            return true;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            Status = ex.GetType().Name + ": " + ex.Message;
            return false;
        }
    }

    readonly Queue<string> _decalQueue = new();
    /// <summary>Systems whose collision descriptions are played (M41), so that their decals are preloaded.</summary>
    readonly HashSet<string> _collisionSystems = new(StringComparer.Ordinal);

    /// <summary>The decals' DDS bytes read in the background (by texture name); the main thread never reads the package (<see cref="FxLibrary"/>: one inflate pass per read).</summary>
    readonly Dictionary<string, byte[]> _decalBytes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The decal textures a system uses (the background load reads their bytes in one pass).</summary>
    public static IEnumerable<string> DecalNames(IEnumerable<CSystem> systems, IReadOnlySet<string>? collisionSystems = null)
    {
        // Collision descriptions count only for the systems that run them (M41: the jump pack's); the others' (blood droplets, grenade craters) are not read.
        static IEnumerable<CNode> Plain(CNode n) { yield return n; foreach (var c in n.Children) foreach (var d in Plain(c)) yield return d; }
        return systems.SelectMany(s => s.Roots.SelectMany(r => collisionSystems?.Contains(s.Name) == true ? r.AllNodes() : Plain(r))).OfType<CDecal>().Select(d => d.Diffuse).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Adds systems compiled elsewhere (the background load) with their decal textures' DDS bytes, and queues the textures for creation a few per frame.</summary>
    public void Preload(IReadOnlyDictionary<string, CSystem> systems, IReadOnlyDictionary<string, byte[]> decalBytes, IReadOnlySet<string>? collisionSystems = null)
    {
        if (collisionSystems is not null) foreach (var name in collisionSystems) _collisionSystems.Add(name);
        foreach (var (name, bytes) in decalBytes) _decalBytes.TryAdd(name, bytes);
        foreach (var (name, system) in systems)
            if (!_systems.TryGetValue(name, out var known) || known is null)
            {
                _systems[name] = system;
                foreach (var decal in DecalNames([system], _collisionSystems))
                    if (!_decalTextures.ContainsKey(decal) && !_decalQueue.Contains(decal)) _decalQueue.Enqueue(decal);
            }
    }

    /// <summary>
    /// A compiled system by name, from those preloaded (<see cref="Preload"/>); null, with the name noted in <see cref="Missing"/>, when there is none.
    /// Never reads the package: that inflates it up to the entry, seconds on a busy machine, and this runs in the frame loop.
    /// </summary>
    public CSystem? System(string name)
    {
        if (_systems.TryGetValue(name, out var s)) return s;
        _missing.Add(name);
        _systems[name] = null;
        return null;
    }

    /// <summary>
    /// Starts an effect. <paramref name="axes"/>' Y column is the effect's axis. <paramref name="lifetime"/> &gt; 0 overrides the system's own;
    /// <paramref name="delay"/> seconds before it starts; <paramref name="repeat"/> restarts it for ever (ambient map effects, started at a random age).
    /// <paramref name="tint"/> recolours the effect (<see cref="FxEffect.Tint"/>; the Chaos plasma, <see cref="SmContent.PlasmaColour"/>); null: the data's colours.
    /// Returns null when the system is unknown or the player is not ready.
    /// </summary>
    /// <summary>Effect names whose lights reach no further than the given metres (added content registers its scaled-up effects here; empty in Classic). Per player instance (review): it goes with the match's view, so a Classic match after a Musou one starts empty.</summary>
    public readonly Dictionary<string, float> LightCaps = new();
    /// <summary>How much the effects' lights light the volumetric fog (Godot's per-light fog energy; 1 Classic). The Musou map's storm look sets <see cref="MusouLightFogEnergy"/> while it is up: a bright explosion light (energy up to 19) lit the 120 m of haze and tinted the whole view, sky included.</summary>
    public static float LightFogEnergy = 1f;
    public const float MusouLightFogEnergy = 0.1f;

    public FxEffect? Play(string name, Vector3 origin, Basis axes, float scale, Vector3? target = null, Func<(Vector3 Position, Basis Axes)?>? follow = null,
                          float lifetime = 0f, double delay = 0.0, bool repeat = false, int priority = 0, bool ambient = false, Color? tint = null, float smokeRein = 1f, float followFor = float.PositiveInfinity)
    {
        if (!IsReady || System(name) is not { } system) return null;
        if (!float.IsFinite(origin.X + origin.Y + origin.Z) || !float.IsFinite(scale)) return null;
        if (SkipPlays.Length > 0 && Array.IndexOf(SkipPlays, name) >= 0) return null;   // --fx-skip (test aid)
        bool allowed = true;
        ExtrasEffectAllowed(name, ambient, ref allowed);   // EXTRAS-HOOK: the low-poly look's effect allow-list (lowpoly-mode-1213; client/Extras/LowPoly)
        if (!allowed) return null;
        DumpTree(name, system);
        if (LogPlays) GD.Print($"FXPLAY {name} scale {scale:F2} priority {priority} at ({origin.X:F1}, {origin.Y:F1}, {origin.Z:F1}) dist {origin.DistanceTo(_camPos):F1}");
        int ambientCount = _ambientCount, cap = MaxEffects;
        ExtrasFxCap(ref cap);   // EXTRAS-HOOK: Musou Mode's GPU sprays raise the cap (musou/gpu-particles)
        if (ambient ? ambientCount >= MaxAmbient : _effects.Count - ambientCount >= cap)
        {
            if (ambient) { Culled++; return null; }
            // Drop the lowest priority at or below the new one's, the farthest from the camera of that priority, then the oldest (fix/fx-hud-leaks, polish item 27: "lower or older" dropped an older 0 before a younger -1;
            // fx-cap-priority, owner 2026-11-15: the farthest first, and a new effect that is itself the farthest of its priority is the one refused).
            _victimEye = _camPos;
            int victim = FxEviction.Victim(_effects, priority, origin.DistanceTo(_camPos), _readVictim ??= e => (e.Ambient, e.Priority, e.Origin.DistanceTo(_victimEye), e.Age));
            if (victim < 0) { Culled++; Refused[FxEviction.Slot(priority)]++; return null; }
            Evicted[FxEviction.Slot(_effects[victim].Priority)]++;
            Release(_effects[victim]); _effects.RemoveAt(victim); Culled++;
        }
        var e = new FxEffect
        {
            System = system, Origin = origin, Axes = axes, Scale = scale, Target = target, Follow = follow, Age = -delay, Repeat = repeat, Priority = priority,
            Seed = _nextSeed++ * 2654435761u, Name = name, Ambient = ambient, SoftEdges = !OldPlasmaEdges && PlasmaSoftEdges.Applies(name), CannonLook = !OldPlasmaEdges && PlasmaSoftEdges.CannonLook(name), Tint = tint, SmokeRein = smokeRein, FollowFor = followFor,
            Life = lifetime > 0f ? lifetime : system.Lifetime is { } l ? l + 0.05 : repeat ? 8.0 : 3.0,
        };
        if (repeat && system.Lifetime is { } rl && rl > 0.01f) e.Life = double.PositiveInfinity;
        if (repeat) e.Life = double.PositiveInfinity;
        if (LightCaps.Count > 0 && LightCaps.TryGetValue(name, out var lightCap)) e.LightCap = lightCap;
        if (system.HasStreamer) e.History = new FxHistory<(double, Vector3)> { ShiftOnRemove = OldEval };
        _effects.Add(e);
        if (ambient) _ambientCount++;
        Spawned++;
        return e;
    }

    public void Clear()
    {
        foreach (var e in _effects) Release(e);
        _effects.Clear();
        _ambientCount = 0;
        ClearDecals();
    }

    /// <summary>Advances every effect by <paramref name="dt"/> and draws them for <paramref name="camera"/>.</summary>
    public void Update(double dt, Camera3D camera)
    {
        if (!IsReady || _batch is null) return;
        _watch.Restart();
        for (int i = 0; i < 2 && _decalQueue.Count > 0; i++) DecalTexture(_decalQueue.Dequeue());
        _camera = camera;
        _camPos = camera.GlobalPosition;
        _camBasis = camera.GlobalBasis;
        _frustum = CullOffScreen ? camera.GetFrustum() : null;
        _batch.Begin(_camPos);
        ExtrasFxBegin(dt);   // EXTRAS-HOOK: Musou Mode's GPU sprays advance their clock (musou/gpu-particles)
        _lights.Clear();
        _frameQuads = 0;
        _gpuDrewThisFrame = false;
        BeginMeshes();
        for (int i = _effects.Count - 1; i >= 0; i--)
        {
            var e = _effects[i];
            e.Age += dt;
            if (e.Age > e.Life) { Release(e); if (e.Ambient) _ambientCount--; _effects.RemoveAt(i); continue; }
            if (e.Follow is not null && e.Age >= e.FollowFor) e.Follow = null;   // feel/scope-lascannon: a shot's effect follows its marker for a moment only, then stays where it is
            if (e.Follow is { } follow)
            {
                if (follow() is { } place) { e.Origin = place.Position; e.Axes = place.Axes; }
                else { e.Follow = null; if (e.StopOnLost) e.Life = Math.Min(e.Life, e.Age + 0.9); }
            }
            if (e.Age < 0.0) continue;
            if (e.History is { } h)
            {
                h.Add((e.Age, e.Origin));
                while (h.Count > 3 && e.Age - h[0].T > 4.0) h.RemoveFirst();   // perf-fx-sound E3: a ring (FxHistory); --old-fx-eval moves the rest down as the list did
            }
            DrawEffect(e);
        }
        if (FxBatch.VerifyEvery > 0 && _verifyFrame++ % FxBatch.VerifyEvery == 0)   // perf-fx-sound E3: --fx-verify N
        {
            VerifyEval();
            if (Stopwatch.GetTimestamp() >= _verifyPrintAt) { _verifyPrintAt = Stopwatch.GetTimestamp() + 10 * Stopwatch.Frequency; GD.Print(VerifyEvalLine()); }
        }
        DebugDraw?.Invoke(_batch);
        _batch.End();
        ExtrasFxEnd();   // EXTRAS-HOOK: Musou Mode's GPU sprays upload what changed (musou/gpu-particles)
        QuadSum += _batch.AdditiveLastFrame + _batch.AlphaLastFrame; AlphaQuadSum += _batch.AlphaLastFrame;
        QuadMax = Math.Max(QuadMax, _batch.AdditiveLastFrame + _batch.AlphaLastFrame);
        FlushMeshes();
        ApplyLights();
        // Decals live on their own once placed (M38): age, fade and retire them.
        FadeDecals(dt);
        _watch.Stop();
        double ms = _watch.Elapsed.TotalMilliseconds;
        CostSum += ms; CostMax = Math.Max(CostMax, ms); CostFrames++;
    }

    void Release(FxEffect e)
    {
        e.PlacedDecals = null;   // M38: its decals stay (they have their own clocks)
        e.Dead = true;           // M40-T13: owners of long-lived effects (the eye glow) see an evicted or cleared effect
        ExtrasFxRelease(e);      // EXTRAS-HOOK: Musou Mode's GPU sprays free the effect's records (musou/gpu-particles)
    }

    // musou/gpu-particles (Musou Mode, added content): hooks of the GPU spray path (client/Extras/Musou/FxPlayer.MusouGpu.cs); without it they compile away and
    // every effect plays on the CPU path as before.
    /// <summary>The live-effect cap for a new effect (<c>MaxEffects</c>, or the GPU path's own).</summary>
    partial void ExtrasFxCap(ref int cap);
    /// <summary>A frame starts (after the batch's Begin): the GPU clock advances by <paramref name="dt"/>.</summary>
    partial void ExtrasFxBegin(double dt);
    /// <summary>A frame ends (after the batch's End): the GPU path hides the sprays not drawn this frame and uploads what changed.</summary>
    partial void ExtrasFxEnd();
    /// <summary>An effect is gone (dead, evicted or cleared): the GPU path frees its records.</summary>
    partial void ExtrasFxRelease(FxEffect e);
    /// <summary>
    /// A spray is drawn: <paramref name="gpu"/> 1 when the GPU path draws its ring children (the CPU draws the rest), 2 when it draws all of it (nothing left for
    /// the CPU), 0 (unchanged) when the CPU draws it all.
    /// </summary>
    partial void ExtrasSpray(FxEffect e, CSpray n, in Ctx c, double age, int depth, uint seed, ref int gpu);
    /// <summary>The GPU path's counts for the effects log line (empty without it).</summary>
    partial void ExtrasFxStats(ref string text);

    // lowpoly-mode-1213 (added content, client/Extras/LowPoly/FxPlayer.LowPoly.cs): the low-poly look's effect rules; without it every effect, decal and light plays as before.
    /// <summary>Whether an effect plays (<paramref name="allowed"/> starts true; <paramref name="ambient"/>: a map's looping decoration).</summary>
    partial void ExtrasEffectAllowed(string name, bool ambient, ref bool allowed);
    /// <summary>Whether an effect's data decal is laid (<paramref name="additive"/>: a glow decal; <paramref name="allowed"/> starts true).</summary>
    partial void ExtrasDecalAllowed(bool additive, ref bool allowed);
    /// <summary>How many of the pooled effect lights shine this frame (<paramref name="count"/>: the number wanted).</summary>
    partial void ExtrasFxLights(ref int count);

    /// <summary>musou/gpu-particles: the GPU spray path's counts for the log ("" when it is off).</summary>
    public string ExtraStats { get { string text = ""; ExtrasFxStats(ref text); return text; } }   // EXTRAS-HOOK

    // ------------------------------------------------------------------------------------------------ evaluation

    readonly struct Ctx(Vector3 pos, Basis b, float s, uint seed)
    {
        public readonly Vector3 Pos = pos;
        public readonly Basis B = b;
        public readonly float S = s;
        public readonly uint Seed = seed;
        // Particle motion (for streamers following their particle): start, direction, speed, drag, gravity, age.
        public readonly bool InParticle;
        public readonly Vector3 P0, Dir;
        public readonly float Speed, Drag, Gravity, Tau;
        /// <summary>hit-sparks-flashes: the effect's reach cap (m) and origin; 0: none.</summary>
        public readonly float Cap;
        public readonly Vector3 CapOrigin;

        public Ctx(Vector3 pos, Basis b, float s, uint seed, Vector3 p0, Vector3 dir, float speed, float drag, float gravity, float tau, float cap = 0f, Vector3 capOrigin = default) : this(pos, b, s, seed)
        {
            InParticle = true; P0 = p0; Dir = dir; Speed = speed; Drag = drag; Gravity = gravity; Tau = tau; Cap = cap; CapOrigin = capOrigin;
        }

        public Ctx With(Vector3 pos, Basis b, float s, uint seed) => InParticle
            ? new Ctx(pos, b, s, seed, P0, Dir, Speed, Drag, Gravity, Tau, Cap, CapOrigin)
            : new Ctx(pos, b, s, seed);
    }

    static Vector3 ParticlePos(in Ctx c, float tau)
    {
        float d = c.Drag;
        float disp = d > 1e-4f ? c.Speed * (1f - MathF.Exp(-d * tau)) / d : c.Speed * tau;
        var p = c.P0 + c.Dir * disp + new Vector3(0f, -Drop(c.Gravity, d, tau), 0f);
        return c.Cap > 0f ? LimitToReach(p, c.CapOrigin, c.Cap) : p;
    }

    /// <summary>The place a particle that would be at <paramref name="p"/> is drawn at under a reach cap: along the same line from the origin, never farther than the cap.</summary>
    internal static Vector3 LimitToReach(Vector3 p, Vector3 origin, float cap)
    {
        var off = p - origin;
        float r = off.Length();
        return r <= 1e-6f ? p : origin + off * (SmClient.ImpactRules.HitFxScaleRules.LimitReach(r, cap) / r);
    }

    /// <summary>How far a particle with gravity <paramref name="g"/> and drag <paramref name="d"/> has fallen after <paramref name="tau"/> seconds.</summary>
    static float Drop(float g, float d, float tau) =>
        d > 1e-4f ? g * (tau / d - (1f - MathF.Exp(-d * tau)) / (d * d)) : 0.5f * g * tau * tau;

    static uint Mix(uint a, int b) { unchecked { return (a ^ ((uint)b * 2654435761u)) * 16777619u + 0x9e3779b9u; } }

    /// <summary>A repeatable pseudo-random number in [0, 1) for a seed and a slot.</summary>
    static float R(uint seed, int k)
    {
        unchecked
        {
            uint h = seed * 747796405u + (uint)k * 2891336453u + 1u;
            h ^= h >> 16; h *= 0x7feb352du; h ^= h >> 15; h *= 0x846ca68bu; h ^= h >> 16;
            return (h & 0xFFFFFF) / 16777216f;
        }
    }

    /// <summary>1 ± (epsilon / 2), never below a quarter: the reading of the files' Epsilon fields.</summary>
    static float Jitter(float epsilon, uint seed, int k) => epsilon == 0f ? 1f : MathF.Max(0.25f, 1f + epsilon * (R(seed, k) - 0.5f));

    static Basis RotXYZ(float ax, float ay, float az) =>
        new Basis(Vector3.Back, az) * new Basis(Vector3.Up, ay) * new Basis(Vector3.Right, ax);

    static Basis FromY(Vector3 y, float roll)
    {
        y = y.LengthSquared() < 1e-10f ? Vector3.Up : y.Normalized();
        var r = MathF.Abs(y.Y) > 0.99f ? Vector3.Right : Vector3.Up;
        var x = r.Cross(y).Normalized();
        var z = x.Cross(y);
        return new Basis(y, roll) * new Basis(x, y, z);
    }

    static float At(FxCurve c, float t, float fallback) => _oldEvalNow ? (c.IsEmpty ? fallback : c.Evaluate(t)) : FxEval.At(c, t, fallback);
    /// <summary>perf-fx-sound E3: a curve's value (span read unless the old path draws).</summary>
    static float Ev(FxCurve c, float t) => _oldEvalNow ? c.Evaluate(t) : FxEval.Evaluate(c, t);
    static System.Numerics.Vector4 Ev(FxColourCurve c, float t) => _oldEvalNow ? c.Evaluate(t) : FxEval.Evaluate(c, t);

    // ---- perf-fx-sound E3 (2026-11-30, identical output): per-spawn constants, span curve reads, a ring for the streamer history and a carried search through it ----

    /// <summary>
    /// <c>--old-fx-eval</c>: the effects are evaluated as before (every spray particle reads nine curves and two cosines at its spawn's time fraction each frame, the curves through their
    /// key lists, the streamer history drops its oldest sample by moving the rest and each ribbon point searches it from the newest end).
    /// </summary>
    public static bool OldEval { get; } = Array.IndexOf(OS.GetCmdlineUserArgs(), "--old-fx-eval") >= 0;

    /// <summary>
    /// perf-fx-sound churn (2026-11-30, identical output) <c>--old-fx-frame</c>: the small per-frame allocations and engine calls of the effects as before: the glow decals' parameter names as
    /// strings, the casings' <c>Visible</c> set and read every frame, a closure per distance trail, and a new set and list each frame in the jump-pack, eye-glow and pickup passes.
    /// </summary>
    public static bool OldFrame { get; } = Array.IndexOf(OS.GetCmdlineUserArgs(), "--old-fx-frame") >= 0;
    /// <summary>The path the current pass draws with: <see cref="OldEval"/> for the frame's own pass, the other one for the <c>--fx-verify</c> pass.</summary>
    static bool _oldEvalNow = OldEval;
    /// <summary>True while the <c>--fx-verify</c> pass draws into its scratch batch: no lights, decals or casings are placed and no counters move.</summary>
    bool _verifyPass, _gpuDrewThisFrame;
    FxBatch? _verifyBatch;
    int _verifyFrame;
    long _verifyFrames, _verifyQuads, _verifyMismatches, _verifyPrintAt, _verifyGpuSkips;
    readonly List<int> _verifyCounts = new();
    /// <summary>perf-fx-sound E3 verify: frames checked, quads compared and frames whose quads (or quad counts) differed between the two evaluation paths.</summary>
    public string VerifyEvalLine() => $"FX-VERIFY eval: frames {_verifyFrames} quads {_verifyQuads} mismatches {_verifyMismatches} (frame's path {(OldEval ? "old" : "new")}, checked against the {(OldEval ? "new" : "old")}); GPU-spray frames skipped {_verifyGpuSkips}";

    /// <summary>
    /// perf-fx-sound E3 verify (<c>--fx-verify N</c>): draws the frame's effects again with the other evaluation path into a scratch batch and compares every quad bit for bit with the frame's
    /// own (same order, same counts); lights, decals and casings are left out of the second pass and every counter it touches is put back.
    /// </summary>
    void VerifyEval()
    {
        if (_batch is null) return;
        if (_gpuDrewThisFrame) { _verifyGpuSkips++; return; }   // the GPU sprays (Musou Mode, --fx-gpu) keep state per draw: a frame they drew in is not checked (Fable review M2: counted in the line)
        if (_verifyBatch is null)
        {
            _verifyBatch = new FxBatch { Name = "VerifySprites" };
            _verifyBatch.InitScratch(_batch);
            AddChild(_verifyBatch);
        }
        var real = _batch;
        int frameQuads = _frameQuads;
        long skips = OffScreenSkips;
        _verifyCounts.Clear();
        for (int i = _effects.Count - 1; i >= 0; i--) _verifyCounts.Add(_effects[i].QuadsThisFrame);
        _batch = _verifyBatch;
        _verifyBatch.Begin(_camPos);
        _verifyPass = true;
        _oldEvalNow = !OldEval;
        int counts = 0;
        try
        {
            _frameQuads = 0;
            for (int i = _effects.Count - 1; i >= 0; i--)
            {
                var e = _effects[i];
                if (e.Age < 0.0) continue;
                DrawEffect(e);
            }
            int k = 0;
            for (int i = _effects.Count - 1; i >= 0; i--, k++)
                if (_effects[i].Age >= 0.0 && _effects[i].QuadsThisFrame != _verifyCounts[k]) counts++;
            if (_frameQuads != frameQuads) counts++;
        }
        finally
        {
            _oldEvalNow = OldEval;
            _verifyPass = false;
            _batch = real;
            _frameQuads = frameQuads;
            OffScreenSkips = skips;
            int k = 0;
            for (int i = _effects.Count - 1; i >= 0; i--, k++) _effects[i].QuadsThisFrame = _verifyCounts[k];
        }
        int diff = real.CompareQuads(_verifyBatch, out int compared);
        _verifyFrames++; _verifyQuads += compared;
        if (diff + counts > 0)
        {
            _verifyMismatches++;
            if (_verifyMismatches <= 10) GD.Print($"FX-VERIFY eval mismatch: {diff} quads differ of {compared}, {counts} quad counts differ ({_effects.Count} effects)");
        }
    }

    public override void _ExitTree()
    {
        if (FxBatch.VerifyEvery > 0) GD.Print(VerifyEvalLine() + " (end)");
    }

    /// <summary>M40-T13: <paramref name="tint"/>'s hue at the colour's brightest channel (alpha kept); the colour itself without a tint.</summary>
    static Color Recolour(Color c, Color? tint) => tint is { } t ? new Color(t.R * Math.Max(c.R, Math.Max(c.G, c.B)), t.G * Math.Max(c.R, Math.Max(c.G, c.B)), t.B * Math.Max(c.R, Math.Max(c.G, c.B)), c.A) : c;

    /// <summary>fx/jumppack-jets: <see cref="Recolour"/> then the effect's <see cref="FxEffect.Opacity"/> on every channel (additive and blended sprites both fade).</summary>
    static Color Shade(Color c, FxEffect e, bool light = false)
    {
        var r = Recolour(c, e.Tint);
        if (e.GammaColours) r = new Color(r.SrgbToLinear().R, r.SrgbToLinear().G, r.SrgbToLinear().B, r.A);
        float o = Math.Clamp(e.Opacity, 0f, 1f);
        if (o >= 1f) return r;
        if (e.OpacityOnce) { var (sr, sg, sb, sa) = ImpactRules.PowerFlashRules.ShadeOnce((r.R, r.G, r.B, r.A), o, light); return new Color(sr, sg, sb, sa); }
        return new Color(r.R * o, r.G * o, r.B * o, r.A * o);
    }

    static Color Tint(FxColourCurve c, float t, float alphaScale = 1f)
    {
        var v = Ev(c, t);
        return new Color(v.X, v.Y, v.Z, v.W * alphaScale);
    }

    /// <summary>Whether a leaf element shows at <paramref name="age"/>; its time fraction and duration.</summary>
    static bool LeafTime(CNode n, double age, uint seed, out float t, out float dur)
    {
        dur = n.Duration + n.Epsilon * (R(seed, 7) - 0.5f);
        if (n.Looping)
        {
            if (dur <= 0.001f) { t = 0f; return age >= 0; }
            t = (float)((age % dur) / dur);
            return age >= 0;
        }
        dur = MathF.Max(dur, 0.001f);
        t = (float)Math.Min(1.0, Math.Max(0.0, age) / dur);
        return age >= 0 && age <= Math.Max(dur, MinShow);
    }

    /// <summary>
    /// musou/perf-pass (ours; a trial, off): an effect wholly outside the view is not evaluated that frame (its age runs on, so it is where it should be when the view turns back). Kept whatever the view: one within
    /// <see cref="CullNear"/> m, a beam (it spans to its target), and one whose sprays touch the ground (their decals are placed while they are evaluated). Measured in a 200 v 200 battle (<c>--perf-ab fxcull</c>):
    /// about 600 effects a second skipped, but no frame-time gain beyond the noise, so it stays off; <c>--fx-cull</c> (test aid) turns it on.
    /// </summary>
    public static bool CullOffScreen { get; set; } = Array.IndexOf(OS.GetCmdlineUserArgs(), "--fx-cull") >= 0;
    /// <summary>The distance within which an effect is always evaluated, and an effect's reach round its origin per unit of scale (m, ours: generous, so nothing at a view's edge is cut).</summary>
    public const float CullNear = 8f, CullReach = 12f;
    Godot.Collections.Array<Plane>? _frustum;
    readonly Dictionary<CSystem, bool> _grounded = new(ReferenceEqualityComparer.Instance);
    /// <summary>Effects left out as off-screen, summed over frames (the log's).</summary>
    public long OffScreenSkips { get; private set; }

    bool OffScreen(FxEffect e, float dist)
    {
        if (_frustum is not { } planes || dist <= CullNear || e.Target is not null || e.Collisions) return false;
        if (!_grounded.TryGetValue(e.System, out bool grounded)) _grounded[e.System] = grounded = e.System.Roots.Any(HoldsDropper);
        if (grounded) return false;
        float reach = CullReach * MathF.Max(1f, e.Scale);
        foreach (var p in planes) if (p.DistanceTo(e.Origin) > reach) return true;
        return false;
    }

    void DrawEffect(FxEffect e)
    {
        if (e.Hidden || e.Opacity <= 0.002f) return;
        float dist = _camPos.DistanceTo(e.Origin);
        // Distance culling (map ambience much farther than a hit spark).
        if (dist > (e.Ambient ? 100f : 220f)) return;
        if (OffScreen(e, dist)) { e.QuadsThisFrame = 0; OffScreenSkips++; return; }
        double age = e.Age;
        if (e.Repeat && e.System.Lifetime is { } l && l > 0.05f && !e.System.HasStreamer) age %= l + 0.05;
        var root = new Ctx(e.Origin, e.Axes, e.Scale, e.Seed);
        int before = _frameQuads;
        if (_batch is not null) { _batch.SoftGround = e.SoftGround; _batch.SoftEdge = e.SoftEdges; _batch.SoftCannon = e.CannonLook; }
        foreach (var node in e.System.Roots)
        {
            if (e.GroundOnly && !HoldsDropper(node)) continue;
            DrawNode(e, node, root, age, 0, Mix(e.Seed, 1));
        }
        if (_batch is not null) { _batch.SoftGround = false; _batch.SoftEdge = false; _batch.SoftCannon = false; }
        e.QuadsThisFrame = _frameQuads - before;
    }

    readonly Dictionary<CNode, bool> _holdsSmoke = new();

    /// <summary>A smoke element: a sprite whose material is a smoke cloud or a smoke trail (<c>lingering_smoke_cloud_*</c>, <c>alpha_trail_*</c>, <c>*smoke*</c>); what <see cref="FxEffect.SmokeRein"/> narrows.</summary>
    static bool IsSmoke(CSprite s) => s.Material.Name.Contains("smoke", StringComparison.OrdinalIgnoreCase) || s.Material.Name.StartsWith("alpha_trail", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a node or one of its descendants is a smoke element (cached).</summary>
    bool HoldsSmoke(CNode n)
    {
        if (_holdsSmoke.TryGetValue(n, out bool known)) return known;
        bool found = n is CSprite s && IsSmoke(s) || n.Children.Any(HoldsSmoke);
        return _holdsSmoke[n] = found;
    }

    readonly Dictionary<CNode, bool> _holdsDropper = new();
    readonly Dictionary<CNode, bool> _holdsAlpha = new();

    /// <summary>gore-original: whether a node or one under it (collision content included) is an alpha-blended sprite (cached): a spray of blood, not of flashes.</summary>
    bool HoldsAlpha(CNode n)
    {
        if (_holdsAlpha.TryGetValue(n, out bool known)) return known;
        bool found = n is CSprite { Additive: false, Distortion: false } || n.Children.Any(HoldsAlpha) || n.OnCollision.Any(HoldsAlpha);
        return _holdsAlpha[n] = found;
    }

    /// <summary>Whether a node or one of its children (not its collision content) is a dropper spray (cached).</summary>
    bool HoldsDropper(CNode n)
    {
        if (_holdsDropper.TryGetValue(n, out bool known)) return known;
        bool found = n is CSpray { Collides: true } || n.Children.Any(HoldsDropper);
        return _holdsDropper[n] = found;
    }

    void DrawNode(FxEffect e, CNode n, in Ctx c, double age, int depth, uint seed)
    {
        if (e.FlashOnly && n.Name is not ("quick flash" or "JET" or "")) return;
        if (e.BrightFlash && n is CSprite bright && (!e.BrightSprites || !SmContent.BrightFlash.Keeps(bright.Additive, bright.Distortion, bright.Name))) return;   // musou/autocannon-flash
        if (e.NoGrit && n is CSprite { Additive: false } grit && SmContent.BrightFlash.IsGrit(grit.Material.Name)) return;   // fx-cap-priority
        if (e.NoMist && n is CSprite mist && SmContent.BrightFlash.IsMistSprite(mist.Additive, mist.Material.Name)) return;   // fx/bolt-smoke
        if (n.Hide || depth > MaxDepth || age < 0.0) return;
        if (FxEffect.DebugSkip is { } skip && skip.Contains(n.Name)) return;   // plasma-cannon-shots test aid (effects view --fx-skip): leave named elements out
        // fx/no-smoke: smoke, dust, mist and haze are not drawn (the owner's change). A smoke sprite is not drawn; its collision content (a dropper collider's decal or debris) is
        // played by DrawSpray's collision path, not from here, so its parents are skipped whole only when that content is smoke too (SmokeOnly).
        if (!ShowSmoke && !e.KeepSmoke && (n.SmokeOnly || n.Smoke)) return;
        if (DecalsOnly && n is not (CCombo or CSpray or CDecal)) return;   // test aid
        switch (n)
        {
            case CCombo combo: DrawCombo(e, combo, c, age, depth, seed); break;
            case CSpray spray: DrawSpray(e, spray, c, age, depth, seed); break;
            case CRing ring: DrawRing(e, ring, c, age, seed); break;
            case CBeam beam: DrawBeam(e, beam, c, age, seed); break;
            case CStreamer streamer: DrawStreamer(e, streamer, c, age, seed); break;
            case CLight light: if (!_verifyPass) DrawLight(e, light, c, age, seed); break;   // perf-fx-sound E3: the verify pass draws quads only
            case CDecal decal: if (!e.NoDecals && !_verifyPass) DrawDecal(e, decal, c, age, seed); break;
            case CMesh mesh: if (!_verifyPass) DrawMesh(e, mesh, c, age, seed); break;
        }
    }

    void DrawCombo(FxEffect e, CCombo n, in Ctx c, double age, int depth, uint seed)
    {
        float dur = MathF.Max(n.Duration, 0.001f);
        float t = n.Looping ? (float)((age % dur) / dur) : (float)Math.Min(1.0, age / dur);
        float scale = c.S * At(n.Scale, t, 1f);
        var off = new Vector3(At(n.OffX, t, 0f), At(n.OffY, t, 0f), At(n.OffZ, t, 0f)) * c.S;
        float D = MathF.PI / 180f;
        float ax = n.UseStart.X ? n.StartAngle.X * D : R(seed, 1) * MathF.Tau;
        float ay = n.UseStart.Y ? n.StartAngle.Y * D : R(seed, 2) * MathF.Tau;
        float az = n.UseStart.Z ? n.StartAngle.Z * D : R(seed, 3) * MathF.Tau;
        var basis = c.B * RotXYZ(ax, ay, az);
        var cc = c.With(c.Pos + c.B * off, basis, scale, seed);
        if (n.OneAtRandom && n.Children.Length > 0)
        {
            int pick = Math.Min(n.Children.Length - 1, (int)(R(seed, 4) * n.Children.Length));
            if (depth + 1 == _gpuLeafDepth && GpuLeaf(n.Children[pick])) return;   // musou/gpu-particles
            DrawNode(e, n.Children[pick], cc, age, depth + 1, Mix(seed, pick + 11));
            return;
        }
        for (int i = 0; i < n.Children.Length; i++)
            if (depth + 1 != _gpuLeafDepth || !GpuLeaf(n.Children[i])) DrawNode(e, n.Children[i], cc, age, depth + 1, Mix(seed, i + 11));   // musou/gpu-particles: the GPU's leaves left out
    }

    void DrawSpray(FxEffect e, CSpray n, in Ctx c, double age, int depth, uint seed)
    {
        if (n.Spawns.Length == 0 || n.Children.Length == 0) return;
        int gpu = 0;
        ExtrasSpray(e, n, c, age, depth, seed, ref gpu);   // EXTRAS-HOOK: Musou Mode's GPU sprays draw the ring and streamer particles (musou/gpu-particles)
        if (gpu != 0) _gpuDrewThisFrame = true;   // perf-fx-sound E3: no --fx-verify pass this frame
        if (gpu == 2) return;
        // musou/gpu-particles: while this spray's particles are drawn, the rings and streamers the GPU drew (its children, and the children of a combo child) are left out here.
        int savedLeafSkip = _gpuLeafDepth;
        _gpuLeafDepth = gpu != 0 ? depth + 2 : -1;
        if (e.PointColumn && n.Looping && n.Duration <= 0.001f && Array.TrueForAll(n.Children, k => k is CBeam))
        {
            // classic-ui-1210 M5: a point effect's light shaft, steady and upright (FxEffect.PointColumn). Re-review R3: only the beams of this looping spray take the column reading (the
            // one-shot "godray startup" beams of mp_defend / mp_captured are read as before); R-N3: through DrawNode, so the children's own guards (hidden, --fx-skip, smoke, decals-only) hold.
            _columnLeaf = true;
            try { for (int k = 0; k < n.Children.Length; k++) DrawNode(e, n.Children[k], c, 0.0, depth + 1, Mix(seed, k + 5)); }
            finally { _columnLeaf = false; _gpuLeafDepth = savedLeafSkip; }
            return;
        }
        try { DrawSprayParticles(e, n, c, age, depth, seed, gpu); }
        finally { _gpuLeafDepth = savedLeafSkip; }
    }

    /// <summary>classic-ui-1210 M5: while a point effect's looping duration-0 spray draws its beams as the light shaft (<see cref="FxEffect.PointColumn"/>).</summary>
    bool _columnLeaf;

    /// <summary>musou/gpu-particles: the depth at which a combo's ring and streamer children are drawn by the GPU sprays (-1: none; set by <see cref="DrawSpray"/>).</summary>
    int _gpuLeafDepth = -1;

    /// <summary>Whether a node at <paramref name="depth"/> (a spray particle's leaf, or a combo's leaf under one) is drawn by the GPU sprays instead.</summary>
    static bool GpuLeaf(CNode n) => n is CRing or CStreamer;

    void DrawSprayParticles(FxEffect e, CSpray n, in Ctx c, double age, int depth, uint seed, int gpu)
    {
        float duration = MathF.Max(n.Duration, 0.001f);
        float life = MathF.Max(n.ChildLife, 0.02f);
        bool pre = !_oldEvalNow && ReferenceEquals(n.PreSpawns, n.Spawns) && n.Pre.Length == n.Spawns.Length && n.PreDuration == duration;   // perf-fx-sound E3
        int cycleMin = 0, cycleMax = 0;
        if (n.Looping)
        {
            cycleMax = (int)Math.Floor(age / duration);
            cycleMin = Math.Max(0, (int)Math.Floor((age - life) / duration));
            if (cycleMax - cycleMin > 6) cycleMin = cycleMax - 6;
        }
        for (int cycle = cycleMin; cycle <= cycleMax; cycle++)
        {
            // gore-original: Musou's blood draws more of each blood spray's particles (Amount; 1 everywhere else).
            bool more = e.Amount > 1f && HoldsAlpha(n);
            bool thin = e.DustShare < 1f && HoldsAlpha(n);   // musou/autocannon-dust
            for (int i = 0; i < n.Spawns.Length; i++)
            for (int copy = 0, copies = more ? SmContent.FxAmount.Copies(e.Amount, R(Mix(seed, cycle * 97 + i), 77)) : 1; copy < copies; copy++)
            {
                bool dropDust = thin && !SmContent.FxAmount.Kept(e.DustShare, R(Mix(seed, cycle * 97 + i), 91));   // musou/autocannon-dust: only the particle's alpha (dust) sprites go; its additive flash and fire stay
                double spawn = cycle * (double)duration + n.Spawns[i];
                float tau = (float)(age - spawn);
                if (tau < 0f || tau > life) continue;
                uint ps = Mix(Mix(seed, cycle * 97 + i), 31);
                if (copy > 0) ps = Mix(ps, 1000 + copy);
                float te = Math.Clamp(n.Spawns[i] / duration, 0f, 1f);
                // perf-fx-sound E3: the spawn's values planned once (CSystem.PlanConstants, the same expressions); the old path evaluates them here per particle.
                SpawnConstants k0 = pre ? n.Pre[i] : default;
                // Direction: uniform over the cone between the inner and the outer deviation about the local +Y axis.
                float devMax = pre ? k0.DevMax : Math.Clamp(At(n.Deviation, te, 0f), 0f, MathF.PI), devMin = pre ? k0.DevMin : Math.Clamp(At(n.Inner, te, 0f), 0f, devMax);
                float cosT = pre ? Mathf.Lerp(k0.CosMin, k0.CosMax, R(ps, 1)) : Mathf.Lerp(MathF.Cos(devMin), MathF.Cos(devMax), R(ps, 1));
                float sinT = MathF.Sqrt(MathF.Max(0f, 1f - cosT * cosT)), phi = R(ps, 2) * MathF.Tau;
                var local = new Vector3(sinT * MathF.Cos(phi), cosT, sinT * MathF.Sin(phi));
                var dir = (c.B * local).Normalized();
                // feel/muzzle-smoke (owner's change, NetworkView.Smoke.cs): a gun's smoke puffs keep their forward speed and lose part of their sideways speed.
                var moveDir = e.SmokeRein < 1f && HoldsSmoke(n) ? c.B * new Vector3(local.X * e.SmokeRein, local.Y, local.Z * e.SmokeRein) : dir;
                float speed = (pre ? k0.Speed : At(n.Speed, te, 0f)) * (n.ScaleSpeed ? c.S : 1f);
                var spawnOff = (pre ? new Vector3(k0.OffX, k0.OffY, k0.OffZ) : new Vector3(At(n.OffX, te, 0f), At(n.OffY, te, 0f), At(n.OffZ, te, 0f))) * c.S;
                if (!n.FromPoint)
                    spawnOff += new Vector3(R(ps, 3) - 0.5f, R(ps, 4) - 0.5f, R(ps, 5) - 0.5f) * (pre ? new Vector3(k0.VolX, k0.VolY, k0.VolZ) : new Vector3(At(n.VolX, te, 0f), At(n.VolY, te, 0f), At(n.VolZ, te, 0f))) * c.S;
                if (e.SprayLeash > 0f && spawnOff.Length() > e.SprayLeash) spawnOff = spawnOff.Normalized() * e.SprayLeash;   // plasma-soft-visuals
                var origin = c.Pos + c.B * spawnOff;
                if (e.Collisions && n.Collides)
                {
                    // M41: the dropper lands where it starts (the effect sits on the ground): its collision descriptions play in the surface's frame (+Y = the normal),
                    // and the collider itself (a sprite of the dropper's own) is not drawn.
                    var landed = new Ctx(origin, c.B, c.S, ps);
                    for (int k = 0; k < n.Children.Length; k++)
                    {
                        var child = n.Children[k];
                        if (child.OnCollision.Length == 0) { DrawNode(e, child, landed, tau, depth + 1, Mix(ps, k + 5)); continue; }
                        for (int h = 0; h < child.OnCollision.Length; h++) DrawNode(e, child.OnCollision[h], landed, tau, depth + 1, Mix(ps, k * 16 + h + 41));
                    }
                    continue;
                }
                float g = n.Gravity;
                var pc = new Ctx(origin, FromY(dir, R(ps, 6) * MathF.Tau), c.S, ps, origin, moveDir, speed, n.Drag, g, tau, e.ReachCap, e.Origin);
                var pos = ParticlePos(pc, tau);
                float scale = c.S * At(n.ParticleScale, Math.Clamp(tau / life, 0f, 1f), 1f);
                var kid = new Ctx(pos, pc.B, scale, ps, origin, moveDir, speed, n.Drag, g, tau, e.ReachCap, e.Origin);
                for (int k = 0; k < n.Children.Length; k++)
                    if ((gpu == 0 || !GpuLeaf(n.Children[k])) && !(dropDust && HoldsAlpha(n.Children[k]))) DrawNode(e, n.Children[k], kid, tau, depth + 1, Mix(ps, k + 5));
            }
        }
    }

    Color Final(CSprite s, float t, uint seed, float alphaScale = 1f)
    {
        var col = s.Colour.IsEmpty ? Colors.White : Tint(s.Colour, t, alphaScale);
        return col;
    }

    int CellFor(CSprite s, float t, uint seed)
    {
        int cells = s.Cells;
        if (cells <= 1) return 0;
        if (s.Material.RandomTile) return Math.Min(cells - 1, (int)(R(seed, 9) * cells));
        float rate = At(s.Anim, t, 1f);
        return Math.Clamp((int)(t * rate * cells), 0, cells - 1);
    }

    void DrawRing(FxEffect e, CRing n, in Ctx c, double age, uint seed)
    {
        if (n.Distortion || _batch is null || !_batch.HasRoom) return;
        if (!LeafTime(n, age, seed, out float t, out float dur)) return;
        float radius = At(n.Radius, t, 0.1f) * c.S * Jitter(n.EpsRadius, seed, 8);
        if (e.CannonLook && PlasmaSoftEdges.ChargedBall(e.Name, n.Name)) radius *= PlasmaSoftEdges.ChargedBallScale;   // plasma-cannon-shots (owner 2026-11-17: the front ball larger, like reference 1; the factor is ours / estimate)
        if (e.SmokeRein < 1f && IsSmoke(n)) radius *= e.SmokeRein;   // feel/muzzle-smoke
        if (radius <= 0.0005f) return;
        var colour = Shade(Final(n, t, seed, n.Additive ? 1f : e.DustShare), e);   // musou/autocannon-dust: an alpha sprite's density
        if (!_batch.Sprite(n.Material, CellFor(n, t, seed), out var rect)) { if (!n.Material.IsEmpty) _missing.Add("sprite:" + n.Material.Name); return; }
        var centre = c.Pos + c.B * (new Vector3(At(n.OffX, t, 0f), At(n.OffY, t, 0f), At(n.OffZ, t, 0f)) * c.S);
        float D = MathF.PI / 180f;
        float dir = n.RandomSpinDirection && R(seed, 12) < 0.5f ? -1f : 1f;
        Vector3 x, y;
        if (n.Billboard)
        {
            float roll = (n.UseStart.Z ? n.StartAngle.Z * D : R(seed, 3) * MathF.Tau) + dir * At(n.SpinZ, t, 0f) * (float)age;
            float cs = MathF.Cos(roll), sn = MathF.Sin(roll);
            var right = _camBasis.X; var up = _camBasis.Y;
            x = (right * cs + up * sn) * (2f * radius);
            y = (up * cs - right * sn) * (2f * radius);
        }
        else
        {
            // A flat sprite across the axis, tumbling by its spin (rad/s).
            float ax = (n.UseStart.X ? n.StartAngle.X * D : R(seed, 1) * MathF.Tau) + dir * At(n.SpinX, t, 0f) * (float)age;
            float ay = (n.UseStart.Y ? n.StartAngle.Y * D : R(seed, 2) * MathF.Tau) + dir * At(n.SpinY, t, 0f) * (float)age;
            float az = (n.UseStart.Z ? n.StartAngle.Z * D : R(seed, 3) * MathF.Tau) + dir * At(n.SpinZ, t, 0f) * (float)age;
            var b = c.B * RotXYZ(ax, ay, az);
            x = b.X * (2f * radius); y = b.Z * (2f * radius);
        }
        if (_batch.Add(n.Additive, centre, x, y, colour, rect, kind: n.Billboard ? FxBatch.QuadKind.CameraBillboard : FxBatch.QuadKind.FlatRing, neutral: e.NeutralHue, rim: RimCard(e, n))) _frameQuads++;
    }

    static bool _rimLogged;
    /// <summary>plasma-cannon-shots: a plasma effect's camera card whose texture is a ball with a bright rim (emp_ball_main).</summary>
    static bool RimCard(FxEffect e, CSprite n)
    {
        bool rim = e.CannonLook && n.Additive && n.Material.Name is "emp_ball_main" or "cloud_highlights_additive_02" or "bright_flash";
        if (rim && !_rimLogged) { _rimLogged = true; GD.Print($"fx: rim card drawn soft ({e.Name}, {n.Name})"); }
        return rim;
    }

    void DrawBeam(FxEffect e, CBeam n, in Ctx c, double age, uint seed)
    {
        if (n.Distortion || _batch is null || !_batch.HasRoom) return;
        if (n.GodRayFade && e.Ambient && !ShowGodRays) return;   // fx/impact-pass: the map's god rays are gone (the owner's change)
        bool column = _columnLeaf && e.PointColumn && !n.Looping && n.Duration <= 0.001f;   // classic-ui-1210 M5: a point's steady shaft (FxEffect.PointColumn; only from its spray, re-review R3)
        float t;
        if (column) t = 0.5f;
        else if (!LeafTime(n, age, seed, out t, out _)) return;
        var axis = c.B.Y.Normalized();
        var start = c.Pos + c.B * (new Vector3(At(n.OffX, t, 0f), At(n.OffY, t, 0f), At(n.OffZ, t, 0f)) * c.S);
        float length;
        float lengthFraction = At(n.Length, t, 1f);
        if (e.Target is { } target && axis.Dot(e.Axes.Y.Normalized()) > 0.98f)
        {
            float span = e.Origin.DistanceTo(target);
            float along = (start - e.Origin).Dot(axis);
            length = MathF.Min(lengthFraction * span, span - along);
        }
        else length = lengthFraction * c.S * Jitter(n.EpsLength, seed, 10) * e.BeamScale;
        if (column && e.ColumnSpan is { } shaft)
        {
            // fog-glow-1218 T3: from the cylinder's floor to the point icon (PointShaft), whatever the data's start along the axis.
            start += axis * (shaft.From - (start - e.Origin).Dot(axis));
            length = shaft.To - shaft.From;
        }
        float width = At(n.Width, t, 0.1f) * c.S * Jitter(n.EpsWidth, seed, 11);
        if (e.SmokeRein < 1f && IsSmoke(n)) width *= e.SmokeRein;   // feel/muzzle-smoke
        bool headBeam = n.USpeed != 0f && n.Material.UAddressMode == 1 && n.MeterPerU > 0.0001f;
        if (headBeam) width *= e.TracerWidthScale;   // fx/visuals-2
        if (length <= 0.001f || width <= 0.0005f) return;
        if (!_batch.Sprite(n.Material, CellFor(n, t, seed), out var rect)) { if (!n.Material.IsEmpty) _missing.Add("sprite:" + n.Material.Name); return; }
        float alphaScale = 1f;
        var mid = start + axis * (length * 0.5f);
        if (n.GodRayFade)
        {
            float cosA = MathF.Abs((mid - _camPos).Normalized().Dot(axis));
            float angle = MathF.Acos(Math.Clamp(cosA, 0f, 1f)) * 180f / MathF.PI;
            alphaScale = Math.Clamp(angle / MathF.Max(1f, n.FadeAngle), 0f, 1f);
        }
        if (!n.Additive) alphaScale *= e.DustShare;   // musou/autocannon-dust
        if (e.SoftEdges) alphaScale *= PlasmaSoftEdges.EndOn(MathF.Abs(axis.Dot((mid - _camPos).Normalized())));   // plasma-soft-visuals: a beam seen end-on is a thin straight line
        var final = Final(n, t, seed, alphaScale);
        if (column && n.Additive && final.A < 0.004f) final.A = alphaScale;   // classic-ui-1210 M5: the shaft's additive keys carry alpha 0
        if (column && e.ColumnBoost != 1f) final = new Color(MathF.Min(1f, final.R * e.ColumnBoost), MathF.Min(1f, final.G * e.ColumnBoost), MathF.Min(1f, final.B * e.ColumnBoost), final.A);   // M5f: the red shaft brighter
        var colour = Shade(final, e);
        // U range: the texture's metres per U, its scroll and offset.
        float u0, u1; int mode;
        bool clamp = n.Material.UAddressMode == 1;
        float mpu = n.MeterPerU * Jitter(n.EpsMeterPerU, seed, 13);
        if (headBeam) mpu *= e.TracerTrailScale;   // fx/visuals-2: a shorter streak
        if (mpu <= 0.0001f)
        {
            float off = At(n.UOffset, t, 0f), rep = At(n.URepeat, t, 1f);
            u0 = off; u1 = off + rep;
            mode = (u0 < 0f || u1 > 1.0001f) ? (clamp ? 2 : 1) : 0;
        }
        else if (n.USpeed != 0f && clamp)
        {
            // A bright streak whose head flies down the beam at USpeed m/s (the effect's HeadSpeed, when set) and trails MeterPerU metres behind (provisional reading).
            float head = (e.HeadSpeed > 0f ? e.HeadSpeed : n.USpeed) * (float)age;
            u0 = 1f - head / mpu; u1 = 1f - (head - length) / mpu; mode = 2;
        }
        else
        {
            float scroll = n.USpeed * (float)age / mpu, off = At(n.UOffset, t, 0f);
            u0 = off - scroll; u1 = u0 + length / mpu; mode = clamp ? 2 : 1;
        }
        // Side vector: around the axis toward the camera (billboard), else the frame's X.
        Vector3 side;
        if (n.Billboard)
        {
            side = axis.Cross(_camPos - mid);
            side = side.LengthSquared() < 1e-8f ? _camBasis.X : side.Normalized();
        }
        else side = c.B.X.Normalized();
        bool tapered = !n.WidthOverLength.IsEmpty && (n.WidthOverLength.Keys.Count > 1 || MathF.Abs(n.WidthOverLength.Keys[0].Value - 1f) > 0.01f);
        // M42: what the quad is, for FxBatch's fades (no edge-on fade on axis billboards; god rays get their own soft, end and near fades).
        var kind = n.GodRayFade ? (n.Billboard ? FxBatch.QuadKind.GodRayAxis : FxBatch.QuadKind.GodRay)
                                : (n.Billboard ? FxBatch.QuadKind.AxisBillboard : FxBatch.QuadKind.FlatCard);
        bool neutral = e.NeutralHue || PlasmaColour.NeutralTexture(e.Name, n.Material.Name, e.Tint is not null);   // fx/chaos-plasma-tracer; plasma-gas-1210 repair 2
        if (!tapered)
        {
            if (_batch.Add(n.Additive, mid, axis * length, side * width, colour, rect, u0, u1, mode, kind, neutral: neutral)) _frameQuads++;   // fx/chaos-plasma-tracer
            return;
        }
        const int segments = 8;
        for (int i = 0; i < segments; i++)
        {
            float f0 = (float)i / segments, f1 = (i + 1f) / segments, fm = (f0 + f1) * 0.5f;
            float w = width * MathF.Max(0f, Ev(n.WidthOverLength, fm));
            if (w <= 0.0005f) continue;
            var centre = start + axis * (length * fm);
            if (e.SoftEdges && _batch.SoftEdge)
            {
                // plasma-soft-visuals: the same tent cross-fade as a streamer's steps (twice as long, fading along it), so a tapered beam's steps meet without a line.
                float ua = Mathf.Lerp(u0, u1, f0), ub = Mathf.Lerp(u0, u1, f1), du = (ub - ua) * 0.5f;
                if (_batch.Add(n.Additive, centre, axis * (length / segments) * 2f, side * w, colour, rect, ua - du, ub + du, mode, kind, neutral: neutral, tent: true)) _frameQuads++;
            }
            else if (_batch.Add(n.Additive, centre, axis * (length / segments), side * w, colour, rect, Mathf.Lerp(u0, u1, f0), Mathf.Lerp(u0, u1, f1), mode, kind, neutral: neutral)) _frameQuads++;
        }
    }

    void DrawStreamer(FxEffect e, CStreamer n, in Ctx c, double age, uint seed)
    {
        if (n.Distortion || _batch is null || !_batch.HasRoom) return;
        if (!LeafTime(n, age, seed, out float t, out float dur)) return;
        int N = e.WidthAlongTrail ? 30 : (e.SoftHead ? 14 : e.SoftEdges ? 24 : 8);   // fix/plasma-trail-slab: a finer ribbon for the rounded, faded head; plasma-original-fx: for the widening along the ribbon (each quad is one width and one colour: 30 keeps the steps small)
        float trail = At(n.Length, t, 0.3f);
        if (trail <= 0.001f) return;
        float seconds = n.LengthAsSeconds ? trail : trail / MathF.Max(2f, c.InParticle ? MathF.Abs(c.Speed) : 4f);
        if (!_batch.Sprite(n.Material, 0, out var rect)) { if (!n.Material.IsEmpty) _missing.Add("sprite:" + n.Material.Name); return; }
        var pts = _scratch;
        if (e.TrailScale > 0f && !c.InParticle && !n.LengthAsSeconds && e.History is { Count: > 1 } path)
            TrailByDistance(path, c.Pos - e.Origin, trail * c.S * e.TrailScale, pts, N);   // fx/impact-pass: the last metres of the path, starting where the effect is now
        else
        for (int j = 0, kFrom = -1; j <= N; j++)
        {
            float back = seconds * j / N;
            if (c.InParticle)
            {
                float tau = MathF.Max(0f, c.Tau - back);
                pts[j] = ParticlePos(c, tau) + (c.Pos - ParticlePos(c, c.Tau));
            }
            else if (e.History is { Count: > 1 } h)
            {
                double want = e.Age - back;
                // perf-fx-sound E3: `want` never grows along the ribbon (back grows with j), and the last point's search showed every sample above its k is later than its own
                // `want`, so it is later than this one too: the search goes on from there (the same k as a search from the newest end).
                int k = _oldEvalNow || kFrom < 0 ? h.Count - 1 : kFrom;
                while (k > 0 && h[k].T > want) k--;
                kFrom = k;
                var a = h[k]; var b = h[Math.Min(k + 1, h.Count - 1)];
                float f = b.T > a.T ? (float)Math.Clamp((want - a.T) / (b.T - a.T), 0.0, 1.0) : 0f;
                pts[j] = a.P.Lerp(b.P, f) + (c.Pos - e.Origin);
            }
            else pts[j] = c.Pos;
        }
        float master = n.MasterColour.IsEmpty ? 1f : Ev(n.MasterColour, t).W;
        float widthScale = c.S;
        if (e.SmokeRein < 1f && IsSmoke(n)) widthScale *= e.SmokeRein;   // feel/muzzle-smoke
        float width0 = At(n.Width, t, 0.1f) * widthScale;
        bool neutral = e.NeutralHue || PlasmaColour.NeutralTexture(e.Name, n.Material.Name, e.Tint is not null);   // fx/chaos-plasma-tracer: the Chaos trails' streamers
        float ribbonLength = 0f;
        int used = N;   // plasma-cannon-shots: a trail younger than its full length is drawn by the first `used` steps only (the rest lie on the launch point); its fades belong to that drawn part
        if (e.SoftEdges)
        {
            for (int j = 0; j < N; j++) ribbonLength += pts[j].DistanceTo(pts[j + 1]);
            used = 0;
            if (e.CannonLook) while (used < N && pts[used].DistanceSquaredTo(pts[used + 1]) >= 1e-8f) used++;
            if (used < 1 || !e.CannonLook) used = N;
        }
        float u = 0f, headDist = 0f;
        for (int j = 0; j < N; j++)
        {
            var a = pts[j]; var b = pts[j + 1];
            var d = b - a;
            float len = d.Length();
            if (len < 1e-4f) continue;
            var ax = d / len;
            var mid = (a + b) * 0.5f;
            var side = ax.Cross(_camPos - mid);
            side = side.LengthSquared() < 1e-8f ? _camBasis.X : side.Normalized();
            float f = (j + 0.5f) / N;
            float width = e.WidthAlongTrail ? MathF.Max(0f, At(n.Width, f, 0.1f)) * widthScale : width0 * (1f - 0.7f * f);   // plasma-original-fx: the width keys along the ribbon (PlasmaOriginalLook.StreamerWidth)
            var col = Shade(n.Colour.IsEmpty ? Colors.White : Tint(n.Colour, f, master), e);
            if (e.CannonLook && PlasmaSoftEdges.ChargedTrail(e.Name)) col = PlasmaSoftEdges.Violet(col.R, col.G, col.B, col.A) is var v ? new Color(v.R, v.G, v.B, v.A) : col;   // plasma-cannon-shots (owner: faint violet traces in the trail only; ours / estimate)
            if (e.SoftHead && f < FxEffect.SoftHeadShare)
            {
                // fix/plasma-trail-slab (owner, 2026-11-09: the original data look, softened): the ribbon's head swells from a point and fades in instead of starting as a hard-edged rectangle.
                float k = f / FxEffect.SoftHeadShare, round = MathF.Max(0.05f, MathF.Sqrt(1f - (1f - k) * (1f - k)));
                width *= round; col = new Color(col.R * round, col.G * round, col.B * round, col.A * round);   // additive: the colour fades too, not only its alpha
            }
            if (e.SoftHead && f > 0.6f) { float fade = MathF.Max(0f, (1f - f) / 0.4f); col = new Color(col.R * fade, col.G * fade, col.B * fade, col.A * fade); }   // the tail fades out too: a young ball's trail ends where it was launched, not as a cut-off rectangle
            if (e.CannonLook)
            {
                // plasma-cannon-shots: the head end fades in (smoothstep) over twice its own width (a 5.7 m ribbon started as a straight vertical cut; the 1 m fade-in of Head() is short against it).
                float dHead = headDist + len * 0.5f, cap = MathF.Max(0.3f, width * 2f);
                float k = MathF.Min(1f, dHead / cap), cut = k * k * (3f - 2f * k);
                col = n.Additive ? new Color(col.R * cut, col.G * cut, col.B * cut, col.A * cut) : new Color(col.R, col.G, col.B, col.A * cut);
            }
            headDist += len;
            if (e.SoftEdges) { float tail = PlasmaSoftEdges.Ribbon(used < N ? MathF.Min(1f, (j + 0.5f) / used) : f, ribbonLength) * PlasmaSoftEdges.EndOn(MathF.Abs(ax.Dot((mid - _camPos).Normalized()))); col = n.Additive ? new Color(col.R * tail, col.G * tail, col.B * tail, col.A * tail) : new Color(col.R, col.G, col.B, col.A * tail); }   // plasma-soft-visuals: the ribbon fades in from its head and out toward its tail
            float u0 = u, u1 = n.MeterPerU > 0.001f ? u + len / n.MeterPerU : (j + 1f) / N;
            if (n.MeterPerU <= 0.001f) u0 = (float)j / N;
            u = u1;
            if (e.SoftEdges && _batch.SoftEdge)
            {
                // plasma-soft-visuals: each step is drawn twice as long with a tent fade along it, so neighbouring steps (each one width, one colour) cross-fade instead of meeting in a straight line.
                float du = (u1 - u0) * 0.5f;
                if (_batch.Add(n.Additive, mid, d * 2f, side * width, col, rect, u0 - du, u1 + du, 1, FxBatch.QuadKind.AxisBillboard, neutral, tent: true)) _frameQuads++;
            }
            else if (_batch.Add(n.Additive, mid, d, side * width, col, rect, u0, u1, 1, FxBatch.QuadKind.AxisBillboard, neutral)) _frameQuads++;
        }
    }

    /// <summary>
    /// fx/impact-pass: <paramref name="count"/> + 1 points along the last <paramref name="metres"/> of a recorded path (newest last), evenly spaced by distance and moved by
    /// <paramref name="offset"/>; point 0 is the newest place (where the effect is drawn this frame). A path shorter than that ends at its oldest sample.
    /// </summary>
    internal void TrailByDistance(FxHistory<(double T, Vector3 P)> path, Vector3 offset, float metres, Vector3[] pts, int count)
    {
        var points = _trailScratch.AsSpan(0, count + 1);
        if (OldFrame) ImpactRules.TrailPath.ByDistance(path.Count, i => { var p = path[i].P; return new System.Numerics.Vector3(p.X, p.Y, p.Z); }, metres, points);   // engine-free, tested
        else
        {
            // perf-fx-sound churn: one kept delegate reading the path given here (a new closure and delegate per streamer per frame before).
            _trailPath = path;
            try { ImpactRules.TrailPath.ByDistance(path.Count, _trailPoint ??= TrailPoint, metres, points); }
            finally { _trailPath = null; }
        }
        for (int j = 0; j <= count; j++) pts[j] = new Vector3(points[j].X, points[j].Y, points[j].Z) + offset;
    }

    FxHistory<(double T, Vector3 P)>? _trailPath;
    Func<int, System.Numerics.Vector3>? _trailPoint;
    System.Numerics.Vector3 TrailPoint(int i) { var p = _trailPath![i].P; return new System.Numerics.Vector3(p.X, p.Y, p.Z); }

    readonly System.Numerics.Vector3[] _trailScratch = new System.Numerics.Vector3[32];

    void DrawLight(FxEffect e, CLight n, in Ctx c, double age, uint seed)
    {
        // A light flashes for its duration (at least 0.1 s: the data's lights are 0 to 5 ms long, one frame) and fades out over it.
        if (e.NoLights) return;
        double show = Math.Max(n.Duration, 0.1);
        if (age < 0 || (!n.Looping && age > show)) return;
        // A looping light (the map's lamps) stays on at its first key; the flash fades out.
        float t = n.Looping ? 0f : (float)(age / show);
        float intensity = At(n.Intensity, t, 1f) * At(n.Power, t, 1f);
        var col = Shade(n.Colour.IsEmpty ? Colors.White : Tint(n.Colour, t), e, light: true);   // the Chaos plasma's lights are purple too
        float range = MathF.Min(At(n.AttenEnd, t, 4f) * c.S, e.LightCap);
        if (range < 0.3f || intensity <= 0f) return;
        var pos = c.Pos + c.B * (new Vector3(At(n.OffX, t, 0f), At(n.OffY, t, 0f), At(n.OffZ, t, 0f)) * c.S);
        if (!n.Looping && LightFilter is { } seen && !seen(pos)) return;
        float fade = n.Looping ? 1f : 1f - t;
        float energy = intensity * 1.6f * fade;
        _lights.Add(new LightRequest { Pos = pos, Colour = new Color(col.R, col.G, col.B), Energy = energy, Range = range, Priority = energy * range / (1f + _camPos.DistanceTo(pos)) });
    }

    /// <summary>Capture aid: the live pooled light nodes (colour, energy, range, attenuation, shadow, position).</summary>
    public string LightReport() => string.Join(" | ", _lightNodes.Where(n => n is not null && n.Visible).Select(n =>
        $"{n.Name} colour {n.LightColor.R:F2},{n.LightColor.G:F2},{n.LightColor.B:F2} energy {n.LightEnergy:F2} range {n.OmniRange:F2} atten {n.OmniAttenuation:F2} shadow {n.ShadowEnabled} at {n.GlobalPosition.X:F2},{n.GlobalPosition.Y:F2},{n.GlobalPosition.Z:F2}")) is { Length: > 0 } r ? r : "none";

    void ApplyLights()
    {
        _lights.Sort((a, b) => b.Priority.CompareTo(a.Priority));
        int n = Math.Min(_lights.Count, MaxLights);
        ExtrasFxLights(ref n);   // EXTRAS-HOOK: the low-poly look turns the effects' lights off (lowpoly-mode-1213; client/Extras/LowPoly)
        for (int i = 0; i < MaxLights; i++)
        {
            var node = _lightNodes[i];
            if (i < n)
            {
                var l = _lights[i];
                node.GlobalPosition = l.Pos; node.LightColor = l.Colour; node.LightEnergy = l.Energy; node.OmniRange = l.Range;
                node.LightVolumetricFogEnergy = LightFogEnergy;
                node.Visible = true;
            }
            else node.Visible = false;
        }
        LastLights = n;
    }
}
