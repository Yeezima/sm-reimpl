using Godot;

namespace SmClient.Extras.Visuals;

/// <summary>
/// visuals-overhaul-1213: the enhanced look's light film grain and vignette (owner's extras picks of 2026-12-13, each its own toggle). One full-screen
/// quad on the camera, multiplied over the 3D picture after everything else in it (render priority 127, effects included) and before the tone mapping;
/// the HUD and menus (2D) are not touched. Grain: a per-pixel noise of +-<c>grain.amount</c>, new every frame; vignette: <c>vig.amount</c> darker at the
/// corners, from <c>vig.start</c> of the half-diagonal outward. Values are ours (provisional approximation).
/// </summary>
public sealed partial class VisualPost : MeshInstance3D
{
    const string Code = """
        shader_type spatial;
        render_mode unshaded, blend_mul, depth_draw_never, depth_test_disabled, cull_disabled, fog_disabled, shadows_disabled;
        uniform float grain = 0.0;
        uniform float vig = 0.0;
        uniform float vig_start = 0.45;
        void vertex() {
            POSITION = vec4(VERTEX.xy, 0.5, 1.0);
        }
        float vp_hash(vec2 p) { vec3 q = fract(vec3(p.xyx) * 0.1031); q += dot(q, q.yzx + 33.33); return fract((q.x + q.y) * q.z); }
        void fragment() {
            float aspect = VIEWPORT_SIZE.x / max(VIEWPORT_SIZE.y, 1.0);
            vec2 c = (SCREEN_UV - 0.5) * vec2(aspect, 1.0);
            float r = length(c) / length(vec2(aspect, 1.0) * 0.5);
            float v = 1.0 - vig * smoothstep(vig_start, 1.0, r);
            float n = vp_hash(FRAGCOORD.xy + floor(fract(TIME * 0.618) * 997.0) * vec2(7.13, 3.71)) - 0.5;
            ALBEDO = vec3(v * (1.0 + 2.0 * grain * n));
        }
        """;

    static Shader? _shader;
    readonly ShaderMaterial _material;

    static float K(string key, float value) => MapLightingView.V(key, value, value);

    public VisualPost(bool grain, bool vignette)
    {
        Name = "VisualPost";
        _material = new ShaderMaterial { Shader = _shader ??= new Shader { Code = Code }, RenderPriority = 127 };
        Mesh = new QuadMesh { Size = new Vector2(2f, 2f) };
        MaterialOverride = _material;
        CastShadow = ShadowCastingSetting.Off;
        CustomAabb = new Aabb(new Vector3(-1e5f, -1e5f, -1e5f), new Vector3(2e5f, 2e5f, 2e5f));
        _material.SetShaderParameter("grain", grain ? K("grain.amount", 0.035f) : 0f);
        _material.SetShaderParameter("vig", vignette ? K("vig.amount", 0.22f) : 0f);
        _material.SetShaderParameter("vig_start", K("vig.start", 0.45f));
    }
}
