using Godot;
using SmClient.Customizer;

namespace SmClient.FrontEnd;

/// <summary>
/// The CROSSHAIR tab's placeholder on the HUD options branch (owner 2026-12-01: the crosshair build makes the real page in its own <c>OptionsView.Crosshair.cs</c>); the lead's integration deletes this
/// file when that page is merged.
/// </summary>
public sealed partial class OptionsView
{
    void BuildCrosshair()
    {
        var note = UiKit.MenuText("THE CROSSHAIR SETTINGS COME WITH THE CROSSHAIR BUILD.", Steel.TextDim, clip: false);
        note.Name = "CrosshairPlaceholder";
        note.CustomMinimumSize = new Vector2(0f, 34f);
        AddWide(note);
    }
}
