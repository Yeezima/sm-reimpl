namespace SmSim.Extras.AddedEquipment;

/// <summary>Why a stealth field ended (the server's log; the client learns only that it ended).</summary>
public enum StealthEnd : byte
{
    /// <summary>Its 8 s ran out.</summary>
    Expired = 1,
    /// <summary>The player started an attack (<see cref="StealthRules.AttackStarted"/>).</summary>
    Attack = 2,
    /// <summary>The player died (or left).</summary>
    Death = 3,
    /// <summary>A new round began.</summary>
    Round = 4,
    /// <summary>An enemy kill within the window while the field ran: the item is ready again and the field ends (the owner, 2026-12-14: "Reset ends the field").</summary>
    Kill = 5,
}

/// <summary>A stealth field: the server tick of its release (its start) and the tick it ends at the latest.</summary>
public readonly record struct StealthField(int Player, uint StartTick, uint EndTick);

/// <summary>
/// The stealth field's rules (stims-1213 T4; docs/added-content.md section 21; the owner 2026-12-13: "makes a player invisible and silent for 8 seconds with a 30 second cooldown. the cooldown is
/// refreshed if the player gets a kill within 8 seconds of activating the stealth field", "attacking ends it but make it so that using equipment does not end it"). Pure functions shared by the
/// world (<c>World.StealthStep</c>) and the tests.
/// </summary>
public static class StealthRules
{
    /// <summary>
    /// What attack, if any, the player started between <paramref name="before"/> and <paramref name="after"/> (one tick), besides a shot or a launched projectile (the world reads those from its
    /// shot events): a weapon charge starting, a melee strike starting (a new step, or the same step again), the bull rush or the jump pack's dash attack starting, a ground pound or sword slash
    /// dive starting, a remote detonation press. Null when none: reloading, switching, aiming, sprinting, jumping, hopping, rolling, using equipment, picking up and taking damage are no attack.
    /// </summary>
    public static string? AttackStarted(in PlayerState before, in PlayerState after)
    {
        if (!after.Alive) return null;
        if (after.Charging && !before.Charging) return "charge";
        if (after.MeleeStep > 0 && (before.MeleeStep == 0 || after.MeleeStep != before.MeleeStep || after.MeleeTime < before.MeleeTime)) return "melee";
        // The first movement tick can already resolve to a stop on a player or a wall.
        if (before.Rush == RushPhase.None && after.Rush != RushPhase.None) return "rush";
        if (before.Jump != JumpPhase.Dive && after.Jump == JumpPhase.Dive) return after.JumpSlash ? "slash" : "ground pound";
        if (after.DetonateHeld && !before.DetonateHeld) return "remote detonation";
        return null;
    }

    /// <summary>Whether a kill at <paramref name="killTick"/> falls in the field's kill window (from its start to <see cref="AddedEquipmentTuning.StealthKillWindow"/> s later, both ends in; read live: tuning-panel M3e).</summary>
    public static bool InKillWindow(in StealthField field, uint killTick, SimConfig c) =>
        killTick >= field.StartTick && killTick <= field.StartTick + (uint)AddedEquipmentRules.Ticks(c, c.AddedEquipmentTuning.StealthKillWindow);
}
