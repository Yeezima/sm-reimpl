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

    // Forward+ only. The back of the proxy supplies rays even at the near plane. The depth buffer clips each ray to the scene.
    const string SmokeVolumeCode = """
        shader_type spatial;
        render_mode blend_mix, cull_front, depth_test_disabled, depth_draw_never, specular_disabled, shadows_disabled;
        uniform sampler3D density_texture : filter_linear, repeat_enable;
        uniform sampler2D scene_depth : hint_depth_texture, filter_nearest, repeat_disable;
        uniform vec3 tint : source_color = vec3(0.53, 0.53, 0.51);
        uniform vec3 eye;
        uniform vec3 sun_direction = vec3(0.0, 0.0, 1.0);
        uniform float sun_visibility = 1.0;
        uniform float opacity = 1.0;
        uniform float age;
        uniform float radius;
        uniform float core_fraction;
        uniform float seed;
        varying vec3 local_pos;
        void vertex() { local_pos = VERTEX; }

        float density_at(vec3 p) {
            // Advect two scales at different rates. A changing displacement circulates the edge without making the cloud rotate as a whole.
            vec3 flow = vec3(0.11 * sin(p.z * 4.1 + age * 0.49), 0.10 * sin(p.x * 4.7 - age * 0.41), 0.12 * cos(p.y * 4.1 + age * 0.54));
            vec3 offset = fract(seed * vec3(0.127, 0.213, 0.371));
            vec3 drift = vec3(0.010, -0.006, -0.024) * age;
            float broad = texture(density_texture, (p + flow) * vec3(0.43, 0.51, 0.37) + offset + drift).r;
            float folds = texture(density_texture, (p + flow * 1.6) * 0.87 - offset - drift * 1.35).r;
            float distance_out = length(p * vec3(1.0, 1.0, 1.05));
            float lobes = 0.90 - distance_out + 0.86 * (broad - 0.48) + 0.31 * (folds - 0.49);
            // Irregular lobes recede into the original silhouette with an additional rim taper.
            float edge = smoothstep(0.0, 0.10, 1.0 - length(p));
            float body = smoothstep(-0.09, 0.14, lobes) * edge;
            return body * mix(0.31, 1.22, smoothstep(0.25, 0.75, broad * 0.64 + folds * 0.36));
        }

        void fragment() {
            vec3 ray = normalize(local_pos - eye);
            float along = -dot(eye, ray);
            float impact_squared = dot(eye, eye) - along * along;
            if (impact_squared >= 1.0) discard;
            float outer_half = sqrt(max(0.0, 1.0 - impact_squared));
            float start = max(0.0, along - outer_half);
            float end = along + outer_half;
            float raw_depth = texture(scene_depth, SCREEN_UV).r;
            if (raw_depth > 0.0) {
                vec4 view_hit = INV_PROJECTION_MATRIX * vec4(SCREEN_UV * 2.0 - 1.0, raw_depth, 1.0);
                end = min(end, length(view_hit.xyz / view_hit.w) / radius);
            }
            float span = end - start;
            if (span <= 0.001) discard;

            float sample_count = start > 5.0 ? 6.0 : 10.0;
            float step_size = span / sample_count;
            float dither = fract(dot(floor(FRAGCOORD.xy), vec2(0.06711056, 0.00583715)));
            float transmittance = 1.0;
            vec3 weighted_point = vec3(0.0);
            float density_total = 0.0;
            for (int i = 0; i < 10; i++) {
                if (float(i) >= sample_count || transmittance < 0.025) break;
                vec3 p = eye + ray * (start + step_size * (float(i) + 0.30 + 0.40 * dither));
                float d = density_at(p);
                float absorb = 1.0 - exp(-4.5 * d * step_size);
                float weight = transmittance * absorb;
                weighted_point += p * weight;
                density_total += d * weight;
                transmittance *= 1.0 - absorb;
            }

            float core_squared = core_fraction * core_fraction;
            bool reaches_core = impact_squared < core_squared &&
                end + 0.006 >= max(0.0, along - sqrt(max(0.0, core_squared - impact_squared)));
            float weight = 1.0 - transmittance;
            vec3 centre = weight > 0.001 ? weighted_point / weight : eye + ray * ((start + end) * 0.5);
            float d = density_at(centre);
            // Join the solid core to the irregular density smoothly. A foreground surface shortens the ray and cuts the skirt.
            float rim = clamp((1.0 - sqrt(max(0.0, impact_squared))) / (1.0 - core_fraction), 0.0, 1.0);
            rim += (d - 0.55) * 0.9 * rim * (1.0 - rim);
            float skirt = smoothstep(0.0, 1.0, rim) * smoothstep(0.05, 0.35, span);
            float coverage = reaches_core ? 1.0 : max(weight, skirt);
            if (coverage <= 0.001) discard;
            vec3 delta = vec3(d - density_at(centre + vec3(0.06, 0.0, 0.0)),
                d - density_at(centre + vec3(0.0, 0.06, 0.0)), d - density_at(centre + vec3(0.0, 0.0, 0.06)));
            NORMAL = normalize(mat3(VIEW_MATRIX * MODEL_MATRIX) * (delta - ray * 0.065));
            LIGHT_VERTEX = (VIEW_MATRIX * MODEL_MATRIX * vec4(centre, 1.0)).xyz;
            float light_depth = density_at(centre + sun_direction * 0.22);
            float lit = 0.50 + 0.33 * exp(-2.0 * light_depth);
            float dense = density_total / max(weight, 0.01);
            ALBEDO = tint * (lit + 0.20 * clamp(dense, 0.0, 1.0));
            ROUGHNESS = 1.0;
            ALPHA = opacity * coverage;
        }

        void light() {
            // Scatter current map and event lights. Directional shadows use the soft coverage precomputed for the cloud.
            float facing = max(0.0, dot(NORMAL, LIGHT));
            float scatter = 0.32 + 0.53 * facing + 0.12 * pow(max(0.0, dot(-VIEW, LIGHT)), 3.0);
            float visible = LIGHT_IS_DIRECTIONAL ? sun_visibility : 1.0;
            DIFFUSE_LIGHT += LIGHT_COLOR * (ATTENUATION * scatter * visible / PI);
        }
        """;
}
