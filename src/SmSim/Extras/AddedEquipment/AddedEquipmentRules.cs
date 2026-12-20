using System.Numerics;

namespace SmSim.Extras.AddedEquipment;

/// <summary>
/// The added equipment's shared frame (stims-1213 T2, lead 58; owner 2026-12-13, agent-coordination decisions/2026-12-13-stims-stealth-smoke-design.md): three items that are not in
/// the 2011 game, offered in the one equipment slot beside the frag, blind grenade and stims of every Space Marine and Chaos class: the smoke grenade, the stealth field and the overshield.
/// <list type="bullet">
/// <item><see cref="On"/>: the Classic PvP Extended profile only (every flag of <see cref="ContentExtrasInfo.All"/>, the weather bit either way; phase 1 of the brief, Warfront is a later
/// phase). No flag of its own (the Extended bolter's precedent, docs/added-content.md section 18): <c>--content faithful</c>, Musou Mode, Warfront and a hand-made list get none.</item>
/// <item>The items are synthetic definitions (names <see cref="SmokeName"/>, <see cref="StealthName"/>, <see cref="OvershieldName"/>: ours, never install files), appended to the match config at
/// the load (<c>SmContent.Extras.AddedEquipment.AddedEquipmentItems</c>). Their behaviour lives in <c>Smoke/</c>, <c>Stealth/</c> and <c>Overshield/</c> beside this file (later tasks).</item>
/// <item>The tunables below are ours (the owner's request and the approved brief; no original evidence) and in the config hash (<see cref="Hash"/>) under the gate only. tuning-panel M3e: the
/// <c>Default*</c> values seed <see cref="AddedEquipmentTuning"/> (<see cref="SimConfig.AddedEquipmentTuning"/>), which the rules read and the tuning panel edits; game code never reads a
/// <c>Default*</c> constant (the customizer's card text and the item seeds aside). The cooldowns, the cloud limit and the fallback use stay constants.</item>
/// </list>
/// </summary>
public static class AddedEquipmentRules
{
    /// <summary>The frame's rules version, in the config hash under the gate (raise it when a rule of the added equipment changes). 2: the smoke cloud's sight rules (stims-1213 T3); 3: the stealth field's rules (T4); 4: the overshield's layer and its armour kept above the bar (T5); 5: the 4.5 m cloud (smoke brief v2); 6: the cloud 30 % bigger, 5.85 m (fog-glow-1218 T6).</summary>
    public const uint Version = 6;   // smoke brief v2: 4.5 m radius; 6: fog-glow-1218 T6, 5.85 m radius

    /// <summary>The smoke grenade's item name (ours; the <c>_mp_eq_</c> stem keeps the bot presets' name match usable).</summary>
    public const string SmokeName = "sr_mp_eq_smoke_grenade";
    /// <summary>The stealth field's item name (ours).</summary>
    public const string StealthName = "sr_mp_eq_stealth_field";
    /// <summary>The overshield's item name (ours).</summary>
    public const string OvershieldName = "sr_mp_eq_overshield";

    /// <summary>The three names in their order in the equipment lists (after the stims).</summary>
    public static readonly IReadOnlyList<string> Names = [SmokeName, StealthName, OvershieldName];

    // ---- Smoke grenade (brief: a cloud 9 m across, 11.7 m since fog-glow-1218 T6, grows 1 s, opaque to 14 s, gone at 15 s, at most 16; ours) ----
    /// <summary>The cloud's radius at full size (m): 11.7 m across (fog-glow-1218 T6, owner 2026-12-19: 30 % bigger than 4.5 m).</summary>
    public const float DefaultSmokeRadius = 5.85f;
    /// <summary>The cloud's centre above the detonation point (m).</summary>
    public const float DefaultSmokeLift = 1.2f;
    /// <summary>Seconds from the detonation to full size (it grows from nothing).</summary>
    public const float DefaultSmokeGrowSeconds = 1f;
    /// <summary>Seconds from the detonation while the cloud is opaque.</summary>
    public const float DefaultSmokeOpaqueSeconds = 14f;
    /// <summary>Seconds from the detonation to the cloud's end (it thins from <see cref="DefaultSmokeOpaqueSeconds"/>).</summary>
    public const float DefaultSmokeSeconds = 15f;
    /// <summary>Most clouds at once (the oldest goes).</summary>
    public const int MaxSmokeClouds = 16;
    /// <summary>The part of the cloud's radius that blocks sight (the opaque core; the soft rim outside it does not): a line passing closer to the centre than this is blocked (T3, ours).</summary>
    public const float DefaultSmokeCoreFraction = 0.85f;
    /// <summary>The opacity a cloud must be above to block sight (1 while opaque, thinning to 0 over the last second): it stops blocking halfway through its thinning, at 14.5 s (T3, ours).</summary>
    public const float DefaultSmokeBlockOpacity = 0.5f;
    /// <summary>Metres within which two points always see each other, smoke or not (arm's length inside a cloud; T3, ours).</summary>
    public const float DefaultSmokeCloseSight = 1.5f;

    // ---- Stealth field (owner: 8 s, 30 s cooldown, reset by a kill within 8 s) ----
    /// <summary>Seconds the field lasts from its release (the owner's "8 seconds").</summary>
    public const float DefaultStealthSeconds = 8f;
    /// <summary>The item's cooldown from its release (s; the owner's "30 second cooldown"): <c>ThrownSpec.Cooldown</c> of the item.</summary>
    public const float StealthCooldown = 30f;
    /// <summary>Seconds after the release within which an enemy kill makes the item ready again (the owner's "within 8 seconds of activating").</summary>
    public const float DefaultStealthKillWindow = 8f;

    // ---- Overshield (owner: "200% armor for 10 seconds", card "Extra shield = full armour", "1 per life") ----
    /// <summary>Seconds the overshield layer lasts from its release.</summary>
    public const float DefaultOvershieldSeconds = 10f;
    /// <summary>The item's cooldown from its release (s; ours, its duration: one use per life makes it moot, the own HUD times the layer by it as the stealth field's).</summary>
    public const float OvershieldCooldown = DefaultOvershieldSeconds;

    // ---- The self-use items' use when the config has no combat stim to borrow from ----
    /// <summary>Seconds from the press to the release when no stim lends its own (the install's stim: 0.2 of its 1.5 s clip; applied as ours).</summary>
    public const float FallbackRelease = 0.3f;
    /// <summary>Seconds the use blocks the weapon when no stim lends its own (the install's stim: 0.6 of its 1.5 s clip; applied as ours).</summary>
    public const float FallbackDuration = 0.9f;

    /// <summary>Whether the added equipment plays under <paramref name="extras"/>: the Classic PvP Extended profile (the weather bit either way), never Musou Mode or Warfront (phase 1).</summary>
    public static bool On(ContentExtras extras) =>
        ContentProfiles.ClassicPvp(extras) && (extras & ~ContentExtras.Weather) == (ContentExtras.All & ~ContentExtras.Weather);

    /// <summary>Whether <paramref name="name"/> is one of the three items.</summary>
    public static bool IsAdded(string? name) => name is not null && Names.Any(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));

    public static bool IsSmoke(ThrownSpec? t) => t is not null && t.Name.Equals(SmokeName, StringComparison.OrdinalIgnoreCase);
    public static bool IsStealth(ThrownSpec? t) => t is not null && t.Name.Equals(StealthName, StringComparison.OrdinalIgnoreCase);
    public static bool IsOvershield(ThrownSpec? t) => t is not null && t.Name.Equals(OvershieldName, StringComparison.OrdinalIgnoreCase);

    /// <summary>The index of the item named <paramref name="name"/> in <see cref="SimConfig.Thrown"/>, or -1.</summary>
    public static int IndexOf(SimConfig c, string name)
    {
        for (int i = 0; i < c.Thrown.Count; i++) if (c.Thrown[i].Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    /// <summary>Seconds of <paramref name="seconds"/> as whole ticks of <paramref name="c"/> (rounded; at least 1).</summary>
    public static int Ticks(SimConfig c, float seconds) => Math.Max(1, (int)MathF.Round(seconds * c.TickRate));

    /// <summary>The frame's block of the config hash (only under <see cref="On"/>; <c>SimConfig.Extras.cs</c>): the version and every tunable.</summary>
    public static void Hash(BinaryWriter w, SimConfig c)
    {
        w.Write("added-equipment"); w.Write(Version);
        var t = c.AddedEquipmentTuning;   // tuning-panel M3e: the tunables' values in force, in the order the constants were written (byte-identical at the defaults)
        w.Write(t.SmokeRadius); w.Write(t.SmokeLift); w.Write(t.SmokeGrowSeconds); w.Write(t.SmokeOpaqueSeconds); w.Write(t.SmokeSeconds); w.Write(MaxSmokeClouds);
        w.Write(t.SmokeCoreFraction); w.Write(t.SmokeBlockOpacity); w.Write(t.SmokeCloseSight);
        w.Write(t.StealthSeconds); w.Write(StealthCooldown); w.Write(t.StealthKillWindow);
        w.Write(t.OvershieldSeconds); w.Write(OvershieldCooldown);
    }
}

/// <summary>
/// A smoke cloud (stims-1213; the smoke task fills it): its <paramref name="Id"/> (a running number of the match), its <paramref name="Centre"/> at full size (game space, metres), the server
/// tick of its detonation and the tick it is gone. Its size and opacity at a tick follow <see cref="AddedEquipmentRules"/>.
/// </summary>
public readonly record struct SmokeCloud(ushort Id, Vector3 Centre, uint StartTick, uint EndTick);
