using System.Collections.Generic;
using Godot;

namespace SmClient.PhysicsExperiment;

/// <summary>
/// perf-1221 P6 (experiment switches for the owner to judge side by side; every default is unchanged): <c>--physics-engine jolt|godot</c> and
/// <c>--physics-interpolation</c> (rules and reasons: <see cref="PhysicsSwitchRules"/>). Without either switch nothing here changes the client.
/// <para>Interpolation scope: Godot's physics interpolation is turned on for the scene tree, the root is set to not interpolate (so every node the client
/// moves itself each frame, from characters to the camera and effects, is drawn exactly as before) and each <see cref="RigidBody3D"/> that enters the tree
/// (ragdoll bodies, dropped magazines, ground-pound chunks, execution heads) is set to interpolate, with its history reset once its creator has placed it
/// (deferred to the end of that frame), so a new body is never drawn sliding from where it was created. The ragdoll reads its bodies' interpolated
/// transforms itself (<see cref="Ragdoll"/>), because its skeleton is not a child of the bodies.</para>
/// </summary>
public static class PhysicsSwitches
{
    /// <summary>True once <c>--physics-interpolation</c> is applied (the ragdoll reads interpolated body transforms).</summary>
    public static bool Interpolate { get; private set; }

    /// <summary>Bodies set to interpolate by the hook (test aid).</summary>
    public static int InterpolatedBodies { get; private set; }

    /// <summary>Logs the engine that runs and applies the switches; false (with the reason printed) when <c>--physics-engine</c> asks for an engine that does not run.</summary>
    public static bool Apply(SceneTree tree, IReadOnlyDictionary<string, string?> args, bool bot)
    {
        var plan = PhysicsSwitchRules.Read(args);
        string serverClass = Engine.HasSingleton("PhysicsServer3D") ? Engine.GetSingleton("PhysicsServer3D").GetClass() : "";
        string setting = ProjectSettings.GetSetting(PhysicsSwitchRules.EngineSetting).AsString();
        var running = PhysicsSwitchRules.Running(serverClass, setting);
        GD.Print($"physics: engine {PhysicsSwitchRules.Name(running)} ({serverClass}, setting '{setting}'), {Engine.PhysicsTicksPerSecond} steps a second, interpolation {(plan.Interpolate && !bot ? "on (physics bodies only)" : "off")}");
        if (plan.Error is { } error) { GD.PrintErr("physics: " + error); return false; }
        if (PhysicsSwitchRules.Mismatch(plan.Engine, running) is { } why) { GD.PrintErr("physics: " + why); return false; }
        if (plan.Interpolate && !bot && !Interpolate) TurnOnInterpolation(tree);
        return true;
    }

    static void TurnOnInterpolation(SceneTree tree)
    {
        tree.Root.PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off;   // first: nothing the client moves itself starts to interpolate
        tree.PhysicsInterpolation = true;
        Engine.PhysicsJitterFix = 0.0;   // Godot's advice with interpolation on (the jitter fix would move the steps the interpolation evens out)
        tree.NodeAdded += OnNodeAdded;
        Interpolate = true;
    }

    static void OnNodeAdded(Node node)
    {
        if (node is not RigidBody3D body) return;
        body.PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.On;
        body.CallDeferred(Node.MethodName.ResetPhysicsInterpolation);   // after the creator has set the start transform in the same frame
        InterpolatedBodies++;
    }
}
