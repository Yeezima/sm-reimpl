using Godot;

namespace SmClient;

public partial class NetworkView
{
    Texture3D? _smokeDensity;
    Shader? _smokeVolumeShader;

    void UseSmokeVolume(ShaderMaterial material, in SmSim.Extras.AddedEquipment.SmokeCloud cloud)
    {
        material.SetShaderParameter("density_texture", _smokeDensity ??= MakeSmokeDensity());
        Vector3 towardSun = Vector3.Back;   // game space: Z up
        if (_sun is { Visible: true } sun && _gameSpace is not null)
            towardSun = (_gameSpace.GlobalTransform.Basis.Inverse() * sun.GlobalTransform.Basis.Z).Normalized();
        material.SetShaderParameter("sun_direction", towardSun);
        material.SetShaderParameter("sun_visibility", SmokeSunVisibility(cloud.Centre, towardSun));
    }

    float SmokeSunVisibility(System.Numerics.Vector3 centre, Vector3 direction)
    {
        if (_client?.Collision is not { } collision) return 1f;
        var ray = new System.Numerics.Vector3(direction.X, direction.Y, direction.Z);
        // A handful of long rays once per cloud give the interior light level without casting hard wall silhouettes on its surface.
        float reach = SmSim.Extras.AddedEquipment.AddedEquipmentRules.SmokeRadius * 0.45f;
        int open = 0;
        for (int i = 0; i < 5; i++)
        {
            var offset = i switch
            {
                1 => new System.Numerics.Vector3(reach, 0f, 0f),
                2 => new System.Numerics.Vector3(-reach, 0f, 0f),
                3 => new System.Numerics.Vector3(0f, reach, 0f),
                4 => new System.Numerics.Vector3(0f, -reach, 0f),
                _ => System.Numerics.Vector3.Zero,
            };
            if (collision.Weapons.Raycast(centre + offset, ray, 36f) is null) open++;
        }
        return open / 5f;
    }

    static Texture3D MakeSmokeDensity()
    {
        const int size = 40;
        var noise = new FastNoiseLite
        {
            Seed = 4109, Frequency = 0.105f, NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin,
            FractalType = FastNoiseLite.FractalTypeEnum.Fbm, FractalOctaves = 3,
        };
        var texture = new ImageTexture3D();
        texture.Create(Image.Format.L8, size, size, size, false, noise.GetSeamlessImage3D(size, size, size));
        return texture;
    }

    // The back of the same proxy supplies both passes with a ray, even as the camera approaches the core.
    const string SmokeRayCode = """
        uniform vec3 eye;
        uniform float core_fraction;
        varying vec3 local_pos;
        void vertex() { local_pos = VERTEX; }

        float ray_impact_squared(vec3 ray) {
            vec3 perpendicular = cross(eye, ray);
            return dot(perpendicular, perpendicular);
        }

        float core_entry(float along, float impact_squared) {
            return along - sqrt(max(0.0, core_fraction * core_fraction - impact_squared));
        }

        float projected_depth(mat4 local_to_clip, vec3 point) {
            vec4 clip = local_to_clip * vec4(point, 1.0);
            if (clip.w <= 0.00001) return 1.0;
            float depth = clip.z / clip.w;
        #if CURRENT_RENDERER == RENDERER_COMPATIBILITY
            depth = depth * 0.5 + 0.5; // OpenGL NDC is [-1, 1].
        #endif
            return clamp(depth, 0.0, 1.0);
        }
        """;

    const string SmokeBlendCode = """
        uniform float screen_opacity = 0.0;

        float alpha_before_overlay(float alpha) {
            // Their combined alpha is max(alpha, screen_opacity) for this cloud.
            if (alpha <= screen_opacity) return 0.0;
            return (alpha - screen_opacity) / (1.0 - screen_opacity);
        }
        """;

    // Forward+ integrates a single density field across the silhouette, using opaque scene depth to clip foreground geometry.
    const string SmokeVolumeCode = """
        shader_type spatial;
        render_mode blend_mix, cull_front, depth_draw_never, specular_disabled, shadows_disabled;
        uniform sampler3D density_texture : filter_linear, repeat_enable;
        uniform sampler2D scene_depth : hint_depth_texture, filter_nearest, repeat_disable;
        uniform vec3 tint : source_color = vec3(0.53, 0.53, 0.51);
        uniform vec3 sun_direction = vec3(0.0, 0.0, 1.0);
        uniform float sun_visibility = 1.0;
        uniform float opacity = 1.0;
        uniform float age;
        uniform float radius;
        uniform float seed;
        varying float sun_through_smoke;
        """ + "\n" + SmokeRayCode + "\n" + SmokeBlendCode + "\n" + """
        vec3 smoke_sample(vec3 p, vec3 offset, vec3 drift) {
            // Wide billows give the edge its shape. Finer folds curl through them and drift upward faster.
            vec3 flow = 0.10 * vec3(sin(p.y * 4.5 + p.z * 2.1 + age * 0.26),
                cos(p.z * 4.9 + p.x * 1.7 - age * 0.29), sin(p.x * 4.3 + p.y * 2.0 + age * 0.31));
            float billow = textureLod(density_texture, (p + flow) * vec3(0.47, 0.47, 0.39) + offset + drift, 0.0).r;
            float fold = textureLod(density_texture, (p - flow * 1.4) * 1.34 - offset + drift * 1.7, 0.0).r;
            float detail = (billow - 0.5) * 0.83 + (fold - 0.5) * 0.17;
            float reach = mix(0.83, 1.04, smoothstep(-0.20, 0.20, detail));
            float radial = length(p);
            float body = smoothstep(-0.045, 0.11, reach - radial) * smoothstep(0.0, 0.05, 1.0 - radial);
            float density = body * mix(0.48, 1.35, smoothstep(-0.23, 0.23, detail));
            return vec3(density, billow, fold);
        }

        void fragment() {
            vec3 ray = normalize(local_pos - eye);
            float along = -dot(eye, ray);
            float impact_squared = ray_impact_squared(ray);
            if (impact_squared >= 1.0) discard;
            float outer_half = sqrt(1.0 - impact_squared);
            float start = max(0.0, along - outer_half);
            float end = along + outer_half;
            float entry = core_entry(along, impact_squared);
            bool intersects_core = impact_squared < core_fraction * core_fraction && entry >= 0.0;
            mat4 local_to_view = VIEW_MATRIX * MODEL_MATRIX;
            mat4 local_to_clip = PROJECTION_MATRIX * local_to_view;
            float raw_depth = texture(scene_depth, SCREEN_UV).r;
            bool owns_depth = false;
            if (raw_depth > 0.0) {
                if (opacity >= 1.0 && intersects_core) {
                    float depth = projected_depth(local_to_clip, eye + ray * entry);
                    owns_depth = abs(raw_depth - depth) <= 0.00000012;
                }
                // The opaque core already rejects anything behind its entry. On those pixels the optical
                // field can continue into the cloud. Every other depth still limits the march.
                if (!owns_depth) {
                    vec4 view_hit = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, raw_depth, 1.0);
                    end = min(end, length(view_hit.xyz / view_hit.w) / radius);
                }
            }
            float span = end - start;
            if (span <= 0.001) discard;

            float sample_count = start > 5.0 ? 6.0 : 10.0;
            float step_size = span / sample_count;
            float dither = fract(52.9829189 * fract(dot(FRAGCOORD.xy, vec2(0.06711056, 0.00583715))));
            vec3 offset = fract(seed * vec3(0.127, 0.213, 0.371));
            vec3 drift = vec3(0.005, -0.003, -0.016) * age;
            float transmittance = 1.0;
            vec3 weighted_point = vec3(0.0);
            float weighted_density = 0.0;
            for (int i = 0; i < 10; i++) {
                if (float(i) >= sample_count || transmittance < 0.025) break;
                vec3 p = eye + ray * (start + step_size * (float(i) + 0.35 + 0.30 * dither));
                float density = smoke_sample(p, offset, drift).x;
                float absorb = 1.0 - exp(-5.2 * density * step_size);
                float weight = transmittance * absorb;
                weighted_point += p * weight;
                weighted_density += density * weight;
                transmittance *= 1.0 - absorb;
            }

            float optical_coverage = 1.0 - transmittance;
            float dense = weighted_density / max(optical_coverage, 0.001);
            // Saturate into the guaranteed sight core, then taper over a lobe-dependent band. Smoke in
            // front of a nearer surface only earns this extra coverage when it reaches the core region.
            float feather = mix(0.035, 0.135, smoothstep(0.1, 0.8, dense));
            float seal = 1.0 - smoothstep(core_fraction, core_fraction + feather, sqrt(impact_squared));
            seal *= smoothstep(0.0, 0.24, end - max(start, entry));
            // Keep full coverage as the core begins to fade, including surfaces just past its entry.
            // The scene depth still excludes any surface in front of that entry.
            bool reaches_core = intersects_core && end > max(start, entry);
            float coverage = owns_depth || reaches_core ? 1.0 : max(optical_coverage, seal);
            float alpha = alpha_before_overlay(opacity * coverage);
            if (alpha <= 0.001) discard;

            vec3 centre = optical_coverage > 0.001 ? weighted_point / optical_coverage : eye + ray * ((start + end) * 0.5);
            // Use the existing two lighting samples for shadowed billows and moving folds. The
            // march still accumulates density alone, so the shading does not affect coverage.
            vec3 face = smoke_sample(centre + sun_direction * 0.06, offset, drift);
            vec3 toward_light = smoke_sample(centre + sun_direction * 0.34, offset, drift);
            float sun_column = 0.55 * face.x + 0.85 * toward_light.x;
            sun_through_smoke = exp(-1.15 * sun_column);
            float height = smoothstep(-0.65, 0.65, centre.z);
            float pocket = smoothstep(0.39, 0.61, mix(face.y, toward_light.y, 0.22)) - 0.5;
            float curl = smoothstep(0.35, 0.65, face.z) - 0.5;
            float lit_edge = smoothstep(-0.35, 0.35, face.x - toward_light.x) - 0.5;
            float body_detail = smoothstep(0.30, 0.86, optical_coverage);
            float tone = 0.76 + 0.13 * height + 0.19 * sun_through_smoke - 0.17 * clamp(dense, 0.0, 1.0);
            tone += body_detail * (-0.32 * pocket + 0.19 * curl + 0.18 * lit_edge);
            NORMAL = normalize(mat3(local_to_view) * vec3(0.0, 0.0, 1.0));
            LIGHT_VERTEX = (local_to_view * vec4(centre, 1.0)).xyz;
            ALBEDO = tint * tone;
            EMISSION = tint * (0.06 + 0.03 * height);
            ROUGHNESS = 1.0;
            // The analytic core entry becomes closest approach at and beyond tangency, so the live
            // test has no depth jump across a covered cut-out. An opaque surface that clipped the
            // march can still receive the partial march in front of it. Reverse Z picks the nearer depth.
            float live_entry = max(start, entry);
            DEPTH = max(raw_depth, projected_depth(local_to_clip, eye + ray * live_entry));
            ALPHA = alpha;
        }

        void light() {
            // Soft scattering from the actual lights, with the sun attenuated by the smoke and the map.
            float scatter = 0.48 + 0.17 * pow(max(0.0, dot(-VIEW, LIGHT)), 2.0);
            float visible = LIGHT_IS_DIRECTIONAL ? sun_visibility * mix(0.40, 1.0, sun_through_smoke) : 1.0;
            DIFFUSE_LIGHT += LIGHT_COLOR * (ATTENUATION * scatter * visible / PI);
        }
        """;
}
