using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using SmNet;
using SmNet.Extras.LaserSight;
using SmSim;
using SmSim.Extras.LaserSight;
using Num = System.Numerics;

namespace SmClient;

/// <summary>
/// The lascannon laser sight on the client (docs/added-content.md section 22; owner 2026-12-13: green, from the centre of the barrel, always on while held, a thin beam plus a dot where the shot will
/// land, seen by every player but not through walls; Classic Extended and Warfront, off with <c>--content faithful</c> and in Musou Mode alone).
/// <list type="bullet">
/// <item>The own laser: computed every frame from the frame's crosshair ray (<c>CenterRayTarget</c>) with the shot's own rule (<see cref="LaserSightRules.End"/>: the barrel rule against the drawn
/// level and the drawn players), so it has no latency and matches what the server would resolve for that input.</item>
/// <item>Other players' lasers: the server's ends (envelope tag 53, <see cref="LaserSightCodec"/>), relative to the holder, interpolated on the remote-interpolation timeline
/// (<see cref="LaserSightTimeline"/>) and added to the holder's drawn position. In Classic, the newest snapshot can invalidate held samples when a player disappears.</item>
/// <item>The beam starts at the drawn muzzle (<c>FxPlace</c> of the weapon's muzzle marker, the bore axis' locator). Level collision can shorten the beam. The dot stays at the selected endpoint.</item>
/// <item>Look: a thin additive unshaded green beam and a camera-facing round dot with a soft round halo (smaller in the zoomed scope: <see cref="LaserSightRules.DotDiameters"/>), depth-tested (walls hide it). Not drawn without a drawn muzzle (lean bots, no weapon model).</item>
/// </list>
/// <c>--no-laser-sight</c>: this client draws no laser (presentation only). <c>--laser-probe</c>: once a second a line per drawn laser (the drawn dot against the server's end).
/// </summary>
public partial class NetworkView
{
    readonly LaserSightTimeline _laserTimeline = new();
    readonly List<LaserSightWireEnd> _laserNow = new();
    readonly List<int> _laserVisiblePlayers = new();
    ImmediateMesh? _laserSightMesh;
    LaserSightNode? _laserSightNode;
    bool _laserSightSurfaceOpen;
    double _laserProbeAt = double.NegativeInfinity;
    int _laserSightDrawn;

    bool? _noLaserSight, _laserProbe;
    bool NoLaserSight => _noLaserSight ??= CmdFlag("no-laser-sight");
    bool LaserProbe => _laserProbe ??= CmdFlag("laser-probe");

    /// <summary>An envelope section: takes tag 53 (<see cref="LaserSightCodec.Tag"/>) into the timeline; a malformed payload is dropped.</summary>
    void LaserSightEnvelope(ExtrasSection section, ref bool handled)
    {
        if (section.Tag != LaserSightCodec.Tag) return;
        handled = true;
        if (LaserSightCodec.Read(section.Payload) is { } ends) _laserTimeline.Add(section.ServerTick, ends);
    }

    /// <summary>
    /// Once a frame (the extras dispatcher, after the camera and the weapons are placed): draws every laser in view. <paramref name="observer"/>: an <c>--observe</c> client (review F2, the lead's
    /// ruling: "anyone in the game can see it"): no own laser, every player's from the server.
    /// </summary>
    void LaserSightFrame(PlayerState me, IReadOnlyList<PlayerState> others, bool observer = false)
    {
        bool on = _config is { } c0 && LaserSightRules.On(c0) && !NoLaserSight && _client is { Status: ClientStatus.Connected } && _camera is not null && _gameSpace is not null;
        if (!on)
        {
            if (_laserSightNode is not null) _laserSightNode.Visible = false;
            if (_client is not { Status: ClientStatus.Connected }) _laserTimeline.Clear();
            return;
        }
        var c = _config!;
        var client = _client!;
        EnsureLaserSightMesh();
        _laserSightMesh!.ClearSurfaces();
        _laserSightSurfaceOpen = false;
        _laserSightNode!.Visible = true;
        _laserSightNode.DrawnFrame = Engine.GetProcessFrames();
        var camera = _camera!.GlobalPosition;
        float fov = Math.Clamp(_camera.Fov, 1f, 170f);
        float pixel = 2f * MathF.Tan(Mathf.DegToRad(fov) * 0.5f) / MathF.Max(1f, GetViewport().GetVisibleRect().Size.Y);   // metres per pixel at 1 m
        bool probe = LaserProbe && _connectedFor - _laserProbeAt >= 1.0;
        if (probe) _laserProbeAt = _connectedFor;
        _laserSightDrawn = 0;
        int ownId = observer ? -1 : client.PlayerId;
        bool checkVisibility = ContentProfiles.ClassicPvp(c.Extras) && !observer;
        if (checkVisibility && client.LatestSnapshotTick > _laserTimeline.SnapshotTick)
        {
            client.CopyLatestSnapshotPlayerIds(_laserVisiblePlayers);
            _laserTimeline.ObservePlayers(client.LatestSnapshotTick, _laserVisiblePlayers);
        }
        _laserTimeline.At(_othersTick, _laserNow);

        // The own laser, from this frame's crosshair ray.
        if (!observer && me.Alive && LaserSightRules.Holds(c, me))
        {
            var input = new PlayerInput(0, 0f, 0f, me.Yaw, default, me.Pitch);
            if (!_bot && Spectate is null) { var (_, _, start, dir) = CenterRayTarget(me, c); input = input.WithShot(start, dir, Combat.EyePosition(me, c)); }
            AimTargets targets = checkVisibility ? LaserSightDrawnAimTargets : DrawnAimTargets;
            if (LaserSightRules.End(me, input, c, client.Collision, targets) is { } end)
            {
                var drawn = DrawLaserSight(me, end, camera, pixel, fov);
                if (probe && drawn is { } d)
                {
                    string server = "none yet";
                    foreach (var e in _laserNow) if (e.PlayerId == ownId) server = $"{V3(me.Position + e.Offset)} gap {Num.Vector3.Distance(d, me.Position + e.Offset):F3} m (the server's is one round trip old)";
                    string marker = end.Kind == LaserEndKind.None ? "beam tip" : "dot";
                    GD.Print($"laser-probe own P{ownId}: {marker} {V3(d)} end {V3(end.Point)} {end.Kind}, server {server}; {LaserProbeSight(camera, d, marker)}; {LaserProbeFrame(me, end.Point)}");
                }
            }
        }

        // Other players' lasers, from the server.
        foreach (var e in _laserNow)
        {
            if (e.PlayerId == ownId) continue;
            PlayerState? holder = null;
            foreach (var o in others) if (o.PlayerId == e.PlayerId) { holder = o; break; }
            if (holder is not { Alive: true } h || !LaserSightRules.Holds(c, h)) continue;   // review F1: only while the drawn state holds the lascannon (a snapshot lost around a switch)
            var end = new LaserEnd(h.Position + e.Offset, e.Kind);
            var drawn = DrawLaserSight(h, end, camera, pixel, fov);
            if (probe && drawn is { } d)
            {
                string marker = end.Kind == LaserEndKind.None ? "beam tip" : "dot";
                GD.Print($"laser-probe remote P{h.PlayerId}: {marker} {V3(d)} server end {V3(end.Point)} {end.Kind} gap {Num.Vector3.Distance(d, end.Point):F3} m; {LaserProbeSight(camera, d, marker)}; {LaserProbeFrame(h, end.Point)}");
            }
        }
        if (_laserSightSurfaceOpen) _laserSightMesh.SurfaceEnd();
    }

    float? LaserSightDrawnAimTargets(Num.Vector3 origin, Num.Vector3 direction, float max) =>
        DrawnAimTargets(origin, direction, max, _laserTimeline.PlayerVisible);

    /// <summary><c>--laser-probe</c>: the holder's feet, view yaw and pitch, the bearing and drop of the end from his eye (degrees), the sim muzzle and the drawn muzzle.</summary>
    string LaserProbeFrame(PlayerState h, Num.Vector3 end)
    {
        var c = _config!;
        var eye = Combat.EyePosition(h, c);
        var to = end - eye;
        float bearing = MathF.Atan2(-to.X, to.Y) * 180f / MathF.PI, drop = MathF.Atan2(to.Z, new Num.Vector2(to.X, to.Y).Length()) * 180f / MathF.PI;
        string sim = BarrelShots.Muzzle(h, h.Yaw, h.Pitch, c) is { } m ? V3(m) : "none";
        string drawn = Loadouts.InHand(c, h) is { } wpn && FxWeapon(EffectsWargear(h.PlayerId, wpn.Name)) is { } w && FxPlace(h.PlayerId, w.MuzzleMarker) is { } p ? V3(ToGame(p.Position)) : "none";
        return string.Create(CultureInfo.InvariantCulture, $"feet {V3(h.Position)} yaw {h.Yaw * 180f / MathF.PI:F1} pitch {h.Pitch * 180f / MathF.PI:F1} aiming {h.Aiming}, end bearing {bearing:F1} drop {drop:F1}, sim muzzle {sim}, drawn muzzle {drawn}");
    }

    /// <summary>
    /// <c>--laser-probe</c>: whether the level's weapon collision lies between this camera and the drawn dot or beam tip.
    /// </summary>
    string LaserProbeSight(Vector3 camera, Num.Vector3 point, string marker)
    {
        var from = ToGame(camera);
        var to = point - from;
        float length = to.Length();
        if (length < 1e-3f || _client?.Collision is not { } world) return $"{marker} sight unknown";
        return world.Weapons.Raycast(from, to / length, length - 0.05f) is { } wall && wall.Distance < length - 0.05f
            ? string.Create(CultureInfo.InvariantCulture, $"{marker} hidden by the level at {wall.Distance:F2} m of {length:F2}")
            : string.Create(CultureInfo.InvariantCulture, $"{marker} in sight at {length:F2} m");
    }

    static string V3(Num.Vector3 v) => string.Create(CultureInfo.InvariantCulture, $"{v.X:F2},{v.Y:F2},{v.Z:F2}");

    void EnsureLaserSightMesh()
    {
        if (_laserSightMesh is not null && _laserSightNode is not null && IsInstanceValid(_laserSightNode)) return;
        _laserSightMesh = new ImmediateMesh();
        var material = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add, NoDepthTest = false, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };
        _laserSightNode = new LaserSightNode { Name = "LaserSight", Mesh = _laserSightMesh, MaterialOverride = material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, ExtraCullMargin = 4096f };
        AddChild(_laserSightNode);
    }

    /// <summary>
    /// Draws one holder's laser and returns the dot or beam tip in game space for the probe.
    /// </summary>
    Num.Vector3? DrawLaserSight(PlayerState holder, LaserEnd end, Vector3 camera, float pixel, float fov)
    {
        var c = _config!;
        if (Loadouts.InHand(c, holder) is not { } weapon || FxWeapon(EffectsWargear(holder.PlayerId, weapon.Name)) is not { } w || FxPlace(holder.PlayerId, w.MuzzleMarker) is not { } muzzle) return null;
        var (beamEnd, dot) = LaserSightRules.Presentation(Combat.EyePosition(holder, c), ToGame(muzzle.Position), end, _client?.Collision?.Weapons);
        if (beamEnd is { } tip)
        {
            var g = LaserSightRules.Green;
            var a = muzzle.Position;
            var b = ToGodot(tip);
            float wa = LaserSightRules.BeamWidthAt(fov, pixel, camera.DistanceTo(a));
            float wb = LaserSightRules.BeamWidthAt(fov, pixel, camera.DistanceTo(b));
            LaserSightRibbon(camera, a, b, wa, wb, new Color(g.X, g.Y, g.Z, LaserSightRules.BeamAlpha));
        }
        if (dot is { } point) LaserSightDot(camera, ToGodot(point), pixel, fov);
        if (dot.HasValue || beamEnd.HasValue) _laserSightDrawn++;
        return dot ?? beamEnd;
    }

    /// <summary>The dot and its halo at <paramref name="b"/> (Godot space).</summary>
    void LaserSightDot(Vector3 camera, Vector3 b, float pixel, float fov)
    {
        var g = LaserSightRules.Green;
        var (size, halo) = LaserSightRules.DotDiameters(fov, pixel, camera.DistanceTo(b));
        LaserSightDisc(camera, b, halo, new Color(g.X, g.Y, g.Z, LaserSightRules.HaloAlpha), soft: true);
        var k = LaserSightRules.DotCore;
        LaserSightDisc(camera, b, size, new Color(k.X, k.Y, k.Z, 1f), soft: false);
    }

    void LaserSightBegin()
    {
        if (_laserSightSurfaceOpen) return;
        _laserSightMesh!.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        _laserSightSurfaceOpen = true;
    }

    /// <summary>A camera-facing ribbon from a to b, <paramref name="widthA"/> wide at a and <paramref name="widthB"/> at b.</summary>
    void LaserSightRibbon(Vector3 camera, Vector3 a, Vector3 b, float widthA, float widthB, Color colour)
    {
        var axis = b - a;
        if (axis.LengthSquared() < 1e-8f) return;
        var side = axis.Cross(camera - (a + b) * 0.5f);
        if (side.LengthSquared() < 1e-10f) return;
        side = side.Normalized();
        var sa = side * (widthA * 0.5f); var sb = side * (widthB * 0.5f);
        LaserSightBegin();
        var m = _laserSightMesh!;
        void V(Vector3 p) { m.SurfaceSetColor(colour); m.SurfaceAddVertex(p); }
        V(a - sa); V(a + sa); V(b + sb);
        V(a - sa); V(b + sb); V(b - sb);
    }

    /// <summary>
    /// A camera-facing round disc of <paramref name="size"/> metres across at <paramref name="at"/> (a fan of <see cref="LaserSightRules.DotSegments"/> triangles); <paramref name="soft"/>: from the
    /// centre's colour to a clear rim (the halo).
    /// </summary>
    void LaserSightDisc(Vector3 camera, Vector3 at, float size, Color colour, bool soft)
    {
        var toCamera = camera - at;
        if (toCamera.LengthSquared() < 1e-8f) return;
        toCamera = toCamera.Normalized();
        var right = toCamera.Cross(MathF.Abs(toCamera.Y) > 0.99f ? Vector3.Right : Vector3.Up).Normalized() * (size * 0.5f);
        var up = right.Cross(toCamera).Normalized() * (size * 0.5f);
        LaserSightBegin();
        var m = _laserSightMesh!;
        var edge = soft ? new Color(colour.R, colour.G, colour.B, 0f) : colour;
        void V(Vector3 p, Color col) { m.SurfaceSetColor(col); m.SurfaceAddVertex(p); }
        int n = LaserSightRules.DotSegments;
        Vector3 Rim(int i) { float a = i * MathF.Tau / n; return at + right * MathF.Cos(a) + up * MathF.Sin(a); }
        var prev = Rim(0);
        for (int i = 1; i <= n; i++) { var next = Rim(i % n); V(at, colour); V(prev, edge); V(next, edge); prev = next; }
    }

    /// <summary>The view leaves the tree: forget the replicated lasers.</summary>
    void LaserSightExit() => _laserTimeline.Clear();
}

/// <summary>
/// The laser sight's mesh node: it hides itself on any frame the view did not draw it (review F7: a lost connection, or any path that skips the extras frame, leaves no stale beam).
/// </summary>
public partial class LaserSightNode : MeshInstance3D
{
    /// <summary>The process frame the view last drew the lasers on.</summary>
    public ulong DrawnFrame;

    public override void _Process(double delta)
    {
        if (Visible && Engine.GetProcessFrames() > DrawnFrame + 1) Visible = false;
    }
}
