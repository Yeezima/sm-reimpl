using System.Collections.Generic;
using System.Globalization;

namespace SmClient.Physics;

/// <summary>The client's physics rate and smoothing for one launch.</summary>
public sealed record PhysicsRatePlan(int Ticks, bool Interpolate, string? Error);

/// <summary>
/// perf-1221 P6 g2 (owner card, 2026-12-21: "Make 30 + smoothing default"; ours): the engine-free half of <see cref="PhysicsRate"/>. Godot's physics in the client
/// moves only presentation bodies (ragdolls, dropped magazines, ground-pound chunks, execution heads); the player's movement, aim and camera and the server's
/// simulation are not Godot physics. Default: 30 physics steps a second with Godot's physics interpolation on for those bodies (they are drawn smoothly between
/// steps). <c>--physics-ticks 60</c> restores the behaviour before (60 steps, no interpolation); any rate below 60 interpolates, 60 and above does not, unless
/// <c>--physics-interpolation on|off</c> says otherwise. A value out of range is reported and the default kept. Lean bots keep their own 30 steps without
/// interpolation (<c>BotLean</c>).
/// </summary>
public static class PhysicsRateRules
{
    public const string TicksFlag = "physics-ticks", InterpolationFlag = "physics-interpolation";
    public const int DefaultTicks = 30, OldTicks = 60, MinTicks = 10, MaxTicks = 240;

    public static PhysicsRatePlan Read(IReadOnlyDictionary<string, string?> args)
    {
        int ticks = DefaultTicks;
        string? error = null;
        if (args.TryGetValue(TicksFlag, out var text))
        {
            if (int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n is >= MinTicks and <= MaxTicks) ticks = n;
            else error = $"--{TicksFlag} '{text}' is not a whole number from {MinTicks} to {MaxTicks}; {DefaultTicks} kept";
        }
        bool interpolate = ticks < OldTicks;
        if (args.TryGetValue(InterpolationFlag, out var word))
        {
            switch (word?.Trim().ToLowerInvariant())
            {
                case null or "" or "on" or "true" or "1": interpolate = true; break;
                case "off" or "false" or "0": interpolate = false; break;
                default: error ??= $"--{InterpolationFlag} '{word}' is not on or off; {(interpolate ? "on" : "off")} kept"; break;
            }
        }
        return new(ticks, interpolate, error);
    }

    /// <summary>The line every client (but a lean bot) logs at start.</summary>
    public static string Describe(PhysicsRatePlan plan) =>
        $"physics: {plan.Ticks} steps a second, interpolation {(plan.Interpolate ? "on (physics bodies only)" : "off")}; --{TicksFlag} {OldTicks} for the old {OldTicks} without interpolation";
}
