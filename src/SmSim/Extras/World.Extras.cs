namespace SmSim;

/// <summary>
/// The world's tick hook for added content (docs/added-content.md section 3): the one implementation of <see cref="ExtrasStep"/>, a dispatcher that calls each feature in a fixed
/// order; each feature returns at once unless its own gate holds in the match's config. The added equipment (stims-1213 T2, Classic Extended: smoke grenade, stealth field,
/// overshield) first, then Musou (its enemies, Musou Mode's war). The two never run in the same match (the added equipment's gate excludes the Musou flag).
/// </summary>
public sealed partial class World
{
    partial void ExtrasStep()
    {
        AddedEquipmentStep();   // Extras/AddedEquipment/World.AddedEquipment.cs
        MusouStep();   // Extras/Musou/World.Musou.cs
    }

    /// <summary>The added equipment's step (implemented in <c>Extras/AddedEquipment/</c>).</summary>
    partial void AddedEquipmentStep();

    /// <summary>Musou's step (implemented in <c>Extras/Musou/World.Musou.cs</c>).</summary>
    partial void MusouStep();
}
