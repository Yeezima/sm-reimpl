namespace SmSim;

public sealed partial record SimConfig
{
    /// <summary>
    /// Host rules M1: the Classic PvP host rules this match runs (<see cref="RuleSet.Apply"/> sets them with the fields they change). Hashed as <c>"rules"</c> and the canonical
    /// bytes (<see cref="RuleSetCodec"/>) only when not <see cref="RuleSet.Default"/>, so every existing hash is unchanged; a client that did not apply the set its server sent
    /// in the Challenge has another hash and is refused. Read by <see cref="Loadouts.Body"/> (max armour, armour regeneration) and <see cref="Loadouts.PerkIndex"/> (perks).
    /// </summary>
    public RuleSet Rules { get; init; } = RuleSet.Default;
}
