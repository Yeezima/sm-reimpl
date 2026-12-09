using Godot;
using SmClient.Looks;

namespace SmClient;

/// <summary>
/// Death screen redesign M2 (lead 43; owner 2026-12-01): the black full-window layer of the respawn transition, on canvas layer <see cref="FadeLayer"/> (<see cref="DeathFadeLayers.Fade"/>). Bug batch 10
/// (owner 2026-12-09: the picker, the Esc menu, the Armoury and Options stay on top): it covers the 3D world, the HUD's layer, the vignettes and flashes, the hints and prompts and added content's HUD
/// lines (layers up to <see cref="DeathFadeLayers.TopPresentation"/>); the death screen (<see cref="DeathFadeLayers.DeathScreen"/>), the Tab scoreboard and match flow (<see cref="DeathFadeLayers.MatchUi"/>)
/// and every menu, dialog, the developer tools, the loading screen, the tooltips and the screen blink are above it, fully visible and usable for the whole wait (until then it was layer 126, over all of
/// them but the blink). The mouse passes through. The opacity is <see cref="DeathFadeRules"/>'s (fade out over the last 2 s of the respawn wait, 1 s with Rapid Deployment; black at the respawn; fade
/// in over the first 1 s alive). Never made for bots. <c>--no-death-fade</c> turns it off (captures); <c>--no-hud</c> does not (it is a transition, not HUD). Warfront's fallen fade is the same class.
/// </summary>
public sealed partial class DeathFade : CanvasLayer
{
    public const int FadeLayer = DeathFadeLayers.Fade;

    readonly ColorRect _black;
    public readonly DeathFadeRules Rules = new();

    public DeathFade()
    {
        Name = "DeathFade";
        Layer = FadeLayer;
        _black = new ColorRect { Name = "Black", Color = new Color(0f, 0f, 0f, 0f), MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        _black.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_black);
    }

    /// <summary>The layer's opacity now.</summary>
    public float Alpha => Rules.Alpha;

    /// <summary>One frame (see <see cref="DeathFadeRules.Step"/>); returns the opacity drawn.</summary>
    public float Step(bool enabled, bool dead, float respawnLeft, float dt, float? fadeTotal = null)
    {
        float a = Rules.Step(enabled, dead, respawnLeft, dt, fadeTotal);
        _black.Color = new Color(0f, 0f, 0f, a);
        _black.Visible = a > 0.001f;
        return a;
    }
}
