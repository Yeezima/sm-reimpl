using System;
using Godot;
using SmClient.Customizer;

namespace SmClient.Extras.Warfront.Progression;

/// <summary>
/// Warfront's level, XP and card counts as a section of the Tab scoreboard (owner, 2026-11-17: the always-on box was "quite invasive"; it "should be integrated into the scoreboard and matched to blend in"). Drawn with the
/// scoreboard's own pieces (<see cref="BoardStyle"/> through <see cref="WarfrontStyle"/>: the recessed steel table, the dark header strip, warm-black rows, the concept lettering and the sizes of the one table), in the 1920 by 1080
/// design space, at the scoreboard's single-column width, directly under its last row. Everything is painted with one font (no live labels mixed in). Shown only while the scoreboard is up (<see cref="Shown"/>, set by the network
/// view's frame hook) and once Progress has arrived. Layout ours, mirroring <c>ScoreboardView</c>'s constants.
/// </summary>
public sealed partial class WarfrontXpBoard : Control
{
    // ScoreboardView's constants (client/ScoreboardView.cs): kept equal so the section lines up with the table above it.
    const float StageW = 1920f, SingleWidth = 1100f, Top = 70f, ScoreBand = 150f, HeaderH = 46f, RowH = 64f, IconPad = 14f, Gap = 24f;

    readonly WarfrontProgressModel _model;
    readonly FontVariation _font = UiKit.ConceptFontOld();   // classic-ui-1210 M1 review repairs: unchanged until the scoreboard restyle (M3) brings the section into the ramp

    /// <summary>The scoreboard is up.</summary>
    public bool Shown { get => _shown; set { if (_shown == value) return; _shown = value; Visible = value && _model.HasProgress && !_model.OfferOpen; QueueRedraw(); } }
    bool _shown;
    /// <summary>The scoreboard's player rows (sets how far down the section sits).</summary>
    public int PlayerRows { get; set; } = 1;

    public WarfrontXpBoard(WarfrontProgressModel model)
    {
        Name = "WarfrontXpBoard";
        _model = model;
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        TextureFilter = TextureFilterEnum.Linear;
        Visible = false;
        model.Changed += () => { Visible = _shown && _model.HasProgress && !_model.OfferOpen; QueueRedraw(); };   // the card picker covers the scoreboard: the section is out of the way while it is open
    }

    public override void _Process(double delta) { if (Visible) QueueRedraw(); }

    /// <summary>
    /// classic-ui-1210 M3: the section's height in the scoreboard's window (board pixels at 1600 x 900): the header strip, the LEVEL row, the counters' strip and their row, at the board's 30 and 32.
    /// </summary>
    public const float SectionHeight = BoardHead * 2f + BoardRow * 2f + 2f;
    const float BoardHead = 30f, BoardRow = 32f, BoardInset = 12f;

    /// <summary>Whether the section has something to show now (the scoreboard reserves its room only then).</summary>
    public bool HasSection => _model.HasProgress && !_model.OfferOpen;

    /// <summary>
    /// classic-ui-1210 M3: the section drawn by the scoreboard inside its window (<see cref="ScoreboardView.ScoreboardFrame.DrawSection"/>), in the scoreboard's own pieces and the menus' ramp:
    /// tags in Oswald 15 px gold on the header strips (PROGRESSION, the cards to pick, the counters' names), the level, the XP and the counts in the row face at 20 px, the XP bar between them.
    /// <paramref name="r"/> is in window pixels, <paramref name="s"/> window pixels per board pixel.
    /// </summary>
    public void DrawSection(Control c, Rect2 r, float s)
    {
        if (!HasSection) return;
        var m = _model;
        var style = WarfrontStyle.Board;
        var tag = UiText.HeadFont;
        var row = UiText.RowFont;
        int Px(int boardPx) => Math.Max(8, UiType.Snap((int)MathF.Round(boardPx * s)));
        void Line(Font font, string text, float x, float cy, int boardPx, Color colour, int align)
        {
            if (text.Length == 0) return;
            int px = Px(boardPx);
            float tw = font.GetStringSize(text, HorizontalAlignment.Left, -1, px).X;
            float left = align < 0 ? x : align == 0 ? x - tw / 2f : x - tw;
            c.DrawString(font, new Vector2(MathF.Round(left), MathF.Round(cy + (font.GetAscent(px) - font.GetDescent(px)) / 2f + UiText.CentreOffset(font, px))), text, HorizontalAlignment.Left, -1, px, colour);
        }
        float x0 = r.Position.X, w = r.Size.X, y = r.Position.Y, head = BoardHead * s, rowH = BoardRow * s, inset = BoardInset * s;
        style.Table(c, new Rect2(x0, y, w, r.Size.Y), s);

        style.HeaderStrip(c, new Rect2(x0, y, w, head), s);
        Line(tag, "PROGRESSION", x0 + inset, y + head / 2f, 15, UiText.HeaderGold, -1);
        if (m.Pending > 0) Line(tag, m.Pending == 1 ? "1 CARD TO PICK" : $"{m.Pending} CARDS TO PICK", x0 + w - inset, y + head / 2f, 15, UiText.HeaderGold, 1);
        y += head + s;

        style.Row(c, new Rect2(x0, y, w, rowH), false, false, s);
        string level = UiText.TitleCaseIfCaps(m.LevelText);
        Line(row, level, x0 + inset, y + rowH / 2f, 20, UiText.Bone, -1);
        string xp = m.XpText;
        float xpW = row.GetStringSize(xp, HorizontalAlignment.Left, -1, Px(20)).X;
        float barX = x0 + 150f * s, barRight = x0 + w - inset - xpW - 20f * s;
        WarfrontProgressDraw.Bar(c, new Rect2(barX, y + (rowH - 12f * s) / 2f, barRight - barX, 12f * s), m.XpFraction, BoardStyle.Gold);
        Line(row, xp, x0 + w - inset, y + rowH / 2f, 20, UiText.Bone, 1);
        y += rowH;

        style.HeaderStrip(c, new Rect2(x0, y, w, head), s);
        int counters = WarfrontProgressModel.CounterLabels.Length;
        float cell = (w - 2f * inset) / counters;
        for (int i = 0; i < counters; i++) Line(tag, WarfrontProgressModel.CounterLabels[i], x0 + inset + (i + 0.5f) * cell, y + head / 2f, 15, UiText.HeaderGold, 0);
        y += head;
        style.Row(c, new Rect2(x0, y, w, rowH), true, false, s);
        for (int i = 0; i < counters; i++) Line(row, m.CardCounts[i].ToString(System.Globalization.CultureInfo.InvariantCulture), x0 + inset + (i + 0.5f) * cell, y + rowH / 2f, 20, UiText.Bone, 0);
    }

    public override void _Draw()
    {
        if (!ScoreboardView.Old) return;   // classic-ui-1210 M3: the scoreboard draws the section inside its window (DrawSection); this standalone table is the --old-scoreboard look
        if (!_shown || !_model.HasProgress || _model.OfferOpen) return;
        var m = _model;
        float x0 = (StageW - SingleWidth) / 2f, w = SingleWidth;
        float y0 = Top + ScoreBand + 14f + HeaderH + Math.Max(1, PlayerRows) * RowH + Gap;   // under the scoreboard's last row
        float h = HeaderH + RowH + HeaderH + RowH;
        var board = WarfrontStyle.Board;
        WarfrontStyle.Table(this, new Rect2(x0, y0, w, h));

        // Header: the section's name and the picks waiting, on the dark steel strip (the table's header).
        WarfrontStyle.Strip(this, new Rect2(x0, y0, w, HeaderH));
        Text("PROGRESSION", x0 + IconPad, y0 + HeaderH / 2f, WarfrontStyle.Body, BoardStyle.Header, -1);
        if (m.Pending > 0) Text(m.Pending == 1 ? "1 CARD TO PICK" : $"{m.Pending} CARDS TO PICK", x0 + w - 20f, y0 + HeaderH / 2f, WarfrontStyle.Body, BoardStyle.Header, 1);

        // Row: LEVEL n, the XP bar, the numbers.
        float y = y0 + HeaderH;
        board.Row(this, new Rect2(x0, y, w, RowH), false, false, 1f);
        Text(m.LevelText, x0 + IconPad, y + RowH / 2f, WarfrontStyle.Heading, BoardStyle.Text, -1);
        string xp = m.XpText;
        float xpW = _font.GetStringSize(xp, HorizontalAlignment.Left, -1, WarfrontStyle.Heading).X;
        float barX = x0 + 190f, barRight = x0 + w - 20f - xpW - 24f;
        WarfrontProgressDraw.Bar(this, new Rect2(barX, y + (RowH - 20f) / 2f, barRight - barX, 20f), m.XpFraction, BoardStyle.Gold);
        Text(xp, x0 + w - 20f, y + RowH / 2f, WarfrontStyle.Heading, BoardStyle.Text, 1);

        // The five card counters as a small table: names in a header strip, counts under them (the sixth, RET, retired with the Retainer card: every player has two; T0 review 2026-11-25).
        y += RowH;
        WarfrontStyle.Strip(this, new Rect2(x0, y, w, HeaderH));
        int counters = WarfrontProgressModel.CounterLabels.Length;
        float cell = (w - 40f) / counters;
        for (int i = 0; i < counters; i++) Text(WarfrontProgressModel.CounterLabels[i], x0 + 20f + (i + 0.5f) * cell, y + HeaderH / 2f, WarfrontStyle.Body, BoardStyle.Header, 0);
        y += HeaderH;
        board.Row(this, new Rect2(x0, y, w, RowH), true, false, 1f);
        for (int i = 0; i < counters; i++)
            Text(m.CardCounts[i].ToString(), x0 + 20f + (i + 0.5f) * cell, y + RowH / 2f, WarfrontStyle.Heading, BoardStyle.Text, 0);
    }

    /// <summary>Text centred vertically on <paramref name="cy"/>; <paramref name="align"/> -1 left, 0 centre, 1 right (as the scoreboard's).</summary>
    void Text(string text, float x, float cy, int size, Color colour, int align)
    {
        if (text.Length == 0) return;
        float tw = _font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X;
        float left = align < 0 ? x : align == 0 ? x - tw / 2f : x - tw;
        DrawString(_font, new Vector2(MathF.Round(left), MathF.Round(cy + (_font.GetAscent(size) - _font.GetDescent(size)) / 2f)), text, HorizontalAlignment.Left, -1, size, colour);
    }
}