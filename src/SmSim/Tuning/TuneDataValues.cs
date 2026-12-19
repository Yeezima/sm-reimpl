namespace SmSim;

/// <summary>
/// tuning-panel M2 (brief tuning-panel v1: "Original" is the build default, "with the SM1 data value marked where they differ"): the install's values that the owner's overrides replaced while the
/// config was built, so the panel can show them beside the build default (<see cref="TuneRow.DataValue"/>). Only what an override changed is kept: weapons by wargear name as the data give them
/// before <c>OwnerBalance</c> (the bolters' damage, the stalker bolter's armour head multiplier), and the throw's times before the owner's quicker throw.
/// <para>
/// Never in the config hash and never in an export or a promoted default (they hold changed values only). Equal to every other holder (as <see cref="CancelLive"/>), so it never makes two configs
/// differ: a config built with it equals one built without it, and every existing equality and hash pin holds.
/// </para>
/// </summary>
public sealed class TuneDataValues
{
    /// <summary>No override recorded: every data value is the config's own.</summary>
    public static readonly TuneDataValues None = new(new Dictionary<string, WeaponSpec>(StringComparer.OrdinalIgnoreCase), null, null);

    readonly IReadOnlyDictionary<string, WeaponSpec> _weapons;

    /// <summary>The throw's release before the owner's quicker throw (<see cref="SimConfig.ThrowRelease"/>), or null when no override changed it.</summary>
    public float? ThrowRelease { get; }
    /// <summary>The throw's duration before the owner's quicker throw (<see cref="SimConfig.ThrowDuration"/>), or null.</summary>
    public float? ThrowDuration { get; }

    TuneDataValues(IReadOnlyDictionary<string, WeaponSpec> weapons, float? throwRelease, float? throwDuration)
    {
        _weapons = weapons;
        ThrowRelease = throwRelease;
        ThrowDuration = throwDuration;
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
        return map.Count == 0 && throwRelease is null && throwDuration is null ? None : new TuneDataValues(map, throwRelease, throwDuration);
    }

    /// <summary>This holder with the throw's data times.</summary>
    public TuneDataValues WithThrow(float? release, float? duration) => release is null && duration is null && ReferenceEquals(this, None) ? None : new TuneDataValues(_weapons, release, duration);

    /// <summary>The data's weapon of this name when an override changed it, else null.</summary>
    public WeaponSpec? Weapon(string name) => _weapons.GetValueOrDefault(name);

    /// <summary>How many weapons an override changed.</summary>
    public int WeaponCount => _weapons.Count;

    public override bool Equals(object? obj) => obj is TuneDataValues;
    public override int GetHashCode() => 0;
}

public sealed partial record SimConfig
{
    /// <summary>
    /// tuning-panel M2: the install's values the owner's overrides replaced (<see cref="TuneDataValues"/>; the panel's SM1 data marker). Not hashed, equal across configs, carried by <c>with</c>.
    /// </summary>
    public TuneDataValues DataValues { get; init; } = TuneDataValues.None;
}
