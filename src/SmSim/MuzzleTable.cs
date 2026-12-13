using System.Numerics;

namespace SmSim;

/// <summary>The weapon stance a muzzle row is for (<see cref="MuzzleTable.StanceOf"/>): the hip carry, aim mode, or the heavy bolter's brace.</summary>
public enum MuzzleStance : byte { Hip = 0, Aimed = 1, Braced = 2 }

/// <summary>
/// One muzzle position (barrel-shots-1213; <see cref="BarrelShots.Muzzle"/>): for a race, weapon family (<see cref="MuzzleTable.FamilyOf"/>) and stance, the barrel's end as an offset in the view
/// frame (X right, Y forward along the view, Z up, metres) from a pivot <paramref name="PivotHeight"/> metres above the feet. The offset turns about the pivot by the view's pitch clamped to
/// -<paramref name="MaxPitchDown"/>..+<paramref name="MaxPitchUp"/> degrees and multiplied by <paramref name="PitchGain"/> (the drawn gun pitches a little more or less than the view).
/// </summary>
public sealed record MuzzleRow(Race Race, string Family, MuzzleStance Stance, Vector3 Offset, float PivotHeight, float MaxPitchUp, float MaxPitchDown, float PitchGain = 1f)
{
    /// <summary>Writes the row for a config hash.</summary>
    internal void Write(BinaryWriter w)
    {
        w.Write((byte)Race); w.Write(Family ?? ""); w.Write((byte)Stance);
        w.Write(Offset.X); w.Write(Offset.Y); w.Write(Offset.Z); w.Write(PivotHeight); w.Write(MaxPitchUp); w.Write(MaxPitchDown); w.Write(PitchGain);
    }
}

/// <summary>
/// The muzzle table (barrel-shots-1213, owner 2026-12-13 "Real path from barrel"): where each race's gun leaves its shots, per weapon family and stance.
/// <para>
/// **Measured** (task T0, 2026-12-13; owner's pick "Variant B"): the drawn <c>fx_Muzzle</c> locator of the original weapon models on the original rigs, logged by the client's muzzle probe
/// (<c>--muzzle-probe</c>, <c>--muzzle-probe-sweep</c>) against the eye (feet + 1.6 m) over view pitches -60..+80 degrees, and fitted by least squares to this model (ours: kind estimate). Numbers
/// only, no original bytes. Standing error per row: mean 0.04-0.09 m and p95 0.07-0.17 m for 26 of 30 rows; lascannon aimed (mean 0.102, p95 0.22-0.25) and launcher aimed (p95 0.35-0.36) are
/// marginal and accepted by the owner. Moving, evading and airborne poses are not modelled (0.1-0.8 m). Raise <see cref="BarrelShots.Version"/> with any change (the table is hashed).
/// </para>
/// <para>
/// No Ork rows (owner 2026-12-13: "skip orks for this work"): the Ork boy's drawn gun hardly follows the view pitch, so Ork bodies keep the camera-ray rule, as the Dreadnought does. The Classic
/// autocannon (<see cref="Autocannon"/>, Extended only) was measured by T2 with the same probe and fit (hip and aimed; it has no brace, a braced stance falls back to aimed). Lateral offsets are used up to <see cref="SimConfig.CapsuleRadius"/> - 0.05 m (<see cref="BarrelShots.Muzzle"/>; the
/// wall-hug bound bites on the Chaos rifle hip row and the heavy bolter's braced rows by 0.01-0.04 m).
/// </para>
/// A body without a row (a missing race, family or weapon, or a body with its own shot-origin cut or capsule: the Musou Dreadnought) keeps the camera-ray rule (<see cref="Combat.ShotOrigin"/>).
/// </summary>
public static class MuzzleTable
{
    public const string Rifle = "rifle", Pistol = "pistol", Heavy = "heavy", Lascannon = "lascannon", Plasma = "plasma", PlasmaCannon = "plasmacannon", Melta = "melta", Launcher = "launcher",
        Autocannon = "autocannon";

    /// <summary>The measured rows (T0's variant B; trailing comments: the standing fit error and sample count).</summary>
    public static readonly IReadOnlyList<MuzzleRow> Defaults = Array.AsReadOnly(new MuzzleRow[]
    {
        // The autocannon (T2, 2026-12-13, run lead57-t2-ac1, the same probe and fit; Classic Extended: no brace, so hip and aimed only)
        new(Race.Chaos, Autocannon, MuzzleStance.Aimed, new Vector3(0.344f, 1.558f, 0.175f), 1.523f, 70f, 55f, 1.10f),   // still mean 0.045 p95 0.072 m, n 543
        new(Race.Chaos, Autocannon, MuzzleStance.Hip, new Vector3(0.342f, 1.404f, -0.005f), 1.271f, 80f, 55f, 1.00f),   // still mean 0.055 p95 0.116 m, n 1267
        new(Race.SpaceMarines, Autocannon, MuzzleStance.Aimed, new Vector3(0.344f, 1.558f, 0.173f), 1.522f, 70f, 55f, 1.10f),   // still mean 0.048 p95 0.091 m, n 540
        new(Race.SpaceMarines, Autocannon, MuzzleStance.Hip, new Vector3(0.343f, 1.404f, -0.006f), 1.272f, 80f, 55f, 1.00f),   // still mean 0.055 p95 0.118 m, n 1224
        new(Race.Chaos, Heavy, MuzzleStance.Aimed, new Vector3(0.352f, 1.119f, -0.095f), 1.284f, 70f, 45f, 1.20f),   // still mean 0.057 p95 0.150 m, n 1172
        new(Race.Chaos, Heavy, MuzzleStance.Braced, new Vector3(0.425f, 1.186f, -0.121f), 1.182f, 80f, 45f, 0.90f),   // still mean 0.062 p95 0.123 m, n 478
        new(Race.Chaos, Heavy, MuzzleStance.Hip, new Vector3(0.353f, 1.125f, -0.065f), 1.274f, 80f, 50f, 1.00f),   // still mean 0.060 p95 0.148 m, n 1850
        new(Race.Chaos, Lascannon, MuzzleStance.Aimed, new Vector3(0.345f, 1.665f, 0.094f), 1.306f, 70f, 50f, 1.20f),   // still mean 0.102 p95 0.252 m, n 1106
        new(Race.Chaos, Lascannon, MuzzleStance.Hip, new Vector3(0.396f, 1.794f, 0.219f), 1.494f, 80f, 55f, 1.00f),   // still mean 0.091 p95 0.170 m, n 2691
        new(Race.Chaos, Launcher, MuzzleStance.Aimed, new Vector3(0.352f, 1.046f, 0.246f), 1.530f, 70f, 55f, 1.05f),   // still mean 0.087 p95 0.348 m, n 552
        new(Race.Chaos, Launcher, MuzzleStance.Hip, new Vector3(0.375f, 1.030f, 0.137f), 1.506f, 80f, 55f, 1.00f),   // still mean 0.074 p95 0.158 m, n 1214
        new(Race.Chaos, Melta, MuzzleStance.Aimed, new Vector3(0.351f, 1.174f, 0.268f), 1.524f, 70f, 55f, 1.10f),   // still mean 0.048 p95 0.113 m, n 603
        new(Race.Chaos, Melta, MuzzleStance.Hip, new Vector3(0.379f, 1.150f, 0.161f), 1.500f, 80f, 55f, 1.00f),   // still mean 0.067 p95 0.140 m, n 926
        new(Race.Chaos, Pistol, MuzzleStance.Aimed, new Vector3(0.052f, 1.490f, 0.243f), 1.541f, 70f, 50f, 0.95f),   // still mean 0.071 p95 0.151 m, n 915
        new(Race.Chaos, Pistol, MuzzleStance.Hip, new Vector3(0.054f, 1.491f, 0.269f), 1.532f, 80f, 55f, 0.80f),   // still mean 0.061 p95 0.109 m, n 1988
        new(Race.Chaos, Plasma, MuzzleStance.Aimed, new Vector3(0.351f, 0.998f, 0.228f), 1.507f, 70f, 70f, 1.05f),   // still mean 0.037 p95 0.075 m, n 648
        new(Race.Chaos, Plasma, MuzzleStance.Hip, new Vector3(0.381f, 0.971f, 0.106f), 1.498f, 80f, 55f, 1.00f),   // still mean 0.060 p95 0.136 m, n 1081
        new(Race.Chaos, PlasmaCannon, MuzzleStance.Aimed, new Vector3(0.342f, 0.984f, 0.107f), 1.285f, 70f, 45f, 1.20f),   // still mean 0.059 p95 0.152 m, n 1079
        new(Race.Chaos, PlasmaCannon, MuzzleStance.Hip, new Vector3(0.380f, 1.110f, 0.214f), 1.494f, 80f, 55f, 1.00f),   // still mean 0.064 p95 0.142 m, n 2404
        new(Race.Chaos, Rifle, MuzzleStance.Aimed, new Vector3(0.379f, 0.868f, 0.248f), 1.509f, 70f, 55f, 1.05f),   // still mean 0.058 p95 0.096 m, n 1075
        new(Race.Chaos, Rifle, MuzzleStance.Hip, new Vector3(0.414f, 0.842f, 0.100f), 1.512f, 80f, 45f, 1.05f),   // still mean 0.075 p95 0.129 m, n 2025
        new(Race.SpaceMarines, Heavy, MuzzleStance.Aimed, new Vector3(0.363f, 1.182f, -0.078f), 1.278f, 75f, 50f, 1.15f),   // still mean 0.060 p95 0.143 m, n 1143
        new(Race.SpaceMarines, Heavy, MuzzleStance.Braced, new Vector3(0.437f, 1.246f, -0.119f), 1.182f, 80f, 45f, 0.90f),   // still mean 0.065 p95 0.125 m, n 476
        new(Race.SpaceMarines, Heavy, MuzzleStance.Hip, new Vector3(0.363f, 1.184f, -0.064f), 1.273f, 85f, 50f, 1.00f),   // still mean 0.061 p95 0.149 m, n 1935
        new(Race.SpaceMarines, Lascannon, MuzzleStance.Aimed, new Vector3(0.342f, 1.724f, 0.128f), 1.281f, 70f, 55f, 1.15f),   // still mean 0.102 p95 0.223 m, n 1088
        new(Race.SpaceMarines, Lascannon, MuzzleStance.Hip, new Vector3(0.396f, 1.851f, 0.211f), 1.495f, 80f, 55f, 1.00f),   // still mean 0.090 p95 0.170 m, n 2636
        new(Race.SpaceMarines, Launcher, MuzzleStance.Aimed, new Vector3(0.352f, 1.044f, 0.247f), 1.537f, 70f, 70f, 1.05f),   // still mean 0.090 p95 0.361 m, n 558
        new(Race.SpaceMarines, Launcher, MuzzleStance.Hip, new Vector3(0.375f, 1.030f, 0.134f), 1.502f, 80f, 55f, 1.00f),   // still mean 0.071 p95 0.156 m, n 1262
        new(Race.SpaceMarines, Melta, MuzzleStance.Aimed, new Vector3(0.350f, 1.182f, 0.245f), 1.524f, 70f, 55f, 1.10f),   // still mean 0.050 p95 0.125 m, n 606
        new(Race.SpaceMarines, Melta, MuzzleStance.Hip, new Vector3(0.379f, 1.157f, 0.143f), 1.498f, 80f, 55f, 1.00f),   // still mean 0.066 p95 0.144 m, n 912
        new(Race.SpaceMarines, Pistol, MuzzleStance.Aimed, new Vector3(0.052f, 1.425f, 0.217f), 1.550f, 70f, 50f, 0.95f),   // still mean 0.079 p95 0.171 m, n 2078
        new(Race.SpaceMarines, Pistol, MuzzleStance.Hip, new Vector3(0.054f, 1.428f, 0.247f), 1.534f, 80f, 55f, 0.80f),   // still mean 0.074 p95 0.145 m, n 4065
        new(Race.SpaceMarines, Plasma, MuzzleStance.Aimed, new Vector3(0.351f, 1.033f, 0.252f), 1.504f, 70f, 70f, 1.05f),   // still mean 0.038 p95 0.067 m, n 632
        new(Race.SpaceMarines, Plasma, MuzzleStance.Hip, new Vector3(0.379f, 1.007f, 0.125f), 1.497f, 80f, 55f, 1.00f),   // still mean 0.062 p95 0.136 m, n 960
        new(Race.SpaceMarines, PlasmaCannon, MuzzleStance.Aimed, new Vector3(0.338f, 1.012f, 0.118f), 1.289f, 70f, 45f, 1.20f),   // still mean 0.061 p95 0.152 m, n 1121
        new(Race.SpaceMarines, PlasmaCannon, MuzzleStance.Hip, new Vector3(0.381f, 1.140f, 0.229f), 1.497f, 80f, 55f, 1.00f),   // still mean 0.067 p95 0.148 m, n 1960
        new(Race.SpaceMarines, Rifle, MuzzleStance.Aimed, new Vector3(0.350f, 0.845f, 0.227f), 1.510f, 70f, 55f, 1.05f),   // still mean 0.038 p95 0.090 m, n 1043
        new(Race.SpaceMarines, Rifle, MuzzleStance.Hip, new Vector3(0.380f, 0.820f, 0.109f), 1.497f, 80f, 50f, 1.00f),   // still mean 0.058 p95 0.136 m, n 1989
    });

    /// <summary>
    /// The family of <paramref name="weapon"/> in <paramref name="s"/>'s hand (as T0's probe grouped them, by the wargear name): the lascannon; the pistol slot or a pistol; the heavy bolter; the
    /// plasma cannon; a plasma gun; a melta; a launcher; the autocannon; else rifle (bolter, storm bolter, Stalker).
    /// </summary>
    public static string FamilyOf(SimConfig c, PlayerState s, WeaponSpec weapon)
    {
        if (LascannonTapTuning.IsLascannon(weapon)) return Lascannon;
        string n = weapon.Name?.ToLowerInvariant() ?? "";
        if (s.Slot == WeaponSlot.Pistol || n.Contains("pistol")) return Pistol;
        if (n.Contains("heavy_bolter") || n.Contains("heavybolter")) return Heavy;
        if (n.Contains("plasma_cannon") || n.Contains("plasmacannon")) return PlasmaCannon;
        if (n.Contains("plasma")) return Plasma;
        if (n.Contains("melta")) return Melta;
        if (n.Contains("launcher")) return Launcher;
        if (n.Contains("autocannon") || n.Contains("auto_cannon")) return Autocannon;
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
