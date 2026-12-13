using System;
using Godot;

namespace SmClient.Extras.Weather;

/// <summary>
/// Weather to the real ground (weather-ground-1213; client only, presentation only, **ours**): the material of the weather's ground layers (the rain's splashes and mist, Low Fog's cards, the Ash Squall's dust), CPU particles laid
/// out round the player as before. It draws what their old <see cref="StandardMaterial3D"/> drew (an unshaded, alpha-blended particle billboard: the albedo colour times the texture times the particle's colour ramp, the
/// install's sprite sheet as particle frames, a pixel distance fade, a proximity fade on the depth texture outside the Compatibility renderer) and moves each particle up or down by its own column's canopy
/// (<see cref="WeatherCanopyTexture"/>) less the height the emitter was laid out on (<c>ground_ref</c>), so each splash, puff, card or sheet lies on the ground of the column it is in: the street below a ledge, the ledge, a roof.
/// A large card (mist, fog, dust: <c>step_m</c> over 0) stands on the levelness-weighted mean canopy of thirteen samples round it (out to <c>step_m</c>: small steps are smoothed, a wall top never lifts it), and fades by
/// a close ring of samples, so it is invisible exactly where its height changes at a ledge or wall line and fades in over the last third of <c>step_m</c> (recheck 3). Splashes stand on their own column. With no canopy it draws
/// exactly where the emitter put it (the old behaviour).
/// </summary>
public static class WeatherGroundMaterial
{
    static readonly StringName PTint = "tint", PTex = "albedo_tex", PH = "h_frames", PV = "v_frames", PFadeMin = "fade_min", PFadeMax = "fade_max", PProx = "prox";
    static readonly StringName PCanopyTex = "canopy_tex", PCanopyOrigin = "canopy_origin", PCanopySpan = "canopy_span", PCanopyOn = "canopy_on", PGroundRef = "ground_ref", PStep = "step_m";
    static Shader? _plain, _prox, _plainNoFog, _proxNoFog;

    /// <summary>A new material: <paramref name="proximity"/> reads the depth texture (never in the Compatibility renderer), <paramref name="fogDisabled"/> draws over the scene's fog (the squall's dust).</summary>
    public static ShaderMaterial Make(Color tint, Texture2D texture, bool proximity, bool fogDisabled, float fadeMin = 0f, float fadeMax = 0f, float proximityM = 0f, float stepM = 0f)
    {
        var m = new ShaderMaterial { Shader = ShaderFor(proximity, fogDisabled) };
        m.SetShaderParameter(PTint, tint);
        m.SetShaderParameter(PTex, texture);
        m.SetShaderParameter(PH, 1); m.SetShaderParameter(PV, 1);
        m.SetShaderParameter(PFadeMin, fadeMin); m.SetShaderParameter(PFadeMax, fadeMax);
        m.SetShaderParameter(PProx, proximityM);
        m.SetShaderParameter(PStep, stepM);
        m.SetShaderParameter(PCanopyOn, 0f);
        return m;
    }

    public static Color Tint(ShaderMaterial m) => m.GetShaderParameter(PTint).AsColor();
    public static void SetTint(ShaderMaterial m, Color c) => m.SetShaderParameter(PTint, c);
    public static void SetTexture(ShaderMaterial m, Texture2D t, int hFrames, int vFrames)
    {
        m.SetShaderParameter(PTex, t);
        m.SetShaderParameter(PH, Math.Max(1, hFrames)); m.SetShaderParameter(PV, Math.Max(1, vFrames));
    }
    public static void SetProximity(ShaderMaterial m, float metres) => m.SetShaderParameter(PProx, metres);
    public static float Proximity(ShaderMaterial m) => m.GetShaderParameter(PProx).AsSingle();
    public static (float Min, float Max) DistanceFade(ShaderMaterial m) => (m.GetShaderParameter(PFadeMin).AsSingle(), m.GetShaderParameter(PFadeMax).AsSingle());
    public static Texture2D? Texture(ShaderMaterial m) => m.GetShaderParameter(PTex).As<Texture2D>();

    /// <summary>Binds the canopy (or none) and the emitter's layout height (Godot y) this frame.</summary>
    public static void SetCanopy(ShaderMaterial m, WeatherCanopyTexture? canopy, float groundRef)
    {
        bool on = canopy is { Ready: true };
        m.SetShaderParameter(PCanopyOn, on ? 1f : 0f);
        if (!on) return;
        m.SetShaderParameter(PCanopyTex, canopy!.Texture);
        m.SetShaderParameter(PCanopyOrigin, canopy.Origin);
        m.SetShaderParameter(PCanopySpan, canopy.Span);
        m.SetShaderParameter(PGroundRef, groundRef);
    }

    /// <summary>Whether the canopy acts on this material now (the selftest).</summary>
    public static bool CanopyOn(ShaderMaterial m) => m.GetShaderParameter(PCanopyOn).AsSingle() > 0.5f;

    /// <summary>The source the shader compiles (the selftest checks it compiles in this renderer).</summary>
    public static string Code(bool proximity, bool fogDisabled) => ShaderFor(proximity, fogDisabled).Code;

    static Shader ShaderFor(bool proximity, bool fogDisabled) => (proximity, fogDisabled) switch
    {
        (false, false) => _plain ??= new Shader { Code = Source(false, false) },
        (true, false) => _prox ??= new Shader { Code = Source(true, false) },
        (false, true) => _plainNoFog ??= new Shader { Code = Source(false, true) },
        _ => _proxNoFog ??= new Shader { Code = Source(true, true) },
    };

    const string ProxFade = "if (prox > 0.0) { float dz = textureLod(depth_tex, SCREEN_UV, 0.0).r; vec4 wp = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, dz, 1.0); wp.xyz /= wp.w; a *= clamp(1.0 - smoothstep(wp.z + prox, wp.z, VERTEX.z), 0.0, 1.0); }";

    static string Source(bool proximity, bool fogDisabled) => $$"""
        shader_type spatial;
        render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled{{(fogDisabled ? ", fog_disabled" : "")}};
        uniform vec4 tint : source_color = vec4(1.0);
        uniform sampler2D albedo_tex : source_color, filter_linear_mipmap, repeat_enable;
        uniform int h_frames = 1;
        uniform int v_frames = 1;
        uniform float fade_min = 0.0;
        uniform float fade_max = 0.0;
        uniform float prox = 0.0;
        uniform sampler2D canopy_tex : filter_nearest, repeat_disable;
        uniform vec2 canopy_origin = vec2(0.0);
        uniform float canopy_span = 128.0;
        uniform float canopy_on = 0.0;
        uniform float ground_ref = 0.0;
        uniform float step_m = 0.0;
        {{(proximity ? "uniform sampler2D depth_tex : hint_depth_texture, filter_nearest, repeat_disable;" : "")}}
        varying float v_vis;
        float canopy_at(vec2 xz) {
            vec2 uv = (xz - canopy_origin) / canopy_span;
            if (canopy_on < 0.5 || uv.x < 0.0 || uv.y < 0.0 || uv.x >= 1.0 || uv.y >= 1.0) return -1e9;
            return textureLod(canopy_tex, uv, 0.0).r;
        }
        void vertex() {
            vec3 p = MODEL_MATRIX[3].xyz;
            float dy = 0.0;
            v_vis = 1.0;
            float h = canopy_at(p.xz);
            if (h > -1e8) {
                dy = h - ground_ref;
                if (step_m > 0.0) {
                    // recheck 1: twelve samples (three radii up to step_m, four directions) plus the centre. The card stands on their mean height, so crossing a ledge or a wall line it slides over the step in thirteen small steps
                    // instead of jumping; its alpha follows how level that ground is (each sample 1 when within 0.4 m of the centre's height, 0 from 2 m), cut hard: 0 at a share of 0.6 or less (a corner, a thin wall's top, a
                    // pillar), 0.3 at a straight edge (0.75), full only from 1. So near an edge a card is faint while it slides, and gone where the ground is broken.
                    // recheck 3: the card stands on the mean of its centre and twelve samples out to step_m (three radii, the second ring turned 45 degrees so an edge along an axis crosses fewer samples at once), each
                    // weighted by how level it is with the centre (1 within 0.4 m, 0 from 2 m): a kerb, a stair or a crate is smoothed, a wall's or building's top never lifts it (F1). Its alpha comes from a close ring
                    // (radii step_m / 9 to step_m / 3, four directions): all level -> full, three of twelve across a tall edge -> 0. So the card is invisible where its centre crosses a ledge or wall line (where its
                    // height changes at once), fades in over the last step_m / 3 to the edge, and keeps full alpha on stairs and in alleys wider than 2 x step_m / 3 (F2, F3).
                    float hsum = h, wsum = 1.0;
                    for (int k = 1; k <= 3; k++) {
                        float r = step_m * float(k) / 3.0;
                        for (int q = 0; q < 4; q++) {
                            vec2 o = q == 0 ? vec2(r, 0.0) : (q == 1 ? vec2(-r, 0.0) : (q == 2 ? vec2(0.0, r) : vec2(0.0, -r)));
                            if (k == 2) o = vec2(o.x - o.y, o.x + o.y) * 0.7071;
                            float nh = canopy_at(p.xz + o);
                            if (nh > -1e8) { float w = 1.0 - smoothstep(0.4, 2.0, abs(nh - h)); hsum += nh * w; wsum += w; }
                        }
                    }
                    dy = hsum / wsum - ground_ref;
                    float near_sum = 0.0;
                    for (int k = 1; k <= 3; k++) {
                        float r = step_m * float(k) / 9.0;
                        for (int q = 0; q < 4; q++) {
                            vec2 o = q == 0 ? vec2(r, 0.0) : (q == 1 ? vec2(-r, 0.0) : (q == 2 ? vec2(0.0, r) : vec2(0.0, -r)));
                            float nh = canopy_at(p.xz + o);
                            near_sum += nh > -1e8 ? 1.0 - smoothstep(0.4, 2.0, abs(nh - h)) : 1.0;
                        }
                    }
                    v_vis = smoothstep(0.75, 1.0, near_sum / 12.0);
                }
            } else if (canopy_on > 0.5) {
                v_vis = 0.0;   // review B1: with the canopy the emitter's layout height is fixed, so a particle in a column not known yet has no ground to stand on: hidden until its tile is built
            }
            mat4 mat_world = mat4(normalize(INV_VIEW_MATRIX[0]), normalize(INV_VIEW_MATRIX[1]), normalize(INV_VIEW_MATRIX[2]), vec4(p.x, p.y + dy, p.z, 1.0));
            mat_world = mat_world * mat4(vec4(cos(INSTANCE_CUSTOM.x), -sin(INSTANCE_CUSTOM.x), 0.0, 0.0), vec4(sin(INSTANCE_CUSTOM.x), cos(INSTANCE_CUSTOM.x), 0.0, 0.0), vec4(0.0, 0.0, 1.0, 0.0), vec4(0.0, 0.0, 0.0, 1.0));
            MODELVIEW_MATRIX = VIEW_MATRIX * mat_world;
            MODELVIEW_MATRIX = MODELVIEW_MATRIX * mat4(vec4(length(MODEL_MATRIX[0].xyz), 0.0, 0.0, 0.0), vec4(0.0, length(MODEL_MATRIX[1].xyz), 0.0, 0.0), vec4(0.0, 0.0, length(MODEL_MATRIX[2].xyz), 0.0), vec4(0.0, 0.0, 0.0, 1.0));
            MODELVIEW_NORMAL_MATRIX = mat3(MODELVIEW_MATRIX);
            float hf = float(h_frames);
            float vf = float(v_frames);
            float total = hf * vf;
            float frame = clamp(floor(INSTANCE_CUSTOM.z * total), 0.0, total - 1.0);
            UV /= vec2(hf, vf);
            UV += vec2(mod(frame, hf) / hf, floor((frame + 0.5) / hf) / vf);
        }
        void fragment() {
            vec4 t = texture(albedo_tex, UV);
            ALBEDO = tint.rgb * COLOR.rgb * t.rgb;
            float a = tint.a * COLOR.a * t.a * v_vis;
            if (fade_max > fade_min) a *= clamp(smoothstep(fade_min, fade_max, length(VERTEX)), 0.0, 1.0);
            {{(proximity ? ProxFade : "")}}
            ALPHA = clamp(a, 0.0, 1.0);
        }
        """;
}
