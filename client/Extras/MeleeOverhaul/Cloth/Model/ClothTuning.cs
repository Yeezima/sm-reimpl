using System;
using System.Collections.Generic;
using SmSim;

namespace SmClient.Extras.MeleeOverhaul.Cloth;

/// <summary>
/// One row of the cloth-whip table (melee overhaul M3; every value **ours**, kind ours in spec/behavior.md "Cloth whip"). Units: per second for the pulls and the drag,
/// metres for the leash, plain factors otherwise.
/// </summary>
/// <param name="Mesh">The piece's mesh name prefix the row is for ("" for the default row).</param>
/// <param name="Pull">How hard a particle at the hang point is pulled back to its place in the animated pose, per second (higher: stiffer, less whip).</param>
/// <param name="TipLoose">Share of <paramref name="Pull"/> the deepest particle loses (0: the whole cloth as stiff as its top; 1: the tip free).</param>
/// <param name="Drag">Velocity lost per second (air drag).</param>
/// <param name="Lag">How much of the body's own movement the free particles do not follow at once (1: they stay where they were in the world; above 1 they are
/// thrown the other way, the whip; below 1 they ride along).</param>
/// <param name="Gravity">Gravity scale.</param>
/// <param name="Leash">Farthest a particle may lag behind its place in the animated pose, metres per link of depth.</param>
/// <param name="Iterations">Link-solving passes per step.</param>
public readonly record struct ClothTuningRow(string Mesh, float Pull, float TipLoose, float Drag, float Lag, float Gravity, float Leash, int Iterations);

/// <summary>The per-piece cloth-whip table, the feature's switch and its level-of-detail rule (melee overhaul M3; engine-free).</summary>
public static class ClothTuning
{
    /// <summary>The default row: lively tabards and belts that whip hard on strikes, rolls and jump-pack bursts and settle in about half a second.</summary>
    public static readonly ClothTuningRow Default = new("", Pull: 7f, TipLoose: 0.75f, Drag: 1.6f, Lag: 1.3f, Gravity: 1f, Leash: 0.16f, Iterations: 2);

    /// <summary>Per mesh (prefix match, first wins): the Space Wolves fur is heavier and stiffer; the rest use <see cref="Default"/>.</summary>
    public static readonly IReadOnlyList<ClothTuningRow> Rows =
    [
        new("sm_armour_mp_spacewolves_cloth", Pull: 10f, TipLoose: 0.6f, Drag: 2.4f, Lag: 1.15f, Gravity: 1f, Leash: 0.12f, Iterations: 2),
        Default with { Mesh = "sm_armour_mp_veteran_belt" },
        Default with { Mesh = "sm_armour_mp_relic_belt" },
        Default with { Mesh = "sm_armour_mp_damage_belt" },
        Default with { Mesh = "sm_armour_blacktemp_belt" },
        Default with { Mesh = "sm_armour_mp_dlc2_set2_torso" },
    ];

    /// <summary>The row for a piece whose mesh (or package) is <paramref name="mesh"/>.</summary>
    public static ClothTuningRow For(string mesh)
    {
        foreach (var row in Rows) if (mesh.StartsWith(row.Mesh, StringComparison.OrdinalIgnoreCase)) return row;
        return Default;
    }

    /// <summary>Beyond this distance from the camera (metres) a character's cloth is drawn rigid and not simulated (**ours**: frame-time guard).</summary>
    public const float SimulateDistance = 40f;
    /// <summary>Longest step simulated at once (seconds); a longer frame is cut into steps of at most this, up to <see cref="MaxSteps"/>.</summary>
    public const float MaxStep = 1f / 60f;
    public const int MaxSteps = 3;
    /// <summary>A hang point that moved farther than this in one frame (metres: a respawn, a teleport) restarts the cloth at rest.</summary>
    public const float TeleportDistance = 3f;

    /// <summary>
    /// Whether the cloth whips in a match with <paramref name="extras"/>: Extended and Warfront (the brief), never the faithful game, never Musou Mode alone.
    /// Keyed on the melee overhaul's own flag (<see cref="ContentExtras.MeleeOverhaul"/>, melee M1; set in exactly those two profiles); the executions flag alone
    /// does not whip (melee-1221 integration, 2026-12-21). <paramref name="rollback"/>: <c>--no-cloth-whip</c>.
    /// </summary>
    public static bool On(ContentExtras extras, bool rollback) => !rollback && (extras & ContentExtras.MeleeOverhaul) != 0;

    /// <summary>The band past <see cref="SimulateDistance"/> a simulated character stays simulated in (metres; **ours**, melee repair g2, review-1 R11: no skin swap and restart on every crossing).</summary>
    public const float Hysteresis = 4f;

    /// <summary>
    /// Whether a character <paramref name="distance"/> metres from the camera is simulated this frame: within <see cref="SimulateDistance"/>, or within it plus <see cref="Hysteresis"/> while it was
    /// simulated the frame before (<paramref name="wasNear"/>).
    /// </summary>
    public static bool Simulates(float distance, bool wasNear = false) => distance <= SimulateDistance + (wasNear ? Hysteresis : 0f);

    /// <summary>The steps a frame of <paramref name="delta"/> seconds is cut into (0 for none) and each step's length.</summary>
    public static (int Steps, float Step) Steps(double delta)
    {
        if (!(delta > 0)) return (0, 0f);
        int steps = Math.Clamp((int)Math.Ceiling(delta / MaxStep - 1e-6), 1, MaxSteps);
        return (steps, (float)Math.Min(delta / steps, MaxStep));
    }
}
