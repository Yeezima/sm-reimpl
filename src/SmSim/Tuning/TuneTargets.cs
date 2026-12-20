namespace SmSim;

/// <summary>
/// tuning-panel M3 (plan m3-architect.md, interface commit M3-0): a composite list target names a part of an item, <c>wargear#part</c> (a strike of a melee combo: <c>sm_mp_melee_chainsword#light1</c>).
/// The separator is none of the characters keys and variant names use (<c>@</c> for a perk variant, <c>/</c> between key segments, <c>+</c> in variant names), so a composite name sits in a key's
/// target segment like a plain wargear name. Twins share a stem part by part (<see cref="TuneTwins.Stem"/>).
/// </summary>
public static class TuneTargets
{
    /// <summary>The separator between the wargear and its part.</summary>
    public const char Part = '#';

    static readonly char[] Reserved = [Part, '@', '/', '+'];

    /// <summary>The composite name of <paramref name="part"/> of <paramref name="wargear"/>; throws for an empty name or one holding <c>#</c>, <c>@</c>, <c>/</c> or <c>+</c>.</summary>
    public static string Compose(string wargear, string part)
    {
        if (string.IsNullOrEmpty(wargear) || wargear.IndexOfAny(Reserved) >= 0) throw new ArgumentException($"wargear name '{wargear}'", nameof(wargear));
        if (string.IsNullOrEmpty(part) || part.IndexOfAny(Reserved) >= 0) throw new ArgumentException($"part name '{part}'", nameof(part));
        return wargear + Part + part;
    }

    /// <summary>The wargear and the part of a composite name; a plain name gives itself and no part.</summary>
    public static (string Wargear, string? Part) Split(string name)
    {
        int i = name.IndexOf(Part, StringComparison.Ordinal);
        return i < 0 ? (name, null) : (name[..i], name[(i + 1)..]);
    }
}
