using Godot;
using SmClient.Looks;

namespace SmClient;

/// <summary>
/// Death screen redesign M2 (lead 43; owner 2026-12-01): the black full-window layer of the respawn transition, on canvas layer <see cref="FadeLayer"/>: above the HUD, the hints, added
/// content's layers, the picker and Esc menu, the developer tools, the loading screen and the tooltips; only the screen blink (127) is above it. The mouse passes through. The opacity is
/// <see cref="DeathFadeRules"/>'s (fade out over the last 2 s of the respawn wait, 1 s with Rapid Deployment; black at the respawn; fade in over the first 1 s alive). Never made for bots.
/// <c>--no-death-fade</c> turns it off (captures); <c>--no-hud</c> does not (it is a transition, not HUD).
/// </summary>
public sealed partial class DeathFade : CanvasLayer
{
    public const int FadeLayer = 126;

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
