namespace SmContent;

/// <summary>
/// Fidelity close-out A7 (2026-12-08; spec "Ammunition and grenade drops"): the drops' world icons (<c>ammo_pickup_decorator</c>, <c>grenade_pickup_decorator</c>; the pictures are
/// <c>Decorator.gfx</c>'s exported <c>AmmoPickup</c> / <c>GrenadePickup</c>). The blueprints' <c>decorator_occlusion_distance</c> is 75 (<see cref="DataRange"/>); since b8b round 3
/// (owner, 2026-12-08, lead 52 items 20-22: the icons were too big) the icons show to 20 m only and at a third of their old size (ours, the owner's call); the height, the size by distance and
/// the fade are ours. pickup-icons-1210 (owner, 2026-12-10: "grenade and ammo icons don't match where the box is. make them 15% smaller and lined up floating just over the box"): both
/// symbols' origin is not their middle (the art lies about 174 and 166 movie pixels right of it and reaches 152 below it), so the icon was drawn right of and down from its anchor; now each
/// icon is pinned by the middle of its bottom edge (<see cref="Pin"/>: the tip of the art's small down-pointing chevron) to a point <see cref="Gap"/> over the drop model's top, kept
/// clear of the model on the screen (<see cref="IconBottom"/>), and 15 % smaller. <c>--old-pickup-icons</c> restores the drawing before (origin at <see cref="Height"/>, a third).
/// </summary>
public static class PickupMarkRules
{
    /// <summary>The blueprints' <c>entity_ext/decorator_occlusion_distance</c> (m): the range until b8b round 3, kept as the data's value.</summary>
    public const float DataRange = 75f;

    /// <summary>Farther than this a drop shows no icon (m; ours, the owner's call 2026-12-08: 20 m instead of the data's 75).</summary>
    public const float Range = 20f;

    /// <summary>The last metres before <see cref="Range"/>, over which the icon fades out (m; ours).</summary>
    public const float FadeMetres = 3f;

    /// <summary>The icon's size at full size before pickup-icons-1210, as a share of the movie's stage size (ours, the owner's call 2026-12-08: about a third of the size before); <c>--old-pickup-icons</c>.</summary>
    public const float OldSizeScale = 1f / 3f;

    /// <summary>The icon's size at full size, as a share of the movie's stage size (ours: the owner's calls, a third on 2026-12-08, then 15 % smaller on 2026-12-10).</summary>
    public const float SizeScale = OldSizeScale * 0.85f;

    /// <summary>Height of the icon's anchor (the symbol's origin) over the drop's position before pickup-icons-1210 (m; ours); <c>--old-pickup-icons</c>.</summary>
    public const float Height = 0.6f;

    /// <summary>Gap between the drop model's top and the bottom of its icon (m; ours, pickup-icons-1210: "floating just over the box").</summary>
    public const float Gap = 0.15f;

    /// <summary>The top of the grey stand-in box drawn when the drop's model cannot be read (m over the drop's position; <c>PickupView</c>'s 0.3 m high box).</summary>
    public const float PlaceholderTop = 0.3f;

    /// <summary>The least screen gap between the icon's bottom and the highest point of the model's top on the screen, as a share of the view's height (ours: about 9 pixels at 1080).</summary>
    public const float ClearShare = 0.008f;

    /// <summary>Nearer than this the icon has its full size (m; ours).</summary>
    public const float NearDistance = 5f;

    /// <summary>The size at <see cref="Range"/>, as a share of the full size (ours; 0.55 at 75 m until b8b round 3, now 0.75 at 20 m: still a little smaller with distance).</summary>
    public const float FarScale = 0.75f;

    /// <summary>Whether a drop <paramref name="distance"/> m away shows its icon: only to a living viewer, within <see cref="Range"/>.</summary>
    public static bool Shown(float distance, bool viewerAlive) => viewerAlive && distance >= 0f && distance <= Range;

    // Whether the icons are drawn at all (fidelity close-out review, 2026-12-08): Classic PvP only, SmSim.ContentProfiles.ClassicPvp (the shared test since batch 8). Musou Mode and Warfront have
    // ammunition boxes too, but their drops and prompts are their own design and stay as they were.

    /// <summary>
    /// The icon's size (1 = the movie's stage size) at <paramref name="distance"/> m: <see cref="SizeScale"/> up to <see cref="NearDistance"/>, then down to <see cref="FarScale"/> of that at the range.
    /// </summary>
    public static float Scale(float distance, bool old = false) => (old ? OldSizeScale : SizeScale) * (1f - (1f - FarScale) * Math.Clamp((distance - NearDistance) / (Range - NearDistance), 0f, 1f));

    /// <summary>
    /// The point of a symbol (movie pixels) pinned to the icon's place: the middle of the bottom edge of its drawn box (<paramref name="x0"/>..<paramref name="x1"/>, bottom
    /// <paramref name="y1"/>; y down). For both drop symbols that is the tip of the small chevron under the art, which then points at the drop.
    /// </summary>
    public static (float X, float Y) Pin(float x0, float x1, float y1) => ((x0 + x1) / 2f, y1);

    /// <summary>
    /// The screen y (pixels, y down) of the icon's bottom: the projected point <see cref="Gap"/> over the model's top (<paramref name="anchorY"/>), raised when needed so it stays
    /// <see cref="ClearShare"/> of the view's height (<paramref name="viewHeight"/>) above the highest projected corner of the model's top (<paramref name="modelTopY"/>; NaN: none known).
    /// </summary>
    public static float IconBottom(float anchorY, float modelTopY, float viewHeight) =>
        float.IsNaN(modelTopY) ? anchorY : Math.Min(anchorY, modelTopY - ClearShare * viewHeight);

    /// <summary>The icon's opacity: 1 until the last <see cref="FadeMetres"/> before the range, then down to 0 at the range (ours).</summary>
    public static float Alpha(float distance) => 1f - Math.Clamp((distance - (Range - FadeMetres)) / FadeMetres, 0f, 1f);
}
