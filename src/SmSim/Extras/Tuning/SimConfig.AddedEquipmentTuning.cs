using SmSim.Extras.AddedEquipment;

namespace SmSim.Extras.AddedEquipment
{
    /// <summary>
    /// tuning-panel M3e (brief tuning-panel v1; architect plan M3 section 2 "M3e"): the added equipment's tunables (smoke grenade, stealth field, overshield; Classic Extended only), each
    /// defaulting to the constant it replaced (<see cref="AddedEquipmentRules"/>, <c>Default*</c>). Every value is ours (no original evidence). Added content's own record: it lives under
    /// <c>Extras/</c>, sits on <see cref="SimConfig.AddedEquipmentTuning"/> and is hashed inside the added equipment's block (<see cref="AddedEquipmentRules.Hash"/>), never in the core
    /// <see cref="TuneConstants"/>, so an extras-off build has none of it and a faithful config hashes as before. The tuning panel edits it through the rows of <c>TuneCatalog.Extras.cs</c>.
    /// </summary>
    public sealed record AddedEquipmentTuning
    {
        /// <summary>Every value at its old constant.</summary>
        public static readonly AddedEquipmentTuning Default = new();

        /// <summary>The cloud's radius at full size (m).</summary>
        public float SmokeRadius { get; init; } = AddedEquipmentRules.DefaultSmokeRadius;
        /// <summary>The cloud's centre above the detonation point (m).</summary>
        public float SmokeLift { get; init; } = AddedEquipmentRules.DefaultSmokeLift;
        /// <summary>Seconds from the detonation to full size.</summary>
        public float SmokeGrowSeconds { get; init; } = AddedEquipmentRules.DefaultSmokeGrowSeconds;
        /// <summary>Seconds from the detonation while the cloud is opaque (read live, within each cloud's own lifetime).</summary>
        public float SmokeOpaqueSeconds { get; init; } = AddedEquipmentRules.DefaultSmokeOpaqueSeconds;
        /// <summary>Seconds from the detonation to the cloud's end (fixed in each cloud's end tick at its detonation).</summary>
        public float SmokeSeconds { get; init; } = AddedEquipmentRules.DefaultSmokeSeconds;
        /// <summary>The part of the cloud's radius that blocks sight (0..1).</summary>
        public float SmokeCoreFraction { get; init; } = AddedEquipmentRules.DefaultSmokeCoreFraction;
        /// <summary>The opacity a cloud must be above to block sight (0..1).</summary>
        public float SmokeBlockOpacity { get; init; } = AddedEquipmentRules.DefaultSmokeBlockOpacity;
        /// <summary>Metres within which two points always see each other, smoke or not.</summary>
        public float SmokeCloseSight { get; init; } = AddedEquipmentRules.DefaultSmokeCloseSight;
        /// <summary>Seconds the stealth field lasts from its release (fixed in each field's end tick).</summary>
        public float StealthSeconds { get; init; } = AddedEquipmentRules.DefaultStealthSeconds;
        /// <summary>Seconds after the stealth field's release within which an enemy kill makes the item ready again (read live).</summary>
        public float StealthKillWindow { get; init; } = AddedEquipmentRules.DefaultStealthKillWindow;
        /// <summary>Seconds the overshield layer lasts from its release (fixed in each layer's end tick).</summary>
        public float OvershieldSeconds { get; init; } = AddedEquipmentRules.DefaultOvershieldSeconds;
    }
}

namespace SmSim
{
    public sealed partial record SimConfig
    {
        /// <summary>
        /// tuning-panel M3e: the added equipment's tunables (<see cref="SmSim.Extras.AddedEquipment.AddedEquipmentTuning"/>; Classic Extended only). Hashed in the added equipment's block,
        /// which only Classic Extended writes; at the defaults that block is byte for byte the one of the constants.
        /// </summary>
        public AddedEquipmentTuning AddedEquipmentTuning { get; init; } = AddedEquipmentTuning.Default;
    }
}
