using System.Numerics;

namespace SmSim;

/// <summary>The weapon stance a muzzle row is for (<see cref="MuzzleTable.StanceOf"/>): the hip carry, aim mode, or the heavy bolter's brace.</summary>
public enum MuzzleStance : byte { Hip = 0, Aimed = 1, Braced = 2 }

/// <summary>
/// One muzzle position (barrel-shots-1213; <see cref="BarrelShots.Muzzle"/>): for a race, weapon family (<see cref="MuzzleTable.Rifle"/>, <see cref="MuzzleTable.Pistol"/>,
/// <see cref="MuzzleTable.Heavy"/>, <see cref="MuzzleTable.Lascannon"/>) and stance, the barrel's end as an offset in the view frame (X right, Y forward along the view, Z up, metres) from a
/// pivot <paramref name="PivotHeight"/> metres above the feet. The view's pitch turns the offset about the pivot only within -<paramref name="MaxPitchDown"/> to +<paramref name="MaxPitchUp"/> degrees
/// (the arms' reach; past it the gun stays at the limit while the aim point still follows the crosshair).
/// </summary>
public sealed record MuzzleRow(Race Race, string Family, MuzzleStance Stance, Vector3 Offset, float PivotHeight, float MaxPitchUp, float MaxPitchDown)
{
    /// <summary>Writes the row for a config hash.</summary>
    internal void Write(BinaryWriter w)
    {
        w.Write((byte)Race); w.Write(Family ?? ""); w.Write((byte)Stance);
        w.Write(Offset.X); w.Write(Offset.Y); w.Write(Offset.Z); w.Write(PivotHeight); w.Write(MaxPitchUp); w.Write(MaxPitchDown);
    }
}

/// <summary>
/// The muzzle table (barrel-shots-1213, owner 2026-12-13 "Real path from barrel"): where each race's gun leaves its shots, per weapon family and stance. The single place the measured numbers go
/// (task T0 measures the drawn <c>fx_Muzzle</c> locator per row with the client's muzzle probe; numbers only, no original bytes).
/// <para>
/// **PROVISIONAL**: every value in <see cref="Defaults"/> is a hand estimate (kind estimate, confidence low) chosen to sit near a marine's right shoulder at the sim's own body scale
/// (<see cref="SimConfig.EyeHeight"/> 1.6 m), not a measurement. T0's numbers replace them; raise <see cref="BarrelShots.Version"/> with any change (the table is hashed). Lateral offsets stay
/// at or under <see cref="SimConfig.CapsuleRadius"/> - 0.05 m (0.40 m) so a flat wall beside a player never takes every shot (plan section 3, wall hugging).
/// </para>
/// Families (<see cref="FamilyOf"/>): a lascannon by name (<see cref="LascannonTapTuning.IsLascannon"/>), else the pistol slot, else a heavy class's primary, else rifle. A body without a row
/// (a missing race or family, or a body with its own shot-origin cut or capsule: the Musou Dreadnought) keeps the camera-ray rule (<see cref="Combat.ShotOrigin"/>).
/// </summary>
public static class MuzzleTable
{
    public const string Rifle = "rifle", Pistol = "pistol", Heavy = "heavy", Lascannon = "lascannon";

    /// <summary>The arms' pitch reach shared by every provisional row, degrees (estimate: the muzzle probe's range of -60 to +80 degrees).</summary>
    public const float DefaultPitchUp = 80f, DefaultPitchDown = 60f;

    static IEnumerable<MuzzleRow> RowsFor(Race race) =>
    [
        // PROVISIONAL (hand estimates, not measured; T0 replaces them). Offset = (right, forward, up) from the pivot, metres.
        new(race, Rifle, MuzzleStance.Hip, new Vector3(0.25f, 0.70f, -0.05f), 1.45f, DefaultPitchUp, DefaultPitchDown),
        new(race, Rifle, MuzzleStance.Aimed, new Vector3(0.20f, 0.75f, 0.05f), 1.50f, DefaultPitchUp, DefaultPitchDown),
        new(race, Pistol, MuzzleStance.Hip, new Vector3(0.30f, 0.55f, -0.05f), 1.45f, DefaultPitchUp, DefaultPitchDown),
        new(race, Pistol, MuzzleStance.Aimed, new Vector3(0.20f, 0.65f, 0.05f), 1.50f, DefaultPitchUp, DefaultPitchDown),
        new(race, Heavy, MuzzleStance.Hip, new Vector3(0.30f, 0.80f, -0.10f), 1.30f, DefaultPitchUp, DefaultPitchDown),
        new(race, Heavy, MuzzleStance.Aimed, new Vector3(0.25f, 0.85f, 0.00f), 1.35f, DefaultPitchUp, DefaultPitchDown),
        new(race, Heavy, MuzzleStance.Braced, new Vector3(0.20f, 0.95f, 0.00f), 1.30f, DefaultPitchUp, DefaultPitchDown),
        new(race, Lascannon, MuzzleStance.Hip, new Vector3(0.30f, 0.90f, 0.00f), 1.55f, DefaultPitchUp, DefaultPitchDown),
        new(race, Lascannon, MuzzleStance.Aimed, new Vector3(0.25f, 0.95f, 0.05f), 1.55f, DefaultPitchUp, DefaultPitchDown),
    ];

    /// <summary>The default rows (PROVISIONAL, see the class): Space Marines, Chaos and Orks alike until measured. One shared instance, so configs built from defaults compare equal.</summary>
    public static readonly IReadOnlyList<MuzzleRow> Defaults = Array.AsReadOnly(RowsFor(Race.SpaceMarines).Concat(RowsFor(Race.Chaos)).Concat(RowsFor(Race.Orks)).ToArray());

    /// <summary>The family of the weapon <paramref name="weapon"/> in <paramref name="s"/>'s hand (see the class).</summary>
    public static string FamilyOf(SimConfig c, PlayerState s, WeaponSpec weapon)
    {
        if (LascannonTapTuning.IsLascannon(weapon)) return Lascannon;
        if (s.Slot == WeaponSlot.Pistol) return Pistol;
        if (s.Slot == WeaponSlot.Ranged && Loadouts.ClassOf(c, s.Class)?.Role == "heavy") return Heavy;
        return Rifle;
    }

    /// <summary>The stance of <paramref name="s"/>: braced (any brace phase), else aim mode, else the hip.</summary>
    public static MuzzleStance StanceOf(PlayerState s) => s.Brace != BracePhase.None ? MuzzleStance.Braced : s.Aiming ? MuzzleStance.Aimed : MuzzleStance.Hip;

    /// <summary>
    /// The row for <paramref name="s"/> with the weapon in its hand under <paramref name="c"/> (<see cref="SimConfig.Muzzles"/>), or null: no weapon in hand, a body with its own shot-origin cut or capsule
    /// (the Dreadnought), or no row for its race and family. A missing stance falls back to Aimed, then Hip.
    /// </summary>
    public static MuzzleRow? Row(SimConfig c, PlayerState s)
    {
        if (Loadouts.InHand(c, s) is not { } weapon) return null;
        var body = c.For(s.Class);
        if (body.MaxShotOriginOffset != c.MaxShotOriginOffset || body.CapsuleRadius != c.CapsuleRadius) return null;   // a walker's body (the Musou Dreadnought): the camera-ray rule
        var race = Races.Of(c, s.Class, s.Team);
        string family = FamilyOf(c, s, weapon);
        var stance = StanceOf(s);
        var rows = c.Muzzles;
        if (rows is null) return null;
        for (var want = stance; ; want = want == MuzzleStance.Braced ? MuzzleStance.Aimed : MuzzleStance.Hip)
        {
            for (int i = 0; i < rows.Count; i++)
                if (rows[i] is { } r && r.Race == race && r.Stance == want && string.Equals(r.Family, family, StringComparison.Ordinal)) return r;
            if (want == MuzzleStance.Hip) return null;
        }
    }

    /// <summary>Writes the rows for a config hash.</summary>
    internal static void Write(BinaryWriter w, IReadOnlyList<MuzzleRow>? rows)
    {
        w.Write(rows?.Count ?? 0);
        foreach (var r in rows ?? []) r.Write(w);
    }
}
