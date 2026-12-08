using System;
using System.Collections.Generic;
using System.Numerics;

namespace SmContent;

/// <summary>Where a Seize Ground point's world marker goes this frame: not drawn, at the point's own place on screen, or pinned to the screen's edge.</summary>
/// <param name="Drawn">Whether the marker is drawn at all.</param>
/// <param name="Pinned">Whether it stands pinned to an edge (the point is off screen or behind the camera).</param>
/// <param name="Position">Its centre in the HUD's virtual units (1080 high).</param>
public readonly record struct PointMarkerPlacement(bool Drawn, bool Pinned, Vector2 Position);

/// <summary>
/// A pinned marker's footprint around its centre (virtual units): half its width, how far it reaches over and under its centre. <see cref="ObjectiveMarkerRules.Footprint"/> is the 85 % triangle without
/// a word (point-markers-1201 step 4); seize-point-hud-1208 passes the banner's or the triangle's with the small CAPTURE / DEFEND word over it.
/// </summary>
public readonly record struct PinFootprint(float HalfWidth, float Top, float Bottom);

/// <summary>
/// The Seize Ground point markers' placement rules that need no engine (point-markers-1201, owner 2026-12-01: "remove completely the capture point hud icons that appear around the players
/// screen ... i just want to see the edge-pinned ones marked A, B, C, D, E. on a map with less than 5 points the markers are centered above the score line"). The world markers: a point whose
/// marker would stand inside the screen area draws nothing; an off-screen or behind point is pinned to the screen's edge, spread so that no two pinned markers overlap. The score row: up to five
/// markers above the score frame, centred on the movie's own four-slot row. <c>--old-point-markers</c> restores the rules before (<see cref="PlaceOld"/>, <see cref="OldScoreRowSlots"/>).
/// Every value here is ours (spec "In-game HUD (M44)": "Point markers: edge-pinned only"; "HUD from the movies (ui/hud-fidelity)": "Score panel: point markers").
/// </summary>
public static class ObjectiveMarkerRules
{
    /// <summary>The screen area's margins (virtual units, 1080 high): the pinned markers stay off the corner panels and the score bar (M44's values, ours).</summary>
    public const float MarginX = 80f, MarginTop = 215f, MarginBottom = 290f;

    /// <summary>
    /// A pinned marker's size against the in-game original's (point-markers-1201 step 4, owner 2026-12-03: "from the in-game original's proportions, 85 % size, keep the letter emblem and
    /// capture bar, drop the word and the distance"): the decorator movie's point marker at 0.85 of its in-game scale (stage to screen), the letter, the capture bar and its place under the
    /// emblem likewise. The score row's markers keep their size (the owner's 85 % covers the edge-pinned markers). <c>--old-point-markers</c> keeps the full-size marker with the word and the
    /// distance.
    /// </summary>
    public const float MarkerScale = 0.85f;

    /// <summary>
    /// A pinned marker's footprint around its centre (virtual units, at <see cref="MarkerScale"/>): the emblem (the movie's widest frame 44 stage units across, 66 at in-game scale, 56 at
    /// 0.85; the owned emblem's top about 20 over the centre) and the capture bar under it (its backing's bottom about 41 under the centre); no word and no distance (step 4). Rounded up with a
    /// little spare: 60 wide, 22 over and 42 under the centre. Two pinned markers whose footprints meet are spread apart (ours).
    /// </summary>
    public const float FootprintHalfWidth = 30f, FootprintTop = 22f, FootprintBottom = 42f;

    /// <summary>The step-4 footprint as a value (<see cref="Place(IReadOnlyList{ValueTuple{Vector2, bool}}, Vector2, List{PointMarkerPlacement})"/>'s).</summary>
    public static readonly PinFootprint Footprint = new(FootprintHalfWidth, FootprintTop, FootprintBottom);

    /// <summary>The space left between two spread markers' footprints (virtual units, ours).</summary>
    public const float SpreadGap = 4f;

    /// <summary>The most markers the score row shows (owner 2026-12-01: "A, B, C, D, E"); a custom map's sixth to eighth point (a match takes eight) has no slot.</summary>
    public const int ScoreRowMax = 5;

    /// <summary>The old score row's slot count (the movie's <c>objective_marker1</c> .. <c>4</c>; <c>--old-point-markers</c>).</summary>
    public const int OldScoreRowSlots = 4;

    /// <summary>Whether a marker at <paramref name="screen"/> (virtual units) stands inside the screen area: in front of the camera and within the margins.</summary>
    public static bool InView(Vector2 screen, bool behind, Vector2 viewport) => InView(screen, behind, viewport, 0f);

    /// <summary><see cref="InView(Vector2, bool, Vector2)"/> with the margins moved <paramref name="inset"/> further in (the HUD editor's edge inset; 0: the margins).</summary>
    public static bool InView(Vector2 screen, bool behind, Vector2 viewport, float inset) =>
        !behind && screen.X > MarginX + inset && screen.X < viewport.X - MarginX - inset && screen.Y > MarginTop + inset && screen.Y < viewport.Y - MarginBottom - inset;

    /// <summary>
    /// The place on the margins' rectangle in the point's direction from the screen's centre (a point behind the camera: the opposite direction), as M44 clamped it; <paramref name="sideEdge"/>
    /// is true when it lands on the left or right edge (else the top or bottom).
    /// </summary>
    public static Vector2 Pin(Vector2 screen, bool behind, Vector2 viewport, out bool sideEdge) => Pin(screen, behind, viewport, 0f, out sideEdge);

    /// <summary><see cref="Pin(Vector2, bool, Vector2, out bool)"/> on the margins moved <paramref name="inset"/> further in.</summary>
    public static Vector2 Pin(Vector2 screen, bool behind, Vector2 viewport, float inset, out bool sideEdge)
    {
        var c = viewport / 2f;
        var dir = screen - c;
        if (behind) dir = -dir;
        if (dir.LengthSquared() < 1f) dir = new Vector2(0f, 1f);
        float sx = dir.X != 0f ? MathF.Max(0f, viewport.X / 2f - MarginX - inset) / MathF.Abs(dir.X) : float.MaxValue;
        float sy = dir.Y != 0f ? MathF.Max(0f, dir.Y > 0 ? viewport.Y / 2f - MarginBottom - inset : viewport.Y / 2f - MarginTop - inset) / MathF.Abs(dir.Y) : float.MaxValue;
        sideEdge = sx < sy;
        return c + dir * MathF.Min(sx, sy);
    }

    /// <summary>Whether two markers' footprints (centres <paramref name="a"/>, <paramref name="b"/>) overlap, with <see cref="SpreadGap"/> between them.</summary>
    public static bool Overlap(Vector2 a, Vector2 b) => Overlap(a, b, Footprint);

    /// <summary>Whether two markers of footprint <paramref name="f"/> overlap, with <see cref="SpreadGap"/> between them.</summary>
    public static bool Overlap(Vector2 a, Vector2 b, PinFootprint f) =>
        MathF.Abs(a.X - b.X) < 2f * f.HalfWidth + SpreadGap && MathF.Abs(a.Y - b.Y) < f.Top + f.Bottom + SpreadGap;

    /// <summary>
    /// The markers' places this frame (the default rule): a point inside the screen area draws nothing; an off-screen or behind one is pinned to the edge (<see cref="Pin"/>), then moved along
    /// its edge (a side edge: up and down; the top or bottom: left and right) to the nearest place on the margins' rectangle where it overlaps no marker placed before it (in the points' order);
    /// only when its edge has no such place, a row further in.
    /// <paramref name="result"/> is cleared and gets one entry per point, in order.
    /// </summary>
    public static void Place(IReadOnlyList<(Vector2 Screen, bool Behind)> points, Vector2 viewport, List<PointMarkerPlacement> result) => Place(points, viewport, result, Footprint, 0f);

    /// <summary>
    /// <see cref="Place(IReadOnlyList{ValueTuple{Vector2, bool}}, Vector2, List{PointMarkerPlacement})"/> for markers of footprint <paramref name="f"/> on the margins moved <paramref name="inset"/> further
    /// in (seize-point-hud-1208: the pins with their word; the HUD editor's edge inset).
    /// </summary>
    public static void Place(IReadOnlyList<(Vector2 Screen, bool Behind)> points, Vector2 viewport, List<PointMarkerPlacement> result, PinFootprint f, float inset)
    {
        result.Clear();
        float stepY = f.Top + f.Bottom + SpreadGap, stepX = 2f * f.HalfWidth + SpreadGap;
        for (int i = 0; i < points.Count; i++)
        {
            var (screen, behind) = points[i];
            if (InView(screen, behind, viewport, inset)) { result.Add(new PointMarkerPlacement(false, false, screen)); continue; }
            var pos = Pin(screen, behind, viewport, inset, out bool side);
            if (Collides(pos, result, f))
            {
                // Along the edge first (nearest first, alternating); only when the edge has no room, a row further in (a side edge: toward the middle in x; the top or bottom: in y).
                // Every place stays within the margins' rectangle.
                float alongStep = side ? stepY : stepX, inStep = side ? stepX : stepY;
                float inSign = side ? (pos.X <= viewport.X / 2f ? 1f : -1f) : (pos.Y <= viewport.Y / 2f ? 1f : -1f);
                int reach = 2 * points.Count + 2;
                bool found = false;
                for (int depth = 0; depth <= points.Count && !found; depth++)
                    for (int k = 0; k <= reach && !found; k++)
                        foreach (float sign in (ReadOnlySpan<float>)[1f, -1f])
                        {
                            if (depth == 0 && k == 0) continue;
                            float along = sign * k * alongStep, inward = inSign * depth * inStep;
                            var tried = side ? new Vector2(pos.X + inward, pos.Y + along) : new Vector2(pos.X + along, pos.Y + inward);
                            if (!InMargins(tried, viewport, inset) || Collides(tried, result, f)) continue;
                            pos = tried; found = true; break;
                        }
            }
            result.Add(new PointMarkerPlacement(true, true, pos));
        }
    }

    /// <summary>Whether a marker centre lies on or within the margins' rectangle (where pinned markers stand).</summary>
    public static bool InMargins(Vector2 pos, Vector2 viewport) => InMargins(pos, viewport, 0f);

    /// <summary><see cref="InMargins(Vector2, Vector2)"/> on the margins moved <paramref name="inset"/> further in.</summary>
    public static bool InMargins(Vector2 pos, Vector2 viewport, float inset) =>
        pos.X >= MarginX + inset - 0.01f && pos.X <= viewport.X - MarginX - inset + 0.01f && pos.Y >= MarginTop + inset - 0.01f && pos.Y <= viewport.Y - MarginBottom - inset + 0.01f;

    static bool Collides(Vector2 pos, List<PointMarkerPlacement> placed, PinFootprint f)
    {
        foreach (var q in placed) if (q.Drawn && Overlap(q.Position, pos, f)) return true;
        return false;
    }

    /// <summary>
    /// The rule before point-markers-1201 (<c>--old-point-markers</c>), exactly: every point draws; inside the screen area at its own place, else pinned (<see cref="Pin"/>); a marker within
    /// 60 x 70 units of one placed before it moves 64 units right, up to four times.
    /// </summary>
    public static void PlaceOld(IReadOnlyList<(Vector2 Screen, bool Behind)> points, Vector2 viewport, List<PointMarkerPlacement> result)
    {
        result.Clear();
        for (int i = 0; i < points.Count; i++)
        {
            var (screen, behind) = points[i];
            bool inside = InView(screen, behind, viewport);
            var pos = inside ? screen : Pin(screen, behind, viewport, out _);
            for (int tries = 0; tries < 4 && result.Exists(q => MathF.Abs(q.Position.X - pos.X) < 60f && MathF.Abs(q.Position.Y - pos.Y) < 70f); tries++) pos.X += 64f;
            result.Add(new PointMarkerPlacement(true, !inside, pos));
        }
    }

    // ---------------------------------------------------------------- the score row

    /// <summary>
    /// The score row's places for <paramref name="count"/> markers (at most <see cref="ScoreRowMax"/>), in the score panel's movie pixels: each marker's registration point's x (the movie's slots
    /// stand at y 7) and the markers' scale about their art's middle (<paramref name="artCentre"/> right of the registration point). The row is centred on the movie's own four slots
    /// (<paramref name="firstSlot"/>, <paramref name="spacing"/> apart, <paramref name="slots"/> of them: 125, 45, 4), so four markers stand exactly in the movie's slots and three are centred on
    /// them. A row whose last marker's art (<paramref name="artHalfWidth"/> either side of its middle, the widest frame's) would reach past <paramref name="rightLimit"/> (the time left's field)
    /// shrinks as a whole, its spacing and its markers by one factor, until it ends there (five: 37.8 apart at 0.84; ours).
    /// </summary>
    public static (float[] Xs, float Scale) ScoreRow(int count, float firstSlot, float spacing, int slots, float artCentre, float artHalfWidth, float rightLimit)
    {
        count = Math.Clamp(count, 0, ScoreRowMax);
        var xs = new float[count];
        if (count == 0) return (xs, 1f);
        float centre = firstSlot + spacing * (slots - 1) / 2f;
        float half = (count - 1) / 2f;
        float scale = 1f;
        // The last marker's art ends at centre + artCentre + step * half + scale * artHalfWidth, with scale = step / spacing.
        float room = rightLimit - (centre + artCentre);
        if (spacing > 0f && centre + artCentre + spacing * half + artHalfWidth > rightLimit && room > 0f)
            scale = Math.Clamp(room / (half * spacing + artHalfWidth), 0.1f, 1f);
        float step = spacing * scale;
        for (int i = 0; i < count; i++) xs[i] = centre + step * (i - half);
        return (xs, scale);
    }
}
