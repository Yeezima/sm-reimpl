using System;
using Godot;

namespace SmClient;

/// <summary>
/// classic-ui-1210 M3 (Warfront, added content): the Tab scoreboard's window names the mode WARFRONT on its title plate and draws the PROGRESSION section (level, XP, card counts;
/// <see cref="Extras.Warfront.Progression.WarfrontXpBoard"/>) inside the window under the rows, while there is progress to show and the card picker is closed. Presentation only.
/// </summary>
public partial class NetworkView
{
    partial void ExtrasScoreboardTitle(ref string title)
    {
        if (WarfrontOn) title = "WARFRONT";
    }

    partial void ExtrasScoreboardSection(ref float height, ref Action<Control, Rect2, float>? draw)
    {
        if (!WarfrontOn || ScoreboardView.Old || _wfProgression is not { } host || !host.Board.HasSection) return;
        height = Extras.Warfront.Progression.WarfrontXpBoard.SectionHeight;
        draw = host.Board.DrawSection;
    }
}
