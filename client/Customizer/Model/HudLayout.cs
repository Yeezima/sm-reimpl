using System;
using System.Collections.Generic;

namespace SmClient.Customizer.Model;

/// <summary>A rectangle in the HUD's virtual space (units of a 1080-high screen; engine-free).</summary>
public readonly record struct HudRect(float X, float Y, float W, float H)
{
    public float Right => X + W;
    public float Bottom => Y + H;
    public float CentreX => X + W / 2f;
    public float CentreY => Y + H / 2f;
    public HudRect Moved(float x, float y) => this with { X = x, Y = y };
}

/// <summary>A part's place and size on the screen: its default box, the box it is drawn in, and the uniform scale between them (a point p of the default drawing lands at <c>Box.X + (p - Default.X) * Scale</c>).</summary>
public readonly record struct HudPlacement(HudRect Default, HudRect Box, float Scale)
{
    public float MapX(float x) => Box.X + (x - Default.X) * Scale;
    public float MapY(float y) => Box.Y + (y - Default.Y) * Scale;
    /// <summary>The offset of the transform <c>p' = p * Scale + Offset</c>.</summary>
    public (float X, float Y) Offset => (Box.X - Default.X * Scale, Box.Y - Default.Y * Scale);
}

/// <summary>One edit-mode snap: the guide drawn (vertical at x, or horizontal at y) and why.</summary>
public readonly record struct HudSnap(bool Vertical, float At, string Reason);

/// <summary>
/// The HUD layout's geometry (owner 2026-12-01, HUD edit mode; ours, engine-free): each part's default box (<see cref="Def"/>, virtual units measured on a 1920 x 1080 frame of today's HUD), where it
/// is drawn at a scale and after a move (<see cref="Place"/>), how a drop is stored relative to the nearest screen edges (<see cref="Anchor"/>), the clamp that keeps a box inside the screen and the
/// snapping (a 60-unit grid, the centre lines, the screen edges and the other parts' edges; Shift turns it off).
/// </summary>
public static class HudLayout
{
    /// <summary>The HUD's virtual height (the window's height maps to it).</summary>
    public const float RefHeight = 1080f;
    /// <summary>The snap grid (virtual units: 60 px at 1080p) and how near (virtual units) an edge must come to snap.</summary>
    public const float Grid = 60f, SnapDistance = 10f;
    /// <summary>The largest stored offset (virtual units) a file or a code may give.</summary>
    public const float MaxOffset = 8000f;

    /// <summary>
    /// A part's default box: anchored at (<see cref="Ax"/>, <see cref="Ay"/>) of the screen (0 left/top, 0.5 centre, 1 right/bottom), its top-left corner (<see cref="X"/>, <see cref="Y"/>) from that
    /// screen point, its size (<see cref="W"/>, <see cref="H"/>); <see cref="Movable"/> false for the size-only parts (their box is edit mode's sample).
    /// </summary>
    public readonly record struct PartDef(HudPart Part, float Ax, float Ay, float X, float Y, float W, float H, bool Movable, string Label);

    /// <summary>The kill feed's row pitch (the feed movie's rows, 37.45 stage pixels at 1.5 virtual units each) and its box's top and spare height.</summary>
    public const float FeedRow = 56.2f, FeedTop = 74f, FeedPad = 14f;

    static readonly PartDef[] Defs =
    [
        // Measured on a 1920 x 1080 shot of today's HUD (ours): the box hugs what the part draws in its usual state.
        new(HudPart.Vitals, 0.5f, 0f, -322f, 104f, 600f, 76f, true, "VITALS"),
        new(HudPart.ScoreBox, 0f, 1f, 515f, -256f, 140f, 120f, true, "SCORE BOX"),
        new(HudPart.WeaponBox, 1f, 1f, -596f, -262f, 500f, 214f, true, "WEAPON BOX"),
        new(HudPart.MatchBar, 0f, 1f, 70f, -244f, 440f, 144f, true, "MATCH BAR"),
        new(HudPart.Prompts, 0.5f, 0f, -230f, 238f, 460f, 56f, true, "PROMPTS"),
        new(HudPart.KillFeed, 1f, 0f, -470f, FeedTop, 420f, FeedRow * HudSettings.DefaultFeedLines + FeedPad, true, "KILL FEED"),
        new(HudPart.NameTags, 0.5f, 0f, 280f, 398f, 180f, 44f, false, "NAME TAGS"),
        new(HudPart.PointMarkers, 0.5f, 0f, -110f, 306f, 220f, 136f, false, "POINT MARKERS"),
        new(HudPart.HitMarkers, 0.5f, 0.5f, -38f, -38f, 76f, 76f, false, "HIT MARKERS"),
        new(HudPart.DamageDirection, 0.5f, 0.5f, -470f, -150f, 220f, 98f, false, "DAMAGE DIRECTION"),
    ];

    public static PartDef Def(HudPart part) => Defs[(int)part];

    /// <summary>The virtual width of a window (its aspect ratio times the virtual height).</summary>
    public static float VirtualWidth(float windowWidth, float windowHeight) => windowHeight > 0f ? windowWidth / windowHeight * RefHeight : RefHeight * 16f / 9f;

    /// <summary>A part's default box on a screen of <paramref name="vw"/> x <paramref name="vh"/> virtual units (the kill feed's height follows its lines).</summary>
    public static HudRect DefaultBox(HudPart part, float vw, float vh = RefHeight, int feedLines = HudSettings.DefaultFeedLines)
    {
        var d = Def(part);
        float h = part == HudPart.KillFeed ? FeedRow * Math.Clamp(feedLines, 1, HudSettings.MaxFeedLines) + FeedPad : d.H;
        return new HudRect(vw * d.Ax + d.X, vh * d.Ay + d.Y, d.W, h);
    }

    /// <summary>An anchor value snapped to 0, 0.5 or 1.</summary>
    public static float SnapAnchor(float a) => !float.IsFinite(a) ? 0f : a < 0.25f ? 0f : a > 0.75f ? 1f : 0.5f;

    /// <summary>
    /// Where a part is drawn: its default box scaled by <paramref name="scale"/> (the global scale times its own) toward its screen anchor (a bottom-right part and its margins grow toward the
    /// bottom-right corner), or, once moved, about its stored anchor and offset; then kept inside the screen.
    /// </summary>
    public static HudPlacement Place(HudPart part, HudPartLayout layout, float scale, float vw, float vh = RefHeight, int feedLines = HudSettings.DefaultFeedLines)
    {
        var d = Def(part);
        var b0 = DefaultBox(part, vw, vh, feedLines);
        float k = float.IsFinite(scale) && scale > 0f ? scale : 1f;
        float w = b0.W * k, h = b0.H * k;
        float x, y;
        if (layout.Moved && d.Movable)
        {
            float ax = SnapAnchor(layout.Ax), ay = SnapAnchor(layout.Ay);
            x = vw * ax + layout.Dx - w * ax;
            y = vh * ay + layout.Dy - h * ay;
        }
        else
        {
            // The whole HUD scales toward its screen anchor (a corner, an edge's middle): the part and its margin to the screen's edge scale together, so neighbours (the match bar and the score
            // box, both bottom left) keep their places relative to one another, as the mockup's HUD scale shows; a centred part stays centred on its line.
            float px = vw * d.Ax, py = vh * d.Ay;
            x = px + (b0.X - px) * k;
            y = py + (b0.Y - py) * k;
        }
        var box = d.Movable || layout.Moved ? Clamp(new HudRect(x, y, w, h), vw, vh) : new HudRect(x, y, w, h);
        return new HudPlacement(b0, box, k);
    }

    /// <summary>A box kept inside the screen (a box larger than the screen keeps its top-left corner on the screen's).</summary>
    public static HudRect Clamp(HudRect r, float vw, float vh = RefHeight)
    {
        float x = r.W >= vw ? 0f : Math.Clamp(r.X, 0f, vw - r.W);
        float y = r.H >= vh ? 0f : Math.Clamp(r.Y, 0f, vh - r.H);
        return r with { X = x, Y = y };
    }

    /// <summary>
    /// Stores a dropped box: the anchor is the third of the screen its centre is in (horizontally and vertically: left / centre / right, top / middle / bottom), the offset is from that screen point to the
    /// box's same relative point. The part's own scale is kept.
    /// </summary>
    public static HudPartLayout Anchor(HudRect box, float vw, float vh, float ownScale)
    {
        float ax = box.CentreX < vw / 3f ? 0f : box.CentreX > vw * 2f / 3f ? 1f : 0.5f;
        float ay = box.CentreY < vh / 3f ? 0f : box.CentreY > vh * 2f / 3f ? 1f : 0.5f;
        float dx = box.X + box.W * ax - vw * ax, dy = box.Y + box.H * ay - vh * ay;
        return new HudPartLayout(ownScale, true, ax, ay, MathF.Round(dx), MathF.Round(dy)).Clamped();
    }

    /// <summary>
    /// Snaps a box being dragged to (<paramref name="x"/>, <paramref name="y"/>): each axis on its own, to the nearest of the screen's centre line (the box's centre), the screen's edges and the other parts'
    /// edges (either edge of the box to either edge of the other, and centre to centre), else to the 60-unit grid (either edge of the box), when within <see cref="SnapDistance"/>. Returns the snapped corner and
    /// the guides that hold it (none on an axis that did not snap).
    /// </summary>
    public static (float X, float Y, List<HudSnap> Guides) Snap(float x, float y, float w, float h, IReadOnlyList<HudRect> others, float vw, float vh = RefHeight)
    {
        var guides = new List<HudSnap>();
        // Candidates: (where the box's corner would go, the guide line's place, why).
        (float At, float Line, string Why)? Best(float pos, float size, float screen, bool vertical)
        {
            (float At, float Line, string Why)? best = null;
            float bestD = SnapDistance + 1e-3f;
            void Try(float corner, float line, string why) { float dd = MathF.Abs(corner - pos); if (dd < bestD) { bestD = dd; best = (corner, line, why); } }
            string edgeA = vertical ? "LEFT" : "TOP", edgeB = vertical ? "RIGHT" : "BOTTOM";
            // The screen's centre line and edges.
            Try(screen / 2f - size / 2f, screen / 2f, "CENTRE LINE");
            Try(0f, 0f, "SCREEN EDGE");
            Try(screen - size, screen, "SCREEN EDGE");
            // The other parts' edges and centres.
            foreach (var o in others)
            {
                float oa = vertical ? o.X : o.Y, ob = vertical ? o.Right : o.Bottom, oc = (oa + ob) / 2f;
                Try(oa, oa, edgeA + " EDGES LEVEL");
                Try(ob - size, ob, edgeB + " EDGES LEVEL");
                Try(ob, ob, "EDGE TO EDGE");
                Try(oa - size, oa, "EDGE TO EDGE");
                Try(oc - size / 2f, oc, "CENTRES LEVEL");
            }
            // The grid only when no line of the screen or of another part is near (those win: they are what a player lines things up with).
            if (best is not null) return best;
            float g0 = MathF.Round(pos / Grid) * Grid; Try(g0, g0, "GRID");
            float g1 = MathF.Round((pos + size) / Grid) * Grid; Try(g1 - size, g1, "GRID");
            return best;
        }
        if (Best(x, w, vw, true) is { } bx) { x = bx.At; guides.Add(new HudSnap(true, bx.Line, bx.Why)); }
        if (Best(y, h, vh, false) is { } by) { y = by.At; guides.Add(new HudSnap(false, by.Line, by.Why)); }
        return (x, y, guides);
    }

    /// <summary>The size a corner drag gives: the part's own scale (50-150 %, snapped to 5 %) for a box dragged to <paramref name="newWidth"/> wide at a global scale of <paramref name="global"/>.</summary>
    public static float ScaleFromWidth(HudPart part, float newWidth, float global, float vw, float vh = RefHeight, int feedLines = HudSettings.DefaultFeedLines)
    {
        float w0 = DefaultBox(part, vw, vh, feedLines).W * (global > 0f ? global : 1f);
        return GameOptions.Snap(w0 > 0f ? newWidth / w0 : 1f, HudSettings.MinPartScale, HudSettings.MaxPartScale, HudSettings.PartScaleStep, 1f);
    }
}
