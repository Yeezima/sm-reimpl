using System;
using System.Collections.Generic;
using Godot;
using SmNet;
using SmSim;
using SmClient.Customizer.Model;

namespace SmClient;

// capture-feedback-1220 (owner 2026-12-20, cards "Above the score box" and "Mockup and build at once"; owner-approved mockup bar.png and its notes; ours): the capture group above the Seize Ground
// score box while the local living player stands on a point being captured, neutralised or contested: the point's letter on the neutral plate, the word centred over the bar, and the bar whose fill
// takes the HUD point colour slots (the Team colours setting and the HUD editor's overrides). Both Classic profiles (an "ours" HUD change, not an Extras feature). What it shows is CaptureBarRules
// (src/SmNet, tested); this draws it in the score box's HUD part. --no-capture-bar removes it; --hud-capture-demo shows it for screenshots.
public sealed partial class Hud
{
    /// <summary><c>--no-capture-bar</c> (rollback switch, capture-feedback-1220): no capture bar above the score box, as before 2026-12-20.</summary>
    public static readonly bool NoCaptureBar = Array.IndexOf(OS.GetCmdlineUserArgs(), "--no-capture-bar") >= 0;

    /// <summary><c>--hud-capture-demo capturing|neutralising|contested[,fill]</c> (screenshot aid, not saved): the group in that state over any Seize Ground HUD with a living player.</summary>
    static readonly string? CaptureDemoArg = ReadCaptureDemoArg();

    static string? ReadCaptureDemoArg()
    {
        var args = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(args, "--hud-capture-demo");
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    /// <summary>The index of the Seize Ground point the local living player stands in (-1: none); <see cref="NetworkView"/> sets it every frame.</summary>
    public int CapturePoint { get; set; } = -1;

    /// <summary>
    /// The group's geometry (approved mockup, virtual units at HUD scale 100 %, 1080 high): the bar 236 x 10 with a 2 px rim, the letter plate 24 x 24 (chamfer 5, rim 1.5) 6 px left of it (the
    /// group 266 wide, centred over the score frame), the word and the letter 16 px (the edge-pin word level, <see cref="PointHudRules.PinWordSize"/>) with outline 3, the word's baseline 5 above the
    /// bar, the bar's centre 75 over the score frame's top (y 812 at 1080 in the default layout: about 20 px over the point row's letters), or 40 under its bottom when the box sits at the top edge.
    /// </summary>
    public const float CaptureBarWidth = 236f, CaptureBarHeight = 10f, CaptureBarRim = 2f, CapturePlate = 24f, CapturePlateGap = 6f, CaptureWordGap = 5f,
        CaptureBarOverFrame = 75f, CaptureBarUnderFrame = 40f, CaptureTopMargin = 12f, CaptureClearGap = 6f;
    /// <summary>The bar's place when the score frame was not drawn (the centred box, the old HUD): the group's centre x and the bar centre's height over the screen's bottom.</summary>
    static readonly Vector2 CaptureBarFallback = new(376f, 268f);
    /// <summary>Bone white of the word and the letter (mockup: 0.97, 0.96, 0.91).</summary>
    static readonly Color CaptureBone = new(0.97f, 0.96f, 0.91f);

    /// <summary>The group's last drawn state (captures and the log read it).</summary>
    public CaptureBarState LastCaptureBar { get; private set; } = CaptureBarState.Hidden;

    /// <summary><c>--log-capture-bar</c> (test aid): a <c>CAPTURE BAR</c> line whenever the bar's word, point or fill side changes, and every 1 s while it shows (HUD clock, point, word, fill, box).</summary>
    static readonly bool LogCaptureBar = Array.IndexOf(OS.GetCmdlineUserArgs(), "--log-capture-bar") >= 0;
    (CaptureBarPhase Phase, int Point, Team Side) _capLogged = (CaptureBarPhase.Hidden, -1, Team.None);
    double _capLogAt;

    void LogCaptureBarLine(CaptureBarState state, int point, string letter, Rect2 box)
    {
        if (!LogCaptureBar) return;
        bool hidden = state.Phase == CaptureBarPhase.Hidden;
        var key = hidden ? (CaptureBarPhase.Hidden, -1, Team.None) : (state.Phase, point, state.FillSide);
        if (key == _capLogged && (hidden || _time < _capLogAt)) return;
        _capLogged = key;
        _capLogAt = _time + 1.0;
        GD.Print($"CAPTURE BAR t {_time:F2} point {letter} {(hidden ? "hidden" : state.Word)} fill {state.Fill:F3} side {state.FillSide}{(state.FillHeld ? " held" : "")} box {box.Position.X:F0},{box.Position.Y:F0} {box.Size.X:F0}x{box.Size.Y:F0}");
    }

    /// <summary>The group (SegPoints, no recolour: the fill is the slot's colour, once), in the score box's part: its place and scale from the HUD options.</summary>
    void DrawCaptureProgress(Vector2 vs)
    {
        LastCaptureBar = CaptureBarState.Hidden;
        DrawCaptureBarCore(vs);
        if (LastCaptureBar.Phase == CaptureBarPhase.Hidden) LogCaptureBarLine(LastCaptureBar, -1, "-", default);
    }

    void DrawCaptureBarCore(Vector2 vs)
    {
        var d = Data;
        if (NoCaptureBar || !d.Seize || !d.Teams || d.NoScorePanel || !d.Alive || d.Spectating || d.ClassicDeathUp) return;
        if (!SmClient.ImpactRules.PlayerHitFxRules.Classic(Content)) return;   // Classic PvP, both profiles (Musou Mode's own HUD has its on-point line)
        int i = CapturePoint;
        string letter;
        CaptureBarState state;
        if (CaptureDemoArg is not null)
        {
            if (CaptureBarRules.Demo(CaptureDemoArg, d.OwnTeam) is not { } demo) return;
            state = demo;
            if (i < 0 || i >= d.Points.Count) i = d.Points.Count > 1 ? 1 : d.Points.Count - 1;
            letter = i >= 0 ? d.Points[i].Letter : "B";
        }
        else
        {
            if (i < 0 || i >= d.Points.Count) return;
            var p = d.Points[i];
            var view = new ControlPointView(p.OwnerTeam, TeamOf(p.Side, d.OwnTeam), p.Progress, p.Contested);
            bool moving = _pointTrack.TryGetValue(p.Letter, out var t) && _time - t.ChangedAt <= WorkingHold;
            state = CaptureBarRules.Of(view, d.OwnTeam, onPoint: true, moving);
            letter = p.Letter;
        }
        if (state.Phase == CaptureBarPhase.Hidden) return;
        LastCaptureBar = state;

        BeginPart(HudPart.MatchBar);
        float cx, cy;
        if (_lastScorePanel is { Frame.Length: 4 } probe)
        {
            float top = MathF.Min(MathF.Min(probe.Frame[0].Y, probe.Frame[1].Y), MathF.Min(probe.Frame[2].Y, probe.Frame[3].Y));
            float bottom = MathF.Max(MathF.Max(probe.Frame[0].Y, probe.Frame[1].Y), MathF.Max(probe.Frame[2].Y, probe.Frame[3].Y));
            cx = probe.FrameCentreX != 0f ? probe.FrameCentreX : (probe.Frame[0].X + probe.Frame[1].X) / 2f;
            // Mockup Q4: the group belongs to the score panel's part; when the box sits at the top edge it flips under the box. QA defect 1 (capture-feedback-1220): with parts moved in the
            // HUD editor, the group also keeps clear of the other parts' boxes (CaptureBarPlace, tested), in the virtual space; at the default layout the place is unchanged.
            cy = CaptureCentreY(top - CaptureBarOverFrame, bottom + CaptureBarUnderFrame, cx, vs);
        }
        else { cx = CaptureBarFallback.X; cy = vs.Y - CaptureBarFallback.Y; }
        float groupLeft = cx - (CapturePlate + CapturePlateGap + CaptureBarWidth) / 2f;
        var box = new Rect2(groupLeft + CapturePlate + CapturePlateGap, cy - CaptureBarHeight / 2f, CaptureBarWidth, CaptureBarHeight);
        LogCaptureBarLine(state, i, letter, box);

        // Mockup Q5: only CONTESTED pulses, the whole group (the point markers' 1 s pulse at the editor's speed, never under 35 %); capturing and neutralising are steady.
        // review-1 F4: each piece's share floored at 35 % (PointHudRules.ShareFloored, as the point markers' bar), not share x pulse.
        float a = state.Phase == CaptureBarPhase.Contested ? PointHudRules.PulseShown(ContestPulseNow, 1f) : 1f;
        float S(float share) => state.Phase == CaptureBarPhase.Contested ? PointHudRules.ShareFloored(share, a) : share;
        int size = PointHudRules.PinWordSize;

        // The letter plate: the neutral plate of the ORIGINAL marker (dark fill, chamfer 5, light rim), the letter in bone white.
        var plate = new Vector2(groupLeft + CapturePlate / 2f, cy);
        Poly(Chamfered(groupLeft, cy - CapturePlate / 2f, CapturePlate, CapturePlate, 5f), new Color(0.03f, 0.03f, 0.03f, S(CaptureBarRules.PlateFillShare)), new Color(0.75f, 0.75f, 0.75f, S(CaptureBarRules.PlateRimShare)), 1.5f);
        Txt(letter, plate.X, plate.Y + 0.36f * size, size, new Color(CaptureBone, a), 0, 3, 2);

        // The word: centred over the bar, bone white in every state (mockup Q2).
        Txt(state.Word, box.Position.X + CaptureBarWidth / 2f, box.Position.Y - CaptureWordGap, size, new Color(CaptureBone, a), 0, 3, 2);

        // The bar: Hud.Bar's look (dark track grown 1.5, rim 2), a flat fill from the left and a 2 px tick at its moving end, the fill lifted 60 % toward white (no full stop: HudRedrawTests reads a word, a dot and a draw call as a call through another object)
        DrawRect(box.Grow(1.5f), new Color(0.04f, 0.04f, 0.04f, S(CaptureBarRules.TrackShare)));
        if (state.Fill > 0f && state.FillSide != Team.None)
        {
            var fill = PC(SlotOf(state.FillSide, state.FillHeld, d.OwnTeam));
            float w = CaptureBarWidth * Math.Clamp(state.Fill, 0f, 1f);
            DrawRect(new Rect2(box.Position, new Vector2(w, CaptureBarHeight)), new Color(fill, a));
            if (w >= 2f) DrawRect(new Rect2(box.Position.X + w - 2f, box.Position.Y, 2f, CaptureBarHeight), new Color(fill.Lerp(Colors.White, 0.6f), a));
        }
        DrawRect(box, new Color(0.73f, 0.70f, 0.63f, S(CaptureBarRules.RimShare)), false, CaptureBarRim);
        EndPart();
    }

    /// <summary>The parts the capture group keeps clear of (every movable part but its own).</summary>
    static readonly HudPart[] CaptureClearOf = [HudPart.Vitals, HudPart.ScoreBox, HudPart.WeaponBox, HudPart.Prompts, HudPart.KillFeed];

    /// <summary>The bar centre's height in the score box's part (local units) from its places over and under the frame: <see cref="CaptureBarPlace.CentreY"/> in the virtual space.</summary>
    float CaptureCentreY(float aboveLocal, float belowLocal, float cxLocal, Vector2 vs)
    {
        var pl = PlacementOf(HudPart.MatchBar);
        float k = pl.Scale;
        var (ox, oy) = pl.Offset;
        var parts = new List<HudRect>(CaptureClearOf.Length);
        foreach (var part in CaptureClearOf)
            if (HudSettings.ElementOf(part) is not { } e || Shown(e)) parts.Add(PlacementOf(part).Box);   // a hidden part is no obstacle
        float up = (CaptureBarHeight / 2f + CaptureWordGap + PointHudRules.PinWordSize) * k, down = MathF.Max(CaptureBarHeight / 2f + 1.5f, CapturePlate / 2f) * k;
        float half = (CapturePlate + CapturePlateGap + CaptureBarWidth) / 2f * k;
        float cyV = CaptureBarPlace.CentreY(oy + aboveLocal * k, oy + belowLocal * k, ox + cxLocal * k, half, up, down, CaptureClearGap * k, CaptureTopMargin * k, vs.Y, parts);
        return (cyV - oy) / k;
    }

    static Team TeamOf(Rel r, Team own) => r switch
    {
        Rel.Own => own,
        Rel.Enemy => own == Team.SpaceMarines ? Team.Chaos : own == Team.Chaos ? Team.SpaceMarines : Team.None,
        _ => Team.None,
    };

    /// <summary>The fill's colour slot: a side's held colour (an owned point's hold) or its capture colour.</summary>
    static PointSlot SlotOf(Team side, bool held, Team own) => side == own
        ? (held ? PointSlot.HeldOurs : PointSlot.CaptureOurs)
        : (held ? PointSlot.HeldEnemy : PointSlot.CaptureEnemy);
}
