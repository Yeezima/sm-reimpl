using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmClient.Customizer;

namespace SmClient;

/// <summary>
/// classic-ui-1210 M3: the Tab scoreboard as the owner-approved board 07 ("Held Tab scoreboard", agent-coordination specifications/2026-12-08-classic-online, geometry/07-scoreboard.json), in the
/// menus' one text ramp. One centred painted window (<see cref="BoardFrame"/>), 1200 board pixels wide on the 1600 x 900 design canvas (scaled uniformly to the window), its height 252 + 32 per row of
/// the fuller side (at least the window's fixed bands, about 4 rows), the scene visible round all four edges. In it: the mode on the title plate (Oswald title level); a plate per side (the menus'
/// painted plate) with the side's emblem (the install's aquila or Chaos star, fitted in 71 x 44 without stretching, in the viewer's ally or enemy colour), its name (Oswald capitals, bone) and its
/// score (Oswald, header gold); under each plate its roster: the column tags (Oswald 15 px, gold), rows 32 high with the names as typed and the figures in the row face (DejaVu Sans Bold 20 px), the
/// own row with the gold wash and bar and a YOU tag, a bot's skill pips after its name, a player's shoulder emblem before the name only when one is known (no empty square). One column (Musou Mode,
/// Warfront, free-for-all) spans both rosters' width. Columns: each the width of its tag or its digit template (fixed while the board is open), one even gap between them. A note of added content (Classic weather) goes under the window; Warfront's PROGRESSION draws inside it.
/// Ours where the board is silent (spec "Tab scoreboard window").
/// </summary>
public sealed partial class ScoreboardView
{
    // The board's geometry (1600 x 900 board pixels; geometry/07-scoreboard.json).
    const float BoardW = 1600f, BoardH = 900f, FrameW = 1200f, InnerX = 71f, InnerW = 1058f, RosterW = 518f, RosterGap = 22f;
    const float PlateTop = 94f, PlateH = 61f, HeadTop = 169f, HeadH = 30f, RowsTop = 200f, Pitch = 32f, BottomPad = 52f, BaseH = 252f, SectionGap = 12f;
    const float EmblemW = 71f, EmblemH = 44f, PlateInset = 34f, NameInset = 12f, IconBox = 24f, IconGap = 8f;
    /// <summary>
    /// M3 review (owner's eye: "column tags touch"): the even gap between two columns' contents (the wider of the tag and the widest figure), and the inset of the last column's content from the roster's
    /// right edge. With the six Classic columns the block is about 340 px, board 07's 341.
    /// </summary>
    public const float ColGap = 12f, ColRightInset = 12f;
    // Text levels at 1600 x 900 (window pixels): the title (54 at 1080), the plate's name (30), the score (48: the board's compact plate, 39 drawn there), cells (24), tags (18).
    const int TitlePx = 45, NamePx = 25, ScorePx = 40, CellPx = 20, TagPx = 15;

    float _bs = 1f;
    Vector2 _bo;

    /// <summary>The window's rectangle the last time it was drawn (window pixels; the self-test and the captures read it).</summary>
    public Rect2 WindowRect { get; private set; }
    /// <summary>The section's rectangle the last time it was drawn (window pixels), empty when none.</summary>
    public Rect2 SectionRect { get; private set; }
    /// <summary>The board's scale the last time it was drawn (window pixels per board pixel).</summary>
    public float BoardScale => _bs;

    Vector2 B(float x, float y) => _bo + new Vector2(x, y) * _bs;
    Rect2 BR(float x, float y, float w, float h) => new(B(x, y), new Vector2(w, h) * _bs);

    /// <summary>
    /// The window's title (M3 review C2): added content's own (<paramref name="extras"/>, Warfront's WARFRONT) when it gives one; else FREE FOR ALL without teams, nothing for a one-column team board
    /// (the archived Musou Mode), else the Classic mode.
    /// </summary>
    public static string TitleFor(string extras, bool teams, bool single, bool seize) =>
        extras.Length > 0 ? extras : !teams ? "FREE FOR ALL" : single ? "" : seize ? "SEIZE GROUND" : "ANNIHILATION";

    /// <summary>The window's height in board pixels for a board with <paramref name="rows"/> rows in its fuller column (the board's 252 + 32 n, never under the painted window's fixed bands).</summary>
    public static float WindowHeight(int rows, bool plates, float section)
    {
        float h = BaseH + Pitch * Math.Max(1, rows) - (plates ? 0f : PlateH + 14f) + (section > 0f ? section + SectionGap : 0f);
        return MathF.Max(h, MathF.Ceiling(BoardFrame.MinHeight(FrameW)));   // M3 review N1: the bands' full height (386), never the squeezed branch
    }

    /// <summary>
    /// The columns' left edges and widths inside a roster <paramref name="rosterW"/> wide (M3 review): each column as wide as its content (<paramref name="needs"/>: the wider of its tag and its widest figure)
    /// plus <see cref="ColGap"/>, packed against the right edge so the last content ends <see cref="ColRightInset"/> from it; so every two neighbouring columns' contents are the same distance apart.
    /// </summary>
    public static (float X, float W)[] Columns(float[] needs, float rosterW)
    {
        var cols = new (float, float)[needs.Length];
        float x = rosterW - ColRightInset + ColGap / 2f;
        for (int i = needs.Length - 1; i >= 0; i--)
        {
            float w = needs[i] + ColGap;
            x -= w;
            cols[i] = (x, w);
        }
        return cols;
    }

    (float X, float W)[] ColumnsOf(ScoreboardFrame f, float rosterW) => ColumnsFor(f.Headers, f.Sides.SelectMany(s => s.Rows).Select(r => r.Cells), _tag!, _regular!, rosterW);

    /// <summary>
    /// The digit template of a column (M3 re-review R1): the figure width every column keeps whatever the live figures are, so ordinary values never move a column (and never change the names' room or
    /// size) while the board is open: the last column (PING) 000, the one before it (SCORE) 0000, RATIO 00.0 on the six-column board, the others 00.
    /// </summary>
    public static string Template(int i, int count) => i == count - 1 ? "000" : i == count - 2 ? "0000" : count == 6 && i == 2 ? "00.0" : "00";

    /// <summary>
    /// The columns of a board: each column's need is the widest of its tag (15 px Oswald), its digit template and its figures (20 px row face) on both sides, so the two rosters line up; only a figure
    /// wider than its template (a five-digit score, a four-digit ping) widens its column.
    /// </summary>
    public static (float X, float W)[] ColumnsFor(string[] headers, IEnumerable<string[]> cells, Font tag, Font row, float rosterW)
    {
        var needs = new float[headers.Length];
        for (int i = 0; i < needs.Length; i++)
            needs[i] = MathF.Max(tag.GetStringSize(UiText.Caps(headers[i]), HorizontalAlignment.Left, -1, TagPx).X, row.GetStringSize(Template(i, needs.Length), HorizontalAlignment.Left, -1, CellPx).X);
        foreach (var c in cells)
            for (int i = 0; i < needs.Length && i < c.Length; i++) needs[i] = MathF.Max(needs[i], row.GetStringSize(c[i], HorizontalAlignment.Left, -1, CellPx).X);
        return Columns(needs, rosterW);
    }

    public override void _Draw()
    {
        if (Old) { DrawOld(); return; }
        if (Frame is not { Sides.Count: > 0 } f || _regular is null || _tag is null) return;
        var size = GetViewportRect().Size;
        _bs = MathF.Min(size.X / BoardW, size.Y / BoardH);
        _bo = (size - new Vector2(BoardW, BoardH) * _bs) / 2f;
        _scale = _bs; _origin = _bo;   // Text() and Fit() place through S() at this scale

        bool pair = !f.Single && f.Sides.Count >= 2;
        bool plates = pair || f.SingleScore;
        int most = 0;
        foreach (var side in f.Sides) most = Math.Max(most, side.Rows.Count);
        float h = WindowHeight(most, plates, f.SectionHeight);
        float x0 = (BoardW - FrameW) / 2f, top = MathF.Round((BoardH - h) / 2f);
        var frameRect = BR(x0, top, FrameW, h);
        WindowRect = frameRect;
        if (!BoardFrame.Draw(this, frameRect)) _style.Table(this, frameRect, _bs);

        // The title plate: the mode in the title level, its capitals in the plate's middle (even padding).
        if (f.Title.Length > 0)
        {
            var plate = BoardFrame.TitlePlate(frameRect);
            var head = UiKit.TitleFace();
            int px = Px(TitlePx);
            string title = UiText.Caps(f.Title);
            while (px > 8 && head.GetStringSize(title, HorizontalAlignment.Left, -1, px).X > plate.Size.X * 0.84f) px--;
            float tw = head.GetStringSize(title, HorizontalAlignment.Left, -1, px).X;
            float baseline = UiText.InkCentreY(head, px, plate.Position.Y, plate.Size.Y);
            var at = new Vector2(plate.Position.X + (plate.Size.X - tw) / 2f, baseline);
            DrawString(head, at + new Vector2(0f, MathF.Max(1f, 2f * _bs)), title, HorizontalAlignment.Left, -1, px, new Color(0f, 0f, 0f, 0.7f));   // the plate's engraved shadow
            DrawString(head, at, title, HorizontalAlignment.Left, -1, px, UiText.Bone);
        }

        float ix = x0 + InnerX;
        float rosterTop = top + (plates ? RowsTop - HeadH - 1f : RowsTop - HeadH - 1f - PlateH - 14f);
        bool icons = f.Sides.Any(s => s.Rows.Any(r => r.Icon is not null));
        float rw = pair ? RosterW : InnerW;
        var cols = ColumnsOf(f, rw);
        int namePx = NameLevel(f, cols, rw, icons);
        if (pair)
        {
            for (int k = 0; k < 2; k++)
            {
                float rx = ix + k * (RosterW + RosterGap);
                SidePlate(rx, top + PlateTop, RosterW, f.Sides[k].Name, f.Sides[k].Emblem, f.Sides[k].EmblemTint, f.Sides[k].Score);
                Roster(f, f.Sides[k], rx, rosterTop, RosterW, icons, cols, namePx);
            }
        }
        else
        {
            if (plates) SidePlate(ix, top + PlateTop, InnerW, f.SingleLabel, null, null, f.Sides[0].Score);
            Roster(f, f.Sides[0], ix, rosterTop, InnerW, icons, cols, namePx);
        }

        SectionRect = new Rect2();
        if (f.SectionHeight > 0f && f.DrawSection is { } section)
        {
            float sy = rosterTop + HeadH + 1f + Pitch * Math.Max(1, most) + SectionGap;
            SectionRect = BR(ix, sy, InnerW, f.SectionHeight);
            section(this, SectionRect, _bs);
        }
        if (f.Note.Length > 0)
        {
            var lines = Wrap(_regular, UiText.Small(f.Note), InnerW, CellPx);   // M3 review C3: the note stays within the window's inner width, in as many lines as it needs
            float widest = 0f; foreach (var l in lines) widest = MathF.Max(widest, Width(_regular, l, CellPx));
            NoteBacking(this, BR(BoardW / 2f - widest / 2f - NotePad, top + h + 22f - NoteLeading / 2f - NotePad / 2f, widest + 2f * NotePad, lines.Count * NoteLeading + NotePad));
            for (int i = 0; i < lines.Count; i++) Text(_regular, lines[i], BoardW / 2f, top + h + 22f + i * NoteLeading, CellPx, UiText.Hint, 0);
        }
    }

    /// <summary>The line pitch of a wrapped note under the window (board px), and the even padding of its backing round the lines.</summary>
    public const float NoteLeading = 26f, NotePad = 12f;

    /// <summary>The note's backing: a dark wash (the rows' warm black, translucent) so the line reads over any scene (M3 review C3).</summary>
    public static void NoteBacking(Control c, Rect2 r) => c.DrawRect(r, new Color(0.03f, 0.03f, 0.03f, 0.62f));

    /// <summary>A text broken at spaces into lines no wider than <paramref name="room"/> board pixels at <paramref name="size"/> (a single word longer than the room stays whole).</summary>
    public static List<string> Wrap(Font font, string text, float room, int size)
    {
        var lines = new List<string>();
        string line = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string tryLine = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && font.GetStringSize(tryLine, HorizontalAlignment.Left, -1, size).X > room) { lines.Add(line); line = word; }
            else line = tryLine;
        }
        if (line.Length > 0) lines.Add(line);
        // M3 re-review R7: two lines are balanced (the break that makes the longer line shortest), so the last line is not a stub of two or three words.
        if (lines.Count == 2)
        {
            var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            float best = float.MaxValue; int at = -1;
            for (int k = 1; k < words.Length; k++)
            {
                float a = font.GetStringSize(string.Join(' ', words[..k]), HorizontalAlignment.Left, -1, size).X, b = font.GetStringSize(string.Join(' ', words[k..]), HorizontalAlignment.Left, -1, size).X;
                if (a <= room && b <= room && MathF.Max(a, b) < best) { best = MathF.Max(a, b); at = k; }
            }
            if (at > 0) { lines[0] = string.Join(' ', words[..at]); lines[1] = string.Join(' ', words[at..]); }
        }
        return lines;
    }

    static readonly Dictionary<(ulong, int, int), ImageTexture?> Emblems = new();

    /// <summary>
    /// A side's emblem for the plate (board 07): the install's sprite (<see cref="SmContent.HudSprites.Aquila"/> or <see cref="SmContent.HudSprites.ChaosStar"/>, regions scaled from the sprite's reference sheet to
    /// the texture's real size), cut out once and made white by its brightness (the brightest pixel white, the alpha kept), so the plate can draw it in the viewer's ally or enemy colour. Null without the art.
    /// </summary>
    public static Texture2D? EmblemPicture(Texture2D? sheet, SmContent.UiSprite sprite)
    {
        if (sheet is null) return null;
        var key = (sheet.GetRid().Id, sprite.X, sprite.Y);
        if (Emblems.TryGetValue(key, out var made)) return made;   // a failure is remembered too (M3 review N3: no retry and no error line every frame)
        try
        {
            var image = sheet.GetImage();
            if (image is null) return Emblems[key] = null;
            image = (Image)image.Duplicate();
            if (image.IsCompressed()) image.Decompress();
            if (image.HasMipmaps()) image.ClearMipmaps();
            image.Convert(Image.Format.Rgba8);
            float kx = image.GetWidth() / (float)Math.Max(1, sprite.TextureWidth), ky = image.GetHeight() / (float)Math.Max(1, sprite.TextureHeight);
            var rect = new Rect2I(Mathf.RoundToInt(sprite.X * kx), Mathf.RoundToInt(sprite.Y * ky), Math.Max(1, Mathf.RoundToInt(sprite.Width * kx)), Math.Max(1, Mathf.RoundToInt(sprite.Height * ky)));
            rect = rect.Intersection(new Rect2I(0, 0, image.GetWidth(), image.GetHeight()));
            if (rect.Size.X < 1 || rect.Size.Y < 1) return Emblems[key] = null;
            var cut = image.GetRegion(rect);
            float top = 0.001f;
            for (int y = 0; y < cut.GetHeight(); y++)
                for (int x = 0; x < cut.GetWidth(); x++) { var c = cut.GetPixel(x, y); if (c.A > 0.2f) top = MathF.Max(top, 0.2126f * c.R + 0.7152f * c.G + 0.0722f * c.B); }
            for (int y = 0; y < cut.GetHeight(); y++)
                for (int x = 0; x < cut.GetWidth(); x++)
                {
                    var c = cut.GetPixel(x, y);
                    float v = MathF.Min(1f, (0.2126f * c.R + 0.7152f * c.G + 0.0722f * c.B) / top);
                    cut.SetPixel(x, y, new Color(v, v, v, c.A));
                }
            cut.GenerateMipmaps();
            made = ImageTexture.CreateFromImage(cut);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            GD.PrintErr($"scoreboard: the side emblem could not be cut ({ex.Message})");
            return Emblems[key] = null;
        }
        if (Emblems.Count > 16) Emblems.Clear();
        return Emblems[key] = made;
    }

    /// <summary>The scale <see cref="BoardStyle.Plate"/> takes so that the plate's painted art (142 px tall, margins 50 at 0.62 per unit) is drawn at the board's 61 px plate height.</summary>
    public static float PlateArt(float boardScale) => PlateH * boardScale / (142f * 0.62f);

    /// <summary>A font size for a board level at the board's scale.</summary>
    int Px(int boardPx) => Math.Max(8, UiType.Snap((int)MathF.Round(boardPx * _bs)));

    /// <summary>A side's plate: emblem, name and score, each the plate's inset from its edges.</summary>
    void SidePlate(float x, float y, float w, string name, Texture2D? emblem, Color? tint, int score)
    {
        _style.Plate(this, BR(x, y, w, PlateH), PlateArt(_bs));   // the plate's art at the plate's height (its 142 px with their transparent margin fill the 61), not squeezed by its nine-slice margins
        float nameX = x + PlateInset;
        if (emblem is not null)
        {
            var box = new Rect2(x + PlateInset, y + (PlateH - EmblemH) / 2f, EmblemW, EmblemH);
            var tex = emblem.GetSize();
            float k = MathF.Min(box.Size.X / tex.X, box.Size.Y / tex.Y);
            var drawn = tex * k;
            var at = box.Position + (box.Size - drawn) / 2f;
            DrawTextureRect(emblem, BR(at.X, at.Y, drawn.X, drawn.Y), false, tint ?? Colors.White);
            nameX = box.End.X + 14f;
        }
        var head = UiKit.TitleFace();
        if (name.Length > 0) Text(head, UiText.Caps(name), nameX, y + PlateH / 2f, NamePx, UiText.Bone, -1);
        Text(head, score.ToString(System.Globalization.CultureInfo.InvariantCulture), x + w - PlateInset, y + PlateH / 2f, ScorePx, UiText.HeaderGold, 1);
    }

    /// <summary>The room a row's name has (board px): from its left (after a shoulder emblem) to the first column, less the YOU tag and the skill pips after it.</summary>
    float NameRoom(Row row, (float X, float W)[] cols, float rosterW, bool icons)
    {
        float firstCol = cols.Length > 0 ? cols[0].X + ColGap / 2f : rosterW - ColRightInset;   // the first column's content edge
        float left = NameInset + (icons ? IconBox + IconGap : 0f);
        return firstCol - ColGap - left - (row.Me ? YouWidth() + 10f : 0f) - (row.SkillStep > 0 ? BPipsW + 10f : 0f);
    }

    /// <summary>
    /// M3 review (owner's eye: "names are cut hard"): the names' size on this board: the row level (20 px) when every name fits its room, else the next level of the ramp (15 px, the step a text too long
    /// for its place takes, <see cref="UiType.StepDown"/>) for every name on the board, so one board keeps one name size; a name still too long then ends in an ellipsis.
    /// </summary>
    int NameLevel(ScoreboardFrame f, (float X, float W)[] cols, float rosterW, bool icons)
    {
        foreach (var side in f.Sides)
            foreach (var row in side.Rows)
                if (Width(_regular!, row.Name, CellPx) > NameRoom(row, cols, rosterW, icons)) return SmallNamePx;
        return CellPx;
    }

    /// <summary>The step-down size of the names (the ramp's tag level, 15 px at 1600 x 900).</summary>
    const int SmallNamePx = 15;

    /// <summary>The name cut to <paramref name="room"/> board pixels at <paramref name="size"/> with one ellipsis character (never the whole name when nothing fits: one letter and the ellipsis; M3 review N2).</summary>
    string FitName(string text, float room, int size)
    {
        if (text.Length == 0 || Width(_regular!, text, size) <= room) return text;   // M3 re-review R6: an empty name stays empty
        for (int n = text.Length - 1; n >= 1; n--)
        {
            string cut = text[..n].TrimEnd() + "\u2026";
            if (Width(_regular!, cut, size) <= room) return cut;
        }
        return text[..1] + "\u2026";
    }

    /// <summary>A roster: the column tags on the header strip, then a row per player.</summary>
    void Roster(ScoreboardFrame f, Side side, float x, float y, float w, bool icons, (float X, float W)[] cols, int namePx)
    {
        int rows = Math.Max(1, side.Rows.Count);
        _style.Table(this, BR(x, y, w, HeadH + 1f + Pitch * rows), _bs);
        _style.HeaderStrip(this, BR(x, y, w, HeadH), _bs);
        for (int i = 0; i < cols.Length; i++) Text(_tag!, UiText.Caps(f.Headers[i]), x + cols[i].X + cols[i].W / 2f, y + HeadH / 2f, TagPx, UiText.HeaderGold, 0);

        float ry = y + HeadH + 1f;
        for (int r = 0; r < side.Rows.Count; r++, ry += Pitch)
        {
            var row = side.Rows[r];
            _style.Row(this, BR(x, ry, w, Pitch), r % 2 == 1, row.Me, _bs);
            var ink = row.Me ? UiText.HeaderGold : UiText.Bone;
            float nx = x + NameInset;
            if (icons)
            {
                if (row.Icon is { } icon) DrawTextureRect(icon, BR(nx, ry + (Pitch - IconBox) / 2f, IconBox, IconBox), false);
                nx += IconBox + IconGap;
            }
            string shown = FitName(row.Name, NameRoom(row, cols, w, icons), namePx);
            Text(_regular!, shown, nx, ry + Pitch / 2f, namePx, ink, -1);
            float after = nx + Width(_regular!, shown, namePx) + 10f;
            if (row.Me) { YouTag(after, ry + Pitch / 2f); after += YouWidth() + 10f; }
            if (row.SkillStep > 0) BoardPips(after, ry + Pitch / 2f, row.SkillStep);
            for (int i = 0; i < cols.Length && i < row.Cells.Length; i++) Text(_regular!, row.Cells[i], x + cols[i].X + cols[i].W / 2f, ry + Pitch / 2f, CellPx, ink, 0);
        }
    }

    /// <summary>The YOU tag of the own row: the tag level in gold in a thin gold box, the box's padding even on all sides.</summary>
    float YouWidth() => Width(_tag!, "YOU", TagPx) + 12f;

    void YouTag(float x, float cy)
    {
        float w = YouWidth(), hh = 20f;
        var box = BR(x, cy - hh / 2f, w, hh);
        DrawRect(box, new Color(UiText.HeaderGold, 0.10f));
        PixelOutline(this, box, new Color(UiText.HeaderGold, 0.75f));
        Text(_tag!, "YOU", x + w / 2f, cy, TagPx, UiText.HeaderGold, 0);
    }

    /// <summary>
    /// A box's 1 px outline as four filled rectangles on whole window pixels (M3 re-review R2): an unfilled rectangle of 1 px lost edges where the box fell between pixels. Used by the YOU tags.
    /// </summary>
    public static void PixelOutline(CanvasItem c, Rect2 r, Color colour)
    {
        float x0 = MathF.Round(r.Position.X), y0 = MathF.Round(r.Position.Y), x1 = MathF.Round(r.End.X), y1 = MathF.Round(r.End.Y);
        if (x1 - x0 < 2f || y1 - y0 < 2f) return;
        c.DrawRect(new Rect2(x0, y0, x1 - x0, 1f), colour);
        c.DrawRect(new Rect2(x0, y1 - 1f, x1 - x0, 1f), colour);
        c.DrawRect(new Rect2(x0, y0 + 1f, 1f, y1 - y0 - 2f), colour);
        c.DrawRect(new Rect2(x1 - 1f, y0 + 1f, 1f, y1 - y0 - 2f), colour);
    }

    const float BPip = 7f, BPipStep = 8f, BPipsW = BPipStep * 4 + BPip;   // M3 review: a little smaller so the names keep more room

    /// <summary>A bot's skill step as five small steel diamonds (the board's size of the old <see cref="SkillPips"/>).</summary>
    void BoardPips(float x, float cy, int step)
    {
        for (int i = 0; i < 5; i++)
        {
            var c = B(x + i * BPipStep + BPip / 2f, cy);
            float hh = BPip / 2f * _bs;
            var diamond = new[] { c + new Vector2(0f, -hh), c + new Vector2(hh, 0f), c + new Vector2(0f, hh), c + new Vector2(-hh, 0f) };
            bool lit = i < step;
            DrawColoredPolygon(diamond, lit ? Steel.SteelHi : Steel.Recess);
            DrawPolyline([diamond[0], diamond[1], diamond[2], diamond[3], diamond[0]], lit ? Steel.Edge : Steel.SteelMid, MathF.Max(1f, _bs), true);
        }
    }
}
