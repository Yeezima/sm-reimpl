using System;
using System.Globalization;
using System.Linq;
using Godot;
using SmClient.Customizer;
using SmNet;

namespace SmClient;

/// <summary>
/// classic-ui-1210 M3 (owner, 2026-12-08 item 12: "ensure the scoreboard/battle record for warfront and classic pvp is also restyled"; 2026-12-10: one text ramp in every menu): the count-up and the battle
/// record in the Tab scoreboard's window (board 07's pieces: <see cref="BoardFrame"/>, its title plate, the menus' plates, the scoreboard's rows), on the same 1600 x 900 board scaled to the window.
/// <list type="bullet">
/// <item><b>Count-up:</b> MATCH RESULTS on the title plate; two plates as the scoreboard's: the viewer's side ("Team Score", counting in the first stage) and, beside it, the other side's score in the
/// first stage, the viewer's own SCORE from the second (counting, as the movie's <c>playerscore</c> stage); under them the side's best players: tags PLAYER, KILLS, DEATHS, SCORE, the class in the
/// hint level, the own row gold with the YOU tag (in place of " (you)").</item>
/// <item><b>Battle record:</b> MATCH RESULTS on the title plate; the original's two tabs on the plates' row: Scoreboard (the dark plate) and Battle Record (the gold plate, ink: the open one); the record's
/// rows as the scoreboard's (32 high), the label in the row face, the value right-aligned as written, a dash in the hint colour when there is none; the note under the window.</item>
/// </list>
/// The whole window fades in and rises into place over the count-up's first intro, as before. Text: tags and plate names Oswald, everything read in DejaVu Sans Bold, at the ramp's levels
/// (title 45, plate name and score 25 / 40, cells 20, tags 15 at 1600 x 900). Restore: <c>--old-scoreboard</c>. Ours (spec "Tab scoreboard window").
/// </summary>
public partial class MatchSummaryView
{
    const float BoardW = ScoreboardView.BoardW, BoardH = ScoreboardView.BoardH, FrameW = ScoreboardView.FrameW, InnerX = ScoreboardView.InnerX, InnerW = ScoreboardView.InnerW, PlateW = ScoreboardView.RosterW, PlateGap = ScoreboardView.RosterGap;   // the scoreboard inner box, inside the frame steel (owner 2026-12-11)
    const float PlateTop = 94f, PlateH = 61f, HeadTop = 169f, HeadH = 30f, Pitch = 32f, BottomPad = 52f, Inset = 34f, CellInset = 12f;
    const int TitlePx = 45, NamePx = 25, ScorePx = 40, CellPx = 20, TagPx = 15, TabPx = 25;

    float _bs = 1f;
    Vector2 _bo;

    /// <summary>The window's rectangle the last time it was drawn (window pixels; the self-test reads it).</summary>
    public Rect2 WindowRect { get; private set; }

    Vector2 B(float x, float y) => _bo + new Vector2(x, y) * _bs;
    Rect2 BR(float x, float y, float w, float h) => new(B(x, y), new Vector2(w, h) * _bs);
    int Px(int boardPx) => Math.Max(8, UiType.Snap((int)MathF.Round(boardPx * _bs)));

    /// <summary>The whole window's fade-in now (the count-up's first intro, the record's 0.3 s); 1 under the restore switch, which fades each piece itself.</summary>
    float BoardFade() => ScoreboardView.Old ? 1f
        : _countUp is not null ? (CountUp.StageAt(_time) is var (stage, t) && stage == 0 ? (float)CountUp.Intro(t) : 1f)
        : (float)Math.Clamp(_time / 0.3, 0.0, 1.0);

    public override void _Draw()
    {
        if (ScoreboardView.Old) { DrawOld(); return; }
        if (_font is null) return;
        var size = Size;
        _bs = MathF.Min(size.X / BoardW, size.Y / BoardH);
        _bo = (size - new Vector2(BoardW, BoardH) * _bs) / 2f;
        if (_countUp is { } up) DrawCountUpBoard(up);
        else if (_summary is { } sum) DrawSummaryBoard(sum);
    }

    /// <summary>The window and its title for <paramref name="rows"/> rows under the plates' row (with or without the header strip); returns the window's top in board pixels.</summary>
    float Window(int rows, bool strip, float lift, float alpha)
    {
        float h = 252f + Pitch * Math.Max(1, rows) - (strip ? 0f : HeadH + 1f);
        h = MathF.Max(h, MathF.Ceiling(BoardFrame.MinHeight(ScoreboardView.ArtBaseW)));
        float top = MathF.Round((BoardH - h) / 2f) + lift;
        var r = BR((BoardW - FrameW) / 2f, top, FrameW, h);
        WindowRect = r;
        if (!BoardFrame.Draw(this, r, ScoreboardView.ArtBaseW * _bs, alpha)) _board.Table(this, r, _bs);
        var plate = BoardFrame.TitlePlate(r, ScoreboardView.ArtBaseW * _bs);
        var head = UiKit.TitleFace();
        int px = Px(TitlePx);
        string title = UiText.Caps(_text.MatchResults);
        while (px > 8 && head.GetStringSize(title, HorizontalAlignment.Left, -1, px).X > plate.Size.X * 0.84f) px--;
        float tw = head.GetStringSize(title, HorizontalAlignment.Left, -1, px).X;
        var at = new Vector2(plate.Position.X + (plate.Size.X - tw) / 2f, UiText.InkCentreY(head, px, plate.Position.Y, plate.Size.Y));
        DrawString(head, at + new Vector2(0f, MathF.Max(1f, 2f * _bs)), title, HorizontalAlignment.Left, -1, px, new Color(0f, 0f, 0f, 0.7f * alpha));
        DrawString(head, at, title, HorizontalAlignment.Left, -1, px, new Color(UiText.Bone, alpha));
        return top;
    }

    /// <summary>Text on the board, its capitals centred on <paramref name="cy"/>; <paramref name="align"/> -1 left, 0 centre, 1 right.</summary>
    void Line(Font font, string text, float x, float cy, int boardPx, Color colour, int align, float room = 0f)
    {
        if (text.Length == 0) return;
        int px = Px(boardPx);
        if (room > 0f) text = Fit(text, px, room * _bs, font, Ellipsis);
        float w = font.GetStringSize(text, HorizontalAlignment.Left, -1, px).X;
        var p = B(x, cy);
        float left = align < 0 ? p.X : align == 0 ? p.X - w / 2f : p.X - w;
        DrawString(font, new Vector2(left, p.Y + (font.GetAscent(px) - font.GetDescent(px)) / 2f + UiText.CentreOffset(font, px)), text, HorizontalAlignment.Left, -1, px, colour);
    }

    /// <summary>A plate of the plates' row: the name at the left inset (Oswald capitals, bone), the number at the right inset (Oswald, header gold).</summary>
    void ScorePlate(float x, string name, string number, float alpha)
    {
        _board.Plate(this, BR(x, PlateTopY, PlateW, PlateH), ScoreboardView.PlateArt(_bs));
        var head = UiKit.TitleFace();
        Line(head, UiText.Caps(name), x + Inset, PlateTopY + PlateH / 2f, NamePx, new Color(UiText.Bone, alpha), -1, PlateW * 0.62f);
        Line(head, number, x + PlateW - Inset, PlateTopY + PlateH / 2f, ScorePx, new Color(UiText.HeaderGold, alpha), 1);
    }

    float PlateTopY;   // the plates' row of the window being drawn (board pixels)

    void DrawCountUpBoard(CountUpData data)
    {
        var (stage, stageTime) = CountUp.StageAt(_time);
        float fade = stage == 0 ? (float)CountUp.Intro(stageTime) : 1f;   // the window eases in once, with the first stage (the view's SelfModulate, set by SetScreen)
        float lift = (1f - fade) * 50f;   // and rises into place while it fades in (the movie's block moves 80 px over its intro)
        const float alpha = 1f;
        int rows = data.Rows.Count;
        float top = Window(rows, strip: true, lift, alpha);
        float ix = (BoardW - FrameW) / 2f + InnerX;
        PlateTopY = top + PlateTop;

        // The plates: the viewer's side counting in the first stage; beside it the other side (first stage) or the viewer's own score (from the second, as the movie's playerscore stage).
        double first = stage == 0 ? stageTime : CountUp.StageSeconds;
        ScorePlate(ix, data.TeamLabel, CountUp.Value(data.TeamScore, first).ToString(CultureInfo.InvariantCulture), alpha);
        if (stage == 0)
        {
            if (data.OtherLabel is { } other) ScorePlate(ix + PlateW + PlateGap, other, CountUp.Value(data.OtherScore, stageTime).ToString(CultureInfo.InvariantCulture), alpha);
            else _board.Plate(this, BR(ix + PlateW + PlateGap, PlateTopY, PlateW, PlateH), ScoreboardView.PlateArt(_bs));
        }
        else ScorePlate(ix + PlateW + PlateGap, data.ScoreLabel, CountUp.Value(data.ViewerScore, stageTime).ToString(CultureInfo.InvariantCulture), (float)CountUp.Intro(stageTime));

        // The side's best players: tags, then a row each (the figures counting with the first stage).
        float y = top + HeadTop;
        var tag = UiText.HeadFont;
        string[] heads = [_text.Kills, _text.Deaths, data.ScoreLabel];
        var cols = ScoreboardView.ColumnsFor(heads, ["00", "00", "0000"], data.Rows.Select(r => new[] { r.Kills.ToString(CultureInfo.InvariantCulture), r.Deaths.ToString(CultureInfo.InvariantCulture), r.Score.ToString(CultureInfo.InvariantCulture) }),
            tag, UiText.RowFont, InnerW);   // the scoreboard's rule: tag or digit template, the same gap between them
        _board.Table(this, BR(ix, y, InnerW, HeadH + 1f + Pitch * Math.Max(1, rows)), _bs);
        _board.HeaderStrip(this, BR(ix, y, InnerW, HeadH), _bs);
        var gold = new Color(UiText.HeaderGold, alpha);
        Line(tag, UiText.Caps(_text.Player), ix + CellInset, y + HeadH / 2f, TagPx, gold, -1);
        for (int i = 0; i < 3; i++) Line(tag, UiText.Caps(heads[i]), ix + cols[i].X + cols[i].W / 2f, y + HeadH / 2f, TagPx, gold, 0);
        float classX = ix + MathF.Round(InnerW * 0.42f);   // the class column at the same share of the wider window (440 of 1058 before)
        float ry = y + HeadH + 1f;
        int r = 0;
        foreach (var row in data.Rows)
        {
            _board.Row(this, BR(ix, ry, InnerW, Pitch), r % 2 == 1, row.IsViewer, _bs);
            var ink = new Color(row.IsViewer ? UiText.HeaderGold : UiText.Bone, alpha);
            float nameRoom = classX - 16f - (ix + CellInset) - (row.IsViewer ? YouWidth() + 10f : 0f);
            string name = Fit(row.Name, Px(CellPx), nameRoom * _bs, UiText.RowFont, Ellipsis);   // the name as typed
            Line(UiText.RowFont, name, ix + CellInset, ry + Pitch / 2f, CellPx, ink, -1);
            if (row.IsViewer) YouTag(ix + CellInset + UiText.RowFont.GetStringSize(name, HorizontalAlignment.Left, -1, Px(CellPx)).X / _bs + 10f, ry + Pitch / 2f, alpha);
            Line(UiText.RowFont, UiText.Value(row.Class), classX, ry + Pitch / 2f, CellPx, new Color(UiText.Muted, alpha), -1, ix + cols[0].X - 12f - classX);
            int[] figures = [row.Kills, row.Deaths, row.Score];
            for (int i = 0; i < 3; i++) Line(UiText.RowFont, CountUp.Value(figures[i], first).ToString(CultureInfo.InvariantCulture), ix + cols[i].X + cols[i].W / 2f, ry + Pitch / 2f, CellPx, ink, 0);
            ry += Pitch; r++;
        }
    }

    void DrawSummaryBoard(SummaryData data)
    {
        const float alpha = 1f;   // the 0.3 s fade-in is the view's SelfModulate (SetScreen)
        int rows = data.Lines.Count;
        float top = Window(rows, strip: false, 0f, alpha);
        float ix = (BoardW - FrameW) / 2f + InnerX;
        PlateTopY = top + PlateTop;

        // The original's tab strip: Scoreboard, then Battle Record, the open one gold with dark ink; tabs are the row level (DejaVu Sans Bold, Title Case), centred on their plates.
        _board.Plate(this, BR(ix, PlateTopY, PlateW, PlateH), ScoreboardView.PlateArt(_bs));
        _board.GoldPlate(this, BR(ix + PlateW + PlateGap, PlateTopY, PlateW, PlateH), ScoreboardView.PlateArt(_bs));
        Line(UiText.RowFont, UiText.Row(_text.Scoreboard), ix + PlateW / 2f, PlateTopY + PlateH / 2f, TabPx, new Color(UiText.Bone, alpha), 0);
        Line(UiText.RowFont, UiText.Row(_text.BattleRecord), ix + PlateW + PlateGap + PlateW / 2f, PlateTopY + PlateH / 2f, TabPx, new Color(UiText.InkOnGold, alpha), 0);

        float y = top + HeadTop;
        _board.Table(this, BR(ix, y, InnerW, Pitch * Math.Max(1, rows)), _bs);
        int idx = 0;
        foreach (var line in data.Lines)
        {
            _board.Row(this, BR(ix, y, InnerW, Pitch), idx % 2 == 1, false, _bs);
            idx++;
            Line(UiText.RowFont, UiText.TitleCaseIfCaps(line.Label), ix + CellInset, y + Pitch / 2f, CellPx, new Color(UiText.Bone, alpha), -1, InnerW * 0.4f);
            bool has = line.Value is not null;
            var c = has ? line.Colour ?? UiText.Bone : UiText.Muted;
            string value = has ? line.Written ? line.Value! : UiText.TitleCaseIfCaps(line.Value!) : "—";   // the nemesis as it came; class, weapon and side values back from capitals
            Line(UiText.RowFont, value, ix + InnerW - CellInset, y + Pitch / 2f, CellPx, new Color(c, alpha), 1, InnerW * 0.55f);
            y += Pitch;
        }
        if (data.Note is { } note)
        {
            // M3 review C3: the live note (SourceNote, 1206 px on one line) wraps within the window's inner width.
            var lines = ScoreboardView.Wrap(UiText.RowFont, UiText.Small(note), InnerW, CellPx);
            float y0 = (WindowRect.End.Y - _bo.Y) / _bs + 22f;
            float widest = 0f; foreach (var l in lines) widest = MathF.Max(widest, W(UiText.RowFont, l, CellPx));
            float pad = ScoreboardView.NotePad;
            ScoreboardView.NoteBacking(this, BR(BoardW / 2f - widest / 2f - pad, y0 - ScoreboardView.NoteLeading / 2f - pad / 2f, widest + 2f * pad, lines.Count * ScoreboardView.NoteLeading + pad));
            for (int i = 0; i < lines.Count; i++) Line(UiText.RowFont, lines[i], BoardW / 2f, y0 + i * ScoreboardView.NoteLeading, CellPx, new Color(UiText.Muted, alpha), 0);
        }
    }

    /// <summary>M3 re-review R4: the one ellipsis character of the scoreboard (the old drawing keeps its three full stops).</summary>
    const string Ellipsis = "\u2026";

    /// <summary>A text's width in board pixels at a board size (measured at that size, as the scoreboard's columns).</summary>
    static float W(Font font, string text, int size) => font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X;

    /// <summary>The battle record's note: where its numbers come from (the live record's line; the screenshot aid shows the same words).</summary>
    public const string SourceNote = "Kills, deaths and assists from the server's scoreboard; the rest counted from the kill feed this client saw.";

    /// <summary>The YOU tag (as the scoreboard's): the tag level in gold in a thin gold box.</summary>
    float YouWidth() => UiText.HeadFont.GetStringSize("YOU", HorizontalAlignment.Left, -1, Px(TagPx)).X / _bs + 12f;

    void YouTag(float x, float cy, float alpha)
    {
        float w = YouWidth(), hh = 20f;
        var box = BR(x, cy - hh / 2f, w, hh);
        DrawRect(box, new Color(UiText.HeaderGold, 0.10f * alpha));
        ScoreboardView.PixelOutline(this, box, new Color(UiText.HeaderGold, 0.75f * alpha), _bs);   // M3 re-review R2: whole pixels; T2: its width follows the board
        Line(UiText.HeadFont, "YOU", x + w / 2f, cy, TagPx, new Color(UiText.HeaderGold, alpha), 0);
    }
}
