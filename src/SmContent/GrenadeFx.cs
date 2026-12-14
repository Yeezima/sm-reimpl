namespace SmContent;

/// <summary>
/// The look of a frag grenade's blast that is not in the effect files (grenade-effects, owner 2026-11-17: "same visual appearance ... explosion sound and effects"; protocol 83). Engine-free; tested
/// (<c>GrenadeFxTests</c>).
/// <para>
/// Camera effect: the frag blueprints' (<c>pp_grenade_multiplayer</c>, <c>_upgraded</c>, <c>_chaos</c>, <c>_chaos_upgraded</c>; the same four blocks) <c>camera_effect</c> command, **original data**:
/// duration 0.07 s, ease out 0.5, blur power 0.5, attenuation from 5 m to 10 m, a shake of 0.05 horizontal and 0.1 vertical at 12 Hz (pitch, yaw and roll 0). The owner asked for the game's
/// shake in place of ours (card G4, "Game's"). What the file does not say (**ours / estimate**): the shake amplitudes are metres of camera offset, ease out is a fraction of the duration, the
/// attenuation is linear, and the blur is not drawn.
/// </para>
/// <para>
/// Smoke: the owner's no-smoke rule (2026-10-29) stands for every effect except the frag blasts, which draw the data's smoke and dust again (card G1, "Smoke on frags only"; the reference clips show it).
/// </para>
/// </summary>
public static class GrenadeFx
{
    /// <summary>Seconds the camera effect lasts (original data: <c>duration</c>).</summary>
    public const float Duration = 0.07f;
    /// <summary>Share of the duration over which the shake fades out at its end (original data: <c>ease_out</c> 0.5; read as a fraction: ours / estimate).</summary>
    public const float EaseOut = 0.5f;
    /// <summary>Shake amplitudes (original data: horizontal 0.05, vertical 0.1; read as metres of camera offset: ours / estimate).</summary>
    public const float Horizontal = 0.05f, Vertical = 0.1f;
    /// <summary>Shake frequency in Hz (original data).</summary>
    public const float Frequency = 12f;
    /// <summary>Full strength up to this distance in metres, none from <see cref="AttenuationEnd"/> (original data: attenuation_start_distance 5, attenuation_end_distance 10; linear between: ours / estimate).</summary>
    public const float AttenuationStart = 5f, AttenuationEnd = 10f;

    /// <summary>The share of the shake at <paramref name="distance"/> metres from the blast: 1 within <see cref="AttenuationStart"/>, 0 from <see cref="AttenuationEnd"/>, linear between.</summary>
    public static float Strength(float distance) =>
        !(distance > AttenuationStart) ? 1f : distance >= AttenuationEnd ? 0f : (AttenuationEnd - distance) / (AttenuationEnd - AttenuationStart);

    /// <summary>The camera effect's blur power (original data: <c>blur_power</c> 0.5; its unit is not stated).</summary>
    public const float BlurPower = 0.5f;
    /// <summary>The widest blur radius in pixels at a 720-pixel-high screen for a blur power of 1 (ours / estimate: the data gives no unit; 0.5 draws a 6 px blur, scaled with the screen height).</summary>
    public const float BlurPixels720 = 12f;

    /// <summary>The share of the effect still running <paramref name="age"/> seconds after the blast: 1 until the ease out begins, then down to 0 at <see cref="Duration"/>; 0 outside it.</summary>
    public static float Envelope(float age)
    {
        if (age < 0f || age >= Duration) return 0f;
        float fadeFrom = Duration * (1f - EaseOut);
        return age <= fadeFrom ? 1f : (Duration - age) / (Duration - fadeFrom);
    }

    /// <summary>The blur radius in pixels on a screen <paramref name="screenHeight"/> pixels high, <paramref name="age"/> seconds after a blast at <paramref name="strength"/> (see <see cref="Strength"/>).</summary>
    public static float BlurRadius(float age, float strength, float screenHeight) =>
        BlurPower * BlurPixels720 * (screenHeight / 720f) * strength * Envelope(age);

    /// <summary>The camera offset (right, up) in metres <paramref name="age"/> seconds after the blast at the given <paramref name="strength"/>; zero once <see cref="Duration"/> has passed.</summary>
    public static (float Right, float Up) Offset(float age, float strength)
    {
        if (age < 0f || age >= Duration || strength <= 0f) return (0f, 0f);
        float fadeFrom = Duration * (1f - EaseOut);
        float envelope = age <= fadeFrom ? 1f : (Duration - age) / (Duration - fadeFrom);
        float wave = MathF.Sin(2f * MathF.PI * Frequency * age) * envelope * strength;
        return (Horizontal * wave, Vertical * wave);
    }

    /// <summary>The share of the frag blast's smoke and dust sprites that is drawn (ours / estimate: the data's full cloud is far thicker than the reference clips' thin grey column; a first guess to check against them).</summary>
    public const float SmokeShare = 0.3f;

    /// <summary>The blast effects that draw their smoke and dust although the no-smoke rule is on: the frag grenades' (loyalist and Chaos); not the krak grenade's or anyone else's.</summary>
    public static bool KeepsSmoke(string effect) =>
        effect.Equals("frag_grenade_explosion", StringComparison.OrdinalIgnoreCase) || effect.Equals("chaos_frag_grenade_explosion", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a thrown item's wargear name is a frag grenade (<c>sm_mp_eq_frag_grenade</c>, <c>csm_mp_eq_frag_grenade</c>).</summary>
    public static bool IsFrag(string wargear) => wargear.Contains("frag_grenade", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The orange in-flight grenade marker (grenade-effects, owner 2026-11-17: "Yes, match the video"; spec "Grenade in-flight marker"). **Original art**: the canister (Decorator.gfx sprite 29, a 30-frame
/// glow pulse) and the chevron (sprite 23, 15 frames); everything else is measured from the four reference clips (**ours / estimate**): it shows for the thrower's own frag grenade (and, since the owner's "also enemy grenades near me", an enemy's within its blast radius + 2 m of the player; a teammate's shows none) from the
/// release until it first lands, on a ring round the screen centre at the grenade's direction as seen from the camera (the release at the right hand: 0 degrees; the throw ahead: 90 degrees), with
/// a thin arc outside the canister and the chevron beyond. Sizes are stage pixels of the 1280 x 720 stage. Whether other players' grenades show it is not in the clips (only own throws were filmed).
/// </summary>
public static class GrenadeRules
{
    /// <summary>The ring the canister sits on, in stage pixels from the centre (the clips: 0.19 of the screen height).</summary>
    public const float RingRadius = 138f;
    /// <summary>The canister's scale over its 16 x 32 art (the clips: about 5 % of the screen height tall).</summary>
    public const float IconScale = 1.9f;
    /// <summary>The arc's distance outside the canister, its half angle in radians (about 25 degrees) and its width in stage pixels.</summary>
    public const float ArcOffset = 26f, ArcHalfAngle = 0.43f, ArcWidth = 3.5f;
    /// <summary>The chevron's distance outside the canister and its scale.</summary>
    public const float CaretOffset = 60f, CaretScale = 1.0f;
    /// <summary>Seconds the marker keeps fading after the grenade lands (the clips: gone within a frame or two).</summary>
    public const float LandedFade = 0.1f;
    /// <summary>An enemy's grenade shows the marker while it is within its blast radius plus this many metres of the player (owner 2026-11-17: "enemy grenades near me"; the margin ours / estimate).</summary>
    public const float NearMargin = 2f;
    /// <summary>The thrower of a grenade is inferred as the player nearest to it within this many metres when it first shows, who was in a throw within <see cref="ThrowerWindow"/> seconds (ours / estimate: the snapshot names no owner).</summary>
    public const float ThrowerReach = 4f, ThrowerWindow = 1.2f;

    /// <summary>Whether a grenade <paramref name="distance"/> metres from the player, with a blast of <paramref name="radius"/> metres, is near enough to show its marker.</summary>
    public static bool Near(float distance, float radius) => radius > 0f && distance <= radius + NearMargin;

    /// <summary>A marker that has not landed after this many seconds is dropped (a grenade lost in flight).</summary>
    public const float MaxAge = 1.5f;

    /// <summary>The direction on the screen (radians, 0 right, counter-clockwise up) of a point <paramref name="right"/> metres to the camera's right and <paramref name="forward"/> metres ahead of the player.</summary>
    public static float Angle(float right, float forward) => MathF.Atan2(forward, right);

    /// <summary>The share of the arc still drawn <paramref name="age"/> seconds after the release: all of it, then fading out first (the clips show the arc gone while the canister is still there).</summary>
    public static float ArcFadeShare(float age) => Math.Clamp(1f - (age - 0.18f) / 0.15f, 0f, 1f);

    /// <summary>The marker's fade: 1 in flight, down to 0 over <see cref="LandedFade"/> after the landing; 0 past <see cref="MaxAge"/>.</summary>
    public static float Fade(float age, float? sinceLanded) =>
        age > MaxAge ? 0f : sinceLanded is { } l ? Math.Clamp(1f - l / LandedFade, 0f, 1f) : 1f;
}

/// <summary>Which icon a nearby grenade shows (grenade-reliability-1214): none (seen: its glow does the work), at its screen place (hidden by cover), or at the screen edge (off screen or behind).</summary>
public enum GrenadeIconMode { None, AtPoint, Edge }

/// <summary>Whose grenade it is by its wargear (grenade-reliability-1214): the glow colour's side.</summary>
public enum GrenadeSide { Marine, Chaos, Ork }

/// <summary>
/// grenade-reliability-1214 (owner 2026-12-14: "the colored glow always needs to show. red for loyalist, purple for chaos grenades"; the approved brief adds green for Ork stikkbombs): the
/// rules of the grenades' reliable glow, loop and icon placement. Engine-free; tested (<c>GrenadeReliabilityTests</c>). Every value is **ours** (spec "Grenade reliability").
/// <para>
/// The side comes from the thrown item's own wargear (<c>csm_</c> Chaos, the Ork Boy's <c>stikkbomb</c>, every other one loyalist), so no thrower inference is needed: the snapshot's projectile
/// record names the item, and each side throws its own files.
/// </para>
/// </summary>
public static class GrenadeReliability
{
    /// <summary>Whether a thrown item is a grenade (a frag or blind grenade of either side, the Ork stikkbomb): the items that get the glow and the kept loop. Not the melta bomb or Musou's charges.</summary>
    public static bool IsGrenade(string wargear) =>
        wargear.Contains("grenade", StringComparison.OrdinalIgnoreCase) || wargear.Contains("stikkbomb", StringComparison.OrdinalIgnoreCase);

    /// <summary>The side a thrown item belongs to by its wargear name.</summary>
    public static GrenadeSide SideOf(string wargear) =>
        wargear.Contains("stikk", StringComparison.OrdinalIgnoreCase) || wargear.StartsWith("ork", StringComparison.OrdinalIgnoreCase) || wargear.StartsWith("or_", StringComparison.OrdinalIgnoreCase) ? GrenadeSide.Ork
        : wargear.StartsWith("csm_", StringComparison.OrdinalIgnoreCase) || wargear.Contains("chaos", StringComparison.OrdinalIgnoreCase) ? GrenadeSide.Chaos
        : GrenadeSide.Marine;

    /// <summary>The glow colours (linear 0..1 RGB; ours, tunable): loyalist red, Chaos purple, Ork green.</summary>
    public static readonly (float R, float G, float B) MarineGlow = (1.0f, 0.16f, 0.08f), ChaosGlow = (0.72f, 0.22f, 1.0f), OrkGlow = (0.35f, 1.0f, 0.18f);

    /// <summary>The glow colour of a side.</summary>
    public static (float R, float G, float B) GlowColour(GrenadeSide side) => side switch
    {
        GrenadeSide.Chaos => ChaosGlow,
        GrenadeSide.Ork => OrkGlow,
        _ => MarineGlow,
    };

    /// <summary>The glow sprite's size in metres (a camera-facing additive dot round the grenade; ours).</summary>
    public const float GlowSize = 0.5f;
    /// <summary>The glow light's reach in metres and its energy (Godot light energy; ours). A plain light of its own, outside the effect player's cap and light pool.</summary>
    public const float GlowLightRange = 2.0f, GlowLightEnergy = 1.2f;
    /// <summary>Seconds between tries of a grenade's data trail the effect cap refused (ours).</summary>
    public const float TrailRetrySeconds = 0.25f;

    // ---- the icon (item 3; owner's design of 2026-12-14 after the mockups) ----

    /// <summary>The icon shows for a grenade within its blast radius plus this many metres of the player (brief item 3: "blast radius + 5 m"; ours).</summary>
    public const float IconMargin = 5f;

    /// <summary>Whether a grenade <paramref name="distance"/> metres from the player with a blast of <paramref name="radius"/> metres shows the icon.</summary>
    public static bool IconNear(float distance, float radius) => radius > 0f && distance <= radius + IconMargin;

    /// <summary>The icon's scale over its 16 x 32 art: half of the old marker's <see cref="GrenadeRules.IconScale"/> (owner 2026-12-14: "half size"; about 26 x 56 px at 1080p), times the HUD scale.</summary>
    public const float IconScale = GrenadeRules.IconScale * 0.5f;

    /// <summary>
    /// The box the icon's centre is kept in, as fractions of the screen (the designer's measure at 1920 x 1080: x 60 to 1860, y 200 to 790), clear of the objective bar at the top, the clock and
    /// vitals at the bottom left and the weapon panel at the bottom right (ours).
    /// </summary>
    public const float BoxLeft = 60f / 1920f, BoxRight = 1860f / 1920f, BoxTop = 200f / 1080f, BoxBottom = 790f / 1080f;

    /// <summary>
    /// The icon box at a HUD scale (Options, 0.75 to 1.25; review R7): the panels grow from the screen's edges with the HUD scale, so the box's inset from each edge grows with it (at 1: the measured
    /// box; at 1.25 the bottom moves up from 790 to 717.5 px at 1080p, at 0.75 down to 862.5 px). The scale is clamped to 0.5 .. 1.5.
    /// </summary>
    public static (float Left, float Right, float Top, float Bottom) Box(float hudScale = 1f)
    {
        float k = Math.Clamp(float.IsFinite(hudScale) ? hudScale : 1f, 0.5f, 1.5f);
        return (BoxLeft * k, 1f - (1f - BoxRight) * k, BoxTop * k, 1f - (1f - BoxBottom) * k);
    }

    /// <summary>
    /// Which icon a grenade near the player shows (owner 2026-12-14: "only show the icon if the grenade is off screen - let the glow do the visual notification work if on screen"; "Yes, icon when
    /// hidden"): none when not near or seen (its glow does the work); at its screen place when on screen but hidden from the camera by cover; at the screen edge when off screen or behind.
    /// </summary>
    public static GrenadeIconMode IconMode(bool near, bool behind, bool onScreen, bool occluded) =>
        !near ? GrenadeIconMode.None
        : behind || !onScreen ? GrenadeIconMode.Edge
        : occluded ? GrenadeIconMode.AtPoint
        : GrenadeIconMode.None;

    /// <summary>A point (screen fractions) kept inside the icon box.</summary>
    public static (float X, float Y) ClampToBox(float x, float y, float hudScale = 1f)
    {
        var (l, r, t, b) = Box(hudScale);
        return (Math.Clamp(x, l, r), Math.Clamp(y, t, b));
    }

    /// <summary>
    /// The edge icon's centre (screen fractions): from the screen centre along (<paramref name="dx"/>, <paramref name="dy"/>) (y down) to the icon box's border. A grenade behind the camera passes its
    /// flat camera-relative direction (right, minus ahead), so straight behind lands at the bottom centre; no direction at all: the bottom centre too.
    /// </summary>
    public static (float X, float Y) EdgeAnchor(float dx, float dy, float hudScale = 1f)
    {
        var (l, r, top, b) = Box(hudScale);
        if (!float.IsFinite(dx) || !float.IsFinite(dy) || (MathF.Abs(dx) < 1e-6f && MathF.Abs(dy) < 1e-6f)) return (0.5f, b);
        float t = float.PositiveInfinity;
        if (dx > 1e-6f) t = MathF.Min(t, (r - 0.5f) / dx);
        if (dx < -1e-6f) t = MathF.Min(t, (0.5f - l) / -dx);
        if (dy > 1e-6f) t = MathF.Min(t, (b - 0.5f) / dy);
        if (dy < -1e-6f) t = MathF.Min(t, (0.5f - top) / -dy);
        return ClampToBox(0.5f + dx * t, 0.5f + dy * t, hudScale);
    }

    /// <summary>Seconds a changed "hidden by cover" reading must hold before the icon follows it (review R10: no flicker at a cover edge; ours).</summary>
    public const double HiddenHold = 0.15;

    /// <summary>
    /// The hidden state after this frame's raw reading (<paramref name="raw"/>): it changes only once the new reading has held <see cref="HiddenHold"/> seconds without a break.
    /// <paramref name="changeSince"/> keeps when the differing reading began (null: none). Engine-free; tested.
    /// </summary>
    public static bool HoldHidden(bool shown, bool raw, ref double? changeSince, double now)
    {
        if (raw == shown) { changeSince = null; return shown; }
        changeSince ??= now;
        if (now - changeSince.Value >= HiddenHold) { changeSince = null; return raw; }
        return shown;
    }

    /// <summary>The icon's fade after its grenade's record is gone (blast): 1 down to 0 over <see cref="GrenadeRules.LandedFade"/> seconds, as the old marker's.</summary>
    public static float GoneFade(float sinceGone) => Math.Clamp(1f - sinceGone / GrenadeRules.LandedFade, 0f, 1f);
}
