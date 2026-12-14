using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using SmClient.Extras.Visuals;
using SmContent;
using SmSim;

namespace SmClient;

/// <summary>
/// visuals-overhaul-1213: the enhanced look on a loaded map (client/Extras/Visuals). Before the map is drawn the style is resolved for this match
/// (<see cref="ExtrasMapLooking"/>); after its lighting the viewport's V4-V6/V8 follow the style, and the far haze, grain and vignette and the rim light
/// are built (<see cref="VisualsRig"/>). Test aids: <c>--visuals-scale3d &lt;f&gt;</c> renders the 3D picture at f times the window (1.333 on the
/// hidden desktop's 1924x1061 window is about a 1440p pixel count); <c>--perf-ab visuals</c> and <c>--perf-ab haze</c> (with <c>--perf-probe</c>)
/// switch the whole enhanced look, or the haze alone, every 5 s window.
/// </summary>
public partial class NetworkView
{
    VisualsRig? _visualsRig;

    partial void ExtrasMapLooking(string name)
    {
        LowPolyMapLooking(name);   // lowpoly-mode-1213: the low-poly look's choice for this map (client/Extras/LowPoly), before the style (it turns the enhanced look off)
        VisualsState.SetMatch(_config?.Extras);
        VisualsState.Resolve(name);
    }

    partial void ExtrasMapLooked(string name, MapContent map, CollisionWorld world, MapScene? scene)
    {
        VisualsAb.Drop();
        if (_visualsRig is not null && GodotObject.IsInstanceValid(_visualsRig)) _visualsRig.QueueFree();
        _visualsRig = null;
        VisualsScale3D();
        var live = VisualsState.Live;
        var viewport = GetViewport();
        VisualsViewport.Follow(viewport, VisualOverhaul.PartOn(VisualOverhaul.Part.Clarity));
        LowPolyMapLooked(name);   // lowpoly-mode-1213: simplified meshes, flat colours, lighting effects off (client/Extras/LowPoly)
        if (_camera is null || (live.Bits == 0 && VisualsPlayerShots is null)) return;   // the player-shot aid keeps an empty rig under today's look too (its camera tick)
        _visualsRig = new VisualsRig(_camera, _camera.Environment ?? _environment, _sun, name, live, VisualsModels, VisualsProbeTick);
        AddChild(_visualsRig);
        _visualsRig.Begin(map, world);
        if (VisualsPlayerShots is { } vps) GD.Print($"visuals player shots: armed ({string.Join(", ", vps)} m)");
        _vpsMap = map; _vpsWorld = world; _vpsClock = -1;
        if (PerfProbe.AbKey is "visuals" or "haze") VisualsAb.Build(PerfProbe.AbKey, _visualsRig, _camera, _environment, _sun, viewport);
    }

    /// <summary>lowpoly-mode-1213 (client/Extras/LowPoly/NetworkView.LowPoly.cs): the low-poly look's choice for the map about to be drawn.</summary>
    partial void LowPolyMapLooking(string name);

    /// <summary>lowpoly-mode-1213: the low-poly look applied to the drawn map (and its rig for what is drawn later).</summary>
    partial void LowPolyMapLooked(string name);

    bool _visualsProbeRestarted;

    /// <summary>Once a frame from the rig: the visuals A/B restarts the probe when the observer stands at the tour's first place; the player-shot aid places the camera.</summary>
    void VisualsProbeTick()
    {
        VisualsPlayerShotTick();
        if (_visualsProbeRestarted || _perfProbe is null || PerfProbe.AbKey is not ("visuals" or "haze") || ObserveTourPlace() != 1) return;
        _visualsProbeRestarted = true;
        _perfProbe.VisualsRestart();
    }

    // ---- Test aid --visuals-player-shots d1,d2,...: a player in front of the far haze ----

    static readonly float[]? VisualsPlayerShots = VisualsFloats("visuals-player-shots");
    static readonly float VisualsPlayerStep = VisualsFloats("visuals-player-step") is [var step] && step >= 2f ? step : 12f;
    MapContent? _vpsMap;
    CollisionWorld? _vpsWorld;
    double _vpsClock = -1;
    ulong _vpsLast, _vpsWaitNote;
    int _vpsStep = -1;
    System.Numerics.Vector3 _vpsFeet, _vpsCam;
    bool _vpsFound;
    Vector3 _vpsSettleAt;
    ulong _vpsSettleSince;

    static float[]? VisualsFloats(string name)
    {
        var a = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(a, "--" + name);
        if (i < 0 || i + 1 >= a.Length) return null;
        var list = new List<float>();
        // ',' or ';' between the values; the line below shows what arrived (visuals-a1b: the aid's first runs never got the flag, a capture script's fault).
        foreach (var part in a[i + 1].Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (float.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && float.IsFinite(v) && v > 0f) list.Add(v);
        GD.Print($"visuals: --{name} '{a[i + 1]}' -> {(list.Count > 0 ? string.Join(", ", list) : "no value, ignored")}");
        return list.Count > 0 ? list.ToArray() : null;
    }

    /// <summary>
    /// Test aid <c>--visuals-player-shots 50,73,120</c> (observer only; with <c>--visuals-player-step s</c>, default 12): once the camera is placed and a
    /// player is drawn and has stood within 1 m for 3 s, the free camera holds <c>s</c> seconds at each distance from the first drawn player, on the side of the
    /// map's control points (so the player stands between the camera and the map's edge), looking at the player's chest: the first of a fan of 20 directions,
    /// each at three heights, with a clear line of sight in the weapon collision (held while the player stays within 3 m). With <c>--screenshot-every</c> and a
    /// player placed by the wall (<c>--bot --bot-goal x,y</c>) it gives stills of a player in front of a hazed boundary wall. Works under today's look too.
    /// </summary>
    void VisualsPlayerShotTick()
    {
        if (VisualsPlayerShots is not { } shots) return;
        CharacterViewer? model = null;
        foreach (var m in _remotes.Values) if (GodotObject.IsInstanceValid(m) && m.IsInsideTree()) { model = m; break; }
        if (!Observe || !_obsPlaced || _vpsWorld is null || _vpsMap is null || _gameSpace is null || model is null)
        {
            ulong t = Time.GetTicksMsec();
            if (t - _vpsWaitNote > 5000) { _vpsWaitNote = t; GD.Print($"visuals player shots: waiting (observer {Observe}, placed {_obsPlaced}, map {_vpsMap is not null}, models {_remotes.Count}, found {model is not null})"); }
            return;
        }
        ulong now = Time.GetTicksMsec();
        if (_vpsClock < 0)
        {
            // a1b: the series starts once the player has stood within 1 m for 3 s (a --bot-goal player walks to its place first)
            var at = model.GlobalPosition;
            if (_vpsSettleSince == 0 || at.DistanceTo(_vpsSettleAt) > 1f) { _vpsSettleAt = at; _vpsSettleSince = now; }
            if (now - _vpsSettleSince < 3000) return;
        }
        if (_vpsClock < 0) { _vpsClock = 0; _vpsLast = now; GD.Print($"visuals player shots: {string.Join(", ", shots)} m, {VisualsPlayerStep:0.#} s each"); }
        _vpsClock += (now - _vpsLast) / 1000.0; _vpsLast = now;
        int step = (int)(_vpsClock / VisualsPlayerStep);
        if (step >= shots.Length) return;
        float d = shots[step];
        var g = model.GlobalPosition;
        var feet = new System.Numerics.Vector3(g.X, -g.Z, g.Y);   // Godot to game space
        var centre = System.Numerics.Vector3.Zero;
        foreach (var p in _vpsMap.ControlPoints) centre += p.Position;
        if (_vpsMap.ControlPoints.Count > 0) centre /= _vpsMap.ControlPoints.Count;
        var toward = new System.Numerics.Vector2(centre.X - feet.X, centre.Y - feet.Y);
        if (toward.LengthSquared() < 1f) toward = new(0f, 1f);
        toward = System.Numerics.Vector2.Normalize(toward);
        var target = feet + new System.Numerics.Vector3(0f, 0f, 1.4f);
        System.Numerics.Vector3 cam;
        bool found;
        if (step == _vpsStep && System.Numerics.Vector3.Distance(feet, _vpsFeet) < 3f) (cam, found) = (_vpsCam, _vpsFound);   // held while the player stays put
        else
        {
            // a1b: a fan of directions, each at three heights (low, raised, high), the first with a clear line of sight to the chest in the weapon collision
            cam = default; found = false;
            int[] fan = [0, 15, -15, 30, -30, 45, -45, 60, -60, 75, -75, 90, -90, 105, -105, 120, -120, 150, -150, 180];
            float[] heights = [3f + d * 0.04f, 6f + d * 0.08f, 10f + d * 0.14f];
            foreach (int deg in fan)
            {
                float r = deg * MathF.PI / 180f, c = MathF.Cos(r), sn = MathF.Sin(r);
                var dir = new System.Numerics.Vector2(toward.X * c - toward.Y * sn, toward.X * sn + toward.Y * c);
                foreach (float h in heights)
                {
                    var at = feet + new System.Numerics.Vector3(dir.X * d, dir.Y * d, h);
                    var ray = target - at;
                    float len = ray.Length();
                    if (deg == fan[0] && h == heights[0]) cam = at;
                    if (_vpsWorld.Weapons.Raycast(at, ray / len, len - 1.5f) is null) { cam = at; found = true; break; }
                }
                if (found) break;
            }
            _vpsFeet = feet; _vpsCam = cam; _vpsFound = found;
        }
        var gc = SpectateG(cam);
        var gt = SpectateG(target);
        var v = gt - gc;
        _obsPos = gc;
        _obsVel = Vector3.Zero;
        _obsYaw = _obsYawShown = MathF.Atan2(-v.X, -v.Z);
        _obsPitch = _obsPitchShown = MathF.Asin(Math.Clamp(v.Y / Math.Max(v.Length(), 1e-3f), -1f, 1f));
        if (step != _vpsStep)
        {
            _vpsStep = step;
            GD.Print($"visuals player shots: {d:0} m from the player at {feet.X:0.#},{feet.Y:0.#},{feet.Z:0.#}; camera {cam.X:0.#},{cam.Y:0.#},{cam.Z:0.#}{(found ? "" : " (no clear line of sight)")}");
        }
    }

    /// <summary>The drawn character models: the own and every other player's.</summary>
    int VisualsModels(List<CharacterViewer> list)
    {
        if (_local is not null) list.Add(_local);
        foreach (var m in _remotes.Values) list.Add(m);
        return list.Count;
    }

    static readonly float? VisualsScale = Array.IndexOf(OS.GetCmdlineUserArgs(), "--visuals-scale3d") is var i and >= 0 && i + 1 < OS.GetCmdlineUserArgs().Length
        && float.TryParse(OS.GetCmdlineUserArgs()[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var f) && f is > 0.25f and <= 2f ? f : null;

    void VisualsScale3D()
    {
        if (VisualsScale is not { } sc || GetViewport() is not { } vp) return;
        vp.Scaling3DMode = Viewport.Scaling3DModeEnum.Bilinear;
        vp.Scaling3DScale = sc;
        var size = vp.GetVisibleRect().Size;
        GD.Print($"visuals scale3d: {sc:0.###} on a {size.X:0}x{size.Y:0} window = {size.X * sc:0}x{size.Y * sc:0} 3D pixels (test aid)");
    }
}
