namespace SmContent;

/// <summary>
/// Fidelity close-out A7 (2026-12-08; spec "Ammunition and grenade drops"): the drops' world icons (<c>ammo_pickup_decorator</c>, <c>grenade_pickup_decorator</c>; the pictures are
/// <c>Decorator.gfx</c>'s exported <c>AmmoPickup</c> / <c>GrenadePickup</c>). The blueprints' <c>decorator_occlusion_distance</c> is 75 (<see cref="DataRange"/>); since b8b round 3
/// (owner, 2026-12-08, lead 52 items 20-22: the icons were too big) the icons show to 20 m only and at a third of their old size (ours, the owner's call); the height, the size by distance and
/// the fade are ours.
/// </summary>
public static class PickupMarkRules
{
    /// <summary>The blueprints' <c>entity_ext/decorator_occlusion_distance</c> (m): the range until b8b round 3, kept as the data's value.</summary>
    public const float DataRange = 75f;

    /// <summary>Farther than this a drop shows no icon (m; ours, the owner's call 2026-12-08: 20 m instead of the data's 75).</summary>
    public const float Range = 20f;

    /// <summary>The last metres before <see cref="Range"/>, over which the icon fades out (m; ours).</summary>
    public const float FadeMetres = 3f;

    /// <summary>The icon's size at full size, as a share of the movie's stage size (ours, the owner's call 2026-12-08: about a third of the size before).</summary>
    public const float SizeScale = 1f / 3f;

    /// <summary>Height of the icon's anchor over the drop's position (m; ours: about a marine's knee, clear of the model).</summary>
    public const float Height = 0.6f;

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
    public static float Scale(float distance) => SizeScale * (1f - (1f - FarScale) * Math.Clamp((distance - NearDistance) / (Range - NearDistance), 0f, 1f));

    /// <summary>The icon's opacity: 1 until the last <see cref="FadeMetres"/> before the range, then down to 0 at the range (ours).</summary>
    public static float Alpha(float distance) => 1f - Math.Clamp((distance - (Range - FadeMetres)) / FadeMetres, 0f, 1f);
}
