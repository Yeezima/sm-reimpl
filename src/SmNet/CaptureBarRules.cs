using SmSim;

namespace SmNet;

/// <summary>What the capture bar says (capture-feedback-1220): nothing, or the point is being captured, neutralised or is contested.</summary>
public enum CaptureBarPhase { Hidden, Capturing, Neutralising, Contested }

/// <summary>
/// The capture bar this frame: its <paramref name="Phase"/>, the <paramref name="Fill"/> (0..1), the side whose colour the fill takes (<paramref name="FillSide"/>; <see cref="Team.None"/>: an empty
/// bar) and whether that is the side's held colour (<paramref name="FillHeld"/>: an owned point's hold) or its capture colour.
/// </summary>
public readonly record struct CaptureBarState(CaptureBarPhase Phase, float Fill, Team FillSide, bool FillHeld = false)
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
/// capture-feedback-1220 (owner 2026-12-20, card "Above the score box", approved mockup <c>bar.png</c>; ours, the original names only the point decorator's <c>bar_capping_mc</c> /
/// <c>bar_uncapping_mc</c>): the bar above the Seize Ground score box while the local living player stands on a point that is being captured, neutralised or is contested. Pure; the client draws
/// it (<c>Hud.CaptureBar.cs</c>).
/// <list type="bullet">
/// <item>Hidden off the point, dead (the caller passes <c>onPoint</c> false), without a side, or when the point is idle: not contested and its progress has not moved within the caller's hold.</item>
/// <item>CAPTURING: a neutral point gaining the own side's progress, or the own eroded hold refilling (owner answer: "ours fills while capturing"); the own capture colour.</item>
/// <item>NEUTRALISING (owner answer "Enemy hold draining"): an enemy point's remaining hold in the enemy's held colour, shrinking; a neutral point's enemy partial capture, shrinking, in the
/// enemy's capture colour.</item>
/// <item>CONTESTED: shown at once (the point is frozen); the fill as it stands in the colour of whoever held the point or was taking it first (today's <c>PointHudRules.Look</c> contested rule).</item>
/// </list>
/// </summary>
public static class CaptureBarRules
{
    const float Epsilon = 1e-4f;

    /// <summary>
    /// The group's opacity shares (approved mockup): the letter plate's fill and rim, the bar's dark track and its rim. The contested pulse floors each at 35 % (the point markers'
    /// <c>PointHudRules.ShareFloored</c>; capture-feedback-1220 review-1 F4), so no piece falls under the floor at the pulse's low.
    /// </summary>
    public const float PlateFillShare = 0.8f, PlateRimShare = 0.7f, TrackShare = 0.85f, RimShare = 0.9f;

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
            if (point.Owner != Team.None) return new CaptureBarState(CaptureBarPhase.Contested, progress, point.Owner, FillHeld: true);
            return point.Side == Team.None || progress <= Epsilon
                ? new CaptureBarState(CaptureBarPhase.Contested, 0f, Team.None)
                : new CaptureBarState(CaptureBarPhase.Contested, progress, point.Side);
        }
        if (!moving) return CaptureBarState.Hidden;
        if (point.Owner == Team.None)
        {
            if (point.Side == Team.None || progress <= Epsilon) return CaptureBarState.Hidden;
            return point.Side == own
                ? new CaptureBarState(CaptureBarPhase.Capturing, progress, own)
                : new CaptureBarState(CaptureBarPhase.Neutralising, progress, point.Side);
        }
        if (point.Owner == own)
            return progress >= 1f - Epsilon ? CaptureBarState.Hidden : new CaptureBarState(CaptureBarPhase.Capturing, progress, own);
        return new CaptureBarState(CaptureBarPhase.Neutralising, progress, point.Owner, FillHeld: true);
    }

    /// <summary>
    /// The screenshot aid's state (<c>--hud-capture-demo capturing|neutralising|contested[,fill]</c>): capturing in the own capture colour, neutralising the enemy's held colour, contested the own
    /// capture frozen; null for an unknown word. The fill defaults to 0.4 and is clamped to 0..1.
    /// </summary>
    public static CaptureBarState? Demo(string? spec, Team own)
    {
        if (string.IsNullOrWhiteSpace(spec) || own == Team.None) return null;
        var parts = spec.Split(',', StringSplitOptions.TrimEntries);
        float fill = parts.Length > 1 && float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var f) && float.IsFinite(f)
            ? Math.Clamp(f, 0f, 1f) : 0.4f;
        var enemy = own == Team.SpaceMarines ? Team.Chaos : Team.SpaceMarines;
        return parts[0].ToLowerInvariant() switch
        {
            "capturing" => new CaptureBarState(CaptureBarPhase.Capturing, fill, own),
            "neutralising" or "neutralizing" => new CaptureBarState(CaptureBarPhase.Neutralising, fill, enemy, FillHeld: true),
            "contested" => new CaptureBarState(CaptureBarPhase.Contested, fill, own),
            _ => null,
        };
    }
}
