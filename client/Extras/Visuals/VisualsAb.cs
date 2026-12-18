using System;
using Godot;

namespace SmClient.Extras.Visuals;

/// <summary>
/// visuals-overhaul-1213: V4-V6 and V8 (anisotropy, debanding, the roughness limiter, bicubic glow) follow the style on the game's viewport. They are
/// renderer-wide and the front end may have applied them before the content profile was known, so a map load under today's look puts them back.
/// </summary>
public static class VisualsViewport
{
    static bool _applied;

    /// <summary>Test aid <c>--visuals-scale3d &lt;f&gt;</c> (0.25 to 2): the 3D render scale, re-applied after every <see cref="Follow"/> (a1c, review S1).</summary>
    public static readonly float? Scale3D = Array.IndexOf(OS.GetCmdlineUserArgs(), "--visuals-scale3d") is var i and >= 0 && i + 1 < OS.GetCmdlineUserArgs().Length
        && float.TryParse(OS.GetCmdlineUserArgs()[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var f) && f is > 0.25f and <= 2f ? f : null;

    /// <summary>Puts the <c>--visuals-scale3d</c> scale on the viewport (nothing without the flag); true when it set one.</summary>
    public static bool HoldScale(Viewport viewport)
    {
        if (Scale3D is not { } sc) return false;
        viewport.Scaling3DMode = Viewport.Scaling3DModeEnum.Bilinear;
        viewport.Scaling3DScale = sc;
        return true;
    }

    public static void Follow(Viewport viewport, bool on)
    {
        FollowInner(viewport, on);
        HoldScale(viewport);   // a1c S1: RenderQuality.Apply (the off arm) put the render scale back, so the A/B ran at window size; the test aid's scale holds in both arms
    }

    static void FollowInner(Viewport viewport, bool on)
    {
        if (on)
        {
            if (VisualOverhaul.ApplyViewport(viewport) is { } note && !_applied) GD.Print(note);
            _applied = true;
            return;
        }
        if (!_applied && !viewport.UseDebanding) return;   // never applied (V5's debanding is the mark of the front end's call)
        _applied = false;
        viewport.AnisotropicFilteringLevel = (Viewport.AnisotropicFiltering)(int)ProjectSettings.GetSetting("rendering/textures/default_filters/anisotropic_filtering_level", 2);
        viewport.UseDebanding = (bool)ProjectSettings.GetSetting("rendering/anti_aliasing/quality/use_debanding", false);
        RenderingServer.EnvironmentGlowSetUseBicubicUpscale((int)ProjectSettings.GetSetting("rendering/environment/glow/upscale_mode", 1) == 1);
        RenderQuality.Apply(viewport);   // the roughness limiter at the anti-aliasing's own values
    }
}

/// <summary>
/// Test aid <c>--perf-ab visuals|haze</c> (with <c>--perf-probe</c>; visuals-overhaul-1213): the probe switches the enhanced look (or the haze alone) on
/// and off every 5 s window, so both states meet the same scene. "Off" is today's look for every setting that costs GPU time: the environment's SSAO,
/// SSIL, sky shader (V7), fog and smog values, the sun's cascades (V3), the camera's eye adaptation (V1), the froxel grid (V9), the viewport's V4-V6/V8,
/// the haze, grain, vignette and rim light; its colour-grade values follow too. The map's region blender keeps updating the "on" environment only (the
/// region colours of the "off" one stay at the map load's). The run starts in the off state (the probe's first window is labelled off).
/// </summary>
public static class VisualsAb
{
    /// <summary>The state the probe asked for last (false until it switches).</summary>
    public static bool Wanted { get; private set; }

    static Action<bool>? _set;

    public static void Drop() { _set = null; _scaleNoted.Clear(); }

    static readonly System.Collections.Generic.HashSet<bool> _scaleNoted = new();

    /// <summary>The probe's switch (<c>PerfProbe.ExtrasPerfAb</c>).</summary>
    public static void Set(bool on)
    {
        Wanted = on;
        _set?.Invoke(on);
    }

    static float V(string key, float classic, float t7) => MapLightingView.V(key, classic, t7);
    static float O(string key, float value) => MapLightingView.V(key, value, value);

    readonly record struct Values(float SsaoR, float SsaoP, float SsaoD, float SsaoL, float SsaoC, float SsilR, float SsilI, float FogSky, float VfSky, float VfHaze,
                                  float VfAniso, float TmExp, float Con, float Sat, float Glow, float FogBegin, float S1, float S2, float S3, float Blur, float VfSun)
    {
        public static Values Read() => new(O("ssao.radius", 1.4f), O("ssao.power", 1.6f), O("ssao.detail", 0.6f), O("ssao.light", 0.15f), O("ssao.channel", 0.3f),
            O("ssil.radius", 6f), O("ssil.int", 2f), V("fog.sky", 0.5f, 0.35f), O("vf.sky", 0.1f), O("vf.haze", 1f), O("vf.aniso", 0.45f), V("tm.exp", 1.15f, 1.25f),
            V("adj.con", 1f, 1.08f), V("adj.sat", 1f, 1f), V("glow.int", 0f, 0.6f), O("fog.begin", 0f), O("sh.s1", 0.05f), O("sh.s2", 0.15f), O("sh.s3", 0.4f),
            O("sh.blur", 1.2f), O("vf.sun", 1.0f));
    }

    public static void Build(string key, VisualsRig rig, Camera3D camera, Godot.Environment? environment, DirectionalLight3D? sun, Viewport viewport)
    {
        if (key == "haze")
        {
            _set = on => { if (rig.Haze is { } h && GodotObject.IsInstanceValid(h)) h.Visible = on; };
            _set(Wanted);
            GD.Print("perf ab visuals: haze (the far haze quad alone)");
            return;
        }
        var enhanced = Values.Read();
        VisualsState.Suppressed = true;
        MapLightingView.RefreshOverrides();
        var today = Values.Read();
        VisualsState.Suppressed = false;
        MapLightingView.RefreshOverrides();

        var envOn = camera.Environment;
        var source = camera.Environment ?? environment;
        Godot.Environment? envOff = null;
        if (source is not null)
        {
            envOff = (Godot.Environment)source.Duplicate(true);
            envOff.SsaoRadius = today.SsaoR; envOff.SsaoPower = today.SsaoP; envOff.SsaoDetail = today.SsaoD; envOff.SsaoLightAffect = today.SsaoL; envOff.SsaoAOChannelAffect = today.SsaoC;
            if (envOff.SsilEnabled) { envOff.SsilRadius = today.SsilR; envOff.SsilIntensity = today.SsilI; }
            if (envOff.FogEnabled) { envOff.FogSkyAffect = today.FogSky; envOff.FogDepthBegin = today.FogBegin; }
            if (envOff.VolumetricFogEnabled)
            {
                envOff.VolumetricFogSkyAffect = today.VfSky;
                envOff.VolumetricFogAnisotropy = today.VfAniso;
                if (enhanced.VfHaze > 1e-4f) envOff.VolumetricFogDensity = source.VolumetricFogDensity * today.VfHaze / enhanced.VfHaze;
            }
            envOff.TonemapExposure = today.TmExp;
            if (envOff.AdjustmentEnabled) { envOff.AdjustmentContrast = today.Con; envOff.AdjustmentSaturation = today.Sat; }
            if (enhanced.Glow > 1e-4f) envOff.GlowIntensity = source.GlowIntensity * today.Glow / enhanced.Glow;
            if (envOff.Sky?.SkyMaterial is ShaderMaterial sky && sky.Shader is { } shader && shader.Code.Contains("vo_smog", StringComparison.Ordinal))
                sky.Shader = new Shader { Code = MapLightingView.VisualsBaseSkyCode };
        }
        var attrsOn = camera.Attributes;
        (float S1, float S2, float S3, float Blur, float Fog)? sunOn = sun is null ? null
            : (sun.DirectionalShadowSplit1, sun.DirectionalShadowSplit2, sun.DirectionalShadowSplit3, sun.ShadowBlur, sun.LightVolumetricFogEnergy);
        bool froxels = source?.VolumetricFogEnabled == true && !SafeMode.Compatibility;
        bool high = MapLightingView.Preset == MapLightingView.LightingPreset.High;
        bool finer = VisualOverhaul.PartOn(VisualOverhaul.Part.FinerSmog) && MapLightingView.Preset == MapLightingView.LightingPreset.Medium;
        bool clarity = VisualOverhaul.PartOn(VisualOverhaul.Part.Clarity);
        _set = on =>
        {
            if (!GodotObject.IsInstanceValid(camera)) return;
            camera.Environment = on ? envOn : envOff;
            camera.Attributes = on ? attrsOn : null;
            if (sun is not null && GodotObject.IsInstanceValid(sun) && sunOn is { } so)
            {
                sun.DirectionalShadowSplit1 = on ? so.S1 : today.S1; sun.DirectionalShadowSplit2 = on ? so.S2 : today.S2; sun.DirectionalShadowSplit3 = on ? so.S3 : today.S3;
                sun.ShadowBlur = on ? so.Blur : today.Blur; sun.LightVolumetricFogEnergy = on ? so.Fog : today.VfSun;
            }
            if (froxels)
            {
                if (on && finer) RenderingServer.EnvironmentSetVolumetricFogVolumeSize((int)O("vf.grid", 128f), (int)O("vf.depth", 80f));
                else RenderingServer.EnvironmentSetVolumetricFogVolumeSize(high ? 160 : 96, high ? 96 : 64);
            }
            VisualsViewport.Follow(viewport, on && clarity);
            if (GodotObject.IsInstanceValid(rig)) rig.SetOn(on);
            if (!_scaleNoted.Contains(on)) { _scaleNoted.Add(on); GD.Print($"perf ab visuals {(on ? "on" : "off")}: 3D scale {viewport.Scaling3DScale:0.####} ({viewport.Scaling3DMode}) on a {viewport.GetVisibleRect().Size.X:0}x{viewport.GetVisibleRect().Size.Y:0} window"); }
        };
        _set(Wanted);
        GD.Print($"perf ab visuals: the enhanced look against today's (SSAO {enhanced.SsaoR:0.##}/{today.SsaoR:0.##} m, SSIL {enhanced.SsilR:0.##}/{today.SsilR:0.##} m, eye adaptation {(attrsOn is not null ? "on" : "none")}, "
                 + $"froxels {(finer ? "128x80" : "preset")}, clarity {(clarity ? "on" : "off")}, haze {(rig.Haze is not null ? "on" : "none")}, grain/vignette {(rig.Post is not null ? "on" : "none")}, rim {(rig.Rim is not null ? "on" : "none")})");
    }
}
