namespace SmClient.Looks;

/// <summary>
/// The respawn fade's place among the client's canvas layers (bug batch 10, owner 2026-12-09: "fade to black after death covers up the menu as well as ingame things so you cant see to select a
/// class while dead"; card answer: "the picker and other Ui elements like menu, armoury, options stay on top"; ours). The fade covers the 3D world and the match's 2D presentation: the HUD's layer
/// (<see cref="Hud"/>: the HUD, the scope overlay, the F1 info), the vignettes and flashes under and over it, the prompts and hints (3), added content's HUD lines (up to the weather warning, 6). Above
/// it: the Classic death screen and Warfront's fallen screen (<see cref="DeathScreen"/>), the Tab scoreboard with the match flow's countdown, splash and summary (<see cref="MatchUi"/>), and every
/// menu and dialog from <see cref="LowestMenu"/> up (Warfront's squad panel 15, its progression layer with its level-up picker 20, its map peeks 50, the Esc menu, Armoury and Options in the loadout picker 60, the HUD
/// editor 70, the developer tools 95, the loading screen 100, the focus glow 110, the tooltips and the brightness pass 120). The screen blink (127), the menu and match change's own transition,
/// stays over everything. Until 2026-12-09 the fade was layer 126, over all of these but the blink.
/// </summary>
public static class DeathFadeLayers
{
    /// <summary>Scene compositing order. World smoke covers the screen-reading effects and remains independent of Hide HUD.</summary>
    public const int SceneBlur = -2;
    public const int DeathVignette = -1;
    public const int WorldSmoke = 0;

    /// <summary>The match HUD's layer (a Godot canvas layer's default, 1): the HUD, the scope overlay, the F1 info.</summary>
    public const int Hud = 1;

    /// <summary>The highest presentation layer the fade covers (the weather warning, 6; the hints and prompts are 3).</summary>
    public const int TopPresentation = 6;

    /// <summary>The respawn fade's own layer (Classic and Warfront's fallen fade).</summary>
    public const int Fade = 10;

    /// <summary>The death screen's layer (the Classic screen: spawn list, killer card, timers, ARMORY; Warfront's fallen screen), just over the fade.</summary>
    public const int DeathScreen = 11;

    /// <summary>The Tab scoreboard and the match flow's views (countdown, splash, summary), over the death screen as they were over the HUD.</summary>
    public const int MatchUi = 12;

    /// <summary>
    /// The lowest menu or dialog layer (Warfront's squad panel, F4: over the fallen screen and the scoreboard as it was, under the progression layer with its level-up picker, 20); every menu layer is at
    /// least this. Nothing is numbered between <see cref="TopPresentation"/> and this but the fade, the death screen and the match UI.
    /// </summary>
    public const int LowestMenu = 15;

    /// <summary>Whether the fade draws over a canvas layer numbered <paramref name="layer"/>.</summary>
    public static bool Covers(int layer) => layer < Fade;
}
