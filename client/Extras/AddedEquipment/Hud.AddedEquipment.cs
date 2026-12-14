using Godot;

namespace SmClient;

/// <summary>
/// The added equipment on the HUD (stims-1213 T6; the owner-approved mockups equip-ui-1213 06 and stims-1213 t6-mockups 01-03): the equipment column's state the networked view works out each
/// frame (<see cref="AddedEquipmentColumn"/>; null outside Classic Extended or with no added state) handed to the core column through <see cref="ExtrasEquipmentState"/>.
/// </summary>
public sealed partial class Hud
{
    /// <summary>This frame's column (own picture or null for the movie's, how many, timer label or null, seconds, picture alpha); null: the column as the core draws it.</summary>
    public (Texture2D? Picture, int Shown, string? Label, float Seconds, float Alpha)? AddedEquipmentColumn { get; set; }

    /// <summary>The own authoritative overshield fraction in Classic Extended, or null when using the original armour calculation.</summary>
    public float? AddedEquipmentShieldFraction { get; set; }

    partial void ExtrasEquipmentState(ref Texture2D? picture, ref int shown, ref string? label, ref float seconds, ref float alpha)
    {
        if (AddedEquipmentColumn is not { } c) return;
        picture = c.Picture; shown = c.Shown; label = c.Label; seconds = c.Seconds; alpha = c.Alpha;
    }
}
