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
        string serverClass = ServerClass();
        string setting = ProjectSettings.GetSetting(PhysicsSwitchRules.EngineSetting).AsString();
        var running = PhysicsSwitchRules.Running(serverClass, setting);
        GD.Print($"physics: engine {PhysicsSwitchRules.Name(running)} ({serverClass}, setting '{setting}'), {Engine.PhysicsTicksPerSecond} steps a second, interpolation {(plan.Interpolate && !bot ? "on (physics bodies only)" : "off")}");
        if (plan.Error is { } error) { GD.PrintErr("physics: " + error); return false; }
        if (PhysicsSwitchRules.Mismatch(plan.Engine, running) is { } why) { GD.PrintErr("physics: " + why); return false; }
        if (plan.Interpolate && !bot && !Interpolate) TurnOnInterpolation(tree);
        return true;
    }

    /// <summary>The physics server, told apart by behaviour: the singleton's class names only the base class (PhysicsServer3D) for both engines, so a throw-away
    /// shape's collision margin is written and read back (Godot Physics does not use margins and reads back 0; Jolt keeps it).</summary>
    static string ServerClass()
    {
        var shape = PhysicsServer3D.BoxShapeCreate();
        try
        {
            PhysicsServer3D.ShapeSetData(shape, Vector3.One);
            PhysicsServer3D.ShapeSetMargin(shape, 0.04f);
            float margin = PhysicsServer3D.ShapeGetMargin(shape);
            return margin > 0.001f ? "JoltPhysicsServer3D" : "GodotPhysicsServer3D";
        }
        finally { PhysicsServer3D.FreeRid(shape); }
    }

    /// <summary>The death and drop test views (<c>--hit-reaction-test</c>, <c>--reload-test</c>; no match, so <c>--physics-ticks</c> is read here too): the same switches, for
    /// side-by-side clips of the same deterministic case.</summary>
    public static bool ApplyToTestView(SceneTree tree, IReadOnlyDictionary<string, string?> args)
    {
        if (args.TryGetValue("physics-ticks", out var pt) && int.TryParse(pt, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int ticks) && ticks is >= 10 and <= 240)
            Engine.PhysicsTicksPerSecond = ticks;
        return Apply(tree, args, bot: false);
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
