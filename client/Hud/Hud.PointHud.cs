using System;
using System.Collections.Generic;
using Godot;
using SmContent;
using SmSim;
using SmClient.Customizer.Model;

namespace SmClient;

// seize-point-hud-1208 (owner-approved mockup v3, 2026-12-08; client only): the Seize Ground point HUD in SM1's presentation. A point in view shows its marker in the world over its capture pad (the word
// CAPTURE or DEFEND above, the standard, the capture bar under it; the original's light beam and pad glow are the install's effects, NetworkView.SeizeBeams.cs); a point off screen or behind is an edge pin
// with the small word; the corner row over the score bars shows one small marker per point. Two arts (Options, Interface, POINT ICONS): NEW, the banner standards (PointBanners), and ORIGINAL, the decorator
// movie's triangles. Colours: PointHudRules.Look -> the HUD team colours (or the HUD editor's overrides). Drawn in two passes: the movie art in SegMarkers (under the team colours' recolour, as before), and
// everything coloured directly (the words, bars, banners, the NEW corner row) in SegPoints, which has no recolour, so each coloured draw gets one colour treatment. --old-point-markers keeps the old HUD.
public sealed partial class Hud
{
    /// <summary>
    /// <c>--old-point-fade</c> (restore switch, bug batch 10): a point's in-world marker fades to 60 % opacity from 25 to 70 m again (plate 2's far opacity); by default it keeps its opacity at any
    /// distance, so a point beyond cover reads through the level as SM1's decorator does (<see cref="PointHudRules.FarAlpha"/>).
    /// </summary>
    public static readonly bool OldPointFade = Array.IndexOf(OS.GetCmdlineUserArgs(), "--old-point-fade") >= 0;

    /// <summary><c>--old-point-pulse</c> (restore switch, classic-ui-1210 M5 re-review): the pulse multiplies the in-world opacity again (75 % x 35 % = 26 % at its lowest).</summary>
    public static readonly bool OldPointPulse = Array.IndexOf(OS.GetCmdlineUserArgs(), "--old-point-pulse") >= 0;

    /// <summary><c>--old-chaos-icon</c> (restore switch, classic-ui-1210 M5f): the corner row's Chaos icon at the data's place (not lowered).</summary>
    public static readonly bool OldChaosIcon = Array.IndexOf(OS.GetCmdlineUserArgs(), "--old-chaos-icon") >= 0;

    /// <summary><c>--old-row-letters</c> (restore switch, classic-ui-1210 M5f): the corner row's triangles without the letters over them (as SM1's row).</summary>
    public static readonly bool OldRowLetters = Array.IndexOf(OS.GetCmdlineUserArgs(), "--old-row-letters") >= 0;

    /// <summary>The corner row's letters (M5f): the triangle's centre and size in canvas pixels (recorded with the score panel's transform), the point's index.</summary>
    readonly List<(Vector2 Centre, float Box, int Index)> _rowLetters = new();

    /// <summary><c>--old-point-word</c> (restore switch, classic-ui-1210 M5): the NEW standard's world word at its size before M5 (44, <see cref="PointHudRules.OldWorldWordSize"/>).</summary>
    public static readonly bool OldPointWord = Array.IndexOf(OS.GetCmdlineUserArgs(), "--old-point-word") >= 0;

    /// <summary><c>--old-point-row</c> (restore switch, classic-ui-1210 M5): the corner row draws the NEW banners again under NEW point icons (default: SM1's triangles, boards 08 / 09).</summary>
    public static readonly bool OldPointRow = Array.IndexOf(OS.GetCmdlineUserArgs(), "--old-point-row") >= 0;

    /// <summary><c>--point-icons original|new</c> (capture aid, not saved): the art for this run whatever the setting.</summary>
    static readonly PointIconMode? PointIconsArg = ReadPointIconsArg();

    static PointIconMode? ReadPointIconsArg()
    {
        var args = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(args, "--point-icons");
        return i >= 0 && i + 1 < args.Length && Enum.TryParse<PointIconMode>(args[i + 1], true, out var m) ? m : null;
    }

    /// <summary>Whether the point markers draw the NEW banners this frame (else SM1's triangles).</summary>
    public bool PointIconsNew => PointHudRules.UseNew(PointIconsArg ?? _opt.PointIcons, PointsFaithful ?? PointHudRules.Faithful(Content));

    /// <summary>
    /// The faithful gate for the point icons when it is not the HUD's own <see cref="Content"/> (review M1): the HUD editor's sample frame from the menu passes the run's content profile here and keeps
    /// <see cref="Content"/> at none, so added content's HUD hooks stay off in the sample. Null: the match's content decides.
    /// </summary>
    public bool? PointsFaithful { get; set; }

    /// <summary>A point's place this frame (from <see cref="DrawObjectives"/>): in the world at its own screen place, or pinned to an edge.</summary>
    readonly record struct PointPlace(int Index, Vector2 Pos, bool Pinned);

    readonly List<PointPlace> _pointPlaces = new();
    /// <summary>The NEW corner row's markers (from the score panel, in canvas pixels): centre, box size in pixels, point index.</summary>
    readonly List<(Vector2 Centre, float Box, int Index)> _rowDraws = new();

    /// <summary>
    /// The ORIGINAL corner row's triangles (from the score panel, batch 8): the part frame they were placed in, the movie marker's transform, frame and blink. Drawn by <see cref="DrawOriginalRow"/> in
    /// <c>SegRow</c>, right after the panels, so the held-colour overrides can reach them without the team colours' recolour (the score panel never had that).
    /// </summary>
    readonly List<(Transform2D Base, Transform2D At, int Frame, float Blink)> _rowOriginal = new();
    HudMovie? _rowMovie;
    int _rowCharacter = -1, _rowMarker = -1;

    /// <summary>The ORIGINAL corner row (SegRow): the movie's objective_marker1 at each recorded place, in the score panel's own part frame.</summary>
    void DrawOriginalRow()
    {
        if (_rowOriginal.Count == 0 || _rowMovie is null) return;
        int marker = _rowMarker;
        _rowMarkDraw = _segNodes is not null && RowColours(_opt) is not null;   // b8b round 2 (review L1): not on the --old-hud-redraw path   // b8b: the added pieces too (they go to the add layer, not this segment)
        foreach (var (frameBase, at, frame, blink) in _rowOriginal)
        {
            _base = frameBase;
            DrawSetTransformMatrix(_base);
            DrawWalk(_rowMovie, _rowCharacter, 0, at, (path, _) => path == "objective_marker1" ? frame : null, ch => ch == marker,
                _ => null, null, blink, skip: path => path != "objective_marker1");
        }
        _rowMarkDraw = false;
        EndPart();
    }

    static PointRel RelOf(Rel r) => r switch { Rel.Own => PointRel.Friendly, Rel.Enemy => PointRel.Enemy, _ => PointRel.None };

    PointHudLook LookOf(Point p) => PointHudRules.Look(RelOf(p.Owner), RelOf(p.Side), p.Progress, p.Contested, PointWorking(p));

    Color PC(PointSlot slot)
    {
        uint c = _opt.Points.Resolve(slot, _opt.TeamPair);
        return new Color(((c >> 24) & 0xFF) / 255f, ((c >> 16) & 0xFF) / 255f, ((c >> 8) & 0xFF) / 255f);
    }

    /// <summary>The blink's mix this frame (1: the side's colour, 0.1: nearly the flash colour): the decorator movie's flash loop, times the editor's speed.</summary>
    float BlinkMix => DecoratorRules.FlashAlpha(_time * _opt.Points.BlinkSpeed, false);

    Color Tone(PointSlot slot, bool blink) => blink ? PC(PointSlot.Flash).Lerp(PC(slot), BlinkMix) : PC(slot);

    /// <summary>The pinned markers' footprint for the placement rules (NEW: the 64-unit banner with its word over it; ORIGINAL: the 85 % triangle with its word), times the edge scale.</summary>
    PinFootprint PinPrint()
    {
        float k = _opt.Points.EdgeScale;
        return PointIconsNew ? new PinFootprint(30f * k, 46f * k, 38f * k) : new PinFootprint(30f * k, 40f * k, 42f * k);
    }

    // ---------------------------------------------------------------- pass 1: places and the movie art (SegMarkers)

    /// <summary>The new presentation's first pass (called from <see cref="DrawObjectives"/>): every point's place; ORIGINAL draws the movie's art here, under the team colours' recolour.</summary>
    void PlacePoints(Vector2 vs)
    {
        var d = Data;
        var pts = _opt.Points;
        ObjectiveMarkerRules.Place(_markerInput, new System.Numerics.Vector2(vs.X, vs.Y), _markerPlaces, PinPrint(), pts.EdgeInset);
        bool neu = PointIconsNew;
        for (int i = 0; i < d.Points.Count; i++)
        {
            var p = d.Points[i];
            var place = _markerPlaces[i];
            bool inWorld = !place.Drawn;
            if (inWorld && (p.Behind || !float.IsFinite(p.Screen.X))) continue;
            var pos = inWorld ? p.Screen / _scale : new Vector2(place.Position.X, place.Position.Y);
            if (inWorld && (pos.X < -200f || pos.X > vs.X + 200f || pos.Y < -200f || pos.Y > vs.Y + 200f)) continue;
            _pointPlaces.Add(new PointPlace(i, pos, !inWorld));
            if (neu) continue;
            BeginScaledAbout(pos, _opt.PartScale(HudPart.PointMarkers));
            if (inWorld)
            {
                var (alpha, fade) = PointHudRules.DistanceFade(p.ViewDistance > 0f ? p.ViewDistance : p.Distance, OldPointFade);
                DrawOriginalMarker(p, pos, pts.StandardScale * fade, alpha);
            }
            else DrawOriginalMarker(p, pos, ObjectiveMarkerRules.MarkerScale * pts.EdgeScale, 1f);
        }
        EndPart();
    }

    /// <summary>SM1's triangle (the decorator movie's marker; the dark plate for a quiet neutral point; the drawn emblem without the movie) at <paramref name="k"/> of its in-game size, no word or bar.</summary>
    void DrawOriginalMarker(Point p, Vector2 pos, float k, float alpha)
    {
        // b8b rounds 3 and 5 (owner 2026-12-09, lead 52 item 23 for both icon sets): a contested point or one a side is taking pulses (instead of the movie's flash), the same pulse as NEW.
        float flash = PointHudRules.MarkerOpacity(LookOf(p).Pulse, ContestPulseNow, PointBlink(p));
        float blink = flash * alpha;
        if (PointLabel(p) != "neutral" && DrawMoviePointMarker(p, pos, blink, k, ownLetter: true))
        {
            int size = (int)MathF.Round(26f * k);
            Txt(p.Letter, pos.X + 0.2f * StageToVirtual * k, pos.Y - 5.1f * StageToVirtual * k + 0.36f * size, size, new Color(1f, 1f, 1f, blink), 0, 4, 2);
            return;
        }
        if (p.OwnerTeam == Team.None)
        {
            Poly(Chamfered(pos.X - 15f * k, pos.Y - 17f * k, 30f * k, 34f * k, 5f * k), new Color(0.03f, 0.03f, 0.03f, 0.8f * blink), new Color(0.75f, 0.75f, 0.75f, 0.7f * blink), 1.5f);
            Txt(p.Letter, pos.X, pos.Y + 9f * k, (int)MathF.Round(26f * k), new Color(1f, 1f, 1f, blink), 0, 2, 2);
        }
        else
        {
            PointEmblem(p, pos, 46f * k, blink);   // b8b round 5 (review nit): the emblem without the movie pulses with its letter
            int size = (int)MathF.Round(26f * k);
            Txt(p.Letter, pos.X, pos.Y + 0.36f * size, size, new Color(1f, 1f, 1f, blink), 0, 4, 2);
        }
    }

    // ---------------------------------------------------------------- pass 2: words, bars, banners (SegPoints)

    /// <summary>
    /// The second pass: for each placed point its word, NEW banner and capture bar (no frame since b8b rounds 3-4); then the NEW corner row. Geometry (virtual units): NEW, the 96-unit art box <see cref="PointHudRules.WorldBox"/>
    /// wide in the world (pins <see cref="PointHudRules.PinBox"/>), the word's baseline <see cref="PointHudSettings.LabelOffset"/> over the crossbar, the bar <see cref="PointHudSettings.BarOffset"/> under
    /// the cloth; ORIGINAL, the movie triangle's top and bottom 30 units from its centre at in-game size.
    /// </summary>
    void DrawPointOverlay(Vector2 vs)
    {
        if (OldPointMarkers) return;
        var d = Data;
        var pts = _opt.Points;
        bool neu = PointIconsNew;
        if (_pointPlaces.Count > 0)
        {
            foreach (var pl in _pointPlaces)
            {
                var p = d.Points[pl.Index];
                var look = LookOf(p);
                BeginScaledAbout(pl.Pos, _opt.PartScale(HudPart.PointMarkers));
                float pulse = look.Pulse ? ContestPulseNow : 1f, alpha = 1f, k;   // b8b rounds 3-4: the whole contested or capturing marker (art, word, bar) pulses
                if (!pl.Pinned)
                {
                    var (a, fade) = PointHudRules.DistanceFade(p.ViewDistance > 0f ? p.ViewDistance : p.Distance, OldPointFade);
                    alpha *= a; k = pts.StandardScale * fade;
                    if (d.PointBeamPreview) BeamPreview(pl.Pos, k);
                }
                else k = pts.EdgeScale;
                if (neu)
                {
                    float box = (pl.Pinned ? PointHudRules.PinBox : PointHudRules.WorldBox) * k;
                    // classic-ui-1210 M5 re-review (owner 2026-12-11, decisions/2026-12-11-capture-pulse.md: "never below 35 %"): the pulse runs from each piece's own opacity down to 35 % shown,
                    // not 35 % of it (the in-world standard's 75 % fell to 26 %); --old-point-pulse multiplies as before.
                    float markerA = PointHudRules.PulseShown(pulse, alpha * (pl.Pinned ? 1f : PointHudRules.WorldMarkerAlpha), OldPointPulse) / MathF.Max(alpha, 1e-4f);
                    float wordA = PointHudRules.PulseShown(pulse, alpha * (pl.Pinned ? 1f : PointHudRules.WorldWordAlpha), OldPointPulse) / MathF.Max(alpha, 1e-4f);
                    float top = pl.Pos.Y - box / 2f + PointHudRules.ArtTop / PointHudRules.ViewBox * box;
                    float bottom = pl.Pos.Y - box / 2f + PointHudRules.ArtBottom / PointHudRules.ViewBox * box;
                    float unit = box / PointHudRules.WorldBox;   // the editor's pixel offsets at the drawn size
                    float barW = 0.78f * box * pts.BarScale, barH = MathF.Max(4f, 0.07f * box) * pts.BarScale;
                    float barY = bottom + pts.BarOffset * unit + barH / 2f;
                    DrawBanner(p, look, pl.Pos, box, alpha * markerA);
                    Word(look, pl.Pos.X, top + (pl.Pinned ? -4f * k : pts.LabelOffset * unit), pl.Pinned ? PointHudRules.PinWordSize * k : (OldPointWord ? PointHudRules.OldWorldWordSize : PointHudRules.WorldWordSize) * k, alpha * wordA);
                    Bar(look, new Vector2(pl.Pos.X, barY), barW, barH, alpha * markerA);
                }
                else
                {
                    float kk = pl.Pinned ? ObjectiveMarkerRules.MarkerScale * k : k;
                    float unit = kk;
                    alpha = PointHudRules.PulseShown(pulse, alpha, OldPointPulse);   // the ORIGINAL word and bar at full base: the pulse as before
                    float top = pl.Pos.Y - 30f * kk, bottom = pl.Pos.Y + 30f * kk;
                    Word(look, pl.Pos.X, top + (pl.Pinned ? -2f * kk : pts.LabelOffset * unit), pl.Pinned ? PointHudRules.PinWordSize * k : PointHudRules.OldWorldWordSize * 0.62f * k, alpha);
                    float barW = 62f * kk * pts.BarScale, barH = 9f * kk * pts.BarScale;
                    Bar(look, new Vector2(pl.Pos.X, bottom + (pl.Pinned ? 4f * kk : pts.BarOffset * unit) + barH / 2f), barW, barH, alpha);
                }
            }
            EndPart();
        }
        if (_rowLetters.Count > 0)
        {
            // classic-ui-1210 M5f (owner 2026-12-12, board 08's A B C over the triangles): each point's letter centred over its triangle in the point words' face and outline
            // (PointHudRules.RowLetterSize / RowLetterGap of the row's box), bone white; it follows the row's place, scale and switch.
            var keepL = _base;
            DrawSetTransformMatrix(Transform2D.Identity);
            foreach (var (centre, box, index) in _rowLetters)
            {
                if (index >= d.Points.Count) continue;
                int size = Math.Max(8, (int)MathF.Round(PointHudRules.RowLetterSize * box));
                float baseline = centre.Y - PointHudRules.RowLetterGap * box;
                Txt(d.Points[index].Letter, centre.X, baseline, size, PC(PointSlot.Neutral), 0, size > 30 ? 4 : 3, 2);   // review nit: the pins' neutral word's colour and outline
            }
            DrawSetTransformMatrix(keepL);
        }
        if (_rowDraws.Count > 0 && neu)
        {
            // The corner row: in canvas pixels (recorded with the score panel's own transform).
            var keep = _base;
            DrawSetTransformMatrix(Transform2D.Identity);
            foreach (var (centre, box, index) in _rowDraws)
            {
                if (index >= d.Points.Count) continue;
                var p = d.Points[index];
                var look = LookOf(p);
                DrawBanner(p, look, centre, box, 1f);
                float bottom = centre.Y - box / 2f + PointHudRules.ArtBottom / PointHudRules.ViewBox * box;
                float barH = MathF.Max(3f, 0.08f * box);
                Bar(look, new Vector2(centre.X, bottom + 0.06f * box + barH / 2f), 0.78f * box, barH, 1f);
            }
            DrawSetTransformMatrix(keep);
        }
    }

    /// <summary>b8b round 3: the contested (round 4: and capturing) pulse now (<see cref="PointHudRules.ContestPulse"/> on the HUD clock at the editor's blink speed).</summary>
    float ContestPulseNow => PointHudRules.ContestPulse(_time * _opt.Points.BlinkSpeed);

    void Word(PointHudLook look, float x, float baseline, float size, float alpha)
    {
        var c = Tone(look.WordColour, look.Blink);
        Txt(look.Word, x, baseline, Math.Max(8, (int)MathF.Round(size)), new Color(c, alpha), 0, size > 30f ? 4 : 3, 2);
    }

    /// <summary>The capture bar (centre <paramref name="c"/>): the fill from the left in the taking side's colour over a dark track with a light rim; hidden at no fill.</summary>
    void Bar(PointHudLook look, Vector2 c, float w, float h, float alpha)
    {
        if (look.BarFill <= 0f) return;
        float fill = DecoratorRules.CaptureBarFill(DecoratorRules.CaptureBarFrame(look.BarFill));
        var box = new Rect2(c.X - w / 2f, c.Y - h / 2f, w, h);
        // classic-ui-1210 M5 recheck (owner 2026-12-11, never below 35 %): the track and rim keep their 85 % / 90 % share but never under 35 % shown while the marker itself shows that much (ours)
        DrawRect(box.Grow(1.5f), new Color(0.04f, 0.04f, 0.04f, PointHudRules.ShareFloored(0.85f, alpha, OldPointPulse)));
        DrawRect(new Rect2(box.Position, new Vector2(w * fill, h)), new Color(PC(look.Bar), alpha));
        DrawRect(box, new Color(0.73f, 0.70f, 0.63f, PointHudRules.ShareFloored(0.9f, alpha, OldPointPulse)), false, MathF.Max(1f, h * 0.18f));
    }

    /// <summary>The NEW standard: the layers of <see cref="PointHudRules.Layers"/> in one box (<paramref name="box"/> wide, centred), masks tinted with the muted slot colour; F to H take the font letter.</summary>
    void DrawBanner(Point p, PointHudLook look, Vector2 centre, float box, float alpha)
    {
        var set = PointBanners.Textures(_opt.Points.Wear);
        if (set is null && !PointBanners.Failed) return;   // review L4: the art is still being rasterised off the draw path (the first frames of a Seize match)
        var rect = new Rect2(centre.X - box / 2f, centre.Y - box / 2f, box, box);
        if (set is null)
        {
            // No art (it failed to load): a plate in the cloth's colour with the letter.
            var cloth = look.Cloth == PointRel.None ? new Color(0.55f, 0.55f, 0.55f) : PC(look.Cloth == PointRel.Friendly ? PointSlot.HeldOurs : PointSlot.HeldEnemy);
            Poly(Chamfered(rect.Position.X + box * 0.15f, rect.Position.Y + box * 0.1f, box * 0.7f, box * 0.7f, box * 0.08f), new Color(cloth.Darkened(0.4f), 0.85f * alpha), new Color(0.8f, 0.78f, 0.7f, alpha), 2f);
        }
        else
        {
            var layers = PointHudRules.Layers(look.Cloth, look.Keeper, p.Letter);
            for (int i = 0; i < layers.Count; i++)
            {
                var (layer, tint, keeper) = layers[i];
                if (!set.TryGetValue(layer, out var tex)) continue;
                // The cloth and trim take the holder's colour; the keeper tab the taking side's.
                var slot = keeper ? (tint == PointRel.Friendly ? PointSlot.CaptureOurs : PointSlot.CaptureEnemy) : (tint == PointRel.Friendly ? PointSlot.HeldOurs : PointSlot.HeldEnemy);
                var mod = tint == PointRel.None ? new Color(1f, 1f, 1f, alpha) : Muted(PC(slot), alpha);
                DrawTextureRect(tex, rect, false, mod);
            }
        }
        if (set is null || !PointHudRules.HasLetterLayer(p.Letter))
        {
            int size = Math.Max(8, (int)MathF.Round(box * 0.42f));
            Txt(p.Letter, centre.X, centre.Y + box * 0.04f + 0.36f * size, size, new Color(0.97f, 0.96f, 0.91f, alpha), 0, Math.Max(2, (int)(box * 0.05f)), 2);
        }
    }

    Color Muted(Color c, float alpha)
    {
        // Owner 2026-12-08 ("brighter ... pop just like the old ones"): the tint lifted (PointHudRules.Vivid), then the wear's light muting.
        var (r, g, b) = PointHudRules.Muted(PointHudRules.Vivid((c.R, c.G, c.B)), _opt.Points.Wear);
        return new Color((float)r, (float)g, (float)b, alpha);
    }

    /// <summary>The HUD editor's sample frame (no 3D world): a soft stand-in for the beam and the pad glow under an in-world marker (ours; in a match the install's effect draws them).</summary>
    void BeamPreview(Vector2 pos, float k)
    {
        var pts = _opt.Points;
        float w = 46f * k * pts.BeamWidth, h = 300f * k * pts.BeamHeight, a = 0.32f * pts.BeamIntensity;
        float padY = pos.Y + 170f * k, topY = padY - h;
        var warm = new Color(1f, 0.93f, 0.75f);
        var clear = new Color(warm, 0f);
        DrawPolygon([new(pos.X - w, topY), new(pos.X, topY), new(pos.X, padY), new(pos.X - w * 1.3f, padY)], [clear, new Color(warm, a * 0.3f), new Color(warm, a), clear]);
        DrawPolygon([new(pos.X, topY), new(pos.X + w, topY), new(pos.X + w * 1.3f, padY), new(pos.X, padY)], [new Color(warm, a * 0.3f), clear, clear, new Color(warm, a)]);
        for (int i = 0; i < 4; i++) DrawSetEllipse(new Vector2(pos.X, padY), 70f * k * (1f - i * 0.2f), 14f * k * (1f - i * 0.2f), new Color(warm, a * 0.35f));
    }

    void DrawSetEllipse(Vector2 c, float rx, float ry, Color col)
    {
        var poly = new Vector2[24];
        for (int i = 0; i < poly.Length; i++) { float t = MathF.Tau * i / poly.Length; poly[i] = c + new Vector2(MathF.Cos(t) * rx, MathF.Sin(t) * ry); }
        DrawColoredPolygon(poly, col);
    }
}
