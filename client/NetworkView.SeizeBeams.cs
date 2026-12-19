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
        /// <summary>Review L1: after a start that failed (the effect missing, the ambient pool full) the next try waits until then (seconds of <see cref="Now"/>); one error line per beam and effect.</summary>
        public double RetryAt;
        public string Failed = "";
    }

    /// <summary><c>--old-point-beams</c> (restore switch, classic-ui-1210 M5): the point effects drawn by the general reading again (no light shaft, only the pad's ring).</summary>
    public static readonly bool OldPointBeams = OS.GetCmdlineUserArgs().Contains("--old-point-beams");

    /// <summary><c>--old-point-red</c> (restore switch, classic-ui-1210 M5f): the enemy-held point's red shaft at the data's colour again (dimmer than the gold one).</summary>
    public static readonly bool OldPointRed = OS.GetCmdlineUserArgs().Contains("--old-point-red");

    /// <summary><c>--old-point-shaft</c> (restore switch, fog-glow-1218 T3): on Mapmaker maps the point effect at the cylinder's centre and its shaft at the data's length again.</summary>
    public static readonly bool OldPointShaft = OS.GetCmdlineUserArgs().Contains("--old-point-shaft");

    /// <summary>The wait before a failed beam start is tried again (ours).</summary>
    const double BeamRetrySeconds = 5.0;

    readonly List<PointBeam> _pointBeams = new();
    (float, float, float, uint, int) _beamTuning;

    static double Now => Time.GetTicksMsec() / 1000.0;

    /// <summary>Per frame after <see cref="UpdateSeize"/>: starts, swaps, tunes and hides the points' beams.</summary>
    void UpdateSeizeBeams()
    {
        var layout = _client?.Scoreboard?.Seize;
        var points = _hudView?.Data.Points;
        var opt = HudOptions.Current;
        if (SeizeGround && layout is not null && _hudView is { PointIconsNew: true }) PointBanners.Textures(opt.Points.Wear);   // review L4: warms the NEW banners off the draw path at match load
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
        string? mapName = _client?.MapName;
        bool shaftOnFloor = PointShaft.IsMapmakerMap(mapName) && !OldPointShaft;   // fog-glow-1218 T3: Mapmaker maps only (owner card 2026-12-19)
        for (int i = 0; i < _pointBeams.Count; i++)
        {
            var b = _pointBeams[i];
            var info = layout.Points[i];
            var rel = i < points!.Count ? points[i].Owner : Hud.Rel.None;
            string name = rel switch { Hud.Rel.Own => PointFxDefend, Hud.Rel.Enemy => PointFxCapture, _ => PointFxNeutral };
            var origin = _gameSpace!.Transform * new Vector3(info.Center.X, info.Center.Y, PointShaft.Base(info.Center.Z, info.HalfHeight, shaftOnFloor));
            bool moved = b.Name != name || b.Origin.DistanceSquaredTo(origin) > 0.01f;
            if (b.Effect is null || b.Effect.Dead || moved)
            {
                if (b.Effect is null && !moved && Now < b.RetryAt) continue;   // a failed start waits (review L1)
                StopBeam(b);
                b.Name = name; b.Origin = origin;
                b.Effect = _fx!.Play(name, origin, Basis.Identity, PointFxScale, null, null, 0f, 0.0, true, -1, ambient: true);
                if (b.Effect is null)
                {
                    b.RetryAt = Now + BeamRetrySeconds;
                    if (b.Failed != name) { b.Failed = name; GD.PrintErr($"seize ground: point beam {name} did not start (effect missing or the ambient pool full); trying again every {BeamRetrySeconds:0} s"); }
                    continue;
                }
                b.Failed = ""; b.RetryAt = 0;
                b.Effect.PointColumn = !OldPointBeams;   // classic-ui-1210 M5: the light shaft drawn (FxEffect.PointColumn)
            }
            if (b.Effect is not { } fx) continue;
            fx.Hidden = false;
            float width = pts.BeamWidth, height = pts.BeamHeight;
            fx.Scale = PointFxScale * width;
            fx.BeamScale = height / MathF.Max(0.05f, width);
            fx.ColumnSpan = PointShaft.SpanFor(mapName, info.Center.Z, info.HalfHeight, height, OldPointShaft);   // fog-glow-1218 T3: floor to icon on Mapmaker maps; null elsewhere
            fx.Opacity = pts.BeamIntensity / PointHudSettings.Default.BeamIntensity;   // 80 % (the default) is the effect's own strength
            fx.OpacityOnce = true;
            var slot = rel == Hud.Rel.Own ? PointSlot.HeldOurs : rel == Hud.Rel.Enemy ? PointSlot.HeldEnemy : PointSlot.None;
            if (slot != PointSlot.None && (tintAll || pts.Override(slot) != 0))
            {
                uint c = pts.Resolve(slot, pair);
                fx.Tint = new Color(((c >> 24) & 0xFF) / 255f, ((c >> 16) & 0xFF) / 255f, ((c >> 8) & 0xFF) / 255f);
            }
            else fx.Tint = null;
            // classic-ui-1210 M5f (owner 2026-12-12, the red shaft "readable like the gold one"; review F1): the enemy-held shaft's factor from the two colours drawn now (each key after its
            // slot's tint), so about 2.12 at ORIGINAL and about 1 where the set's enemy colour is already as bright as its ally colour.
            fx.ColumnBoost = name == PointFxCapture && !OldPointRed ? PointHudRules.RedShaftFactor(SlotTint(PointSlot.HeldOurs), SlotTint(PointSlot.HeldEnemy)) : 1f;
        }
        int started = 0;
        foreach (var b in _pointBeams) if (b.Effect is not null) started++;
        uint? SlotTint(PointSlot s) => tintAll || pts.Override(s) != 0 ? pts.Resolve(s, pair) : null;
        var tuning = (pts.BeamWidth, pts.BeamHeight, pts.BeamIntensity, pair.Ally ^ pair.Enemy, started);
        if (tuning != _beamTuning && started > 0) { _beamTuning = tuning; GD.Print($"seize ground: point beams ({started} of {_pointBeams.Count} started): the install's mp_neutral / mp_defend / mp_captured at scale {PointFxScale * pts.BeamWidth:F2}, beam length x{pts.BeamHeight / MathF.Max(0.05f, pts.BeamWidth):F2}, strength {pts.BeamIntensity:P0}"); }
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
