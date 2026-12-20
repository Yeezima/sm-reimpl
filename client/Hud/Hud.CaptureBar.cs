using System;
using Godot;
using SmNet;
using SmSim;
using SmClient.Customizer.Model;

namespace SmClient;

// capture-feedback-1220 (owner 2026-12-20, cards "Above the score box" and "Mockup and build at once"; ours): the capture bar above the Seize Ground score box while the local living player stands
// on a point being captured, neutralised or contested: the point's letter and the word over a progress bar whose fill takes the taking side's team colour (the HUD's point colour slots, which follow
// the Team colours setting and the HUD editor's overrides). What it shows is CaptureBarRules (src/SmNet, tested); this draws it. --no-capture-bar removes it.
public sealed partial class Hud
{
    /// <summary><c>--no-capture-bar</c> (rollback switch, capture-feedback-1220): no capture bar above the score box, as before 2026-12-20.</summary>
    public static readonly bool NoCaptureBar = Array.IndexOf(OS.GetCmdlineUserArgs(), "--no-capture-bar") >= 0;

    /// <summary>The index of the Seize Ground point the local living player stands in (-1: none); <see cref="NetworkView"/> sets it every frame.</summary>
    public int CapturePoint { get; set; } = -1;

    /// <summary>
    /// The bar's geometry in the score box's part frame (virtual units, ours, provisional until the approved mockup): its width and height, the gap from the score frame's top to the bar's bottom
    /// (clears the corner row of point markers that stands over the frame), the word's size and its baseline's height over the bar, and the place used when the score frame was not drawn.
    /// </summary>
    public const float CaptureBarWidth = 260f, CaptureBarHeight = 12f, CaptureBarGap = 78f, CaptureBarWordGap = 9f;
    public const int CaptureBarWordSize = 22;
    static readonly Vector2 CaptureBarFallback = new(380f, 290f);   // centre x, height of the bar's bottom over the screen's bottom

    /// <summary>The bar's last drawn state and box (virtual units in the score box's part; tests and captures read it).</summary>
    public CaptureBarState LastCaptureBar { get; private set; } = CaptureBarState.Hidden;

    /// <summary>The bar: in the score box's part (its place and scale from the HUD options) and SegPoints, which has no recolour (the fill is the slot's colour, once).</summary>
    void DrawCaptureProgress(Vector2 vs)
    {
        LastCaptureBar = CaptureBarState.Hidden;
        var d = Data;
        if (NoCaptureBar || !d.Seize || !d.Teams || d.NoScorePanel || !d.Alive || d.Spectating || d.ClassicDeathUp) return;
        if (!SmClient.ImpactRules.PlayerHitFxRules.Classic(Content)) return;   // Classic PvP only (Musou Mode's own HUD has its on-point line)
        int i = CapturePoint;
        if (i < 0 || i >= d.Points.Count) return;
        var p = d.Points[i];
        var view = new ControlPointView(p.OwnerTeam, TeamOf(p.Side, d.OwnTeam), p.Progress, p.Contested);
        bool moving = _pointTrack.TryGetValue(p.Letter, out var t) && _time - t.ChangedAt <= WorkingHold;
        var state = CaptureBarRules.Of(view, d.OwnTeam, onPoint: true, moving);
        if (state.Phase == CaptureBarPhase.Hidden) return;
        LastCaptureBar = state;

        BeginPart(HudPart.MatchBar);
        float cx, bottom;
        if (_lastScorePanel is { Frame.Length: 4 } probe)
        {
            float top = MathF.Min(MathF.Min(probe.Frame[0].Y, probe.Frame[1].Y), MathF.Min(probe.Frame[2].Y, probe.Frame[3].Y));
            cx = probe.FrameCentreX != 0f ? probe.FrameCentreX : (probe.Frame[0].X + probe.Frame[1].X) / 2f;
            bottom = top - CaptureBarGap;
        }
        else { cx = CaptureBarFallback.X; bottom = vs.Y - CaptureBarFallback.Y; }
        var box = new Rect2(cx - CaptureBarWidth / 2f, bottom - CaptureBarHeight, CaptureBarWidth, CaptureBarHeight);

        // The word line: the letter, then the word; contested pulses as the point markers do (never under 35 %).
        float alpha = state.Phase == CaptureBarPhase.Contested ? PointHudRules.PulseShown(ContestPulseNow, 1f) : 1f;
        var bone = PC(PointSlot.Neutral);
        string letter = p.Letter;
        int size = CaptureBarWordSize;
        float baseline = box.Position.Y - CaptureBarWordGap;
        float letterW = TextWidth(letter, size, 2), gap = 0.6f * size, wordW = TextWidth(state.Word, size, 2);
        float x0 = cx - (letterW + gap + wordW) / 2f;
        Txt(letter, x0, baseline, size, new Color(bone, 1f), -1, 3, 2);
        var wordColour = state.Taker == Team.None ? bone : PC(SlotOf(state.Taker, d.OwnTeam));
        Txt(state.Word, x0 + letterW + gap, baseline, size, new Color(wordColour, alpha), -1, 3, 2);

        // The bar: the point HUD's capture bar look (dark track, light rim), the fill from the left in the taking side's colour.
        DrawRect(box.Grow(1.5f), new Color(0.04f, 0.04f, 0.04f, 0.85f));
        if (state.Fill > 0f && state.Taker != Team.None)
            DrawRect(new Rect2(box.Position, new Vector2(CaptureBarWidth * Math.Clamp(state.Fill, 0f, 1f), CaptureBarHeight)), new Color(PC(SlotOf(state.Taker, d.OwnTeam)), 1f));
        DrawRect(box, new Color(0.73f, 0.70f, 0.63f, 0.9f), false, MathF.Max(1f, CaptureBarHeight * 0.18f));
        EndPart();
    }

    static Team TeamOf(Rel r, Team own) => r switch
    {
        Rel.Own => own,
        Rel.Enemy => own == Team.SpaceMarines ? Team.Chaos : own == Team.Chaos ? Team.SpaceMarines : Team.None,
        _ => Team.None,
    };

    static PointSlot SlotOf(Team taker, Team own) => taker == own ? PointSlot.CaptureOurs : PointSlot.CaptureEnemy;
}
