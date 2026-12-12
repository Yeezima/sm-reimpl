using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace SmClient.FrontEnd;

// classic-ui-1210 M3: the Tab scoreboard's window (approved board 07), the count-up's and the battle record's.
public sealed partial class UiSelfTest
{
    async Task ScoreboardChecks()
    {
        // The columns (M3 review): each column its content's width plus one even gap, packed right; the last content ends 12 px from the roster's edge.
        float[] needs = [31f, 46f, 36f, 51f, 56f, 42f];
        var cols = ScoreboardView.Columns(needs, 518f);
        bool even = true;
        for (int i = 0; i + 1 < cols.Length; i++)
        {
            float gap = (cols[i + 1].X + cols[i + 1].W / 2f - needs[i + 1] / 2f) - (cols[i].X + cols[i].W / 2f + needs[i] / 2f);
            even &= Math.Abs(gap - ScoreboardView.ColGap) < 0.01f;
        }
        Check("scoreboard: neighbouring columns' contents are the same 12 px apart and the last ends 12 px from the edge",
            even && Math.Abs(cols[5].X + cols[5].W / 2f + needs[5] / 2f - (518f - ScoreboardView.ColRightInset)) < 0.01f, string.Join(", ", cols.Select(c => $"{c.X:F1}/{c.W:F1}")));
        // M3 re-review R1: the columns rest on digit templates, so ordinary live figures (a ping of 99 then 100, a score of 999 then 1000) never move them. Owner 2026-12-11: four columns (no RATIO, no ASSISTS).
        string[] heads4 = ["KILLS", "DEATHS", "SCORE", "PING"];
        string[] temps4 = ["00", "00", "0000", "000"];
        var tagFont = Customizer.UiText.HeadFont; var rowFont = Customizer.UiText.RowFont;
        float rw = ScoreboardView.RosterW;
        var c99 = ScoreboardView.ColumnsFor(heads4, temps4, [["9", "3", "999", "99"]], tagFont, rowFont, rw);
        var c100 = ScoreboardView.ColumnsFor(heads4, temps4, [["99", "10", "1000", "100"]], tagFont, rowFont, rw);
        Check("scoreboard: ping 99 / 100, kills 9 / 99, score 999 / 1000 give the same columns", c99.SequenceEqual(c100), string.Join(", ", c99.Select(c => $"{c.X:F1}")) + " / " + string.Join(", ", c100.Select(c => $"{c.X:F1}")));
        float room = ScoreboardView.NameRoom(c99, rw, false), roomIcons = ScoreboardView.NameRoom(c99, rw, true);
        // Owner 2026-12-11 ("make the scoreboards larger so that longer names fit better"): a 24-character name (the longest a nickname takes) at 20 px: in capitals beside no emblem, mixed case beside one.
        Check("scoreboard: the wider window gives a name about 374 px: 24 capitals whole, and 24 mixed-case characters beside a shoulder emblem",
            rowFont.GetStringSize("BROTHER MAXIMUS AURELIAN", HorizontalAlignment.Left, -1, 20).X <= room && rowFont.GetStringSize("Vet. Sergeant Aurelianus", HorizontalAlignment.Left, -1, 20).X <= roomIcons, $"room {room:F1}, with emblems {roomIcons:F1}");
        // ui-polish-1212 (owner 2026-12-12, "Centre name and dots as one block"): a bot's dots clear the face's descent by at least 1.5 board px, the block inside the row, at the 1600 x 900 and
        // 1280 x 720 scales (the face measured here at the size the board draws it, independently of the layout's own sums).
        var nameFace = Customizer.UiKit.ConceptFont();
        foreach (float s in new[] { 1f, 0.8f })
        {
            int px = Math.Max(8, Customizer.UiType.Snap((int)MathF.Round(20f * s)));
            float a = nameFace.GetAscent(px), d = nameFace.GetDescent(px);
            var (nameCy, dotsCy) = ScoreboardView.BotRowPlace(nameFace, s);
            float baseline = nameCy + ((a - d) / 2f + Customizer.UiText.CentreOffset(nameFace, px)) / s;
            float capTop = baseline - Customizer.UiText.CapHeight(nameFace, px) / s, descBottom = baseline + d / s;
            float dotsTop = dotsCy - ScoreboardView.DotSize / 2f, dotsBottom = dotsCy + ScoreboardView.DotSize / 2f;
            Check($"scoreboard: a bot's skill dots clear the name's descent by at least 1.5 px and the name and dots sit inside the row as one centred block (scale {s:F1})",
                dotsTop - descBottom >= 1.5f - 0.01f && capTop >= 0f && dotsBottom <= ScoreboardView.RowPitch && MathF.Abs(capTop - (ScoreboardView.RowPitch - dotsBottom)) <= 0.51f,
                $"px {px}, cap top {capTop:F2}, baseline {baseline:F2}, descent to {descBottom:F2}, dots {dotsTop:F2}..{dotsBottom:F2} of {ScoreboardView.RowPitch}");
        }
        // T1: the count-up's templates are keyed by column (DEATHS 00, SCORE 0000), not by position.
        var cu = ScoreboardView.ColumnsFor(["KILLS", "DEATHS", "SCORE"], ["00", "00", "0000"], [], tagFont, rowFont, ScoreboardView.InnerW);
        Check("count-up: SCORE gets the four-digit template, DEATHS the two-digit one", cu[2].W > cu[1].W, string.Join(", ", cu.Select(c => $"{c.W:F1}")));
        float h8 = ScoreboardView.WindowHeight(8, true, 0f), h1 = ScoreboardView.WindowHeight(1, true, 0f), h6 = ScoreboardView.WindowHeight(6, true, 0f);
        Check("scoreboard: the window is 252 + 32 per row (8v8: 508, 6: 444) and never under the painted bands' 386", h8 == 508f && h6 == 444f && h1 == 386f, $"8 {h8}, 6 {h6}, 1 {h1}");
        // The title (M3 review C2): added content's own, FREE FOR ALL without teams, none for a one-column team board, else the mode.
        Check("scoreboard: titles WARFRONT / FREE FOR ALL / none / SEIZE GROUND / ANNIHILATION",
            ScoreboardView.TitleFor("WARFRONT", true, true, false) == "WARFRONT" && ScoreboardView.TitleFor("", false, true, false) == "FREE FOR ALL" && ScoreboardView.TitleFor("", true, true, true) == ""
            && ScoreboardView.TitleFor("", true, false, true) == "SEIZE GROUND" && ScoreboardView.TitleFor("", true, false, false) == "ANNIHILATION");
        // The note wraps within the window's inner width (M3 review C3); a note longer than the room takes two balanced lines.
        var noteLines = ScoreboardView.Wrap(Customizer.UiText.RowFont, MatchSummaryView.SourceNote, ScoreboardView.InnerW, 20);
        var narrow = ScoreboardView.Wrap(Customizer.UiText.RowFont, MatchSummaryView.SourceNote, 1000f, 20);
        Check("note: a note wider than its room wraps in two lines, each inside it", narrow.Count == 2 && narrow.All(l => Customizer.UiText.RowFont.GetStringSize(l, HorizontalAlignment.Left, -1, 20).X <= 1000f), string.Join(" | ", narrow));
        Check("battle record: the live note keeps within the window's inner width (one line in the 1500 window, two would wrap evenly)", noteLines.Count >= 1 && noteLines.All(l => Customizer.UiText.RowFont.GetStringSize(l, HorizontalAlignment.Left, -1, 20).X <= ScoreboardView.InnerW), string.Join(" | ", noteLines));

        // A live 8v8 board and a one-column board with a section: centred, the scene round all four edges, the section inside the window.
        var art = Customizer.BoardFrame.Texture;
        Check("scoreboard: the painted window (overlay-panel) is here", art is not null);
        foreach (var (name, single, rows, section) in new[] { ("8v8", false, 8, 0f), ("4v3", false, 4, 0f), ("single + section", true, 3, 124f) })
        {
            var view = new ScoreboardView { Name = "SelfTestBoard" };
            var frame = new ScoreboardView.ScoreboardFrame { Single = single, SingleScore = true, SingleLabel = single ? "TOTAL SCORE" : "", Title = single ? "WARFRONT" : "SEIZE GROUND", Headers = ["KILLS", "DEATHS", "SCORE", "PING"], Templates = ["00", "00", "0000", "000"] };
            bool drawn = false;
            if (section > 0f) { frame.SectionHeight = section; frame.DrawSection = (_, _, _) => drawn = true; frame.NamesLeft = true; }   // the Warfront-like board: names by their icons
            for (int s = 0; s < (single ? 1 : 2); s++)
            {
                var side = new ScoreboardView.Side { Score = 10 + s, Name = s == 0 ? "SPACE MARINES" : "CHAOS" };
                for (int i = 0; i < rows - s; i++) side.Rows.Add(new ScoreboardView.Row { Name = $"Player {i}", Me = s == 0 && i == 0, Cells = ["1", "2", "50", "40"] });
                frame.Sides.Add(side);
            }
            view.Frame = frame;
            _front.AddChild(view);
            await Frames(3);
            var vp = view.GetViewportRect().Size;
            var w = view.WindowRect;
            float left = w.Position.X, right = vp.X - w.End.X, top = w.Position.Y, bottom = vp.Y - w.End.Y;
            Check($"scoreboard {name}: the window is centred with scene round all four edges (1500 of the 1600 board: 15/16 of the width)",
                w.Size.X > 0f && Math.Abs(left - right) <= 1.5f && Math.Abs(top - bottom) <= 1.5f && left > 0f && top > 0f && Math.Abs(w.Size.X / vp.X - 0.9375f) < 0.01f, $"window {w}, viewport {vp}");
            if (section > 0f)
                Check("scoreboard: added content's section is drawn inside the window under the rows", drawn && w.Encloses(view.SectionRect) && view.SectionRect.Size.Y > 0f, $"section {view.SectionRect}, window {w}");
            view.QueueFree();
        }

        // The count-up and the battle record in the same window.
        foreach (bool countUp in new[] { true, false })
        {
            var view = new MatchSummaryView { Name = "SelfTestSummary" };
            _front.AddChild(view);
            if (countUp) view.SetScreen(new CountUpData("Team Score", 41, "Chaos", 37, 1100, [new CountUpRow("Brother Castus", "Assault Marine", 19, 6, true, 1100)], new Color(1f, 0.8f, 0f)), null, 9.0);
            else view.SetScreen(null, new SummaryData([new SummaryLine("BEST CLASS", "Assault Marine"), new SummaryLine("NEMESIS", null)], "note"), 2.0);
            await Frames(3);
            var vp = view.Size;   // the view draws on its own full-rect size
            var w = view.WindowRect;
            Check($"{(countUp ? "count-up" : "battle record")}: in the scoreboard's window, centred, fully faded in",
                w.Size.X > 0f && Math.Abs(w.Position.X - (vp.X - w.End.X)) <= 1.5f && Math.Abs(w.Position.Y - (vp.Y - w.End.Y)) <= 1.5f && view.SelfModulate.A > 0.99f, $"window {w}, viewport {vp}, alpha {view.SelfModulate.A}");
            view.QueueFree();
        }
        await Frames(2);
    }
}
