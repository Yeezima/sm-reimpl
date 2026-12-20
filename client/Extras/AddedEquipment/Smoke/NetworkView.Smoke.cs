using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using Godot;
using SmNet;
using SmNet.Extras.AddedEquipment;
using SmSim;
using SmSim.Extras.AddedEquipment;
using Num = System.Numerics;

namespace SmClient;

/// <summary>
/// The smoke grenade in the networked view (stims-1213 T3; docs/added-content.md section 21; Classic Extended only, reached from the added equipment's frame and hooks). Every look and sound is
/// **ours** (no install smoke texture or sound is used yet: a *placeholder demonstration* of the owner's "obscuring cloud"):
/// <list type="bullet">
/// <item>The cloud list (envelope tag 54, kind 2) replaces the last one; each cloud is drawn at the server tick the others are shown at (the newest snapshot less the interpolation delay) with
/// <see cref="SmokeRules"/>' size and opacity. At full opacity the analytic sight core writes depth. The outer shell feathers at the rim and thins with the cloud.
/// Forward+ integrates a rolling density field under map lights. The fallback uses <see cref="SmokePuffs"/> soft billboards. A camera inside sees a grey screen whose opacity follows its depth.</item>
/// <item>The detonation: no frag blast, sound or placeholder sphere (<c>ExtrasDetonationFx</c>), but a generated pop and hiss at the point.</item>
/// <item>An enemy under the crosshair whose head the camera sees only through a cloud's core gets no red crosshair, name or bar (<c>ExtrasFoeHidden</c>; allies keep their markers).</item>
/// <item>Bots: <c>IBotWorldView.SightBlocked</c> answers from the clouds (<c>ExtrasSightBlocked</c>), so a bot neither sees nor shoots at an enemy it cannot see.</item>
/// </list>
/// A lean (headless) bot builds no visual and plays no sound; it keeps the list for its sight.
/// </summary>
public partial class NetworkView
{
    /// <summary>Billboard puffs round each cloud.</summary>
    const int SmokePuffs = 28;
    static bool SmokeVolumeOn => RenderingServer.GetCurrentRenderingMethod() == "forward_plus";
    /// <summary>The smoke's grey (lit; ours).</summary>
    static readonly Color SmokeTint = new(0.53f, 0.53f, 0.51f);
    static readonly Color SmokePuffTint = SmokeTint.Darkened(0.20f);
    /// <summary>The camera-inside screen's grey at full depth (ours).</summary>
    static readonly Color SmokeScreen = new(0.46f, 0.46f, 0.45f);

    /// <summary>
    /// release-aids-61 (QA: 5 of 12 smoke demo presses under load gave no cloud and no throw record on the server): without <c>--bot-grenade-hold-ticks</c> the smoke demo press is held this many input ticks, so one
    /// lost input tick cannot drop the throw (the throw takes the press's rising edge, so a longer hold is still one throw). Test aid only; a player's input is unchanged. <c>--bot-grenade-hold-ticks 1</c>: the old one-tick press.
    /// </summary>
    internal const int SmokeDemoDefaultHoldTicks = 3;
    static readonly int SmokeDemoHoldTicks = SmokeDemoTrigger.HoldTicks(CmdFlag("bot-grenade-hold-ticks"), CmdArg("bot-grenade-hold-ticks"), SmokeDemoDefaultHoldTicks);
    static readonly bool ContinuousSmokeDemo = SmokeDemoTrigger.Requested(CmdFlag("bot-grenade-hold-continuous"), CmdFlag("bot-grenade-hold-ticks"));
    static readonly bool SmokeClearProbe = CmdFlag("smoke-clear-probe");
    uint? _smokeDemoHoldStart;
    SmokeDemoTrigger? _smokeDemoTrigger;
    GameClient? _smokeDemoClient;
    uint? _smokeDemoSampleTick;
    SmokeCloud? _smokeProbeLastVisible;
    bool _smokeProbeAwaitingServerEmpty;
    uint? _smokeProbeServerEmptyTick;

    SmokeCloud[] _smokeClouds = [];
    readonly Dictionary<ushort, SmokeLook> _smokeLooks = new();
    readonly HashSet<ushort> _smokeBlockedLogged = new();
    Node3D? _smokeRoot;
    CanvasLayer? _smokeScreenLayer;
    ColorRect? _smokeScreen;
    SphereMesh? _smokeSphere;
    Shader? _smokeCoreShader, _smokeShellShader, _smokeContactShader, _smokeMsaaContactShader;
    StandardMaterial3D? _smokePuffMaterial;
    AudioStreamWav? _smokePop;

    /// <summary>Cloud lists taken, detonations drawn as smoke, enemies hidden at the crosshair and bot sight lines blocked (counters for the log and the tests).</summary>
    public int SmokeListsHeard { get; private set; }
    public int SmokeDetonationsDrawn { get; private set; }
    public int SmokeFoesHidden { get; private set; }
    public int SmokeSightBlocks { get; private set; }

    sealed class SmokeLook
    {
        public required Node3D Root;
        public required MeshInstance3D Core, Shell;
        public required ShaderMaterial CoreMaterial, ShellMaterial;
        public ShaderMaterial? CoreFadeMaterial, ContactMaterial;
        public ShaderMaterial? MsaaContactMaterial, MsaaCoreFadeMaterial;
        public float SunVisibility;
        public int OverlapCount, OverlapIndex;
        public required MultiMesh? Puffs;
        public required Num.Vector3[] PuffDirections;
        public required float[] PuffReach, PuffSize, PuffPhase;
    }

    partial void ExtrasSmokeDemoHold(uint tick, bool press, ref bool held)
    {
        if (ContinuousSmokeDemo && ContinuousSmokeFixture())
        {
            held = SampleContinuousSmokeDemo(tick, press);
            return;
        }
        if (SmokeDemoHoldTicks <= 1) return;
        if (press && AddedEquipmentOn && _config is { } config && _client is { } client &&
            AddedEquipmentRules.IsSmoke(Loadouts.Equipment(config, client.Predicted)))
        {
            _smokeDemoHoldStart = tick;
            GD.Print(FormattableString.Invariant($"t {_connectedFor:F3} s: smoke QA: hold grenade for {SmokeDemoHoldTicks} ticks from input tick {tick}"));
        }
        // Keep one continuous press even if the client samples several input ticks in one frame.
        if (_smokeDemoHoldStart is { } start)
        {
            if (unchecked(tick - start) < (uint)SmokeDemoHoldTicks) held = true;
            else _smokeDemoHoldStart = null;
        }
    }

    bool ContinuousSmokeFixture()
    {
        if (_smokeDemoTrigger is not null) return true;
        if (!AddedEquipmentOn || Observe || _demoPlayback is not null || CmdFlag("bot-grenade-turn") ||
            _loadout.Equipment is null || _config is not { } config ||
            !IPEndPoint.TryParse(_target.Trim(), out var endpoint) || !IPAddress.IsLoopback(endpoint.Address))
            return false;
        var choices = Loadouts.EquipmentChoices(config, _requestedClass);
        if (_requestedEquipment >= choices.Count) return false;
        int item = choices[_requestedEquipment];
        return item >= 0 && item < config.Thrown.Count && AddedEquipmentRules.IsSmoke(config.Thrown[item]);
    }

    bool SampleContinuousSmokeDemo(uint tick, bool press)
    {
        if (_client is not { Status: ClientStatus.Connected } client) return false;
        if (_smokeDemoTrigger is null)
        {
            _smokeDemoTrigger = new SmokeDemoTrigger(client.PlayerId, _requestedClass);
            if (client.ExtrasCarry is not null) { StopContinuousSmokeDemo(); return false; }
            _smokeDemoClient = client;
            client.ExtrasCarry = ObserveContinuousSmokeDemo;   // Accepted full own record, before prediction replay.
        }
        if (_smokeDemoTrigger.Stopped) return false;
        if (!OwnsContinuousSmokeDemo(client)) { StopContinuousSmokeDemo(); return false; }
        _smokeDemoSampleTick = tick;
        bool held = _smokeDemoTrigger.Sample(press, ContinuousSmokePlaying(client));
        if (_smokeDemoTrigger.Stopped) StopContinuousSmokeDemo();
        if (press && held)
            GD.Print(FormattableString.Invariant($"t {_connectedFor:F3} s: smoke QA: continuous grenade hold from input tick {tick}"));
        return held;
    }

    static bool ContinuousSmokePlaying(GameClient client) =>
        client.Match is { State: MatchState.Playing, Mode: GameMode.Annihilation, NextMap: false };

    bool OwnsContinuousSmokeDemo(GameClient client) =>
        ReferenceEquals(client, _smokeDemoClient) && client.ExtrasCarry == ObserveContinuousSmokeDemo &&
        AddedEquipmentOn && !Observe && client.Status == ClientStatus.Connected;

    PlayerState ObserveContinuousSmokeDemo(PlayerState record, uint _)
    {
        if (_client is not { } client || !OwnsContinuousSmokeDemo(client) || client.PlayerId != record.PlayerId ||
            _config is not { } config || _smokeDemoTrigger is not { } trigger)
        {
            StopContinuousSmokeDemo();
            return record;
        }
        trigger.Observe(record, AddedEquipmentRules.IsSmoke(Loadouts.Equipment(config, record)), ContinuousSmokePlaying(client));
        if (trigger.Stopped) StopContinuousSmokeDemo();
        return record;
    }

    void CheckContinuousSmokeDemoSample(PlayerInput input)
    {
        if (_smokeDemoTrigger is not { Stopped: false } trigger) return;
        // A missing tick never enters here. An actual input from another path is an interruption.
        trigger.CheckSample(_smokeDemoSampleTick == input.Tick, (input.Buttons & InputButtons.Grenade) != 0);
        _smokeDemoSampleTick = null;
        if (trigger.Stopped) StopContinuousSmokeDemo();
    }

    void StopContinuousSmokeDemo()
    {
        _smokeDemoTrigger?.Stop();
        if (_smokeDemoClient is { } client && client.ExtrasCarry == ObserveContinuousSmokeDemo)
            client.ExtrasCarry = null;
        _smokeDemoClient = null;
        _smokeDemoSampleTick = null;
    }

    /// <summary>The server tick the clouds are evaluated at: the newest snapshot's, less the interpolation delay (the time the other players are shown at).</summary>
    double SmokeTick() => _othersTick;

    partial void SmokeSection(ExtrasSection section)
    {
        if (!AddedEquipmentWire.TryDecode(section.Payload, out SmokeCloud[] clouds)) { AddedEquipmentUnknownKinds++; return; }
        if (!_equipmentTimeline.AcceptList(AddedEquipmentWire.SmokeKind, section.ServerTick)) return;
        SmokeListsHeard++;
        bool changed = clouds.Length != _smokeClouds.Length || !clouds.Select(c => c.Id).SequenceEqual(_smokeClouds.Select(c => c.Id));
        _smokeClouds = clouds;
        if (changed && _bot)
            GD.Print($"t {_connectedFor:F1} s: id {_client?.PlayerId} smoke: {clouds.Length} cloud(s) {string.Join(", ", clouds.Select(c => $"#{c.Id} at {c.Centre.X:0.0},{c.Centre.Y:0.0},{c.Centre.Z:0.0} ticks {c.StartTick}-{c.EndTick}"))} " +
                     $"(lists heard {SmokeListsHeard}, sight blocks {SmokeSightBlocks})");
        if (SmokeClearProbe && _bot && !Lean)
        {
            // Receipt can follow local expiry, so track it independently of changes to the render list.
            if (clouds.Length > 0)
            {
                _smokeProbeAwaitingServerEmpty = true;
                _smokeProbeServerEmptyTick = null;
            }
            else if (_smokeProbeAwaitingServerEmpty)
            {
                _smokeProbeAwaitingServerEmpty = false;
                _smokeProbeServerEmptyTick = section.ServerTick;
                GD.Print(FormattableString.Invariant($"t {_connectedFor:F3} s: id {_client?.PlayerId} smoke QA: accepted server-empty tick {section.ServerTick}"));
            }
        }
    }

    partial void SmokeDetonationFx(ProjectileView detonation, ref bool handled)
    {
        if (_config is null || !detonation.Thrown || detonation.Weapon < 0 || detonation.Weapon >= _config.Thrown.Count || !AddedEquipmentRules.IsSmoke(_config.Thrown[detonation.Weapon])) return;
        handled = true;
        SmokeDetonationsDrawn++;
        if (_bot) GD.Print($"t {_connectedFor:F1} s: id {_client?.PlayerId} smoke: detonation of #{detonation.Id} at {detonation.Position.X:0.0},{detonation.Position.Y:0.0},{detonation.Position.Z:0.0} drawn as smoke (no blast)");
        if (Lean || _gameSpace is null) return;
        _smokePop ??= MakeSmokePop();
        var player = new AudioStreamPlayer3D
        {
            Name = "SmokePop", Stream = _smokePop, Bus = SoundSystem.BusName, UnitSize = 8f, MaxDistance = 70f, VolumeDb = -3f + (_sound?.GlobalGainDb ?? 0f),
            DopplerTracking = AudioStreamPlayer3D.DopplerTrackingEnum.Disabled,
        };
        AddChild(player);
        player.GlobalPosition = ToGodot(detonation.Position);
        player.Finished += player.QueueFree;
        player.Play();
    }

    partial void SmokeFoeHidden(PlayerState foe, ref bool hidden)
    {
        if (hidden || _smokeClouds.Length == 0 || _camera is null || _gameSpace is null || _config is null) return;
        var cam = _gameSpace.ToLocal(_camera.GlobalPosition);
        var from = new Num.Vector3(cam.X, cam.Y, cam.Z);
        var head = foe.Position + new Num.Vector3(0f, 0f, _config.EyeHeight);
        if (!SmokeRules.SightBlocked(_smokeClouds, from, head, SmokeTick(), _config.TickRate, _config.AddedEquipmentTuning)) return;
        hidden = true;
        SmokeFoesHidden++;
    }

    partial void SmokeSightBlocked(Num.Vector3 from, Num.Vector3 to, ref bool blocked)
    {
        if (blocked || _smokeClouds.Length == 0 || _config is null) return;
        double tick = SmokeTick();
        foreach (var cloud in _smokeClouds)
        {
            if (!SmokeRules.Blocks(cloud, from, to, tick, _config.TickRate, _config.AddedEquipmentTuning)) continue;
            blocked = true;
            SmokeSightBlocks++;
            if (_bot && _smokeBlockedLogged.Add(cloud.Id)) GD.Print($"t {_connectedFor:F1} s: id {_client?.PlayerId} smoke: cloud #{cloud.Id} blocks the bot's sight (sight blocks {SmokeSightBlocks})");
            return;
        }
    }

    partial void SmokeFrame()
    {
        if (_config is null) return;
        if (Lean || _gameSpace is null) { _smokeClouds = DropEnded(_smokeClouds); return; }
        double tick = SmokeTick();
        int rate = _config.TickRate;
        var tuning = _config.AddedEquipmentTuning;   // tuning-panel M3e: the config's values, the same the server's rules read
        bool probe = SmokeClearProbe && _bot;
        bool hadCloudsBeforeExpiry = probe && _smokeClouds.Length > 0;
        _smokeClouds = DropEnded(_smokeClouds);
        // Looks for the clouds of the list; the others go.
        foreach (var id in _smokeLooks.Keys.ToList())
            if (!_smokeClouds.Any(c => c.Id == id)) { _smokeLooks[id].Root.QueueFree(); _smokeLooks.Remove(id); }
        float screen = 0f;
        var msaa = SafeMode.Compatibility ? GetViewport().Msaa3D : (Viewport.Msaa?)null;
        bool msaaContact = msaa == Viewport.Msaa.Msaa4X;
        Num.Vector3? camera = null;
        if (_camera is not null) { var g = _gameSpace.ToLocal(_camera.GlobalPosition); camera = new Num.Vector3(g.X, g.Y, g.Z); }
        foreach (var cloud in _smokeClouds)
        {
            if (!_smokeLooks.TryGetValue(cloud.Id, out var look)) _smokeLooks[cloud.Id] = look = NewSmokeLook(cloud);
            float age = SmokeRules.Age(cloud, tick, rate);
            float radius = SmokeRules.Radius(age, tuning), opacity = SmokeRules.Opacity(age, SmokeRules.Lasts(cloud, rate), tuning);
            look.Root.Visible = radius > 0.01f && opacity > 0.001f;
            if (!look.Root.Visible) continue;
            if (probe) _smokeProbeLastVisible = cloud;
            var cameraLocal = camera is { } eye ? (eye - cloud.Centre) / radius : new Num.Vector3(0f, 0f, 2f);
            bool insideCore = cameraLocal.LengthSquared() <= tuning.SmokeCoreFraction * tuning.SmokeCoreFraction;
            // The camera overlay owns the view inside the core. Compatibility uses this same mesh
            // for a depth-tested blend at core entry during the fade.
            bool opaque = opacity >= 1f;
            var coreMaterial = opaque ? look.CoreMaterial : msaaContact ? look.MsaaCoreFadeMaterial : look.CoreFadeMaterial;
            look.Core.Visible = coreMaterial is not null && !insideCore;
            var scale = Vector3.One * radius;
            look.Core.Scale = scale;
            look.Shell.Visible = !insideCore;
            look.Shell.Scale = scale;
            float cameraOpacity = camera is { } c ? SmokeRules.Inside(cloud, c, tick, rate, tuning) : 0f;
            screen = MathF.Max(screen, cameraOpacity);
            var shellMaterial = look.ShellMaterial;
            if (look.ContactMaterial is { } contact)
            {
                shellMaterial = msaa switch
                {
                    Viewport.Msaa.Disabled => contact,
                    Viewport.Msaa.Msaa4X => look.MsaaContactMaterial!,
                    _ => look.ShellMaterial,
                };
                if (look.Shell.MaterialOverride != shellMaterial) look.Shell.MaterialOverride = shellMaterial;
                if (shellMaterial != look.ShellMaterial) shellMaterial.SetShaderParameter("radius", radius);
            }
            shellMaterial.SetShaderParameter("opacity", opacity);
            shellMaterial.SetShaderParameter("screen_opacity", cameraOpacity);
            var localEye = new Vector3(cameraLocal.X, cameraLocal.Y, cameraLocal.Z);
            shellMaterial.SetShaderParameter("eye", localEye);
            if (look.Core.Visible && coreMaterial is not null)
            {
                if (look.Core.MaterialOverride != coreMaterial) look.Core.MaterialOverride = coreMaterial;
                coreMaterial.SetShaderParameter("eye", localEye);
                if (!opaque)
                {
                    coreMaterial.SetShaderParameter("opacity", opacity);
                    coreMaterial.SetShaderParameter("screen_opacity", cameraOpacity);
                    if (msaaContact) coreMaterial.SetShaderParameter("radius", radius);
                }
            }
            if (look.Puffs is null)
            {
                look.ShellMaterial.SetShaderParameter("age", age);
                look.ShellMaterial.SetShaderParameter("radius", radius);
            }
            else for (int i = 0; i < SmokePuffs; i++)
            {
                float bob = 0.12f * MathF.Sin((float)_connectedFor * 0.35f + look.PuffPhase[i]);
                var at = look.PuffDirections[i] * (look.PuffReach[i] * radius) + new Num.Vector3(0f, 0f, bob);
                float size = MathF.Min(look.PuffSize[i] * radius, 2f * MathF.Max(0f, radius - at.Length()));
                look.Puffs.SetInstanceTransform(i, new Transform3D(Basis.Identity.Scaled(Vector3.One * size), new Vector3(at.X, at.Y, at.Z)));
                look.Puffs.SetInstanceColor(i, new Color(SmokePuffTint, opacity * (0.25f + 0.12f * MathF.Sin(look.PuffPhase[i]))));
            }
        }
        if (_smokeVolumeShader is not null && (_smokeClouds.Length > 1 || _smokeHasOverlap))
            UpdateSmokeOverlap(tick, rate);
        SmokeScreenFrame(screen);
        if (probe && _smokeClouds.Length == 0 && _smokeProbeLastVisible is { } lastVisible)
        {
            _smokeProbeLastVisible = null;
            string source = hadCloudsBeforeExpiry ? "local-expiry" : "server-empty";
            string serverEmpty = _smokeProbeServerEmptyTick?.ToString(CultureInfo.InvariantCulture) ?? "pending";
            GD.Print(FormattableString.Invariant($"t {_connectedFor:F3} s: id {_client?.PlayerId} smoke QA: render-list clear after #{lastVisible.Id} end tick {lastVisible.EndTick}, source={source}, server-empty tick={serverEmpty}"));
        }
    }

    /// <summary>The list without the clouds whose end has passed (the server's next list says so too; this keeps the look from waiting for it).</summary>
    SmokeCloud[] DropEnded(SmokeCloud[] clouds)
    {
        if (clouds.Length == 0 || _config is null) return clouds;
        return clouds.All(_equipmentTimeline.SmokeActive) ? clouds : clouds.Where(_equipmentTimeline.SmokeActive).ToArray();
    }

    partial void ResetSmoke()
    {
        _smokeClouds = [];
        _smokeDemoHoldStart = null;
        StopContinuousSmokeDemo();
        _smokeProbeLastVisible = null;
        _smokeProbeAwaitingServerEmpty = false;
        _smokeProbeServerEmptyTick = null;
        foreach (var look in _smokeLooks.Values)
            if (GodotObject.IsInstanceValid(look.Root)) look.Root.QueueFree();
        _smokeLooks.Clear();
        _smokeBlockedLogged.Clear();
        SmokeScreenFrame(0f);
    }

    void SmokeScreenFrame(float depth)
    {
        if (depth <= 0.001f) { if (_smokeScreenLayer is not null) _smokeScreenLayer.Visible = false; return; }
        if (_smokeScreenLayer is null)
        {
            // World visibility belongs to a scene layer that Hide HUD and the death vignette cannot cover.
            _smokeScreenLayer = new CanvasLayer { Name = "WorldSmoke", Layer = SmClient.Looks.DeathFadeLayers.WorldSmoke };
            _smokeScreen = new ColorRect { Name = "SmokeScreen", MouseFilter = Control.MouseFilterEnum.Ignore };
            _smokeScreen.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _smokeScreenLayer.AddChild(_smokeScreen);
            AddChild(_smokeScreenLayer);
        }
        _smokeScreenLayer.Visible = true;
        _smokeScreen!.Color = new Color(SmokeScreen, depth);
    }

    SmokeLook NewSmokeLook(SmokeCloud cloud)
    {
        if (_smokeRoot is null) { _smokeRoot = new Node3D { Name = "SmokeClouds" }; _gameSpace!.AddChild(_smokeRoot); }
        // Enclose the analytic outer sphere so the back-face proxy still covers its grazing rays.
        _smokeSphere ??= new SphereMesh { Radius = 1.02f, Height = 2.04f, RadialSegments = 32, Rings = 16 };
        float seed = (cloud.Id * 7.31f) % 97f;
        float coreFraction = (_config?.AddedEquipmentTuning ?? AddedEquipmentTuning.Default).SmokeCoreFraction;   // tuning-panel M3e: a cloud's look takes the core share in force when it appears
        ShaderMaterial Material(Shader shader)
        {
            var material = new ShaderMaterial { Shader = shader, RenderPriority = RenderQuality.TransparentEffectPriority };
            material.SetShaderParameter("tint", SmokeTint);
            material.SetShaderParameter("seed", seed);
            material.SetShaderParameter("core_fraction", coreFraction);
            return material;
        }
        bool volume = SmokeVolumeOn;
        var coreMaterial = Material(_smokeCoreShader ??= new Shader { Code = SmokeCoreCode });
        var shellShader = volume ? (_smokeVolumeShader ??= new Shader { Code = SmokeVolumeCode })
            : (_smokeShellShader ??= new Shader { Code = SmokeShellCode.Replace("CONTACT_DEFINE", "") });
        var shellMaterial = Material(shellShader);
        float sunVisibility = volume ? UseSmokeVolume(shellMaterial, cloud) : 0f;
        var root = new Node3D { Name = $"Smoke{cloud.Id}", Position = new Vector3(cloud.Centre.X, cloud.Centre.Y, cloud.Centre.Z) };   // game space (the parent turns it)
        var core = new MeshInstance3D
        {
            Name = "Core", Mesh = _smokeSphere, MaterialOverride = coreMaterial, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        var shell = new MeshInstance3D
        {
            Name = "Shell", Mesh = _smokeSphere, MaterialOverride = shellMaterial, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        root.AddChild(core);
        root.AddChild(shell);
        _smokeRoot.AddChild(root);
        if (volume)
            return new SmokeLook
            {
                Root = root, Core = core, Shell = shell, CoreMaterial = coreMaterial, ShellMaterial = shellMaterial, SunVisibility = sunVisibility,
                Puffs = null, PuffDirections = [], PuffReach = [], PuffSize = [], PuffPhase = [],
            };

        ShaderMaterial? contactMaterial = null, msaaContactMaterial = null, msaaCoreFadeMaterial = null;
        if (SafeMode.Compatibility)
        {
            contactMaterial = Material(_smokeContactShader ??= new Shader
            {
                Code = SmokeShellCode.Replace("CONTACT_DEFINE", "#define SOFT_CONTACT 1"),
            });
            var msaaContactShader = _smokeMsaaContactShader ??= new Shader
            {
                Code = SmokeShellCode.Replace("CONTACT_DEFINE", "#define SOFT_CONTACT 1\n#define MSAA_CONTACT 1"),
            };
            msaaContactMaterial = Material(msaaContactShader);
            msaaCoreFadeMaterial = Material(msaaContactShader);
            msaaCoreFadeMaterial.SetShaderParameter("core_fade", true);
        }
        var coreFadeMaterial = Material(shellShader);
        coreFadeMaterial.SetShaderParameter("core_fade", true);
        _smokePuffMaterial ??= new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha, BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled, BillboardKeepScale = true,
            VertexColorUseAsAlbedo = true, AlbedoTexture = MakeSmokePuffTexture(), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            RenderPriority = RenderQuality.TransparentEffectPriority,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled, DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled, DisableReceiveShadows = true,
        };
        var puffs = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true,
            Mesh = new QuadMesh { Size = Vector2.One, Material = _smokePuffMaterial },
        };
        puffs.InstanceCount = SmokePuffs;
        root.AddChild(new MultiMeshInstance3D { Name = "Puffs", Multimesh = puffs, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        // The puffs' places from the cloud's id (the same on every client): round the shell, more on its sides and top than under it.
        var rng = new Random(cloud.Id * 7919 + 17);
        var directions = new Num.Vector3[SmokePuffs];
        float[] reach = new float[SmokePuffs], size = new float[SmokePuffs], phase = new float[SmokePuffs];
        for (int i = 0; i < SmokePuffs; i++)
        {
            float z = (float)(rng.NextDouble() * 1.6 - 0.6), a = (float)(rng.NextDouble() * Math.Tau);
            float ring = MathF.Sqrt(MathF.Max(0f, 1f - z * z));
            directions[i] = new Num.Vector3(ring * MathF.Cos(a), ring * MathF.Sin(a), z);
            reach[i] = 0.55f + 0.4f * (float)rng.NextDouble();
            size[i] = 0.75f + 0.5f * (float)rng.NextDouble();
            phase[i] = (float)(rng.NextDouble() * Math.Tau);
        }
        return new SmokeLook
        {
            Root = root, Core = core, Shell = shell, CoreMaterial = coreMaterial, CoreFadeMaterial = coreFadeMaterial,
            ShellMaterial = shellMaterial, ContactMaterial = contactMaterial,
            MsaaContactMaterial = msaaContactMaterial, MsaaCoreFadeMaterial = msaaCoreFadeMaterial,
            Puffs = puffs, PuffDirections = directions, PuffReach = reach, PuffSize = size, PuffPhase = phase,
        };
    }

    // Compatibility uses two scales of procedural noise for the density of the core and the shell.
    const string SmokeNoiseCode = """
        uniform vec3 tint : source_color = vec3(0.53, 0.53, 0.51);
        uniform float seed = 0.0;
        float hash3(vec3 p) { p = fract(p * 0.3183099 + 0.1); p *= 17.0; return fract(p.x * p.y * p.z * (p.x + p.y + p.z)); }
        float noise3(vec3 x) {
            vec3 i = floor(x); vec3 f = fract(x); f = f * f * (3.0 - 2.0 * f);
            return mix(mix(mix(hash3(i), hash3(i + vec3(1.0, 0.0, 0.0)), f.x), mix(hash3(i + vec3(0.0, 1.0, 0.0)), hash3(i + vec3(1.0, 1.0, 0.0)), f.x), f.y),
                       mix(mix(hash3(i + vec3(0.0, 0.0, 1.0)), hash3(i + vec3(1.0, 0.0, 1.0)), f.x), mix(hash3(i + vec3(0.0, 1.0, 1.0)), hash3(i + vec3(1.0, 1.0, 1.0)), f.x), f.y), f.z);
        }
        vec3 colour_sample(vec3 ray, float along, float outer_half) {
            return eye + ray * max(0.0, along - 0.42 * outer_half);
        }

        float density_noise(vec3 p) {
            vec3 bend = vec3(sin(p.y * 4.0 + p.z * 2.0), cos(p.z * 4.0 + p.x * 2.0), sin(p.x * 3.0 + p.y * 3.0)) * 0.13;
            float broad = noise3((p + bend) * 3.2 + vec3(seed, seed * 0.5, -TIME * 0.16));
            float fold = noise3((p - bend) * 8.0 + vec3(seed * 0.5, seed, -TIME * 0.32));
            return mix(broad, fold, 0.28);
        }
        vec3 smoke_colour(vec3 p, float density) {
            float height = smoothstep(-0.6, 0.65, p.z);
            return tint * (0.63 + 0.17 * height + 0.26 * density);
        }
        """;

    // No ALPHA output routes the core through the opaque pass, with depth for later transparent geometry and effects.
    const string SmokeCoreCode = """
        shader_type spatial;
        render_mode cull_front, unshaded;
        """ + "\n" + SmokeRayCode + "\n" + SmokeNoiseCode + "\n" + """
        void fragment() {
            vec3 ray = normalize(local_pos - eye);
            float impact_squared = ray_impact_squared(ray);
            if (impact_squared >= core_fraction * core_fraction) discard;
            float along = -dot(eye, ray);
            float entry = core_entry(along, impact_squared);
            if (entry < 0.0) discard;
            DEPTH = projected_depth(PROJECTION_MATRIX * (VIEW_MATRIX * MODEL_MATRIX), eye + ray * entry);
        #if CURRENT_RENDERER == RENDERER_COMPATIBILITY
            vec3 p = colour_sample(ray, along, sqrt(1.0 - impact_squared));
            ALBEDO = smoke_colour(p, density_noise(p));
        #else
            ALBEDO = tint * 0.72;
        #endif
        }
        """;

    const string SmokeShellCode = """
        shader_type spatial;
        render_mode blend_mix, depth_draw_never, cull_front, unshaded;
        uniform float opacity = 1.0;
        uniform bool core_fade = false;
        CONTACT_DEFINE
        #ifdef SOFT_CONTACT
        uniform sampler2D opaque_depth : hint_depth_texture, filter_nearest, repeat_disable;
        uniform float radius;
        #endif
        """ + "\n" + SmokeRayCode + "\n" + SmokeBlendCode + "\n" + SmokeNoiseCode + "\n" + """
        #ifdef SOFT_CONTACT
        void sample_contact(mat4 local_to_clip, mat4 inv_projection, vec2 screen_uv, vec3 ray,
                float entry, float opaque_entry, float silhouette, inout float alpha, inout float live_depth) {
            if (silhouette <= 0.0 || opaque_entry <= entry) return;
            float surface_depth = texture(opaque_depth, screen_uv).r;
            float core_depth = projected_depth(local_to_clip, eye + ray * opaque_entry);
            // Reversed Z puts nearer surfaces higher. Leave two steps of 24-bit depth
            // for equality with core entry. Far/invalid samples keep the analytic feather.
            if (surface_depth > core_depth + 0.00000012 && surface_depth < 1.0) {
                vec4 view_hit = inv_projection * vec4(screen_uv * 2.0 - 1.0, surface_depth * 2.0 - 1.0, 1.0);
                if (view_hit.w > 0.000001) {
                    float surface = length(view_hit.xyz / view_hit.w) / radius;
        #ifdef MSAA_CONTACT
                    // A foreground sample ahead of the shell must not erase its feather
                    // on farther samples exposed by a hole in that same pixel.
                    if (surface_depth > live_depth) return;
        #endif
                    float contact_start = mix(entry, opaque_entry, 0.66);
                    float contact = smoothstep(contact_start, opaque_entry, surface);
                    alpha = alpha_before_overlay(opacity * silhouette * contact);
                    live_depth = surface_depth;
                }
            }
        }
        #endif

        void fragment() {
            vec3 ray = normalize(local_pos - eye);
            float impact_squared = ray_impact_squared(ray);
            if (impact_squared >= 1.0) discard;
            float along = -dot(eye, ray);
            float outer_half = sqrt(1.0 - impact_squared);
            if (along + outer_half <= 0.0) discard;
            float opaque_entry = core_entry(along, impact_squared);
            float closest = along >= 0.0 ? sqrt(impact_squared) : length(eye);
            if (core_fade) {
                if (impact_squared >= core_fraction * core_fraction || opaque_entry < 0.0) discard;
            }
        #ifndef SOFT_CONTACT
            else if (closest <= 2.0 * core_fraction - 1.0) {
                discard; // The hardware-only feather is zero this far inside the silhouette.
            }
        #endif

            vec3 p = colour_sample(ray, along, outer_half);
            float density = density_noise(p);
            float reach = mix(0.92, 1.0, smoothstep(0.2, 0.8, density));
            float inner = 2.0 * core_fraction - reach;
            // The same feather covers both sides of the core silhouette, even when a wall rejects
            // the core's depth. Fade it out toward the centre so near foreground stays visible.
            float silhouette = 1.0 - smoothstep(core_fraction, reach, closest);
            float feather = smoothstep(inner, core_fraction, closest) * silhouette;
            float entry = max(0.0, along - sqrt(max(0.0, reach * reach - impact_squared)));
            mat4 local_to_clip = PROJECTION_MATRIX * (VIEW_MATRIX * MODEL_MATRIX);
            float alpha = alpha_before_overlay(opacity * feather);
            float live_depth = projected_depth(local_to_clip, eye + ray * entry);
        #ifdef MSAA_CONTACT
            // Use the same resolved feather in both passes. Its test depth is always nearer
            // than core entry, so a live sample passing the core test also passes the feather.
            sample_contact(local_to_clip, INV_PROJECTION_MATRIX, SCREEN_UV, ray, entry, opaque_entry, silhouette, alpha, live_depth);
        #endif
            if (core_fade) {
                // If the core entry passes depth, the nearer feather has passed too. Fill only its
                // remaining opacity. Both passes use the same procedural colour.
                float total_alpha = alpha_before_overlay(opacity);
                if (alpha >= total_alpha) discard;
                alpha = (total_alpha - alpha) / (1.0 - alpha);
                live_depth = projected_depth(local_to_clip, eye + ray * opaque_entry);
            }
        #ifdef SOFT_CONTACT
        #ifndef MSAA_CONTACT
            if (!core_fade)
                sample_contact(local_to_clip, INV_PROJECTION_MATRIX, SCREEN_UV, ray, entry, opaque_entry, silhouette, alpha, live_depth);
        #endif
        #endif
        #ifdef MSAA_CONTACT
            if (alpha <= 0.0) discard;
        #else
            if (alpha <= 0.001) discard;
        #endif
            // Test at entry or at the clipped surface. Nearer geometry (including cut-outs
            // missing from the snapshot) still rejects the fragment. Neither blend writes depth.
            DEPTH = live_depth;
            ALBEDO = smoke_colour(p, density);
            ALPHA = alpha;
        }
        """;

    /// <summary>A soft puff (ours): a white disc whose alpha falls off smoothly from the middle, broken up by value noise; 64 x 64.</summary>
    static ImageTexture MakeSmokePuffTexture()
    {
        const int n = 64;
        var image = Image.CreateEmpty(n, n, false, Image.Format.Rgba8);
        var rng = new Random(4242);
        var grid = new float[9, 9];
        for (int y = 0; y < 9; y++) for (int x = 0; x < 9; x++) grid[x, y] = (float)rng.NextDouble();
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f;
                float r = MathF.Sqrt(u * u + v * v);
                float fall = MathF.Max(0f, 1f - r);
                fall = fall * fall * (3f - 2f * fall);
                float gx = (x + 0.5f) / n * 8f, gy = (y + 0.5f) / n * 8f;
                int ix = Math.Min(7, (int)gx), iy = Math.Min(7, (int)gy);
                float fx = gx - ix, fy = gy - iy;
                float noise = grid[ix, iy] * (1 - fx) * (1 - fy) + grid[ix + 1, iy] * fx * (1 - fy) + grid[ix, iy + 1] * (1 - fx) * fy + grid[ix + 1, iy + 1] * fx * fy;
                image.SetPixel(x, y, new Color(1f, 1f, 1f, Math.Clamp(fall * (0.65f + 0.5f * noise), 0f, 1f)));
            }
        return ImageTexture.CreateFromImage(image);
    }

    /// <summary>The detonation's pop and hiss (ours, generated: a short low thump with a noise crack, then a high-passed hiss that swells and fades over about 2.5 s); 22.05 kHz mono.</summary>
    static AudioStreamWav MakeSmokePop()
    {
        const int rate = 22050;
        int samples = (int)(rate * 2.8);
        var raw = new float[samples];
        var rng = new Random(1213);
        float lastNoise = 0f, hp = 0f, lp = 0f;
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / rate;
            float white = (float)(rng.NextDouble() * 2.0 - 1.0);
            hp = 0.92f * (hp + white - lastNoise);   // a one-pole high-pass: the hiss
            lastNoise = white;
            lp += 0.25f * (white - lp);   // a low-passed copy: the pop's body
            float pop = (MathF.Sin(MathF.Tau * 95f * t) * 0.9f + lp * 0.8f) * MathF.Exp(-t / 0.035f);
            float swell = t < 0.08f ? t / 0.08f : MathF.Exp(-(t - 0.08f) / 0.9f);
            float hiss = hp * 0.55f * swell * MathF.Min(1f, (2.8f - t) / 0.2f);
            raw[i] = pop + hiss;
        }
        float peak = raw.Max(MathF.Abs);
        float gain = peak > 0f ? 0.8f / peak : 1f;
        var data = new byte[samples * 2];
        for (int i = 0; i < samples; i++)
        {
            short s = (short)Math.Clamp(raw[i] * gain * 32767f, -32768f, 32767f);
            data[2 * i] = (byte)s; data[2 * i + 1] = (byte)(s >> 8);
        }
        return new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = rate, Stereo = false, Data = data };
    }
}
