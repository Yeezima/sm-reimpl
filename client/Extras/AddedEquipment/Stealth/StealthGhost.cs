using System;
using System.Collections.Generic;
using Godot;

namespace SmClient;

/// <summary>A stealthed character's surface materials. The hit and team overlays, skin, pose and attached effects stay on the original meshes.</summary>
internal sealed class StealthGhost(bool own)
{
    internal const string MaterialMeta = "stealth_ghost";
    const float SelfBodyAlpha = 0.50f, SelfRimAlpha = 0.10f;
    const float AllyBodyAlpha = 0.04f, AllyRimAlpha = 0.21f;

    static Shader? _shader;
    readonly Dictionary<Material, ShaderMaterial> _materials = new();
    ShaderMaterial? _untextured;
    readonly Dictionary<(MeshInstance3D Mesh, int Index), (Material? Original, ShaderMaterial Applied)> _surfaces = new();

    public void Show(CharacterViewer character)
    {
        if (character.Skeleton is not { } skeleton) return;
        var pending = new Stack<Node>();
        pending.Push(skeleton);
        while (pending.TryPop(out var node))
        {
            string name = node.Name;
            if (name == OvershieldShell.NodeName || name == "Bones" || name.EndsWith("_shell", StringComparison.Ordinal)) continue;
            if (node is MeshInstance3D { Mesh: { } mesh, MaterialOverride: null } display && mesh is not QuadMesh)
            {
                for (int i = 0; i < mesh.GetSurfaceCount(); i++)
                {
                    var current = display.GetSurfaceOverrideMaterial(i);
                    if (_surfaces.TryGetValue((display, i), out var previous) && previous.Applied == current) continue;
                    var ghost = MaterialFor(display.GetActiveMaterial(i));
                    _surfaces[(display, i)] = (current, ghost);
                    display.SetSurfaceOverrideMaterial(i, ghost);
                }
            }
            foreach (var child in node.GetChildren())
                if (!child.IsQueuedForDeletion()) pending.Push(child);
        }
    }

    public void Restore()
    {
        foreach (var ((display, index), (original, applied)) in _surfaces)
            if (GodotObject.IsInstanceValid(display) && display.Mesh is { } mesh && index < mesh.GetSurfaceCount() &&
                display.GetSurfaceOverrideMaterial(index) == applied)
                display.SetSurfaceOverrideMaterial(index, original);
        _surfaces.Clear();
    }

    ShaderMaterial MaterialFor(Material? source)
    {
        if (source is null) return _untextured ??= Make(null);
        if (!_materials.TryGetValue(source, out var material)) _materials[source] = material = Make(source);
        return material;
    }

    ShaderMaterial Make(Material? source)
    {
        var ghost = new ShaderMaterial { Shader = _shader ??= new Shader { Code = GhostCode } };
        ghost.SetMeta(MaterialMeta, true);
        ghost.SetShaderParameter("body_alpha", own ? SelfBodyAlpha : AllyBodyAlpha);
        ghost.SetShaderParameter("rim_alpha", own ? SelfRimAlpha : AllyRimAlpha);
        Texture2D? diffuse = null;
        if (source is BaseMaterial3D standard)
        {
            diffuse = standard.AlbedoTexture;
            ghost.SetShaderParameter("base_colour", standard.AlbedoColor);
            ghost.SetShaderParameter("cutout", standard.Transparency != BaseMaterial3D.TransparencyEnum.Disabled);
            if (standard.Transparency == BaseMaterial3D.TransparencyEnum.AlphaScissor)
                ghost.SetShaderParameter("alpha_cut", standard.AlphaScissorThreshold);
        }
        else if (source is ShaderMaterial painted)
        {
            diffuse = painted.GetShaderParameter("albedo_tex").As<Texture2D>() ?? painted.GetShaderParameter("albedo1").As<Texture2D>();
            bool cutout = painted.Shader?.Code.Contains("ALPHA_SCISSOR_THRESHOLD", StringComparison.Ordinal) == true;
            ghost.SetShaderParameter("cutout", cutout);
            if (cutout && painted.GetShaderParameter("alpha_tex").Obj is Texture2D mask)
            {
                ghost.SetShaderParameter("alpha_mask", mask);
                ghost.SetShaderParameter("separate_mask", true);
                var threshold = painted.GetShaderParameter("alpha_cut");
                if (threshold.VariantType == Variant.Type.Float) ghost.SetShaderParameter("alpha_cut", threshold);
            }
        }
        if (diffuse is not null) ghost.SetShaderParameter("diffuse", diffuse);
        return ghost;
    }

    // Plain uniforms and an explicit alpha work in Forward+ and Compatibility.
    const string GhostCode = """
        shader_type spatial;
        render_mode blend_mix, depth_draw_never, unshaded, shadows_disabled;
        uniform sampler2D diffuse : source_color, hint_default_white, filter_linear_mipmap_anisotropic;
        uniform vec4 base_colour : source_color = vec4(0.72, 0.80, 0.85, 1.0);
        uniform bool cutout = false;
        uniform sampler2D alpha_mask : hint_default_white, filter_linear_mipmap, repeat_enable;
        uniform bool separate_mask = false;
        uniform float alpha_cut = 0.5;
        uniform float body_alpha;
        uniform float rim_alpha;
        void fragment() {
            vec4 base = texture(diffuse, UV) * base_colour;
            if (cutout && (separate_mask ? texture(alpha_mask, UV).a : base.a) < alpha_cut) discard;
            float facing = max(0.0, dot(normalize(NORMAL), normalize(VIEW)));
            float rim = pow(1.0 - facing, 3.0);
            vec3 cyan = vec3(0.59, 0.86, 0.95);
            ALBEDO = mix(base.rgb * (0.6 + 0.4 * facing), cyan, 0.25 + 0.75 * rim);
            ALPHA = body_alpha + rim_alpha * rim;
        }
        """;
}
