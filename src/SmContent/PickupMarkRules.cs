namespace SmContent;

/// <summary>
/// Fidelity close-out A7 (2026-12-08; spec "Ammunition and grenade drops"): the drops' world icons (<c>ammo_pickup_decorator</c>, <c>grenade_pickup_decorator</c>; the pictures are
/// <c>Decorator.gfx</c>'s exported <c>AmmoPickup</c> / <c>GrenadePickup</c>). The range is the blueprints' <c>decorator_occlusion_distance</c> (75), read as the distance beyond which the
/// icon is not drawn (<b>interpretation</b>: the engine's use of the value is not in the data); the height, the size by distance and the fade are ours.
/// </summary>
public static class PickupMarkRules
{
    /// <summary>The blueprints' <c>entity_ext/decorator_occlusion_distance</c> (m).</summary>
    public const float Range = 75f;

    /// <summary>Height of the icon's anchor over the drop's position (m; ours: about a marine's knee, clear of the model).</summary>
    public const float Height = 0.6f;

    /// <summary>Nearer than this the icon has its full size (m; ours).</summary>
    public const float NearDistance = 5f;

    /// <summary>The size at <see cref="Range"/>, as a share of the full size (ours).</summary>
    public const float FarScale = 0.55f;

    /// <summary>Whether a drop <paramref name="distance"/> m away shows its icon: only to a living viewer, within <see cref="Range"/>.</summary>
    public static bool Shown(float distance, bool viewerAlive) => viewerAlive && distance >= 0f && distance <= Range;

    /// <summary>
    /// Whether the icons are drawn at all in a match of <paramref name="extras"/> (fidelity close-out review, 2026-12-08): Classic PvP only. Musou Mode and Warfront (whose profile carries
    /// <see cref="SmSim.ContentExtras.Musou"/>) have ammunition boxes too, but their drops and prompts are their own design and stay as they were.
    /// </summary>
    public static bool InMatch(SmSim.ContentExtras extras) => !extras.HasFlag(SmSim.ContentExtras.Musou);

    /// <summary>The icon's size (1 = the movie's stage size) at <paramref name="distance"/> m: full up to <see cref="NearDistance"/>, then down to <see cref="FarScale"/> at the range.</summary>
    public static float Scale(float distance) => 1f - (1f - FarScale) * Math.Clamp((distance - NearDistance) / (Range - NearDistance), 0f, 1f);

    /// <summary>The icon's opacity: 1 up to 85 % of the range, then down to 0 at the range (ours, as the player decorators fade).</summary>
    public static float Alpha(float distance) => 1f - Math.Clamp((distance - 0.85f * Range) / (0.15f * Range), 0f, 1f);
}
