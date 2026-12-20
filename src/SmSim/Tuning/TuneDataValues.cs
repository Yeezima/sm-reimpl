namespace SmSim;

/// <summary>
/// tuning-panel M2 (brief tuning-panel v1: "Original" is the build default, "with the SM1 data value marked where they differ"): the install's values that the owner's overrides replaced while the
/// config was built, so the panel can show them beside the build default (<see cref="TuneRow.DataValue"/>). Only what an override changed is kept: weapons by wargear name as the data give them
/// before <c>OwnerBalance</c> (the bolters' damage, the stalker bolter's armour head multiplier), and the throw's times before the owner's quicker throw. tuning-panel M3c: the ground speeds, their
/// acceleration cap and the jump packs before the owner's movement scale (<c>MovementScale</c>, × 0.9; <see cref="Speeds"/>, <see cref="JumpPack"/>).
/// <para>
/// Never in the config hash and never in an export or a promoted default (they hold changed values only). Equal to every other holder (as <see cref="CancelLive"/>), so it never makes two configs
/// differ: a config built with it equals one built without it, and every existing equality and hash pin holds.
/// </para>
/// </summary>
public sealed class TuneDataValues
{
    // before None: static fields initialise in this order
    static readonly IReadOnlyDictionary<string, JumpPackSpec> EmptyPacks = new Dictionary<string, JumpPackSpec>(StringComparer.OrdinalIgnoreCase);

    /// <summary>No override recorded: every data value is the config's own.</summary>
    public static readonly TuneDataValues None = new(new Dictionary<string, WeaponSpec>(StringComparer.OrdinalIgnoreCase), null, null, null, EmptyPacks);

    readonly IReadOnlyDictionary<string, WeaponSpec> _weapons;
    readonly IReadOnlyDictionary<string, JumpPackSpec> _packs;

    /// <summary>The throw's release before the owner's quicker throw (<see cref="SimConfig.ThrowRelease"/>), or null when no override changed it.</summary>
    public float? ThrowRelease { get; }
    /// <summary>The throw's duration before the owner's quicker throw (<see cref="SimConfig.ThrowDuration"/>), or null.</summary>
    public float? ThrowDuration { get; }

    /// <summary>tuning-panel M3c: the ground speeds and acceleration cap before the owner's movement scale, or null when no scale changed them.</summary>
    public TuneDataSpeeds? Speeds { get; }

    TuneDataValues(IReadOnlyDictionary<string, WeaponSpec> weapons, float? throwRelease, float? throwDuration, TuneDataSpeeds? speeds, IReadOnlyDictionary<string, JumpPackSpec> packs)
    {
        _weapons = weapons;
        ThrowRelease = throwRelease;
        ThrowDuration = throwDuration;
        Speeds = speeds;
        _packs = packs;
    }

    /// <summary>
    /// A holder of the data's weapons that differ from the built ones (<paramref name="data"/> and <paramref name="built"/> in the same order, as <c>OwnerBalance</c> keeps the indices; a weapon equal in
    /// both is not kept) and the throw's data times (null: unchanged).
    /// </summary>
    public static TuneDataValues Of(IReadOnlyList<WeaponSpec> data, IReadOnlyList<WeaponSpec> built, float? throwRelease = null, float? throwDuration = null)
    {
        var map = new Dictionary<string, WeaponSpec>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < data.Count && i < built.Count; i++)
            if (string.Equals(data[i].Name, built[i].Name, StringComparison.OrdinalIgnoreCase) && !data[i].Equals(built[i])) map[data[i].Name] = data[i];
        return map.Count == 0 && throwRelease is null && throwDuration is null ? None : new TuneDataValues(map, throwRelease, throwDuration, null, EmptyPacks);
    }

    /// <summary>This holder with the throw's data times.</summary>
    public TuneDataValues WithThrow(float? release, float? duration) =>
        release is null && duration is null && ReferenceEquals(this, None) ? None : new TuneDataValues(_weapons, release, duration, Speeds, _packs);

    /// <summary>
    /// tuning-panel M3c: this holder with the movement of <paramref name="data"/> (the config before the owner's movement scale; null: no scale applied, this holder unchanged) where it differs
    /// from <paramref name="built"/>: the ground speeds and acceleration cap (<see cref="Speeds"/>), and each jump pack (by name, in the same order: the scale keeps the indices) that differs.
    /// </summary>
    public TuneDataValues WithMovement(SimConfig? data, SimConfig built)
    {
        if (data is null) return this;
        var speeds = TuneDataSpeeds.Of(data);
        if (speeds == TuneDataSpeeds.Of(built)) speeds = null;
        var packs = new Dictionary<string, JumpPackSpec>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < data.JumpPacks.Count && i < built.JumpPacks.Count; i++)
            if (string.Equals(data.JumpPacks[i].Name, built.JumpPacks[i].Name, StringComparison.OrdinalIgnoreCase) && !data.JumpPacks[i].Equals(built.JumpPacks[i]))
                packs.TryAdd(data.JumpPacks[i].Name, data.JumpPacks[i]);
        if (speeds is null && packs.Count == 0) return this;
        return new TuneDataValues(_weapons, ThrowRelease, ThrowDuration, speeds, packs.Count == 0 ? EmptyPacks : packs);
    }

    /// <summary>tuning-panel M3c: the data's jump pack of this name when the owner's movement scale changed it, else null.</summary>
    public JumpPackSpec? JumpPack(string name) => _packs.GetValueOrDefault(name);

    /// <summary>The data's weapon of this name when an override changed it, else null.</summary>
    public WeaponSpec? Weapon(string name) => _weapons.GetValueOrDefault(name);

    /// <summary>How many weapons an override changed.</summary>
    public int WeaponCount => _weapons.Count;

    public override bool Equals(object? obj) => obj is TuneDataValues;
    public override int GetHashCode() => 0;
}

/// <summary>
/// tuning-panel M3c: the ground speeds and their acceleration cap as the data give them (before <c>MovementScale</c>), for the Movement tab's SM1 data marker (<see cref="TuneDataValues.Speeds"/>).
/// </summary>
public sealed record TuneDataSpeeds(float Run, float Strafe, float Back, float Sprint, float AimRun, float AimStrafe, float AimBack, float MaxAcceleration)
{
    /// <summary>The speeds of a config.</summary>
    public static TuneDataSpeeds Of(SimConfig c) => new(c.RunSpeed, c.StrafeSpeed, c.BackSpeed, c.SprintSpeed, c.AimRunSpeed, c.AimStrafeSpeed, c.AimBackSpeed, c.MaxAcceleration);
}

public sealed partial record SimConfig
{
    /// <summary>
    /// tuning-panel M2: the install's values the owner's overrides replaced (<see cref="TuneDataValues"/>; the panel's SM1 data marker). Not hashed, equal across configs, carried by <c>with</c>.
    /// </summary>
    public TuneDataValues DataValues { get; init; } = TuneDataValues.None;
}
