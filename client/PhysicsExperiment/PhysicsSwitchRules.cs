using System;
using System.Collections.Generic;

namespace SmClient.PhysicsExperiment;

/// <summary>Which 3D physics engine Godot runs (the client's ragdolls, dropped magazines, ground-pound chunks and execution heads; the server's simulation is not Godot physics).</summary>
public enum PhysicsEngineChoice { GodotPhysics, Jolt }

/// <summary>What the physics switches of one launch ask for.</summary>
public sealed record PhysicsSwitchPlan(PhysicsEngineChoice? Engine, bool Interpolate, string? Error);

/// <summary>
/// perf-1221 P6 (experiment switches for the owner to judge; every default is unchanged): the engine-free half of <see cref="PhysicsSwitches"/>.
/// <list type="bullet">
/// <item><c>--physics-engine jolt|godot</c>: Godot picks its 3D physics engine from the project setting <c>physics/3d/physics_engine</c> before any script runs
/// and has no command-line option for it (checked in 4.7.2's option list), so the switch cannot choose the engine itself. The way Godot allows is its
/// <c>override.cfg</c> file (in the project folder for an editor run, beside the exported executable for an export) with <see cref="OverrideText"/>.
/// The switch states the request: the client logs the engine that runs and refuses the match when the two differ, so a capture or timing run can never
/// measure the wrong engine without noticing.</item>
/// <item><c>--physics-interpolation</c>: Godot's physics interpolation for the physics-driven bodies only (with <c>--physics-ticks 30</c> it keeps ragdolls and
/// drops smooth between the 30 steps a second). Everything the client moves itself each frame (characters, camera, effects) stays as it is.</item>
/// </list>
/// </summary>
public static class PhysicsSwitchRules
{
    public const string EngineFlag = "physics-engine", InterpolationFlag = "physics-interpolation";
    /// <summary>The project setting and the engine names Godot 4.7 uses in it.</summary>
    public const string EngineSetting = "physics/3d/physics_engine", JoltSettingName = "Jolt Physics", GodotSettingName = "GodotPhysics3D";

    public static PhysicsSwitchPlan Read(IReadOnlyDictionary<string, string?> args)
    {
        bool interpolate = args.ContainsKey(InterpolationFlag);
        if (!args.TryGetValue(EngineFlag, out var text)) return new(null, interpolate, null);
        PhysicsEngineChoice? engine = text?.Trim().ToLowerInvariant() switch
        {
            "jolt" => PhysicsEngineChoice.Jolt,
            "godot" or "godotphysics" or "default" => PhysicsEngineChoice.GodotPhysics,
            _ => null,
        };
        return new(engine, interpolate, engine is null ? $"--{EngineFlag} '{text}' is not jolt or godot" : null);
    }

    /// <summary>The engine that runs, from the physics server's class (<c>JoltPhysicsServer3D</c>, <c>GodotPhysicsServer3D</c>); a server behind Godot's thread wrapper
    /// is judged by the effective project setting.</summary>
    public static PhysicsEngineChoice Running(string serverClass, string setting)
    {
        if (serverClass.Contains("Jolt", StringComparison.OrdinalIgnoreCase)) return PhysicsEngineChoice.Jolt;
        if (serverClass.Contains("GodotPhysics", StringComparison.OrdinalIgnoreCase)) return PhysicsEngineChoice.GodotPhysics;
        return string.Equals(setting, JoltSettingName, StringComparison.Ordinal) ? PhysicsEngineChoice.Jolt : PhysicsEngineChoice.GodotPhysics;
    }

    /// <summary>Null when the request is met (or there is none); else why not and how to get it.</summary>
    public static string? Mismatch(PhysicsEngineChoice? requested, PhysicsEngineChoice running) =>
        requested is not { } want || want == running ? null :
        $"--{EngineFlag} asks for {Name(want)} but {Name(running)} runs. Godot picks the 3D physics engine before any script runs: put an override.cfg holding " +
        $"\"{OverrideText(want).Replace("\n", "\\n")}\" in the client folder (editor run) or beside the exported executable, start again, and remove the file afterwards.";

    /// <summary>The text of Godot's <c>override.cfg</c> that selects <paramref name="engine"/>.</summary>
    public static string OverrideText(PhysicsEngineChoice engine) =>
        $"[physics]\n\n3d/physics_engine=\"{(engine == PhysicsEngineChoice.Jolt ? JoltSettingName : GodotSettingName)}\"\n";

    public static string Name(PhysicsEngineChoice engine) => engine == PhysicsEngineChoice.Jolt ? "Jolt" : "Godot Physics";
}
