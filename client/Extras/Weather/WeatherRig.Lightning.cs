using System;
using Godot;
using SmSim.Extras.Weather;

namespace SmClient.Extras.Weather;

/// <summary>
/// The Thunderstorm's lightning light (weather-ground-1213, the owner 2026-12-13: "it should be more like a bright white light is added directly above the map for a split second while the lightning is active"; client only,
/// presentation only, **ours**, every number an estimate to tune by eye): for each strike a white directional light shining straight down over the whole map (<see cref="UpdateBolt"/>) for the strike's split-second pulse
/// (<see cref="WeatherPlan.FullFlash"/>, <see cref="WeatherPlan.ReducedFlash"/>), with the sky glow brightening and whitening with it (<see cref="UpdateFx"/>). It casts shadows where the renderer can afford them, so a roof keeps the
/// room under it dark. The full setting is brighter (<see cref="BoltFullEnergy"/>; it also lifts the grade's exposure, as before); the reduced setting (the default) is softer (<see cref="BoltReducedEnergy"/>, a slower edge, no exposure
/// lift). Between strikes the light is hidden (no cost). The strikes are the shared clock's, so every client sees the same storm.
/// </summary>
public sealed partial class WeatherRig
{
    /// <summary>The light's energy at the pulse's peak with the full and the reduced setting, its colour, and its tilt from straight down (degrees).</summary>
    public const float BoltFullEnergy = 2.4f, BoltReducedEnergy = 0.9f, BoltTiltDeg = 12f;
    /// <summary>
    /// The light's energy share in the Compatibility renderer (lead 57 for the owner, 2026-12-13: the full flash read overexposed there, its lighting has no tonemapped headroom like Forward+'s; tuned by eye on the stills
    /// stage): full 2.4 x 0.4 = 0.96, reduced 0.9 x 0.4 = 0.36.
    /// </summary>
    public const float BoltCompatScale = 0.4f;
    static readonly bool Compat = RenderingServer.GetCurrentRenderingMethod() == "gl_compatibility";
    /// <summary>The sky flash's scale in the Compatibility renderer, and in this renderer (recheck N-g: its own constant).</summary>
    public const float SkyCompatScale = 0.7f;
    public static float SkyRendererScale => Compat ? SkyCompatScale : 1f;
    /// <summary>The light's energy scale in this renderer (1, or <see cref="BoltCompatScale"/>; the selftest).</summary>
    public static float BoltRendererScale => Compat ? BoltCompatScale : 1f;

    /// <summary>How far from the camera (m) the light's shadows reach (a roof beyond keeps no shadow from it; the flash is a split second).</summary>
    public const float BoltShadowM = 80f;
    /// <summary>The sky glow's alpha at the reduced setting's flash peak (the full one reaches <see cref="WeatherPlan.FullGlowMaxAlpha"/>).</summary>
    public const float ReducedSkyFlashAlpha = 0.12f;
    static readonly Color BoltColour = new(0.88f, 0.93f, 1f);

    DirectionalLight3D? _bolt;

    /// <summary>The lightning light is on now, and its energy (the selftest, the flash log).</summary>
    public bool BoltLit => _bolt is { Visible: true };
    public float BoltEnergy => _bolt is { Visible: true } b ? b.LightEnergy : 0f;

    /// <summary>Whether this renderer and preset cast the light's shadows (not in safe mode or with the lighting preset Off or Low).</summary>
    static bool BoltShadows => !SafeMode.Active && MapLightingView.Preset is not (MapLightingView.LightingPreset.Off or MapLightingView.LightingPreset.Low);

    void UpdateBolt(float flash)
    {
        float energy = Math.Clamp(flash, 0f, 1f) * (FullFlash ? BoltFullEnergy : BoltReducedEnergy) * (Compat ? BoltCompatScale : 1f);
        if (!BoltShadows || Compat) energy *= 1f - Shelter;   // review S3: with no shadow the light would light rooms through their roofs: under cover it is scaled down by the cover level (a room seen from outside still flashes)
        if (energy > 0.01f && _bolt is null)
        {
            _bolt = new DirectionalLight3D
            {
                Name = "LightningLight",
                LightColor = BoltColour,
                LightEnergy = 0f,
                ShadowEnabled = BoltShadows,
                DirectionalShadowMode = DirectionalLight3D.ShadowMode.Orthogonal,   // one split: the least of the shared directional shadow atlas (the map's sun keeps the most of it during the split second)
                DirectionalShadowMaxDistance = BoltShadowM,
                SkyMode = DirectionalLight3D.SkyModeEnum.LightOnly,   // lights the world; the sky's brightening is the glow's (no sun disc overhead)
                RotationDegrees = new Vector3(-90f + BoltTiltDeg, 30f, 0f),   // straight down from over the map, a little tilted so walls catch some of it
                Visible = false,
            };
            AddChild(_bolt);
        }
        if (_bolt is null) return;
        if (energy > 0.01f && !_bolt.Visible) _bolt.ShadowEnabled = BoltShadows && !Compat;   // recheck N-d: the preset may have changed since the light was made
        _bolt.Visible = energy > 0.01f;
        if (_bolt.Visible) _bolt.LightEnergy = energy;
    }
}
