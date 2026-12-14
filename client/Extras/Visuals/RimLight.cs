using System;
using System.Collections.Generic;
using Godot;

namespace SmClient.Extras.Visuals;

/// <summary>
/// visuals-overhaul-1213: the enhanced look's subtle character rim light (owner's extras pick of 2026-12-13): a team-neutral white fresnel edge, added as
/// the next pass of each armour piece's own material (the skeleton's mesh children marked as armour pieces, the ones <see cref="CharacterViewer.SetOverlay"/> covers), so
/// the hit and break flashes (the overlay slot) keep working. Cut-out materials, whole-mesh overrides and per-surface stealth ghosts get none. <c>rim.amount</c> and <c>rim.power</c>; values are ours (provisional approximation). Taken off again by <see cref="Clear"/>.
/// </summary>
public sealed class RimLight
{
    const string Code = """
        shader_type spatial;
        render_mode unshaded, blend_add, depth_draw_never, cull_back, fog_disabled, shadows_disabled;
        uniform float amount = 0.18;
        uniform float power = 3.0;
        void fragment() {
            float f = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), power);
            ALBEDO = vec3(0.86, 0.9, 1.0) * f * amount;
        }
        """;

    static Shader? _shader;
    readonly ShaderMaterial _pass;
    readonly HashSet<ulong> _seen = new();
    readonly List<Material> _given = new();

    static float K(string key, float value) => MapLightingView.V(key, value, value);

    public RimLight()
    {
        _pass = new ShaderMaterial { Shader = _shader ??= new Shader { Code = Code } };
        _pass.SetShaderParameter("amount", K("rim.amount", 0.18f));
        _pass.SetShaderParameter("power", K("rim.power", 3f));
    }

    /// <summary>Gives the rim pass to every armour material of <paramref name="model"/> that has none yet.</summary>
    public void Cover(CharacterViewer model)
    {
        // The armour pieces are mesh children of the model's skeleton, marked with CharacterViewer.ArmourMeta (AddPieces); the model's own direct
        // children hold none (visuals-a1b defect 1: the first cut walked those and covered nothing).
        if (model.Skeleton is not { } skeleton || !GodotObject.IsInstanceValid(skeleton)) return;
        foreach (var child in skeleton.GetChildren())
        {
            if (child is not MeshInstance3D mesh || !mesh.HasMeta(CharacterViewer.ArmourMeta) || mesh.MaterialOverride is not null || mesh.Mesh is null) continue;
            for (int i = 0; i < mesh.GetSurfaceOverrideMaterialCount(); i++)
            {
                if (mesh.GetActiveMaterial(i) is not { } m || !_seen.Add(m.GetInstanceId())) continue;
                if (m.NextPass is not null || IsCutOut(m) || IsStealthGhost(m)) continue;
                m.NextPass = _pass;
                _given.Add(m);
            }
        }
    }

    static bool IsCutOut(Material m) =>
        m.RenderPriority == RenderQuality.CutOutPriority
        || (m is BaseMaterial3D b && b.Transparency != BaseMaterial3D.TransparencyEnum.Disabled)
        || (m is ShaderMaterial { Shader: { } shader } && shader.Code.Contains("ALPHA_SCISSOR_THRESHOLD", StringComparison.Ordinal));

    // Stealth swaps each surface's active material, leaving MaterialOverride null. The original
    // retains its pass so it can be restored as-is, while the ghost never gets an additive pass.
    static bool IsStealthGhost(Material m) =>
        m is ShaderMaterial { Shader: { } shader }
        && shader.Code.Contains("uniform float body_alpha;", StringComparison.Ordinal)
        && shader.Code.Contains("uniform float rim_alpha;", StringComparison.Ordinal);

    /// <summary>Takes the rim pass off every material it was given to.</summary>
    public void Clear()
    {
        foreach (var m in _given) if (GodotObject.IsInstanceValid(m) && ReferenceEquals(m.NextPass, _pass)) m.NextPass = null;
        _given.Clear();
        _seen.Clear();
    }

    public int Covered => _given.Count;
}
