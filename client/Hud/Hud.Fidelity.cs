using System;
using System.Collections.Generic;
using Godot;
using SmContent;
using SmFormats.Gfx;
using SmSim;
using SmClient.Customizer.Model;

namespace SmClient;

// ui/hud-fidelity (owner, 2026-10-29: "a true-replication pass on the HUD"): the kill feed, the reward lines, the score panel, the Seize Ground markers and the pick-up prompt
// laid out and drawn from the original movies (HudEventLog.gfx, Hud.gfx score_mc, HudText.gfx mp_score_mc and Prompt_mc, Decorator.gfx's point decorator): the pieces are the
// movies' own art rendered at runtime, the text fields' places, sizes, alignment and colours are the movies', the animations are the movies' frames at 30 fps. What the movies
// leave to their scripts (when a line goes, which state picks which frame) is measured on the reference footage or ours (spec "HUD from the movies (ui/hud-fidelity)").
public sealed partial class Hud
{
    /// <summary>The score fields' colours in <c>HudText.gfx</c> (<c>marine_kills</c> 255,204,0; <c>chaos_kills</c> 255,51,0): the viewer's side and the enemy.</summary>
    static readonly Color MovieGold = new(1f, 0.8f, 0f), MovieRed = new(1f, 0.2f, 0f);

    // ---------------------------------------------------------------- kill feed (HudEventLog.gfx)

    /// <summary>The feed movie's entries (<c>logentry0_mc</c> .. <c>logentry2_mc</c>, 37.45 stage pixels apart).</summary>
    const int MovieFeedRows = 3;
    /// <summary>
    /// Measured on the reference footage (ui/hud-fidelity, 0.1 s steps): a new line fades in on the top row over about 0.4 s and pushes the others down a row (within 0.1 s), the
    /// fourth drops off the bottom; a line stays about 4 s. Values: footage, rounded (ours).
    /// </summary>
    const double FeedFadeIn = 0.4, FeedLife = 4.0, FeedFadeOut = 0.5, FeedSlide = 0.1;

    /// <summary>The feed's names on the footage are 0.8 of the field's 18 pixels in our font (Bahnschrift's capitals stand taller than the original's): measured (ours).</summary>
    const float FeedFontScale = 0.8f;

    /// <summary>The feed from <c>HudEventLog.gfx</c>: killer right-aligned, the movie's weapon icon (added), victim left-aligned; the newest on top. False without the movie.</summary>
    bool DrawMovieKillFeed(Vector2 vs)
    {
        if (OldHud || _movieArt?.Movies?.EventLog is not { } log) return false;
        if (log.Find("logentry0_mc") is not { } row0 || log.Find("logentry1_mc") is not { } row1) return false;
        float step = (float)(row1.ToStage.Ty - row0.ToStage.Ty);
        var entry = row0.Placement.Character;
        var iconSprite = log.Find("logentry0_mc/weapon_icon_mc")?.Placement.Character ?? -1;
        var labels = iconSprite >= 0 ? log.Labels(iconSprite) : new Dictionary<string, int>();
        var stage = Stage(vs, 1);
        int n = 0;
        // HUD options (2026-12-01): the lines (3-8; the movie's 3 rows by default, more at the rows' own pitch) and the time (3-10 s; the footage's 4 by default).
        int rows = FeedRowsShown; double life = FeedLifeShown;
        for (int i = _feed.Count - 1; i >= 0 && n < rows; i--, n++)
        {
            var (k, at) = _feed[i];
            double age = _time - at;
            if (age > life) continue;
            float alpha = (float)Math.Clamp(age / FeedFadeIn, 0.0, 1.0) * (float)Math.Clamp((life - age) / FeedFadeOut, 0.0, 1.0);
            // The row slides down from the one above when a newer line arrives.
            double since = i + 1 < _feed.Count ? _time - _feed[i + 1].At : double.MaxValue;
            float slide = n == 0 ? 0f : (float)Math.Clamp(since / FeedSlide, 0.0, 1.0);
            float y = step * (n - 1 + slide);
            var m = row0.ToStage; m = m with { Ty = m.Ty + (n == 0 ? 0 : y) };
            var root = stage * ToXf(m);
            string? label = _art?.Art?.FeedLabel(k.Wargear);
            int iconFrame = label is not null && labels.TryGetValue(label, out int lf) ? lf : -1;
            var killerColour = MovieNameColour(k.KillerRel); var victimColour = MovieNameColour(k.VictimRel);
            DrawWalk(log, entry, 0, root, (path, _) => path == "weapon_icon_mc" ? Math.Max(0, iconFrame) : null, ch => ch == iconSprite,
                path => path switch
                {
                    "killer_name_txt" => k.Killer,
                    "victim_name_txt" => k.Victim + k.Suffix,
                    _ => null,
                },
                path => path == "killer_name_txt" ? killerColour : path == "victim_name_txt" ? victimColour : null, alpha, fontScale: FeedFontScale);
            if (iconFrame < 0 && k.Weapon.Length > 0 && log.Find("logentry0_mc/weapon_icon_mc") is { } icon)
            {
                // No picture for this weapon: its name in the icon's place (ours).
                var c = root * new Vector2((float)(icon.ToStage.Tx - row0.ToStage.Tx) + 24f, (float)(icon.ToStage.Ty - row0.ToStage.Ty) + 24f);
                Txt(k.Weapon, c.X, c.Y + 6f, 16, new Color(0.92f, 0.92f, 0.92f, alpha), 0, 2);
            }
        }
        return true;
    }

    static Color MovieNameColour(Rel r) => r switch { Rel.Own => MovieGold, Rel.Enemy => MovieRed, _ => White };

    // ---------------------------------------------------------------- reward lines (Hud.gfx score_mc)

    /// <summary>
    /// The reward lines from <c>Hud.gfx</c>'s <c>score_mc</c>: <c>xp_event_1_mc</c> .. <c>_4_mc</c> (32.65 stage pixels apart), each the experience ("+50", right-aligned), the reward's
    /// icon (<c>icon_mc</c> frame by the reward's frame name: <c>mp_bonus_kill</c>, the skull) and its name, stamped in by the movie's own clips (the icon falls from 27 times its size,
    /// white, over 17 frames; the number and the name over 12; at 30 fps) and faded out by them. The newest on the top line (ours). The lines are the rewards of <see cref="RewardTracker"/>
    /// (the kill's own, headshot, revenge, multi kills, killstreaks ...: experience, icon frame and name from <see cref="RewardTable"/>, ui/hud-2). False without the movie.
    /// </summary>
    /// <summary>The reward lines' scale (ours, owner 2026-10-30: 0.82 before; ui/hud-camera-2: smaller still, the text most) and the text's further factor.</summary>
    const float RewardScale = 0.7f, RewardFontScale = 0.8f;

    bool DrawMovieRewards(Vector2 vs)
    {
        if (OldHud || HudMovie is not { } hud) return false;
        if (hud.Find("score_mc/xp_event_1_mc") is not { } line1 || hud.Find("score_mc/xp_event_2_mc") is not { } line2) return false;
        if (hud.Find("score_mc/xp_event_1_mc/xp_icons_mc/xp_icon_1_mc/icon_mc") is not { } iconPlaced) return false;
        int iconSprite = iconPlaced.Placement.Character;
        var iconLabels = hud.Labels(iconSprite);
        int skull = iconLabels.TryGetValue(RewardTable.Kill.Frame, out int sk) ? sk : 0;
        // The icon's frame for a reward: its own label, else (a streak step the movie has no picture of) the killstreak 3 picture, else the skull.
        int IconFrame(RewardSpec spec) => iconLabels.TryGetValue(spec.Frame, out int f) ? f : iconLabels.TryGetValue("mp_bonus_killstreak_3", out int ks) && spec.Key.StartsWith("killstreak", StringComparison.Ordinal) ? ks : skull;
        float step = (float)(line2.ToStage.Ty - line1.ToStage.Ty);
        int eventSprite = line1.Placement.Character;
        var stage = Stage(vs, 0);
        bool deadZone = (!Data.Alive || Data.DemoDeadRewards) && Data.NewDeathScreen;
        if (deadZone) stage = Transform2D.Identity.Translated(new Vector2(Data.DeadRewardDx, Data.DeadMovieRewardShift)) * stage;   // death screen redesign: zone F while dead (re-review SF1: shifted beside the score panel)
        int lines = deadZone ? Math.Clamp(Data.DeadRewardLines, 0, 4) : 4;   // re-review SF1: capped above the score panel
        // The clips' labels (fadein .. in .. fadeout).
        int iconClip = hud.Find("score_mc/xp_event_1_mc/xp_icons_mc/xp_icon_1_mc")?.Placement.Character ?? -1;
        int xpClip = hud.Find("score_mc/xp_event_1_mc/xp_mc")?.Placement.Character ?? -1;
        int nameClip = hud.Find("score_mc/xp_event_1_mc/name_offset_mc/name_mc")?.Placement.Character ?? -1;
        int n = 0;
        double below = 0;   // headshot medal: a line with a description pushes the older lines down by the description's height
        for (int i = _events.Count - 1; i >= 0 && n < lines; i--, n++)
        {
            var (text, at, line) = _events[i];
            var spec = line ?? RewardTable.Kill;
            double age = _time - at;
            var m = line1.ToStage; m = m with { Ty = m.Ty + step * n + below };
            // ui/hud-3 (owner 2026-10-30): the centre announcements a little smaller, about the screen's middle line and the first line's top (ours).
            var root = stage * new Transform2D(0f, new Vector2(RewardScale, RewardScale), 0f, new Vector2(640f * (1f - RewardScale), (float)line1.ToStage.Ty * (1f - RewardScale))) * ToXf(m);
            int Clip(int sprite, string path)
            {
                var l = hud.Labels(sprite);
                int fadeIn = l.GetValueOrDefault("fadein", 1), hold = l.GetValueOrDefault("in", fadeIn), fadeOut = l.GetValueOrDefault("fadeout", hold + 1);
                int count = hud.FrameCount(sprite);
                double outAt = EventSeconds - (count - fadeOut) / ReticleRules.FramesPerSecond;
                if (age >= outAt) return Math.Min(count - 1, fadeOut + (int)((age - outAt) * ReticleRules.FramesPerSecond));
                return Math.Min(hold, fadeIn + (int)(age * ReticleRules.FramesPerSecond));
            }
            int iconF = iconClip >= 0 ? Clip(iconClip, "icon") : 0, xpF = xpClip >= 0 ? Clip(xpClip, "xp") : 0, nameF = nameClip >= 0 ? Clip(nameClip, "name") : 0;
            string name = line is null ? text.TrimStart('+', ' ') : RewardName(spec);
            int icon = IconFrame(spec);
            DrawWalk(hud, eventSprite, 0, root, (path, _) => path switch
            {
                "xp_icons_mc/xp_icon_1_mc" => iconF,
                "xp_icons_mc/xp_icon_1_mc/icon_mc" => icon,
                "xp_mc" => xpF,
                "name_offset_mc/name_mc" => nameF,
                _ => null,   // xp_icon_2..4: their first frame ("none", hidden); the texts' "basic" frame
            }, ch => ch == iconSprite,
                path => path.EndsWith("xp_txt", StringComparison.Ordinal) ? $"+{spec.Experience}" : path.EndsWith("name_txt", StringComparison.Ordinal) ? name : null,
                fontScale: RewardFontScale);
            if (RewardDescription(spec) is { Length: > 0 } description)
            {
                // Headshot medal (the owner, 2026-11-07): the data's description (display_description) under the line, centred on the screen, white like the name, fading with the line (ours: the
                // HUD movie has no description field; the original's reward screens show these texts).
                float a = (float)(Math.Clamp(EventSeconds - age, 0.0, 0.5) / 0.5 * Math.Clamp(age / 0.25, 0.0, 1.0));
                var under = root * new Vector2(0f, (float)step * 1.45f);
                Txt(description, vs.X / 2f, under.Y, Math.Max(14, (int)MathF.Round(vs.Y / 1080f * 22f)), new Color(1f, 1f, 1f, a), 0, 3, 0);
                below += step * 0.9;
            }
        }
        return true;
    }

    // ---------------------------------------------------------------- score panel (HudText.gfx mp_score_mc)

    /// <summary>
    /// The panel's slight tilt on the footage (its lines rise to the right, about 1.5 degrees; the movie draws it flat, the original projects it): measured (ours). The dark band behind
    /// it is not in the movie either (footage; M44's band, placed in the panel's frame).
    /// </summary>
    const float ScoreTilt = -2.3f, ScoreShift = 17f;

    /// <summary>The dark band's edges in the panel's frame (ui/hud-camera-2, owner 2026-10-30: opaque, and it holds the timer, the scores, the bars and the limit; ui/hud-3: 330 before; side by side with the owner's frame the band ends at the bars' end, not 55 px past it; ours).</summary>
    const float BandRight = 362f, BandTop = 24f, BandBottom = 98f;

    /// <summary>
    /// The thin frame's edges (classic-score-hud, owner 2026-11-17: the original's element 1:1), in the panel's frame, from the owner's three screenshots of the original (measured, ours): it runs from
    /// <see cref="ScoreFrameLeft"/> movie pixels before the bars to <see cref="ScoreFrameRight"/> past them, from <see cref="ScoreFrameTop"/> above the upper bar to <see cref="ScoreFrameBottom"/> below the lower
    /// one, its left end slanted by <see cref="ScoreFrameSlant"/>; only the scores and the bars are inside it (the timer, the limit and the markers stand outside).
    /// </summary>
    const float ScoreFrameLeft = 46f, ScoreFrameRight = 8f, ScoreFrameTop = 2f, ScoreFrameBottom = 5f, ScoreFrameSlant = 9f;

    /// <summary>The frame's corners (panel frame) around the two bars' extent: top-left, top-right, bottom-right, bottom-left.</summary>
    static Vector2[] ScoreFrameCorners(Rect2 bars) =>
        [new(bars.Position.X - ScoreFrameLeft + ScoreFrameSlant / 2f, bars.Position.Y - ScoreFrameTop), new(bars.End.X + ScoreFrameRight, bars.Position.Y - ScoreFrameTop),
         new(bars.End.X + ScoreFrameRight, bars.End.Y + ScoreFrameBottom), new(bars.Position.X - ScoreFrameLeft - ScoreFrameSlant / 2f, bars.End.Y + ScoreFrameBottom)];

    /// <summary>How far up (movie pixels) the enemy's score and the limit stand against the movie's own places, side by side with the owner's screenshots (measured, ours).</summary>
    const float ScoreRowNudge = 2.4f;

    /// <summary>The frame's line (the original's thin gold line, about 1 movie pixel).</summary>
    static readonly Color ScoreFrameLine = new(0.93f, 0.78f, 0.22f, 0.9f);

    /// <summary>
    /// The team score panel from <c>HudText.gfx</c> <c>mp_score_mc</c>, anchored bottom left, laid out as the movie lays it out: the side emblem (<c>team_2</c>, the movie's own image: the loyalist
    /// aquila for Space Marines, the Chaos star for Chaos, in both modes), the own score (gold) and the enemy's (red) right-aligned in their fields, the movie's bars (<c>sm_bar_mc</c> gold for the
    /// viewer's side, <c>chaos_bar_mc</c> red for the enemy: frame = score / limit x 100 of their 105-frame fill clips) inside the thin gold frame, the time left above and right of it, the large
    /// score limit past its end, and in Seize Ground one marker per point above it (<c>objective_marker1</c>..<c>4</c>: the frame of the point's state label, <see cref="DecoratorRules.PointLabel"/>,
    /// blinking while a point is being taken). False without the movie.
    /// </summary>
    /// <summary>What the last default score panel drew (the ui-selftest's probe): the frame's four corners in viewport pixels, the markers drawn, the side whose emblem stood at the left and the viewport it was drawn for.</summary>
    public sealed record ScorePanelProbe(Vector2[] Frame, int Markers, Team Emblem, Vector2 Viewport)
    {
        /// <summary>point-markers-1201: the score row's markers' art middles (viewport x), their scale and the frame's middle (viewport x); empty under <c>--old-point-markers</c>.</summary>
        public float[] MarkerCentres { get; init; } = [];
        public float MarkerScale { get; init; } = 1f;
        public float FrameCentreX { get; init; }
    }

    ScorePanelProbe? _lastScorePanel;

    /// <summary>The ui-selftest's probe of the default (original-layout) score panel as last drawn; null before it is drawn or while the centred box is on.</summary>
    public ScorePanelProbe? LastScorePanel => _lastScorePanel;

    bool DrawMovieScorePanel(Vector2 vs)
    {
        var d = Data;
        if (OldHud || _movieArt?.Movies?.Text is not { } text || !d.Teams) return false;
        if (text.Find("mp_score_mc") is not { } panel) return false;
        // The footage's panel sits 17 stage pixels right of the movie's place (its emblem where the movie's would be): measured side by side (ours).
        var root = Stage(vs, -1) * new Transform2D(0f, new Vector2(ScoreShift, 0f)) * ToXf(panel.ToStage);
        root *= new Transform2D(Mathf.DegToRad(ScoreTilt), new Vector2(200f, 70f)) * new Transform2D(0f, new Vector2(-200f, -70f));
        // The centred box of ui/score-box-center is kept behind --centred-score-box (Hud.ScoreBox.cs); the default is the original's layout.
        var layout = LayoutScoreBox(text, d.OwnScore, d.EnemyScore, d.ScoreLimit, d.Clock);
        Vector2[] band;
        if (layout is { } l0) band = ScoreBoxCorners(l0);
        else if (ScoreBarsLocal(text) is { } measured) band = ScoreFrameCorners(measured);
        else return true;   // the bars are still being built: nothing for a moment (the frame is sized by them)
        var bandV = new Vector2[4];
        for (int i = 0; i < 4; i++) bandV[i] = root * band[i];
        float fill = layout is null ? 0.72f : 0.8f;   // the original's frame lets the ground show faintly (screenshots 1 and 3); the centred box stays opaque-ish
        _lastScorePanel = layout is null ? new ScorePanelProbe(bandV, 0, d.OwnTeam, vs) : null;
        DrawPolygon(bandV, [new Color(0f, 0f, 0f, fill), new Color(0f, 0f, 0f, fill + 0.06f), new Color(0f, 0f, 0f, fill + 0.06f), new Color(0f, 0f, 0f, fill)]);
        var line = layout is null ? ScoreFrameLine : new Color(0.85f, 0.85f, 0.82f, 0.5f);
        DrawLine(bandV[0], bandV[1], line, layout is null ? 1.3f : 1.5f, true);
        DrawLine(bandV[3], bandV[2], line, layout is null ? 1.3f : 1.5f, true);
        float limit = MathF.Max(d.ScoreLimit, 1);
        int Fill(int score) => Math.Clamp((int)MathF.Round(Math.Clamp(score / limit, 0f, 1f) * 100f), 0, 100);
        int own = Fill(d.OwnScore), enemy = Fill(d.EnemyScore);
        int ownSprite = text.Find("mp_score_mc/sm_bar_mc")?.Placement.Character ?? -1, enemySprite = text.Find("mp_score_mc/chaos_bar_mc")?.Placement.Character ?? -1;
        int marker = text.Find("mp_score_mc/objective_marker1")?.Placement.Character ?? -1;
        var markerLabels = marker >= 0 ? text.Labels(marker) : new Dictionary<string, int>();
        bool IsMarker(string path) => path.StartsWith("objective_marker", StringComparison.Ordinal);
        // The emblem: the original's picture (hud_i7: the loyalist aquila for Space Marines, the Chaos star for Chaos, in both modes) at the footage's size and place (the movie's own team_2 places
        // whole atlas images the engine crops, which the renderer cannot; M44).
        // The aquila's and the star's own sizes and centres, from the owner's screenshots 1 and 3 (the star's spikes reach further left, its centre sits lower and nearer the scores; measured, ours).
        if (d.OwnTeam == Team.Chaos) SideEmblem(d.OwnTeam, root * new Vector2(75f, 84f), 80f, Rel.Own);
        else SideEmblem(d.OwnTeam, root * new Vector2(63f, 76f), 88f, Rel.Own);
        // The points' markers sit above the frame; each blinks by its own state. point-markers-1201 (owner 2026-12-01: "on a map with less than 5 points the markers are centered above the score
        // line"): up to five, centred on the movie's four slots (four stand exactly in them), the row shrunk to stay left of the time when it would reach it (ObjectiveMarkerRules.ScoreRow);
        // each is the movie's objective_marker1 moved to its place. --old-point-markers: the movie's own four slots, one point each.
        if (d.Seize && OldPointMarkers)
            for (int i = 0; i < d.Points.Count && i < ObjectiveMarkerRules.OldScoreRowSlots; i++)
            {
                var point = d.Points[i];
                string slot = $"objective_marker{i + 1}";
                int frame = markerLabels.GetValueOrDefault(PointLabel(point), 0);
                if (_lastScorePanel is { } probe) _lastScorePanel = probe with { Markers = probe.Markers + 1 };
                DrawWalk(text, panel.Placement.Character, 0, layout is null ? root : root * new Transform2D(0f, new Vector2(0f, -ScoreMarkerLift)), (path, _) => path == slot ? frame : null, ch => ch == marker,
                    _ => null, null, PointBlink(point), skip: path => path != slot);
            }
        else if (d.Seize && d.Points.Count > 0 && text.Find("mp_score_mc/objective_marker1") is { } slot1)
        {
            var row = ScoreRowPlaces(text, d.Points.Count);
            float slotX = (float)(slot1.ToStage.Tx - panel.ToStage.Tx), slotY = (float)(slot1.ToStage.Ty - panel.ToStage.Ty);
            var lifted = layout is null ? root : root * new Transform2D(0f, new Vector2(0f, -ScoreMarkerLift));
            // seize-point-hud-1208: the HUD editor's corner row shift (virtual units, after the panel's own placement), size and switch; NEW draws the banners later (SegPoints, DrawPointOverlay).
            var pts = _opt.Points;
            if (pts.RowX != 0f || pts.RowY != 0f) lifted = new Transform2D(0f, new Vector2(pts.RowX, pts.RowY)) * lifted;
            float rowScale = row.Scale * pts.RowScale;
            bool banners = PointIconsNew && OldPointRow;   // classic-ui-1210 M5: boards 08 / 09 keep SM1's triangles in the corner row with the NEW standards (--old-point-row: the banners)
            var probeXs = new float[row.Xs.Length];
            for (int i = 0; i < row.Xs.Length; i++)
            {
                var point = d.Points[i];
                int frame = markerLabels.GetValueOrDefault(PointLabel(point), 0);
                // objective_marker1 moved from its slot to this marker's place, scaled about its art's middle.
                var mid = new Vector2(row.Xs[i] + ScoreMarkerArtCentre.X, slotY + ScoreMarkerArtCentre.Y);
                var at = lifted * new Transform2D(0f, mid) * new Transform2D(0f, new Vector2(rowScale, rowScale), 0f, Vector2.Zero) * new Transform2D(0f, -mid)
                    * new Transform2D(0f, new Vector2(row.Xs[i] - slotX, 0f));
                // classic-ui-1210 M5f (owner 2026-12-12: "slightly lower the chaos icons in the triangle capture point icons pinned"): under NEW icons a Chaos-held point's icon in the row sits
                // PointHudRules.RowChaosDrop movie px lower (the data places the star that much higher than the Marine emblem); --old-chaos-icon keeps the data's place.
                if (!banners && PointIconsNew && !OldChaosIcon && PointLabel(point).Contains("chaos", StringComparison.Ordinal)) at *= new Transform2D(0f, new Vector2(0f, PointHudRules.RowChaosDrop));
                probeXs[i] = (lifted * mid).X;
                if (!pts.RowVisible) continue;
                if (banners)
                {
                    // The banner's box: PointHudRules.RowBox virtual units at the row's scale, centred on the movie marker's art middle (recorded in canvas pixels).
                    var canvas = _base * (lifted * mid);
                    float px = (_base * (lifted * (mid + new Vector2(1f, 0f)))).DistanceTo(canvas);   // canvas pixels per movie pixel
                    _rowDraws.Add((canvas, PointHudRules.RowBox / StageToVirtual * rowScale * px, i));
                    continue;
                }
                // Batch 8 (review L5 follow-up): the ORIGINAL triangles are drawn later in their own segment (SegRow, DrawOriginalRow), whose material takes the HUD editor's held-colour
                // overrides only; with every slot at TEAM it has none and the row looks as before.
                _rowOriginal.Add((_base, at, frame, PointBlink(point)));
                if (banners is false && PointIconsNew && !OldRowLetters)
                {
                    // classic-ui-1210 M5f (owner 2026-12-12: "Letters on triangles", board 08): the point's letter over its triangle, drawn with the point words (SegPoints).
                    var canvas = _base * (lifted * mid);
                    float px = (_base * (lifted * (mid + new Vector2(1f, 0f)))).DistanceTo(canvas);
                    _rowLetters.Add((canvas, PointHudRules.RowBox / StageToVirtual * rowScale * px, i));
                }
                _rowMovie = text; _rowCharacter = panel.Placement.Character; _rowMarker = marker;
            }
            if (_lastScorePanel is { } probe) _lastScorePanel = probe with { Markers = row.Xs.Length, MarkerCentres = probeXs, MarkerScale = row.Scale, FrameCentreX = (root * ((band[0] + band[1] + band[2] + band[3]) / 4f)).X };
        }
        // The block: in the original's layout where the movie has it (the timer above and right of the frame, the limit past its end); with the centred box moved to the box's middle.
        var content = layout is { } l1 ? root * new Transform2D(0f, l1.Shift) : root;
        _originalFontText = layout is null;
        // HUD options (2026-12-01): the bars and scores in the match bar's placement (the caller's), the time and the limit in the score box's (two walks of the one panel; at the defaults both
        // placements are the identity and the panel draws as one).
        bool Clock(string path) => path is "kill_number" or "mp_timer_txt";
        string? Field(string path)
        {
            _fieldNudge = path switch { "chaos_kills" => -ScoreRowNudge, "kill_number" => -ScoreRowNudge, _ => 0f };
            return path switch
            {
                "marine_kills" => d.OwnScore.ToString(),
                "chaos_kills" => d.EnemyScore.ToString(),
                "kill_number" when layout is null => d.ScoreLimit > 0 ? d.ScoreLimit.ToString() : "-",
                "mp_timer_txt" when layout is null => d.Clock,
                _ => null,
            };
        }
        DrawWalk(text, panel.Placement.Character, 0, content, (path, _) => path switch
        {
            "sm_bar_mc" => own,
            "chaos_bar_mc" => enemy,
            _ => null,
        }, ch => ch == ownSprite || ch == enemySprite,
            path => layout is null && Clock(path) ? null : Field(path), path => path == "marine_kills" ? MovieGold : path == "chaos_kills" ? MovieRed : null,
            1f, skip: path => path is "team_1" or "team_2" || IsMarker(path));
        if (layout is null)
        {
            var barsBase = _base;
            BeginPart(HudPart.ScoreBox);
            DrawWalk(text, panel.Placement.Character, 0, content, null, _ => false, Field, null, 1f, skip: path => !Clock(path));
            _base = barsBase; DrawSetTransformMatrix(_base);
        }
        _originalFontText = false;
        _fieldNudge = 0f;
        if (layout is { } l)
        {
            var timerField = text.Movie.EditTexts[text.Find("mp_score_mc/mp_timer_txt")!.Value.Placement.Character];
            var limitField = text.Movie.EditTexts[text.Find("mp_score_mc/kill_number")!.Value.Placement.Character];
            Color FieldColour(GfxEditText t) => new(t.Colour.R, t.Colour.G, t.Colour.B, t.Colour.A);
            // HUD options (review nit): the centred box's time and limit follow the score box's placement too, as in the original layout above (identity at the defaults).
            var barsBase = _base;
            BeginPart(HudPart.ScoreBox);
            if (d.Clock.Length > 0) Txt(d.Clock, (content * new Vector2(l.ColumnCentre, l.TimerBase)).X, (content * new Vector2(l.ColumnCentre, l.TimerBase)).Y, l.TimerSize, FieldColour(timerField), 0, 0, l.TimerStyle);
            Txt(d.ScoreLimit > 0 ? d.ScoreLimit.ToString() : "-", (content * new Vector2(l.ColumnCentre, l.LimitBase)).X, (content * new Vector2(l.ColumnCentre, l.LimitBase)).Y, l.LimitSize, FieldColour(limitField), 0, 0, l.LimitStyle);
            _base = barsBase; DrawSetTransformMatrix(_base);
        }
        return true;
    }

    /// <summary>
    /// The score row's marker art middle against its registration point and its widest frame's half width (movie px): measured on the install's <c>objective_marker1</c> frames with
    /// <c>smtool gfx-dump --path mp_score_mc/objective_marker1 --frame n</c> (the triangle and the eagle about 22.5 right and 26 under it; the Chaos star the widest, about 59 px; ours).
    /// </summary>
    static readonly Vector2 ScoreMarkerArtCentre = new(22.5f, 26f);
    const float ScoreMarkerArtHalfWidth = 29.5f;

    /// <summary>The score row's places (<see cref="ObjectiveMarkerRules.ScoreRow"/>) from the movie's own slots and the time left's field (its left edge, 2 px gutter).</summary>
    static (float[] Xs, float Scale) ScoreRowPlaces(HudMovie text, int count)
    {
        float first = 125f, spacing = 45f, right = 315.45f;
        if (text.Find("mp_score_mc") is { } panel)
        {
            if (text.Find("mp_score_mc/objective_marker1") is { } m1 && text.Find("mp_score_mc/objective_marker2") is { } m2)
            {
                first = (float)(m1.ToStage.Tx - panel.ToStage.Tx);
                spacing = (float)(m2.ToStage.Tx - m1.ToStage.Tx);
            }
            if (text.Find("mp_score_mc/mp_timer_txt") is { } timer && text.Movie.EditTexts.TryGetValue(timer.Placement.Character, out var field))
                right = (float)(timer.ToStage.Tx - panel.ToStage.Tx + field.X0);
        }
        int slots = 0;
        while (slots < 9 && text.Find($"mp_score_mc/objective_marker{slots + 1}") is not null) slots++;
        return ObjectiveMarkerRules.ScoreRow(count, first, spacing, Math.Max(slots, 1), ScoreMarkerArtCentre.X, ScoreMarkerArtHalfWidth, right);
    }

    static int? PointIndex(string path) => path.Length > 16 && int.TryParse(path.AsSpan(16), out int i) ? i - 1 : null;

    // ---------------------------------------------------------------- Seize Ground markers (Decorator.gfx point decorator)

    /// <summary>
    /// A control point's marker from <c>Decorator.gfx</c>'s point decorator: <c>anim_mc</c> at the frame of its state label (the pointer triangle, grey neutral, gold or red while a side
    /// captures it; the owner's eagle or Chaos star; added) at 0.5 and the point's letter in <c>number_txt</c> (black, 35 px at 0.5) over it, at the movie's own size (1 stage pixel per
    /// movie pixel, as the footage shows it: the triangle 40 stage pixels wide), times <paramref name="scale"/> (the edge-pinned marker: 0.85, point-markers-1201 step 4). With
    /// <paramref name="ownLetter"/> the movie's letter (<c>number_txt</c>) is left out and the caller draws a stronger one (owner 2026-12-03: "Stronger letter"). False without the movie (the caller draws the M44 marker).
    /// </summary>
    bool DrawMoviePointMarker(Point p, Vector2 pos, float blink, float scale = 1f, bool ownLetter = false)
    {
        if (OldHud || _movieArt?.Movies?.Decorator is not { } deco) return false;
        if (!_pointDecoratorSearched)
        {
            // Once: the point decorator is the sprite that places "anim_mc" and "number_mc" (sprite 158 in the install).
            _pointDecoratorSearched = true;
            foreach (var (id, sprite) in deco.Movie.Sprites)
            {
                if (sprite.Frames.Count == 0) continue;
                int a = -1; bool hasNumber = false;
                foreach (var pl in sprite.Frames[0].Display.Values) { if (pl.Name == "anim_mc") a = pl.Character; if (pl.Name == "number_mc") hasNumber = true; }
                if (a >= 0 && hasNumber) { _pointDecorator = id; _pointAnim = a; break; }
            }
        }
        if (_pointDecorator < 0) return false;
        int anim = _pointAnim;
        int frame = deco.Labels(anim).GetValueOrDefault(PointLabel(p), 0);
        var root = new Transform2D(0f, new Vector2(StageToVirtual * scale, StageToVirtual * scale), 0f, pos);
        DrawWalk(deco, _pointDecorator, 0, root, (path, _) => path == "anim_mc" ? frame : null, ch => ch == anim,
            path => !ownLetter && path.EndsWith("number_txt", StringComparison.Ordinal) ? p.Letter : null, null, blink,
            skip: path => path.StartsWith("bar_", StringComparison.Ordinal));
        return true;
    }

    int _pointDecorator = -1, _pointAnim = -1;
    bool _pointDecoratorSearched;

    // ---------------------------------------------------------------- pick-up prompt (HudText.gfx Prompt_mc)

    double _promptSince = -1;
    string _promptShown = "";

    /// <summary>
    /// The pick-up prompt from <c>HudText.gfx</c>'s <c>Prompt_mc</c>: its band and its centred text field (24 px) where the movie holds them (the clip slides them in from 40 stage
    /// pixels lower and fades them in over 19 frames), and the key above in a gold-framed box at the movie's <c>button_mc</c> (the button art comes from another movie: drawn by us,
    /// gold frame after the footage). False without the movie.
    /// </summary>
    bool DrawMoviePrompt(Vector2 vs)
    {
        var d = Data;
        if (d.Prompt.Length == 0) { _promptSince = -1; return !OldHud && _movieArt?.Movies?.Text is not null; }
        if (OldHud || _movieArt?.Movies?.Text is not { } text || text.Find("Prompt_mc") is not { } prompt) return false;
        if (_promptSince < 0 || _promptShown != d.Prompt) { _promptSince = _time; _promptShown = d.Prompt; }
        var labels = text.Labels(prompt.Placement.Character);
        int inAt = labels.GetValueOrDefault("in", 1), outAt = labels.GetValueOrDefault("out", 74);
        // Hold where the slide ends (the frame after which the placement stops changing: 19 in the install), before "out".
        int frame = Math.Max(0, Math.Min(Math.Min(outAt - 1, inAt + 18), inAt + (int)((_time - _promptSince) * ReticleRules.FramesPerSecond)));
        var root = Stage(vs, 0) * ToXf(prompt.ToStage);
        DrawWalk(text, prompt.Placement.Character, frame, root, null, _ => false,
            path => path.EndsWith("Objective_txt", StringComparison.Ordinal) ? d.Prompt : null, null, 1f,
            skip: path => path.EndsWith("icon_mc", StringComparison.Ordinal) || path.EndsWith("button_mc", StringComparison.Ordinal));
        // The key box at the movie's button (centred on its origin; 36 stage pixels, the footage's size).
        if (text.Find("Prompt_mc/Objective_mc/button_mc") is { } button && text.Find("Prompt_mc/Objective_mc") is { } holder
            && text.Movie.Sprites.TryGetValue(prompt.Placement.Character, out var clip) && clip.Frames.Count > frame)
        {
            float alpha = 1f;
            foreach (var pl in clip.Frames[frame].Display.Values) if (pl.Name == "Objective_mc") alpha = pl.Colour?.MulA ?? 1f;
            var inHolder = holder.ToStage.Inverse() is { } inv ? inv.After(button.ToStage) : button.ToStage;
            float holderY = 0f;
            foreach (var pl in clip.Frames[frame].Display.Values) if (pl.Name == "Objective_mc") holderY = (float)((pl.Matrix?.Ty ?? 0) / 20.0);
            var c = root * new Vector2((float)(holder.ToStage.Tx - prompt.ToStage.Tx + inHolder.Tx), holderY + (float)inHolder.Ty);
            float half = 13.5f * StageToVirtual;   // the footage's key box: 27 stage pixels
            var box = new Rect2(c.X - half, c.Y - half - 6f, half * 2f, half * 2f);
            DrawRect(box, new Color(0.02f, 0.02f, 0.02f, 0.75f * alpha));
            DrawRect(box, new Color(MovieGold, 0.95f * alpha), false, 3f);
            Txt(d.PromptKey, box.GetCenter().X, box.GetCenter().Y + 7f, 18, new Color(1f, 1f, 1f, alpha), 0, 0, 2);
        }
        return true;
    }

    // The armour and health bar is drawn from the movie's unifiedhealth_mc in Hud.Vitals.cs (since ui/hud-2): the cyan ironhalo_mc for the Iron Halo perk's carrier, the cream
    // lightdamagebar_mc for everyone else (ui/hud-bar-colours); M44's Hud.DrawVitals is only the fallback (--old-hud, or without the movie).

    // ---------------------------------------------------------------- weapon box (Hud.gfx weaponInfo_Slide)

    /// <summary>The box's turn on the footage (its edges fall to the right, about 2.5 degrees: the original projects it; the movie draws it flat): measured (M44, ours).</summary>
    const float BoxTilt = 2.5f;

    /// <summary>
    /// The box on the footage is 1.12 times the movie's own size (259 against 232 pixels of a 1280-wide frame, side by side; the original's projection brings it nearer): measured (ours).
    /// The weapon's picture in it shows at 0.8 of the holder's size and dimmed to 0.55 (the footage's dark grey gun): measured (ours).
    /// </summary>
    const float BoxScale = 1.12f, BoxPictureScale = 0.8f, BoxPictureShade = 0.55f;

    /// <summary><c>--hud-launcher-demo</c> (screenshot aid): the launcher display counts its rounds down and up (two a second) instead of showing the rounds left.</summary>
    static readonly bool LauncherDemo = Array.IndexOf(OS.GetCmdlineUserArgs(), "--hud-launcher-demo") >= 0;

    /// <summary>W0b, added content: the weapon box of a weapon only it carries (<paramref name="spec"/> left as the rules gave it without added content or for a weapon of the data).</summary>
    partial void ExtrasWeaponBox(string wargear, bool chaos, ref WeaponBoxSpec? spec);

    // The box's path sets, built once (not every frame).
    static readonly HashSet<string> OptionalPaths = new(WeaponBoxRules.Optional, StringComparer.Ordinal), NoPaths = new(StringComparer.Ordinal);
    // fix/fx-hud-leaks (polish item 30): keyed by the paths, not the list's identity (one set per display; keyed by identity it gained a set a frame).
    static readonly WeaponBoxShowSets ShowSets = new();

    /// <summary>
    /// The weapon box from <c>Hud.gfx</c> (<c>weaponInfo_Slide</c> at the end of its slide-in, bottom right): the frame with the winged skull (with or without the grenade column),
    /// the grenades held (<c>grenade00</c> .. <c>04</c>, the equipment's picture), the weapon's picture where the movie loads it (<c>gun_mc</c>), the family's ammunition display
    /// (<see cref="WeaponBoxRules"/>) with its bar at the clip's or the heat's frame, and the count. False without the movie (the caller draws the M44 box).
    /// </summary>
    bool DrawMovieWeaponBox(Vector2 vs)
    {
        var d = Data;
        if (OldHud || HudMovie is not { } hud) return false;
        const string Box = "weaponInfo_Slide/weaponInfo_container/weaponInfo_mc";
        int slideSprite = hud.Find("weaponInfo_Slide")?.Placement.Character ?? -1;
        int slideEnd = slideSprite >= 0 ? hud.FrameCount(slideSprite) - 1 : 0;
        if (hud.Find(Box, id => id == slideSprite ? slideEnd : null) is not { } box) return false;
        bool chaos = d.OwnTeam == Team.Chaos;
        var spec = WeaponBoxRules.For(d.WeaponWargear, _art?.Art?.WeaponType(d.WeaponWargear), chaos);
        ExtrasWeaponBox(d.WeaponWargear, chaos, ref spec);   // EXTRAS-HOOK added content (Musou's autocannon): the weapon box of a weapon only it carries
        var root = Stage(vs, 1) * ToXf(box.ToStage);
        // Turned and enlarged about the frame's top-left corner (box pixels 28, 18): the footage's box is 1.12 times the movie's, its top-left corner where the movie puts it.
        root *= new Transform2D(Mathf.DegToRad(BoxTilt), new Vector2(BoxScale, BoxScale), 0f, new Vector2(28f, 18f)) * new Transform2D(0f, new Vector2(-28f, -18f));
        // The bar's frame: the clip's spent part or the heat (the bar drains as it heats).
        int barSprite = spec?.Bar is { } barPath ? hud.Find($"{Box}/{barPath}")?.Placement.Character ?? -1 : -1;
        int barFrame = 0;
        if (barSprite >= 0 && spec is not null)
        {
            float full = spec.Value switch
            {
                WeaponBoxBar.Heat => d.HasHeat ? 1f - Math.Clamp(d.Heat / MathF.Max(d.HeatMax, 1f), 0f, 1f) : 1f,
                WeaponBoxBar.Spent => d.ClipMax > 0 ? Math.Clamp(d.Clip / (float)d.ClipMax, 0f, 1f) : 1f,
                _ => 1f,
            };
            if (d.WeaponBarFull >= 0f) full = d.WeaponBarFull;   // ui/hud-3: the melta's progress between shots
            barFrame = WeaponBoxRules.BarFrame(full, hud.FrameCount(barSprite));
            // fix/bolter-hud-last-round: an empty clip shows the strip's last frame (no white tick left), not the one before it.
            if (spec.Value == WeaponBoxBar.Spent && WeaponBoxRules.UsesEmptyBarFrame(spec.Family) && d.WeaponBarFull < 0f && WeaponBoxRules.ClipEmpty(d.Clip, d.ClipMax)) barFrame = WeaponBoxRules.EmptyBarFrame(hud.FrameCount(barSprite));
        }
        bool reserve = (d.ReserveMax > 0 || d.Reserve > 0) && !HudRules.EndlessReserve(d.Reserve);   // an endless reserve (the Dreadnought's cannon) shows the clip
        int count = reserve ? d.Reserve : d.Clip;
        bool empty = count == 0 && d.Clip == 0;
        IReadOnlySet<string> show = spec is null ? NoPaths : ShowSets.Get(spec.Show);
        var optional = OptionalPaths;
        string equipment = d.GrenadeWargear.Contains("krak", StringComparison.OrdinalIgnoreCase) || d.GrenadeWargear.Contains("blind", StringComparison.OrdinalIgnoreCase) ? "blind_grenade_mc"
            : d.GrenadeWargear.Contains("stim", StringComparison.OrdinalIgnoreCase) ? "stimpack_mc" : "grenade_mc";
        int grenades = d.HasGrenade ? Math.Clamp(d.Grenades, 0, 5) : 0;
        var column = EquipmentState(grenades);   // stims-1213 T6: added content's own picture, count and timer for the column (none: the movie's pictures as before)
        if (column.Picture is not null) grenades = 0;   // the movie's pictures give way to the added item's own
        int Last(string path) => hud.Find($"{Box}/{path}")?.Placement.Character is int c ? hud.FrameCount(c) - 1 : 0;
        int frameGren = Last("frame_gren_mc"), frameNoGren = Last("frame_nogren_mc");
        string? bar = spec?.Bar;
        DrawWalk(hud, box.Placement.Character, 0, root, (path, _) => path == "frame_gren_mc" ? frameGren : path == "frame_nogren_mc" ? frameNoGren
            : path == "loadout_mc/grenade_bg_mc" ? 0 : bar is not null && path == bar ? barFrame : null,
            ch => hud.HasClip(ch),
            path => path == spec?.Count ? count.ToString() : null,
            path => path == spec?.Count && empty ? MovieRed : null, 1f,
            skip: path =>
            {
                if (optional.Contains(path)) return !show.Contains(path);
                if (path == "frame_gren_mc") return true;   // its frames hold almost nothing as read; the box frame is frame_nogren_mc in both cases (ours)
                if (path == "frame_nogren_mc") return false;
                if (path.EndsWith("ammo_depleted", StringComparison.Ordinal) || path.EndsWith("weapon_txt", StringComparison.Ordinal)) return true;
                if (path.StartsWith("loadout_mc/grenade_bg_mc/grenade0", StringComparison.Ordinal))
                {
                    // grenade00 is the bottom one; the held ones show, each with the equipment's picture.
                    string rest = path["loadout_mc/grenade_bg_mc/grenade0".Length..];
                    if (rest.Length >= 1 && rest[0] - '0' >= grenades) return true;
                    int slash = rest.IndexOf('/');
                    return slash >= 0 && rest[(slash + 1)..] != equipment;
                }
                if (path.StartsWith(WeaponBoxRules.LauncherDisplay, StringComparison.Ordinal))
                {
                    // The launcher's rounds (ui/hud-2): the slots below the rounds left (clip and reserve); its red reload glow is not driven (hidden).
                    if (WeaponBoxRules.LauncherRoundIndex(path) is int slot) return !WeaponBoxRules.LauncherRoundLoaded(slot, LauncherDemo ? (int)(_time * 2.0) % 19 : d.Clip + d.Reserve);
                    return path.EndsWith("vengeance_reload", StringComparison.Ordinal);
                }
                if (path.StartsWith("Ammo_Stalker_mc/round", StringComparison.Ordinal) && path.Length > 21 && char.IsDigit(path[21]))
                    return !WeaponBoxRules.RoundLoaded(path[21] - '0', d.Clip, d.ClipMax);
                return false;
            }, fontScale: FeedFontScale);   // the count's digits on the footage: 0.8 of the field's size in our font, as the feed's names (measured)
        if (column.Picture is not null || column.Label is not null) DrawEquipmentColumn(hud, Box, box, root, slideSprite, slideEnd, column);
        // The weapon's picture where the movie loads it (gun_mc: an empty holder the game fills; its registration point is the picture's top left).
        if (hud.Find($"{Box}/loadout_mc/gun_mc", id => id == slideSprite ? slideEnd : null) is { } gun && box.ToStage.Inverse() is { } inv
            && d.WeaponWargear.Length > 0 && _art?.WeaponIcon(d.WeaponWargear) is { } icon && _art.Texture(icon) is { } tex)
        {
            var xf = root * ToXf(inv.After(gun.ToStage));
            var size = tex.GetSize();
            DrawSetTransformMatrix(_base * _localXf * xf);
            DrawTextureRect(tex, new Rect2(size * (1f - BoxPictureScale) / 2f, size * BoxPictureScale), false, new Color(BoxPictureShade, BoxPictureShade, BoxPictureShade, 1f));
            DrawSetTransformMatrix(_base * _localXf);
        }
        return true;
    }

    // ---- the equipment column's added states (stims-1213 T6; the owner-approved mockups equip-ui-1213 06 and stims-1213 t6-mockups 01-03) ----

    /// <summary>What the equipment column shows: an own picture (null: the movie's) drawn <c>Shown</c> times from the bottom at <c>Alpha</c>, and a timer (gold label over white seconds; null: none).</summary>
    readonly record struct EquipmentColumn(Texture2D? Picture, int Shown, string? Label, float Seconds, float Alpha);

    /// <summary>The column's state: the movie's pictures for <paramref name="held"/> items and no timer, unless added content says otherwise (<see cref="ExtrasEquipmentState"/>).</summary>
    EquipmentColumn EquipmentState(int held)
    {
        Texture2D? picture = null; string? label = null; int shown = held; float seconds = 0f, alpha = 1f;
        if (Data.HasGrenade) ExtrasEquipmentState(ref picture, ref shown, ref label, ref seconds, ref alpha);   // EXTRAS-HOOK added content (stims-1213 T6: the added items' pictures, STEALTH / RECHARGE / SHIELD / STIMS timers)
        return new EquipmentColumn(picture, Math.Clamp(shown, 0, 5), label, MathF.Max(0f, seconds), Math.Clamp(alpha, 0f, 1f));
    }

    /// <summary>
    /// Hook for added content (stims-1213 T6): the equipment column's own <paramref name="picture"/> (drawn <paramref name="shown"/> times, at <paramref name="alpha"/>) and timer
    /// (<paramref name="label"/> over <paramref name="seconds"/>); called with the movie's count in <paramref name="shown"/> and nothing else set. Nothing without added content.
    /// </summary>
    partial void ExtrasEquipmentState(ref Texture2D? picture, ref int shown, ref string? label, ref float seconds, ref float alpha);

    /// <summary>
    /// The timer's label (Bahnschrift at width 80, the owner's 17 px card of 2026-12-14), the seconds (30 px) and the picture (48 x 32 px), at 1920 x 1080 and HUD 100 %, where the movie's five grenade
    /// slots span <see cref="ColumnSpanPx"/>; every size and place scales with that span, so the column keeps its look at any HUD scale and window (measured on a windowed capture: the slots' points sit
    /// at the column's left edge, the column is about 0.65 of the span right of them).
    /// </summary>
    const float ColumnLabelPx = 17f, ColumnSecondsPx = 30f, ColumnSpanPx = 106f, ColumnAcross = 0.65f, ColumnLabelDown = 0.15f, ColumnSecondsGap = 0.34f, ColumnPictureUp = 0.06f;
    static readonly Vector2 ColumnPicturePx = new(48f, 32f);

    /// <summary>The added column: the own pictures in the movie's grenade slots from the bottom, the timer at the top of the column, tilted with the box.</summary>
    void DrawEquipmentColumn(HudMovie hud, string boxPath, (SmFormats.Gfx.GfxPlacement Placement, SmFormats.Gfx.GfxMatrix ToStage) box, Transform2D root, int slideSprite, int slideEnd, in EquipmentColumn column)
    {
        if (box.ToStage.Inverse() is not { } inv) return;
        Vector2? Slot(int i) => hud.Find($"{boxPath}/loadout_mc/grenade_bg_mc/grenade0{i}", id => id == slideSprite ? slideEnd : null) is { } g ? (root * ToXf(inv.After(g.ToStage))).Origin : null;
        if (Slot(0) is not { } bottom || Slot(4) is not { } top) return;
        float span = (top - bottom).Length();
        if (span < 1f) return;
        var up = (top - bottom) / span;
        var right = new Vector2(-up.Y, up.X);
        if (right.X < 0f) right = -right;
        float k = span / ColumnSpanPx;   // the box's size against the 1080p reference
        float angle = MathF.Atan2(right.Y, right.X);
        var tint = new Color(1f, 1f, 1f, column.Alpha);
        if (column.Picture is { } tex)
            for (int i = 0; i < column.Shown; i++)
            {
                var at = (Slot(i) ?? bottom + (top - bottom) * (i / 4f)) + right * (ColumnAcross * span) + up * (ColumnPictureUp * span);
                DrawSetTransformMatrix(_base * _localXf * new Transform2D(angle, at));
                DrawTextureRect(tex, new Rect2(-ColumnPicturePx * k / 2f, ColumnPicturePx * k), false, tint);
            }
        if (column.Label is { } label)
        {
            var at = top + right * (ColumnAcross * span) - up * (ColumnLabelDown * span);
            DrawSetTransformMatrix(_base * _localXf * new Transform2D(angle, at));
            Txt(label, 0f, 0f, Math.Max(6, (int)MathF.Round(ColumnLabelPx * k)), MovieGold, 0, 3, 3);
            Txt(column.Seconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture), 0f, ColumnSecondsGap * span, Math.Max(8, (int)MathF.Round(ColumnSecondsPx * k)), White, 0, 3);
        }
        DrawSetTransformMatrix(_base * _localXf);
    }
}
