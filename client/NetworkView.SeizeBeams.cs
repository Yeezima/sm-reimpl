using System;
using System.Collections.Generic;
using Godot;
using SmClient.Customizer.Model;
using SmNet;
using SmSim;

namespace SmClient;

/// <summary>
/// seize-point-hud-1208 (owner 2026-12-08: "keep the tall light glow"): each Seize Ground point's light beam and pad glow are the original's own effects from the install (<em>original asset loaded</em>):
/// the point entity <c>waaagh_banner_objective</c> binds <c>mp_neutral</c> (a neutral point), <c>mp_defend</c> (its "capture" action: a point the viewer's side must take, enemy held) and
/// <c>mp_captured</c> (its "defend" action: a point the viewer's side holds), all at scale 2.5 (<c>ebps.oppc</c>; docs/discovery.md "Point entity"). Each looping effect stands on the pad's centre and is
/// swapped when the point's owner changes for the viewer. The HUD editor's beam height, width and strength scale its beams' length (<see cref="FxEffect.BeamScale"/>), the whole effect and its opacity
/// (ours). Under a team colour set other than ORIGINAL (or a held-colour override) the captured / defend effect is tinted with the held colour (ours: one colour treatment, the effect's own hue
/// replaced). Hidden with the HUD (Hide HUD, <c>--no-hud</c>, the point markers' switch) and with <c>--old-point-markers</c> (none before).
/// </summary>
public partial class NetworkView
{
    /// <summary>The point entity's effects (original data names).</summary>
    public const string PointFxNeutral = "mp_neutral", PointFxCapture = "mp_defend", PointFxDefend = "mp_captured";
    /// <summary>The point entity's effect scale (<c>ebps.oppc</c>, all three actions).</summary>
    const float PointFxScale = 2.5f;

    sealed class PointBeam
    {
        public FxEffect? Effect;
        public string Name = "";
        public Vector3 Origin;
    }

    readonly List<PointBeam> _pointBeams = new();
    (float, float, float, uint) _beamTuning;

    /// <summary>Per frame after <see cref="UpdateSeize"/>: starts, swaps, tunes and hides the points' beams.</summary>
    void UpdateSeizeBeams()
    {
        var layout = _client?.Scoreboard?.Seize;
        var points = _hudView?.Data.Points;
        var opt = HudOptions.Current;
        bool show = SeizeGround && _client?.Status == ClientStatus.Connected && layout is not null && points is not null && _fx is { IsReady: true } && _gameSpace is not null
            && HudShown && opt.IsShown(HudElement.PointMarkers) && !Hud.OldPointMarkers;
        if (!show)
        {
            foreach (var b in _pointBeams) if (b.Effect is { } e) e.Hidden = true;
            if (layout is null || _fx is not { IsReady: true }) StopPointBeams();
            return;
        }
        while (_pointBeams.Count > layout!.Points.Length) { StopBeam(_pointBeams[^1]); _pointBeams.RemoveAt(_pointBeams.Count - 1); }
        while (_pointBeams.Count < layout.Points.Length) _pointBeams.Add(new PointBeam());
        var pts = opt.Points;
        var pair = opt.TeamPair;
        bool tintAll = opt.Colours != TeamColourSet.Original;
        for (int i = 0; i < _pointBeams.Count; i++)
        {
            var b = _pointBeams[i];
            var info = layout.Points[i];
            var rel = i < points!.Count ? points[i].Owner : Hud.Rel.None;
            string name = rel switch { Hud.Rel.Own => PointFxDefend, Hud.Rel.Enemy => PointFxCapture, _ => PointFxNeutral };
            var origin = _gameSpace!.Transform * new Vector3(info.Center.X, info.Center.Y, info.Center.Z);
            if (b.Effect is null || b.Effect.Dead || b.Name != name || b.Origin.DistanceSquaredTo(origin) > 0.01f)
            {
                StopBeam(b);
                b.Name = name; b.Origin = origin;
                b.Effect = _fx!.Play(name, origin, Basis.Identity, PointFxScale, null, null, 0f, 0.0, true, -1, ambient: true);
                _beamTuning = default;
            }
            if (b.Effect is not { } fx) continue;
            fx.Hidden = false;
            float width = pts.BeamWidth, height = pts.BeamHeight;
            fx.Scale = PointFxScale * width;
            fx.BeamScale = height / MathF.Max(0.05f, width);
            fx.Opacity = pts.BeamIntensity / PointHudSettings.Default.BeamIntensity;   // 80 % (the default) is the effect's own strength
            fx.OpacityOnce = true;
            var slot = rel == Hud.Rel.Own ? PointSlot.HeldOurs : rel == Hud.Rel.Enemy ? PointSlot.HeldEnemy : PointSlot.None;
            if (slot != PointSlot.None && (tintAll || pts.Override(slot) != 0))
            {
                uint c = pts.Resolve(slot, pair);
                fx.Tint = new Color(((c >> 24) & 0xFF) / 255f, ((c >> 16) & 0xFF) / 255f, ((c >> 8) & 0xFF) / 255f);
            }
            else fx.Tint = null;
        }
        var tuning = (pts.BeamWidth, pts.BeamHeight, pts.BeamIntensity, pair.Ally ^ pair.Enemy);
        if (tuning != _beamTuning) { _beamTuning = tuning; GD.Print($"seize ground: point beams ({_pointBeams.Count}): the install's mp_neutral / mp_defend / mp_captured at scale {PointFxScale * pts.BeamWidth:F2}, beam length x{pts.BeamHeight / MathF.Max(0.05f, pts.BeamWidth):F2}, strength {pts.BeamIntensity:P0}"); }
    }

    static void StopBeam(PointBeam b)
    {
        if (b.Effect is { } e && !e.Dead) e.Life = Math.Min(e.Life, e.Age);   // ends at the player's next step (EyeGlow's way)
        b.Effect = null; b.Name = "";
    }

    void StopPointBeams()
    {
        foreach (var b in _pointBeams) StopBeam(b);
        _pointBeams.Clear();
    }
}
