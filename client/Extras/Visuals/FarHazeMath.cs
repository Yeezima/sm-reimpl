using System;
using System.Numerics;

namespace SmClient.Extras.Visuals;

/// <summary>
/// The far haze's rule on the CPU (pure; the shader in <c>FarHaze.cs</c> computes the same per pixel, FarHazeMathTests pin it). Game space (Z up, metres).
/// </summary>
public static class FarHazeMath
{
    internal const float ShellFeatherHeight = 4f;

    /// <summary>The haze settings (look keys <c>haze.*</c>, <see cref="VisualLook.DistanceHaze"/>).</summary>
    public readonly record struct Settings(float Max, float D0, float D1, float Near0, float Near1, float HeightMargin, float Sky, bool Shell, float ShellMax,
                                           float S0, float S1, float ShellHeight, float Horizon, float PlayerRadius)
    {
        /// <summary>Width of one footprint grid column, in metres.</summary>
        public float Cell { get; init; } = 2f;

        /// <summary>The enhanced look's values (D3 with the boundary-light shell).</summary>
        public static Settings Enhanced { get; } = new(0.82f, 10f, 75f, 30f, 70f, 28f, 0.5f, true, 0.38f, 20f, 110f, 2.5f, 0.35f, 1.3f);
    }

    /// <summary>What the footprint texture holds at a point: metres outside the footprint, the nearest footprint column's top floor, the shell share (0..1, filtered).</summary>
    public readonly record struct Column(float Outside, float RefFloor, float Shell);

    public static float SmoothStep(float e0, float e1, float x)
    {
        float t = Math.Clamp((x - e0) / (e1 - e0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>
    /// The haze's opacity (0..1) at a drawn point. <paramref name="beyondGrid"/>: metres the point lies beyond the footprint grid (full shell one cell beyond);
    /// <paramref name="playerDistance"/>: distance (m) to the nearest player's capsule (feet to 3 m up), <see cref="float.PositiveInfinity"/> for none.
    /// </summary>
    public static float Amount(in Settings s, Column c, float beyondGrid, float pointZ, float cameraDistance, float playerDistance)
    {
        if (playerDistance < s.PlayerRadius) return 0f;   // players, their weapons and what they hold are never hazed (owner 2026-12-13)
        float outside = c.Outside + beyondGrid;
        float above = s.Shell ? 0f : MathF.Max(pointZ - (c.RefFloor + s.HeightMargin), 0f);
        float h = SmoothStep(s.D0, s.D1, MathF.Max(outside, above)) * SmoothStep(s.Near0, s.Near1, cameraDistance);
        if (s.Shell)
        {
            // Weights stay within the old mask: a mixed column admits haze only above the floor clearance,
            // and only predominantly exterior columns can receive haze at floor height.
            float edge = SmoothStep(0.25f, 0.5f, c.Shell);
            float core = SmoothStep(0.75f, 1f, c.Shell);
            float height = SmoothStep(0f, ShellFeatherHeight, pointZ - (c.RefFloor + s.ShellHeight));
            float onShell = core + (1f - core) * edge * height;
            onShell += (1f - onShell) * SmoothStep(0f, s.Cell, beyondGrid);
            h = MathF.Max(h, onShell * SmoothStep(s.S0, s.S1, cameraDistance) * s.ShellMax / MathF.Max(s.Max, 0.01f));
        }
        return Math.Clamp(h * s.Max, 0f, 1f);
    }

    /// <summary>The sky's opacity: <c>haze.sky</c>, or the horizon band (strongest at the horizon, gone 0.35 up the unit direction) when that is more.</summary>
    public static float SkyAmount(in Settings s, float directionUp)
    {
        float band = s.Shell ? s.Horizon * (1f - SmoothStep(0f, 0.35f, directionUp)) / MathF.Max(s.Max, 0.01f) : 0f;
        return Math.Clamp(MathF.Max(s.Sky, band) * s.Max, 0f, 1f);
    }

    /// <summary>Distance from a point to a player's capsule (the segment from the feet to 3 m up; game space).</summary>
    public static float CapsuleDistance(Vector3 point, Vector3 feet, float height = 3f)
    {
        float z = Math.Clamp(point.Z - feet.Z, 0f, height);
        return Vector3.Distance(point, feet + new Vector3(0f, 0f, z));
    }
}
