using System.Collections.Generic;
using Godot;

namespace SmClient.Physics;

/// <summary>
/// perf-1221 P6 g2 (owner card, 2026-12-21: "Make 30 + smoothing default"; ours): sets the client's physics steps a second and Godot's physics interpolation
/// (rules: <see cref="PhysicsRateRules"/>). Called once at start for every client but a lean bot.
/// <para>Interpolation scope: the scene tree interpolates, the root does not (so everything the client moves itself each frame, from characters to the camera and
/// effects, inherits "off" and is drawn exactly as before) and each <see cref="RigidBody3D"/> that enters the tree is set to interpolate, its history reset at
/// the end of that frame once its creator has placed it, so a new body never slides in from where it was made. Bodies the client moves itself later call
/// <see cref="HandOver"/> (a settled head or chunk sinking into the ground), a pooled body put somewhere new calls <see cref="Placed"/>, and code that draws a
/// skeleton from bodies reads <see cref="Drawn"/> / <see cref="DrawnLocal"/>.</para>
/// </summary>
public static class PhysicsRate
{
    /// <summary>True once interpolation is on (the default).</summary>
    public static bool Interpolate { get; private set; }

    /// <summary>Bodies set to interpolate (test aid).</summary>
    public static int InterpolatedBodies { get; private set; }

    public static void Apply(SceneTree tree, IReadOnlyDictionary<string, string?> args)
    {
        var plan = PhysicsRateRules.Read(args);
        if (plan.Error is { } error) GD.PrintErr("physics: " + error);
        Engine.PhysicsTicksPerSecond = plan.Ticks;
        if (plan.Interpolate && !Interpolate) TurnOnInterpolation(tree);
        GD.Print(PhysicsRateRules.Describe(plan));
    }

    /// <summary>The body's transform as drawn this frame (between the last two physics steps with interpolation on).</summary>
    public static Transform3D Drawn(Node3D body) => Interpolate ? body.GetGlobalTransformInterpolated() : body.GlobalTransform;

    /// <summary><see cref="Drawn"/> in the body's parent's space (its <c>Transform</c> without interpolation).</summary>
    public static Transform3D DrawnLocal(Node3D body) =>
        !Interpolate ? body.Transform : body.GetParentNode3D() is { } parent ? parent.GlobalTransform.AffineInverse() * body.GetGlobalTransformInterpolated() : body.GetGlobalTransformInterpolated();

    /// <summary>A body the client has just put somewhere new (a pooled body thrown again): drawn there at once, not slid in from where it was.</summary>
    public static void Placed(Node3D body) { if (Interpolate) body.ResetPhysicsInterpolation(); }

    /// <summary>The client moves this body itself from now on (frozen, then sunk each frame): drawn where the client puts it, not a physics step behind.</summary>
    public static void HandOver(Node3D body) { if (Interpolate) body.PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off; }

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
