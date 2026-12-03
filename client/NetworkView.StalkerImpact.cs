using System;
using System.IO;
using Godot;
using SmClient.ImpactRules;
using SmNet;
using SmSim;

namespace SmClient;

/// <summary>
/// stalker-impact (owner, 2026-12-01: "make the stalker on hit flash effect be 1.5x the bolter. its currently far too large."; client presentation only): the Stalker Bolter's impact effects are scaled by
/// <see cref="StalkerImpactRules.Scale"/> wherever the broken-ceramite container or the map crater plays: <c>FxImpact</c> (the map crater in every mode; a body hit with no player victim, since a body or head hit
/// on an identified player draws no container), and the Extras sites on Musou Mode's and Warfront's enemies (<c>OrkBloodHit</c>'s Chaos Marine branch, <c>MusouFx</c>'s enemy hit, <c>MusouContact</c>'s
/// predicted own hit); the Orks' own flesh entry with the original blood on is not scaled. <c>--old-stalker-impact</c> restores the sizes before.
/// Capture aids for the comparison (with <c>--observe --bolt-fx-demo &lt;wargear&gt; --bolt-fx-range &lt;m&gt;</c>): <c>--bolt-fx-wall</c> (the demo's shot strikes the nearest wall beside the first living player,
/// the camera that many metres in front of it on the wall's normal), <c>--bolt-fx-stills &lt;dir&gt;</c> (a PNG of the frame before each demo shot and of the next <c>--bolt-fx-still-frames</c>, default 12, frames),
/// <c>--stalker-impact-area</c> (the area reading: 1.5 times the area instead of the width).
/// </summary>
public partial class NetworkView
{
    bool? _oldStalkerImpact, _stalkerImpactArea;
    bool OldStalkerImpact => _oldStalkerImpact ??= CmdFlag(StalkerImpactRules.RestoreFlag);
    bool StalkerImpactArea => _stalkerImpactArea ??= CmdFlag(StalkerImpactRules.AreaAidFlag);

    /// <summary>The factor on an impact effect of <paramref name="wargear"/>'s shot (1 for every weapon but the Stalker Bolter).</summary>
    float StalkerImpactScale(string wargear, ShotHit hit, bool? armourUp) => StalkerImpactRules.Scale(wargear, hit, armourUp, OldStalkerImpact, StalkerImpactArea);

    // ---- capture aids ----

    bool? _boltFxWall;
    bool BoltFxWallOn => _boltFxWall ??= CmdFlag("bolt-fx-wall");
    (System.Numerics.Vector3 Point, System.Numerics.Vector3 Normal, int Surface, System.Numerics.Vector3 Eye, System.Numerics.Vector3 Shooter)? _bfWall;
    bool _bfWallSearched;

    /// <summary>
    /// <c>--bolt-fx-wall</c>: the nearest wall within 30 m of <paramref name="v"/>'s chest (24 directions), whose normal leaves <paramref name="range"/> m of open line in front of it, its point slid 2.5-5 m along the
    /// same flat wall so the player is off the camera's line: its point, normal, surface, the eye there and the shooter (game space; the shooter 18 m off at about 50 degrees from the normal, out of the view, so
    /// the muzzle flash and its light stay out of the frame; the eye when no side is open). Searched once.
    /// </summary>
    (System.Numerics.Vector3 Point, System.Numerics.Vector3 Normal, int Surface, System.Numerics.Vector3 Eye, System.Numerics.Vector3 Shooter)? BoltFxWallFor(PlayerState v, float range)
    {
        if (_bfWallSearched) return _bfWall;
        if (_client?.Collision is not { } world) return null;
        _bfWallSearched = true;
        var chest = v.Position + new System.Numerics.Vector3(0f, 0f, 1.45f);
        float bestDistance = float.MaxValue;
        for (int k = 0; k < 24; k++)
        {
            float a = k * MathF.Tau / 24f;
            var dir = new System.Numerics.Vector3(MathF.Cos(a), MathF.Sin(a), 0f);
            if (world.Weapons.Raycast(chest, dir, 30f) is not { } hit || hit.Distance >= bestDistance) continue;
            var n = System.Numerics.Vector3.Dot(hit.Normal, dir) > 0f ? -hit.Normal : hit.Normal;
            if (MathF.Abs(n.Z) > 0.35f) continue;
            n = System.Numerics.Vector3.Normalize(new System.Numerics.Vector3(n.X, n.Y, 0f));
            var start = hit.Point + n * 0.05f;
            if (world.Weapons.Raycast(start, n, range) is not null) continue;   // the camera's line to the wall must be open
            var up = new System.Numerics.Vector3(0f, 0f, 0.2f);
            var tangent = new System.Numerics.Vector3(-n.Y, n.X, 0f);
            (System.Numerics.Vector3 Point, System.Numerics.Vector3 Normal, int Surface, System.Numerics.Vector3 Eye, System.Numerics.Vector3 Shooter)? pick = null;
            foreach (float d in new[] { 3.5f, -3.5f, 5f, -5f, 2.5f, -2.5f })
            {
                // the same flat wall there: a short ray back onto it meets it square on, and the camera's line from it is open
                if (world.Weapons.Raycast(hit.Point + tangent * d + n * 0.6f, -n, 1.5f) is not { } side) continue;
                var sn = System.Numerics.Vector3.Dot(side.Normal, n) < 0f ? -side.Normal : side.Normal;
                if (System.Numerics.Vector3.Dot(sn, n) < 0.95f || world.Weapons.Raycast(side.Point + n * 0.05f, n, range) is not null) continue;
                var shooter = side.Point + up + n * range;   // fallback: from the eye
                foreach (float s in new[] { MathF.Sign(d), -MathF.Sign(d) })
                {
                    var toShooter = System.Numerics.Vector3.Normalize(n + tangent * (1.2f * s));
                    if (world.Weapons.Raycast(side.Point + n * 0.05f, toShooter, 18f) is null) { shooter = side.Point + toShooter * 18f + new System.Numerics.Vector3(0f, 0f, 0.3f); break; }
                }
                pick = (side.Point, n, world.Weapons.MaterialOf(side.Triangle), side.Point + n * range + up, shooter);
                break;
            }
            if (pick is null) continue;
            bestDistance = hit.Distance;
            _bfWall = pick;
        }
        GD.Print(_bfWall is { } w ? $"bolt-fx-wall: wall at {w.Point} normal {w.Normal} surface {w.Surface} ({_catalogue?.SurfaceName(w.Surface)}), eye {w.Eye}, shooter {w.Shooter}, {range:F1} m" : "bolt-fx-wall: no wall with an open line found");
        return _bfWall;
    }

    bool? _boltFxNoModelFlash;
    /// <summary><c>--bolt-fx-no-model-flash</c> (capture aid, only with <c>--bolt-fx-demo</c>): a shot on a player draws no model flash (<c>CharacterFlashHit</c>), so a still holds the impact effect alone.</summary>
    bool BoltFxNoModelFlash => _boltFxNoModelFlash ??= BoltFxDemoOn && CmdFlag("bolt-fx-no-model-flash");
    Vector3? _bfOffAxis;

    /// <summary>
    /// <c>--bolt-fx-off-axis &lt;deg&gt;</c> (capture aid, with <c>--bolt-fx-range</c>): the at-range player demo's shot comes from a shooter turned that many degrees about the victim off the camera's line (the first
    /// side with an open line), so the muzzle flash and its light stay out of the scoped view; <paramref name="toShooter"/> (the camera's side) without the flag or an open side. Chosen once.
    /// </summary>
    Vector3 BoltFxOffAxisDir(Vector3 chest, Vector3 toShooter, float range)
    {
        if (_bfOffAxis is { } known) return known;
        float deg = CmdFloat("bolt-fx-off-axis");
        _bfOffAxis = toShooter;
        if (!float.IsFinite(deg) || deg == 0f || _client?.Collision is not { } world) return toShooter;
        foreach (float s in new[] { 1f, -1f })
        {
            var d = toShooter.Rotated(Vector3.Up, s * deg * MathF.PI / 180f).Normalized();
            if (world.Weapons.Raycast(ToNum(chest), ToNum(d), range) is not null) continue;
            _bfOffAxis = d;
            GD.Print($"bolt-fx-off-axis: shooter turned {s * deg:F0} deg, open {range:F0} m line");
            return d;
        }
        GD.Print($"bolt-fx-off-axis: no open side at {deg:F0} deg; the shot comes from the camera's side");
        return toShooter;
    }

    bool? _boltFxClear;
    float? _bfClearTurn;

    /// <summary>
    /// <c>--bolt-fx-clear</c> (with <c>--bolt-fx-range</c>): the demo shooter's turn about the victim (radians, as <c>--bolt-fx-angle</c> sets it) nearest to <paramref name="turn"/> whose line from his chest to the shooter
    /// <paramref name="range"/> m away is open (24 directions), so the camera at the shooter's eye sees the hit in an open area; chosen once.
    /// </summary>
    float BoltFxClearTurn(PlayerState v, float range, float turn)
    {
        if (!(_boltFxClear ??= CmdFlag("bolt-fx-clear")) || !float.IsFinite(range) || range <= 1f || _client?.Collision is not { } world) return turn;
        if (_bfClearTurn is { } known) return known;
        var chest = v.Position + new System.Numerics.Vector3(0f, 0f, 1.45f);
        for (int k = 0; k < 24; k++)
        {
            float t = turn + (k % 2 == 0 ? 1f : -1f) * ((k + 1) / 2) * MathF.Tau / 24f;
            // the demo's shooter direction in Godot space (sin t, 0, -cos t) is game (sin t, cos t, 0)
            var dir = new System.Numerics.Vector3(MathF.Sin(t), MathF.Cos(t), 0f);
            if (world.Weapons.Raycast(chest, dir, range + 1f) is not null) continue;
            _bfClearTurn = t;
            GD.Print($"bolt-fx-clear: turn {t * 180f / MathF.PI:F0} deg has an open {range:F0} m line");
            return t;
        }
        _bfClearTurn = turn;
        GD.Print($"bolt-fx-clear: no open {range:F0} m line found; the demo's turn is kept");
        return turn;
    }

    /// <summary><c>--bolt-fx-wall</c>: holds the camera on the wall and fires the demo shot at it every 2.4 s; returns false when there is no wall.</summary>
    bool BoltFxWallDemo(PlayerState v, string name)
    {
        float range = CmdFloat("bolt-fx-range") is var r && float.IsFinite(r) && r > 1f ? r : 15f;
        if (_camera is null || _config is null || BoltFxWallFor(v, range) is not { } wall) return false;
        var point = ToGodot(wall.Point);
        var eye = ToGodot(wall.Eye);
        _camera.GlobalTransform = new Transform3D(Basis.LookingAt((point - eye).Normalized(), Vector3.Up), eye);
        _camera.Fov = CmdFloat("bolt-fx-fov") is var fv && float.IsFinite(fv) && fv > 0f ? fv : 20f;
        BoltFxStillsFrame();
        if (_connectedFor - _boltFxDemoAt < 2.4) return true;
        int index = -1;
        for (int i = 0; i < _config.Weapons.Count; i++) if (_config.Weapons[i].Name.Equals(name, StringComparison.OrdinalIgnoreCase)) { index = i; break; }
        if (index < 0 || FxWeapon(name) is not { } w) { if (_boltFxDemoShots++ == 0) GD.Print($"  bolt-fx-demo: no weapon '{name}'"); return true; }
        if (!BoltFxStillsBefore()) return true;   // the frame before the shot is saved first
        _boltFxDemoAt = _connectedFor;
        var from = ToGodot(wall.Shooter);   // off to the side, out of the view (the eye when no side was open)
        var dir = (point - from).Normalized();
        FxShot(-999, _config.Weapons[index], w, index, 0, point, ShotHit.World, wall.Surface, DirToGodot(wall.Normal).Normalized(), dir, ToGame(from - dir * 0.9f), own: false, -1, null, rayOrigin: from, rayDir: dir);
        _boltFxDemoShots++;
        BoltFxStillsShot();
        GD.Print($"t {_connectedFor:F1} s: bolt-fx-demo wall shot {_boltFxDemoShots} of {name} at {range:F1} m");
        return true;
    }

    string? _bfStillsDir;
    int _bfStillShot = -1, _bfStillFrame = -1;
    bool _bfStillBefore;

    /// <summary>
    /// The folder of <c>--bolt-fx-stills</c>, or empty (never inside the repository: the capture shows original assets). Only an absolute path is taken; a relative one is refused (it would land under the
    /// client's working folder, inside the repository), with a line in the log.
    /// </summary>
    string? BoltFxStillsDir => _bfStillsDir ??= BoltFxStillsFolder(CmdArg("bolt-fx-stills"));

    static string BoltFxStillsFolder(string? d)
    {
        if (d is not { Length: > 0 } || d.StartsWith("--", StringComparison.Ordinal)) return "";
        if (Path.IsPathFullyQualified(d)) return Path.GetFullPath(d);
        GD.Print($"bolt-fx-stills: '{d}' is not an absolute path; no stills are saved (give a folder outside the repository)");
        return "";
    }

    void BoltFxStillSave(string tag)
    {
        if (string.IsNullOrEmpty(BoltFxStillsDir) || DisplayServer.GetName() == "headless") return;
        Directory.CreateDirectory(BoltFxStillsDir);
        string path = Path.Combine(BoltFxStillsDir, $"shot{_bfStillShot:00}_{tag}.png");
        var err = GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print(err == Error.Ok ? $"BFSTILL {tag} shot {_bfStillShot} t {_connectedFor:F3} -> {path}" : $"BFSTILL failed {path}");
    }

    /// <summary>Saves the frame before the next demo shot once; true when the shot may go.</summary>
    bool BoltFxStillsBefore()
    {
        if (string.IsNullOrEmpty(BoltFxStillsDir) || _bfStillFrame >= 0) return _bfStillFrame < 0;
        if (_bfStillBefore) { _bfStillBefore = false; return true; }
        _bfStillShot++;
        BoltFxStillSave("base");
        _bfStillBefore = true;
        return false;
    }

    /// <summary>A demo shot went out: the following frames are saved.</summary>
    void BoltFxStillsShot() { if (!string.IsNullOrEmpty(BoltFxStillsDir)) _bfStillFrame = 0; }

    /// <summary>
    /// <c>--bolt-fx-stills</c> on a hit that is not the bolt demo's (the scripted Musou gore feed's shot hits): the viewport still holds the last frame drawn without the hit, saved as the base, and the next
    /// frames follow (<see cref="BoltFxStillsFrame"/>, which the feed's frame calls). A hit while frames are still being saved is skipped.
    /// </summary>
    void BoltFxStillsOnHit()
    {
        if (string.IsNullOrEmpty(BoltFxStillsDir) || _bfStillFrame >= 0) return;
        _bfStillShot++;
        BoltFxStillSave("base");
        _bfStillFrame = 0;
    }

    /// <summary>Each frame: saves the frames after a demo shot.</summary>
    void BoltFxStillsFrame()
    {
        if (_bfStillFrame < 0) return;
        int frames = CmdFloat("bolt-fx-still-frames") is var f && float.IsFinite(f) && f >= 1f ? (int)f : 12;
        BoltFxStillSave($"f{_bfStillFrame:00}");
        if (++_bfStillFrame >= frames) _bfStillFrame = -1;
    }
}
