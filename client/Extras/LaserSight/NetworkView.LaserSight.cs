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
/// <item>Every laser, own and remote, leaves the drawn muzzle (<c>FxPlace</c> of the weapon's muzzle marker) along the drawn barrel's own axis (the locator's +Y) and ends by
/// <see cref="LaserSightRules.AlongBarrel"/> against the drawn level and the players as drawn (fog-glow-1218 T4; owner 2026-12-19 card "Laser = barrel, shot unchanged": the laser points where the gun
/// points, not at the crosshair; the shot's own rule is unchanged, so the dot marks the shot's landing only while the gun is aimed). No latency, and every viewer draws the same barrel pose.</item>
/// <item>Other players' lasers are drawn only while the server sends their ends (envelope tag 53, <see cref="LaserSightCodec"/>, on the remote-interpolation timeline <see cref="LaserSightTimeline"/>):
/// that section is the visibility gate (stealth hiding, Classic snapshot culling; in Classic the newest snapshot can invalidate held samples when a player disappears). Its end is no longer drawn.</item>
/// <item>Level collision can shorten the beam. The dot stays at the selected endpoint.</item>
/// <item>Look: a thin additive unshaded green beam and a camera-facing round dot with a soft round halo (smaller in the zoomed scope: <see cref="LaserSightRules.DotDiameters"/>), depth-tested (walls hide it). Not drawn without a drawn muzzle (lean bots, no weapon model).</item>
/// </list>
/// <c>--no-laser-sight</c>: this client draws no laser (presentation only). <c>--laser-probe</c>: once a second a line per drawn laser (the drawn dot, and the angle between the drawn barrel axis
/// and the crosshair or the holder's aim).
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

        // The own laser, along the drawn barrel.
        if (!observer && me.Alive && LaserSightRules.Holds(c, me))
        {
            Num.Vector3? crosshair = null;
            if (probe && !_bot && Spectate is null) crosshair = CenterRayTarget(me, c).Direction;
            LaserSightHolder(me, null, checkVisibility, camera, pixel, fov, probe ? $"own P{ownId}" : null, crosshair);
        }

        // Other players' lasers: while the server sends theirs (the visibility gate), along their drawn barrels.
        foreach (var e in _laserNow)
        {
            if (e.PlayerId == ownId) continue;
            PlayerState? holder = null;
            foreach (var o in others) if (o.PlayerId == e.PlayerId) { holder = o; break; }
            if (holder is not { Alive: true } h || !LaserSightRules.Holds(c, h)) continue;   // review F1: only while the drawn state holds the lascannon (a snapshot lost around a switch)
            LaserSightHolder(h, observer ? null : me, checkVisibility, camera, pixel, fov, probe ? $"remote P{h.PlayerId}" : null, null);
        }
        if (_laserSightSurfaceOpen) _laserSightMesh.SurfaceEnd();
    }

    /// <summary>
    /// One holder's laser along his drawn barrel: the drawn muzzle and its axis, <see cref="LaserSightRules.AlongBarrel"/> against the drawn level and bodies, then the drawing. <paramref name="viewer"/>:
    /// this client's own player as drawn, a body a remote holder's beam can stop on (null for the own laser and an observer). <paramref name="probe"/>: the probe line's label, or null.
    /// </summary>
    void LaserSightHolder(PlayerState holder, PlayerState? viewer, bool checkVisibility, Vector3 camera, float pixel, float fov, string? probe, Num.Vector3? crosshair)
    {
        var c = _config!;
        if (LaserSightMuzzle(holder) is not { } m) return;   // no drawn muzzle (lean bots, no weapon model): no laser, as before
        var eye = Combat.EyePosition(holder, c);
        if (LaserSightRules.AlongBarrel(holder, c, eye, m.Game, m.Axis, _client?.Collision, LaserSightBodies(holder.PlayerId, viewer, checkVisibility)) is not { } end) return;
        var drawn = DrawLaserSight(eye, m.Godot, m.Game, end, camera, pixel, fov);
        if (probe is null || drawn is not { } d) return;
        string marker = end.Kind == LaserEndKind.None ? "beam tip" : "dot";
        var aim = crosshair ?? Combat.AimDirection(holder.Yaw, holder.Pitch);
        string against = crosshair is null ? "aim" : "crosshair";
        GD.Print(string.Create(CultureInfo.InvariantCulture,
            $"laser-probe {probe}: {marker} {V3(d)} end {V3(end.Point)} {end.Kind}, barrel axis {V3(m.Axis)} {LaserSightRules.AxisOffDegrees(m.Axis, aim):F2} deg off the {against}; {LaserProbeSight(camera, d, marker)}; {LaserProbeFrame(holder, end.Point)}"));
    }

    /// <summary>The holder's drawn muzzle (Godot and game space) and the drawn barrel's axis (game space, unit: the muzzle locator's +Y); null without a weapon model.</summary>
    (Vector3 Godot, Num.Vector3 Game, Num.Vector3 Axis)? LaserSightMuzzle(PlayerState holder)
    {
        var c = _config!;
        if (Loadouts.InHand(c, holder) is not { } weapon || FxWeapon(EffectsWargear(holder.PlayerId, weapon.Name)) is not { } w || FxPlace(holder.PlayerId, w.MuzzleMarker) is not { } muzzle) return null;
        var at = ToGame(muzzle.Position);
        var axis = ToGame(muzzle.Position + muzzle.Axes.Y) - at;
        float length = axis.Length();
        if (!(length > 1e-6f) || !float.IsFinite(length)) return null;
        return (muzzle.Position, at, axis / length);
    }

    /// <summary>
    /// The bodies a laser can stop on, as this client draws them: every other player but the holder (in Classic only those the newest snapshot still shows), this client's own player for a remote
    /// holder's beam, and an added mode's drawn enemies (<c>ExtrasDrawnAimTargets</c>: Warfront's).
    /// </summary>
    AimTargets LaserSightBodies(int holderId, PlayerState? viewer, bool checkVisibility) => (origin, direction, max) =>
    {
        float? best = null;
        void Try(PlayerState o)
        {
            var (zone, distance) = Combat.HitShapes(origin, direction, o.Position, HitBodyAsDrawn(o), max, o.Yaw);
            if (zone != HitZone.None && distance <= max && (best is null || distance < best)) best = distance;
        }
        foreach (var o in _lastOthers)
            if (o.Alive && o.PlayerId != holderId && (!checkVisibility || _laserTimeline.PlayerVisible(o.PlayerId))) Try(o);
        if (viewer is { Alive: true } v && v.PlayerId != holderId) Try(v);
        ExtrasDrawnAimTargets(origin, direction, max, ref best);
        return best;
    };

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
    /// Draws one holder's laser from his drawn muzzle (<paramref name="muzzle"/> in Godot space, <paramref name="muzzleGame"/> in game space) and returns the dot or beam tip in game space for the probe.
    /// </summary>
    Num.Vector3? DrawLaserSight(Num.Vector3 eye, Vector3 muzzle, Num.Vector3 muzzleGame, LaserEnd end, Vector3 camera, float pixel, float fov)
    {
        var (beamEnd, dot) = LaserSightRules.Presentation(eye, muzzleGame, end, _client?.Collision?.Weapons);
        if (beamEnd is { } tip)
        {
            var g = LaserSightRules.Green;
            var a = muzzle;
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
