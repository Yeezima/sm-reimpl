using SmSim;

namespace SmNet;

/// <summary>What the capture bar says (capture-feedback-1220): nothing, or the point is being captured, neutralised or is contested.</summary>
public enum CaptureBarPhase { Hidden, Capturing, Neutralising, Contested }

/// <summary>
/// The capture bar this frame: its <paramref name="Phase"/>, the <paramref name="Fill"/> (0..1) and the <paramref name="Taker"/>, whose team colour the fill takes
/// (<see cref="Team.None"/>: no fill colour, an empty bar).
/// </summary>
public readonly record struct CaptureBarState(CaptureBarPhase Phase, float Fill, Team Taker)
{
    public static readonly CaptureBarState Hidden = new(CaptureBarPhase.Hidden, 0f, Team.None);

    /// <summary>The word the bar shows (empty when hidden).</summary>
    public string Word => Phase switch
    {
        CaptureBarPhase.Capturing => "CAPTURING",
        CaptureBarPhase.Neutralising => "NEUTRALISING",
        CaptureBarPhase.Contested => "CONTESTED",
        _ => "",
    };
}

/// <summary>
/// capture-feedback-1220 (owner 2026-12-20, card "Above the score box"; ours, the original names a decorator bar only, <c>bar_capping_mc</c> / <c>bar_uncapping_mc</c>): the bar above the Seize
/// Ground score box while the local living player stands on a point that is being captured, neutralised or is contested. Pure; the client draws it (<c>Hud.CaptureBar.cs</c>).
/// <list type="bullet">
/// <item>Hidden off the point, dead (the caller passes <c>onPoint</c> false), without a side, or when the point is idle: not contested and its progress has not moved within the caller's hold.</item>
/// <item>Contested: shown at once (the point is frozen); the fill as it stands.</item>
/// <item>A neutral point: the local side's own progress rising is CAPTURING; the other side's partial progress draining is NEUTRALISING.</item>
/// <item>An owned point: the enemy's hold draining is NEUTRALISING (the fill drains toward neutral); the own side refilling its eroded hold is CAPTURING (the fill rises to full).</item>
/// <item>The fill is the point's progress in its current phase (a neutral point's capture, an owned point's hold); its colour the side taking the point: the local side while it works the
/// point alone; while contested, the side whose work the fill shows (a neutral point's capturing side, an owned point's attacker).</item>
/// </list>
/// </summary>
public static class CaptureBarRules
{
    const float Epsilon = 1e-4f;

    static Team Opposite(Team t) => t switch { Team.SpaceMarines => Team.Chaos, Team.Chaos => Team.SpaceMarines, _ => Team.None };

    /// <summary>
    /// The bar for <paramref name="point"/> (the point the local player stands on). <paramref name="own"/>: the local side; <paramref name="onPoint"/>: the local player is alive and inside the
    /// point; <paramref name="moving"/>: the point's progress, side or owner changed within the caller's hold (a frozen point between rounds is idle).
    /// </summary>
    public static CaptureBarState Of(ControlPointView point, Team own, bool onPoint, bool moving)
    {
        if (!onPoint || own == Team.None) return CaptureBarState.Hidden;
        float progress = Math.Clamp(float.IsFinite(point.Progress) ? point.Progress : 0f, 0f, 1f);
        if (point.Contested)
        {
            var taker = point.Owner != Team.None ? Opposite(point.Owner) : point.Side;
            return new CaptureBarState(CaptureBarPhase.Contested, progress <= Epsilon || taker == Team.None ? 0f : progress, taker);
        }
        if (!moving) return CaptureBarState.Hidden;
        if (point.Owner == Team.None)
        {
            if (point.Side == Team.None || progress <= Epsilon) return CaptureBarState.Hidden;
            return new CaptureBarState(point.Side == own ? CaptureBarPhase.Capturing : CaptureBarPhase.Neutralising, progress, own);
        }
        if (point.Owner == own)
            return progress >= 1f - Epsilon ? CaptureBarState.Hidden : new CaptureBarState(CaptureBarPhase.Capturing, progress, own);
        return new CaptureBarState(CaptureBarPhase.Neutralising, progress, own);
    }
}
