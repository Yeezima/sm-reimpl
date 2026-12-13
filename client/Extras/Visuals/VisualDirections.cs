using System;
using System.Collections.Generic;
using Godot;

namespace SmClient.Extras.Visuals;

/// <summary>
/// SPIKE A0 (visuals-overhaul-1213; pictures only, never merged): <c>--visual-direction before|v19|d1|d2|d3</c> picks one candidate look for
/// matched stills and GPU timing. <c>before</c> (or no flag) = today's look. Every direction is the visual-overhaul proposal V1-V9 as its base
/// (<see cref="VisualOverhaul"/> is switched on by the direction), plus its own look constants (below, layered over V1-V9 and under
/// <c>--look-set</c>) and the far haze (<see cref="FarHaze"/>) with the direction's settings. <c>v19</c> = V1-V9 alone, no far haze.
/// <c>--far-haze off</c> drops the haze from a direction. Every value is ours, tuned by eye on the stills (provisional approximation).
/// <list type="bullet">
/// <item>D1 "grimdark haze" (closer to Space Marine 2 / Darktide): darker exposure, more contrast, lower saturation, denser volumetric
/// smog with stronger sun shafts, deeper and wider contact shading, more bloom on emissives, strong far haze starting closest.</item>
/// <item>D2 "crisp": brighter exposure, contrast with neutral saturation, the data's depth fog pushed back 30 m and thinner (clear near and
/// mid range), thin volumetric smog, tighter and sharper contact shading, sharper near shadows, less bloom, far haze starting farthest.</item>
/// <item>D3 "blend": between the two.</item>
/// </list>
/// </summary>
public static class VisualDirections
{
    public enum Direction { Before, V19, D1, D2, D3 }

    public static Direction Current { get; } = Parse();

    /// <summary>Whether a direction asks for V1-V9 (every one but <see cref="Direction.Before"/>).</summary>
    public static bool WantsOverhaul => Current != Direction.Before;

    public static bool HazeOn => (Current is Direction.D1 or Direction.D2 or Direction.D3) && !NoHaze;

    static readonly bool NoHaze = ArgValue("far-haze") is "off" or "0" or "false" || (ArgValue("visual-direction")?.EndsWith("-nohaze", StringComparison.Ordinal) ?? false);

    static string? ArgValue(string name)
    {
        var a = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(a, "--" + name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1].ToLowerInvariant() : null;
    }

    static Direction Parse()
    {
        switch (ArgValue("visual-direction")?.Replace("-nohaze", "", StringComparison.Ordinal).Replace("-light", "", StringComparison.Ordinal).Replace("-strong", "", StringComparison.Ordinal))
        {
            case null or "before" or "today": return Direction.Before;
            case "v19": return Direction.V19;
            case "d1": return Direction.D1;
            case "d2": return Direction.D2;
            case "d3": return Direction.D3;
            case var t: GD.PrintErr($"--visual-direction '{t}' is not known (before, v19, d1, d2, d3); before is used"); return Direction.Before;
        }
    }

    /// <summary>The direction's look constants (layered over V1-V9, under <c>--look-set</c>).</summary>
    static IReadOnlyDictionary<string, float>? _look;
    public static IReadOnlyDictionary<string, float> LookOverrides => _look ??= WithShell(Current switch
    {
        Direction.D1 => D1, Direction.D2 => D2, Direction.D3 => D3, _ => Empty,
    });

    /// <summary>haze2 (owner 2026-12-13, "Boundary walls + sky"): <c>-light</c> / <c>-strong</c> after a direction adds the shell haze rule.</summary>
    public static string ShellMode => ArgValue("visual-direction") is { } v ? v.EndsWith("-strong", StringComparison.Ordinal) ? "strong" : v.EndsWith("-light", StringComparison.Ordinal) ? "light" : "" : "";

    static IReadOnlyDictionary<string, float> WithShell(Dictionary<string, float> baseKeys)
    {
        if (ShellMode == "") return baseKeys;
        var d = new Dictionary<string, float>(baseKeys, StringComparer.OrdinalIgnoreCase) { ["haze.shell"] = 1f, ["haze.shellh"] = 2.5f };
        if (ShellMode == "light") { d["haze.shellmax"] = 0.38f; d["haze.s0"] = 20f; d["haze.s1"] = 110f; d["haze.horizon"] = 0.35f; }
        else { d["haze.shellmax"] = 0.72f; d["haze.s0"] = 12f; d["haze.s1"] = 70f; d["haze.horizon"] = 0.6f; }
        return d;
    }

    static readonly Dictionary<string, float> Empty = new();

    // Layered over the default remaster look (tm.exp 1.2, adj.con 1.22, adj.sat 1.15, fog.k 0.55, vf.haze 0.45, vf.aniso 0.5, vf.sun 1.2, glow.int 0.45,
    // grade.toe 0.025, grade.cool 0.04) and V1-V9 (ssao.radius 2.4, ssao.power 1.8, ssil.int 2.6, sh.blur 0.8).
    static readonly Dictionary<string, float> D1 = new(StringComparer.OrdinalIgnoreCase)
    {
        ["tm.exp"] = 1.08f, ["adj.con"] = 1.27f, ["adj.sat"] = 0.9f, ["grade.toe"] = 0.035f, ["grade.cool"] = 0.06f,
        ["fog.k"] = 0.7f, ["vf.haze"] = 1.1f, ["vf.aniso"] = 0.7f, ["vf.sun"] = 2.0f,
        ["ssao.radius"] = 2.8f, ["ssao.power"] = 2.3f,
        ["glow.int"] = 0.75f,
        ["haze.max"] = 0.88f, ["haze.d0"] = 8f, ["haze.d1"] = 60f, ["haze.near0"] = 25f, ["haze.near1"] = 60f,
        ["haze.sky"] = 0.55f, ["haze.sun"] = 0.55f, ["haze.lift"] = 0.9f, ["haze.hmargin"] = 25f,
    };

    static readonly Dictionary<string, float> D2 = new(StringComparer.OrdinalIgnoreCase)
    {
        ["tm.exp"] = 1.25f, ["adj.con"] = 1.28f, ["adj.sat"] = 1.08f,
        ["fog.begin"] = 30f, ["fog.k"] = 0.4f, ["vf.haze"] = 0.25f,
        ["ssao.radius"] = 1.8f, ["ssao.power"] = 2.0f, ["ssao.detail"] = 1.0f,
        ["sh.blur"] = 0.6f,
        ["glow.int"] = 0.4f,
        ["haze.max"] = 0.75f, ["haze.d0"] = 15f, ["haze.d1"] = 90f, ["haze.near0"] = 35f, ["haze.near1"] = 80f,
        ["haze.sky"] = 0.4f, ["haze.sun"] = 0.25f, ["haze.lift"] = 1.05f, ["haze.hmargin"] = 30f,
    };

    static readonly Dictionary<string, float> D3 = new(StringComparer.OrdinalIgnoreCase)
    {
        ["tm.exp"] = 1.15f, ["adj.con"] = 1.25f, ["adj.sat"] = 1.0f, ["grade.toe"] = 0.03f,
        ["fog.begin"] = 15f, ["fog.k"] = 0.55f, ["vf.haze"] = 0.7f, ["vf.aniso"] = 0.6f, ["vf.sun"] = 1.6f,
        ["ssao.radius"] = 2.4f, ["ssao.power"] = 2.0f,
        ["glow.int"] = 0.6f,
        ["haze.max"] = 0.82f, ["haze.d0"] = 10f, ["haze.d1"] = 75f, ["haze.near0"] = 30f, ["haze.near1"] = 70f,
        ["haze.sky"] = 0.5f, ["haze.sun"] = 0.4f, ["haze.lift"] = 1.0f, ["haze.hmargin"] = 28f,
    };

    public static string Describe() => Current switch
    {
        Direction.Before => "before (today's look)",
        Direction.V19 => "v19 (the visual-overhaul proposal V1-V9 alone)",
        _ => $"{Current} (V1-V9 + {string.Join(", ", Values())}){(HazeOn ? " + far haze" : ", no far haze")}{(ShellMode != "" ? $" + shell haze ({ShellMode})" : "")}",
    };

    static IEnumerable<string> Values() { foreach (var (k, v) in LookOverrides) if (!k.StartsWith("haze.", StringComparison.Ordinal)) yield return $"{k}={v:0.####}"; }
}
