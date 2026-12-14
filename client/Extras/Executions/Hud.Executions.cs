using System;
using Godot;

namespace SmClient;

/// <summary>
/// Overshield tint shared by Warfront executions and Classic Extended equipment. The armour bar is modulated toward <see cref="OvershieldTint"/> using the layer's fraction and
/// <see cref="OvershieldShell.StrengthAt"/>, the same strength curve the shell uses. It returns to the movie's own colours when the layer expires.
/// No Execute text is drawn (owner 2026-11-25: the world-space red dot, <see cref="ExecutionMarker"/>, replaced the text prompt), so the X5a prompt seam (<c>ExecutionsHud</c>) stays empty.
/// </summary>
public sealed partial class Hud
{
    /// <summary>The armour bar's modulate at a full overshield and strength 1 (RGB; ours, the owner's "deeper blue armour HUD"; spec/behavior.md "camera, input, HUD and shield (X6)").</summary>
    public static readonly Color OvershieldTint = new(0.36f, 0.56f, 1f);

    /// <summary>The armour tint applied this frame (White: none; the self-test reads it).</summary>
    public Color ExecutionArmourTintLast { get; private set; } = White;
    /// <summary>The X6 test aids' overshield (a fraction of the cap; null: the own record's), for the tint only.</summary>
    public static float? ExecutionsTestOvershield { get; set; }
    /// <summary>The armour bar's tint hook has run (the movie's bar is drawn in this run).</summary>
    public bool ExecutionsTintCalled { get; private set; }

    /// <summary>The armour bar's modulate for <paramref name="shield"/> of <paramref name="shieldMax"/>: White at or under the bar, else toward <see cref="OvershieldTint"/> by the overshield's fraction.</summary>
    public static Color ArmourTintFor(float shield, float shieldMax) =>
        ArmourTintForFraction(ExecutionCameraMath.OvershieldFraction(shield, shieldMax));

    static Color ArmourTintForFraction(float fraction) => fraction > 0f
        ? White.Lerp(OvershieldTint, Math.Clamp(fraction * OvershieldShell.StrengthAt(fraction), 0f, 1f)) : White;

    partial void ExecutionsArmourTint(ref Color tint)
    {
        var d = Data;
        float fraction = ExecutionsTestOvershield ?? AddedEquipmentShieldFraction ?? ExecutionCameraMath.OvershieldFraction(d.Shield, d.ShieldMax);
        tint = d.Alive ? ArmourTintForFraction(Math.Clamp(fraction, 0f, 1f)) : White;
        ExecutionArmourTintLast = tint;
        ExecutionsTintCalled = true;
    }
}
