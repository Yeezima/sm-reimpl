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
        // The board's geometry: the six columns' left edges in a 518 px roster, the height function and its floor.
        var cols = ScoreboardView.Columns(6, 518f);
        Check("scoreboard: the six columns sit where board 07 puts them (177, 225, 275, 325, 379, 453; widths 48 to 65)",
            cols.Select(c => c.X).SequenceEqual([177f, 225f, 275f, 325f, 379f, 453f]) && cols[5].W == 65f, string.Join(", ", cols.Select(c => $"{c.X}/{c.W}")));
        var four = ScoreboardView.Columns(4, 518f);
        Check("scoreboard: four columns keep the right-most widths (assists 54, score 74, ping 65)", four.Select(c => c.W).SequenceEqual([50f, 54f, 74f, 65f]) && four[3].X + four[3].W == 518f, string.Join(", ", four.Select(c => $"{c.X}/{c.W}")));
        float h8 = ScoreboardView.WindowHeight(8, true, 0f), h1 = ScoreboardView.WindowHeight(1, true, 0f), h6 = ScoreboardView.WindowHeight(6, true, 0f);
        Check("scoreboard: the window is 252 + 32 per row (8v8: 508, 6: 444) and never under the painted bands' floor (1 row: 386)", h8 == 508f && h6 == 444f && h1 >= 380f && h1 <= 390f, $"8 {h8}, 6 {h6}, 1 {h1}");

        // A live 8v8 board and a one-column board with a section: centred, the scene round all four edges, the section inside the window.
        var art = Customizer.BoardFrame.Texture;
        Check("scoreboard: the painted window (overlay-panel) is here", art is not null);
        foreach (var (name, single, rows, section) in new[] { ("8v8", false, 8, 0f), ("4v3", false, 4, 0f), ("single + section", true, 3, 124f) })
        {
            var view = new ScoreboardView { Name = "SelfTestBoard" };
            var frame = new ScoreboardView.ScoreboardFrame { Single = single, SingleScore = true, SingleLabel = single ? "TOTAL SCORE" : "", Title = single ? "WARFRONT" : "SEIZE GROUND", Headers = ["KILLS", "DEATHS", "RATIO", "ASSISTS", "SCORE", "PING"] };
            bool drawn = false;
            if (section > 0f) { frame.SectionHeight = section; frame.DrawSection = (_, _, _) => drawn = true; }
            for (int s = 0; s < (single ? 1 : 2); s++)
            {
                var side = new ScoreboardView.Side { Score = 10 + s, Name = s == 0 ? "SPACE MARINES" : "CHAOS" };
                for (int i = 0; i < rows - s; i++) side.Rows.Add(new ScoreboardView.Row { Name = $"Player {i}", Me = s == 0 && i == 0, Cells = ["1", "2", "0.5", "0", "50", "40"] });
                frame.Sides.Add(side);
            }
            view.Frame = frame;
            _front.AddChild(view);
            await Frames(3);
            var vp = view.GetViewportRect().Size;
            var w = view.WindowRect;
            float left = w.Position.X, right = vp.X - w.End.X, top = w.Position.Y, bottom = vp.Y - w.End.Y;
            Check($"scoreboard {name}: the window is centred with scene round all four edges (3/4 of the width)",
                w.Size.X > 0f && Math.Abs(left - right) <= 1.5f && Math.Abs(top - bottom) <= 1.5f && left > 0f && top > 0f && Math.Abs(w.Size.X / vp.X - 0.75f) < 0.01f, $"window {w}, viewport {vp}");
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
