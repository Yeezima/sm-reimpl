using System;
using System.Globalization;
using System.Numerics;
using SmSim;

namespace SmClient.Extras.MeleeOverhaul;

/// <summary>melee-1221 M2: what throws a corpse (<see cref="DeathFlingRules.Classify"/>).</summary>
public enum FlingKind
{
    /// <summary>No fling: today's push (Faithful, gunfire, a fall, the rollback switch).</summary>
    None,
    /// <summary>A light melee kill (the combo's light strikes).</summary>
    Melee,
    /// <summary>A heavy strike or charge (bull rush) kill.</summary>
    Heavy,
    /// <summary>A heavy combo's foot stomp (<see cref="MeleeStep.Stomp"/>): up and out.</summary>
    Stomp,
    /// <summary>A jump-pack landing or ground pound (<see cref="KillCause.JumpPack"/>): up and out.</summary>
    Pound,
    /// <summary>An explosion (a thrown item, a perk's blast, a weapon's splash): away from the centre. Classic PvP Extended only.</summary>
    Blast,
}

/// <summary>The killer's strike when the kill was noted (client view of its snapshot state): a heavy strike, the heavy combo's stomp, a charge.</summary>
public readonly record struct KillerStrike(bool Heavy, bool Stomp, bool Charge);

/// <summary>One throw: <paramref name="Out"/> along the hit and <paramref name="Up"/> straight up, m/s, given to every ragdoll body (ours).</summary>
public readonly record struct FlingShot(float Out, float Up);

/// <summary>
/// The death fling's values (melee-1221 M2; all **ours (estimate)**, tuned by flight on a flat floor without damping: distance = out x 2 up / g). A light melee kill
/// about 5 m, a heavy strike or charge about 7 m (the brief's "4-8 m along the hit"), the stomp and the pound more up than out (about 2 m high, 4.6 m out), a blast about
/// 7 m away from its centre. <see cref="Scale"/> multiplies every throw (<c>--death-fling-scale</c>, 0..3).
/// </summary>
public sealed record DeathFlingTuning
{
    public FlingShot Melee { get; init; } = new(7f, 3.5f);
    public FlingShot Heavy { get; init; } = new(8.6f, 4f);
    public FlingShot Stomp { get; init; } = new(3.5f, 6.5f);
    public FlingShot Pound { get; init; } = new(3.5f, 6.5f);
    public FlingShot Blast { get; init; } = new(8f, 4.5f);
    public float Scale { get; init; } = 1f;

    public static DeathFlingTuning Default { get; } = new();

    /// <summary>The most <see cref="Scale"/> may be.</summary>
    public const float MaxScale = 3f;

    /// <summary>The <c>--death-fling-scale</c> value: a number clamped to 0..<see cref="MaxScale"/>; missing or unreadable: 1.</summary>
    public static float ParseScale(string? text)
    {
        if (text is null || !float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || !float.IsFinite(v)) return 1f;
        return Math.Clamp(v, 0f, MaxScale);
    }

    public FlingShot Of(FlingKind kind) => kind switch
    {
        FlingKind.Melee => Melee,
        FlingKind.Heavy => Heavy,
        FlingKind.Stomp => Stomp,
        FlingKind.Pound => Pound,
        FlingKind.Blast => Blast,
        _ => default,
    };
}

/// <summary>
/// melee-1221 M2, the death fling (added content, client cosmetics only; owner-approved plan 2026-12-19 and brief melee-1221 v1): in Classic PvP Extended and Warfront a melee
/// or heavy-strike kill throws the ragdoll along the hit, a pound or stomp kill up and out, and (Classic PvP Extended only, owner: "Make corpses in extended classic PvP fly
/// away from the explosion that killed them") a blast kill away from the blast's centre. The throw replaces the original push (<c>NetworkView.DeathKick</c>) and adds no spin.
/// Gunfire, a fall out of the level, Faithful and Musou Mode alone keep today's push. Engine-free (game space: z up), tested in SmNet.Tests.
/// </summary>
public static class DeathFlingRules
{
    /// <summary>Rollback switch: <c>--no-death-fling</c> on the client keeps today's push everywhere.</summary>
    public const string OffFlag = "no-death-fling";
    /// <summary>Tuning switch: <c>--death-fling-scale &lt;f&gt;</c> multiplies every throw (0..3).</summary>
    public const string ScaleFlag = "death-fling-scale";
    /// <summary>The gravity the flight sums use (m/s²; Godot's default, which the ragdolls fall with).</summary>
    public const float Gravity = 9.81f;

    /// <summary>
    /// Whether the match flings: Classic PvP Extended and Warfront, never Faithful or Musou Mode alone, never with <paramref name="off"/>.
    /// Stand-in for M1's <c>ContentExtras.MeleeOverhaul</c> (not on main when M2 was written): the executions flag is set in exactly the same two profiles (the
    /// extended list and the Warfront profile). Integration replaces this one test with the M1 flag.
    /// </summary>
    public static bool Applies(ContentExtras extras, bool off) => !off && extras.HasFlag(ContentExtras.Executions);

    /// <summary>The fling a kill gets: its cause, whether the weapon's shot explodes (<paramref name="blastWeapon"/>) and the killer's strike when the kill was noted.</summary>
    public static FlingKind Classify(ContentExtras extras, bool off, KillCause cause, bool blastWeapon, KillerStrike strike)
    {
        if (!Applies(extras, off)) return FlingKind.None;
        switch (cause)
        {
            case KillCause.Melee:
                return strike.Stomp ? FlingKind.Stomp : strike.Heavy || strike.Charge ? FlingKind.Heavy : FlingKind.Melee;
            case KillCause.JumpPack:
                return FlingKind.Pound;
            case KillCause.Thrown or KillCause.Perk:
                return BlastFlings(extras) ? FlingKind.Blast : FlingKind.None;
            case KillCause.Weapon:
                return blastWeapon && BlastFlings(extras) ? FlingKind.Blast : FlingKind.None;   // gunfire keeps today's push
            default:
                return FlingKind.None;
        }
    }

    /// <summary>The blast fling is Classic PvP Extended's (the owner's words name it); Warfront keeps today's blast push.</summary>
    static bool BlastFlings(ContentExtras extras) => !extras.HasFlag(ContentExtras.Warfront) && !extras.HasFlag(ContentExtras.Musou);

    /// <summary>
    /// The throw (game space, m/s): <see cref="FlingShot.Out"/> along the hit's horizontal direction (<paramref name="hit"/>, the server's kill direction: melee from the attacker,
    /// a blast or pound from its point to the body) plus <see cref="FlingShot.Up"/> straight up, times the scale. A hit with no horizontal part (straight down or up, or none) uses
    /// <paramref name="fallback"/>'s (away from the killer or backward from the facing); with neither, the throw is straight up.
    /// </summary>
    public static Vector3 Velocity(FlingKind kind, Vector3 hit, Vector3 fallback, DeathFlingTuning tuning)
    {
        if (kind == FlingKind.None) return Vector3.Zero;
        var shot = tuning.Of(kind);
        var flat = Horizontal(hit);
        if (flat == Vector3.Zero) flat = Horizontal(fallback);
        return (flat * shot.Out + Vector3.UnitZ * shot.Up) * tuning.Scale;
    }

    static Vector3 Horizontal(Vector3 v)
    {
        var flat = new Vector3(v.X, v.Y, 0f);
        float length = flat.Length();
        return length > 0.05f && float.IsFinite(length) ? flat / length : Vector3.Zero;
    }

    /// <summary>The flight's horizontal distance on a flat floor without damping (m): out x 2 up / g.</summary>
    public static float FlightDistance(Vector3 v) => v.Z <= 0f ? 0f : new Vector2(v.X, v.Y).Length() * 2f * v.Z / Gravity;

    /// <summary>The flight's highest point above the start (m): up² / 2g.</summary>
    public static float PeakHeight(Vector3 v) => v.Z <= 0f ? 0f : v.Z * v.Z / (2f * Gravity);
}
