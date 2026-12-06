using System.Numerics;

namespace SmFormats.Havok;

/// <summary>
/// One leg of an <c>hkbFootIkDriverInfo</c> (batch strafe-legs-1206; read-only): the knee's hinge axis in the knee (calf) bone's local space, the foot's end in the ankle's
/// space, the ankle heights (model space, m) and the knee angle limits (degrees), and the hip, knee and ankle bone indices.
/// <para>Layout (interpretation of the Havok 2010 leg, read against the marine MP rig: research-strafe-legs.md section 3): the driver's leg array at +8 (pointer) / +12 (count),
/// 64 bytes a leg: knee axis (hkVector4) +0, foot end (hkVector4) +16, planted / raised / max / min ankle height +32..+44, max / min knee angle +48 / +52, hip / knee index (int16)
/// +56 / +58, ankle index +60. The rig's two drivers hold legs (4, 5, 6) and (9, 10, 11) = RIG_L_Thigh / Calf / Foot and RIG_R_*, knee axis (0, 0, 1), knee limits 0 to 180.</para>
/// </summary>
public sealed record HavokFootIkLeg(Vector3 KneeAxisLocal, Vector3 FootEndLocal, float PlantedAnkleHeight, float RaisedAnkleHeight, float MaxAnkleHeight, float MinAnkleHeight,
    float MaxKneeAngleDegrees, float MinKneeAngleDegrees, int HipIndex, int KneeIndex, int AnkleIndex)
{
    public const int Size = 64;

    /// <summary>Every leg of every <c>hkbFootIkDriverInfo</c> in the packfile (empty when it has none, or when a leg's numbers are not plausible for that layout).</summary>
    public static IReadOnlyList<HavokFootIkLeg> ReadAll(HavokPackfile pack)
    {
        var legs = new List<HavokFootIkLeg>();
        foreach (var o in pack.OfClass("hkbFootIkDriverInfo"))
        {
            var (at, count) = pack.Array(o.Offset + 8, Size);
            if (at is not { } a || count is <= 0 or > 8) continue;
            for (int i = 0; i < count; i++)
            {
                int p = a + i * Size;
                var leg = new HavokFootIkLeg(
                    new Vector3(pack.ReadSingle(p), pack.ReadSingle(p + 4), pack.ReadSingle(p + 8)),
                    new Vector3(pack.ReadSingle(p + 16), pack.ReadSingle(p + 20), pack.ReadSingle(p + 24)),
                    pack.ReadSingle(p + 32), pack.ReadSingle(p + 36), pack.ReadSingle(p + 40), pack.ReadSingle(p + 44),
                    pack.ReadSingle(p + 48), pack.ReadSingle(p + 52), pack.ReadInt16(p + 56), pack.ReadInt16(p + 58), pack.ReadInt16(p + 60));
                if (leg.Plausible) legs.Add(leg);
            }
        }
        return legs;
    }

    /// <summary>A unit-ish knee axis, limits within 0 to 360 degrees with min below max, and distinct non-negative bone indices.</summary>
    public bool Plausible =>
        float.IsFinite(KneeAxisLocal.X) && MathF.Abs(KneeAxisLocal.Length() - 1f) < 0.05f
        && MaxKneeAngleDegrees is > 0f and <= 360f && MinKneeAngleDegrees is >= 0f and < 360f && MinKneeAngleDegrees < MaxKneeAngleDegrees
        && HipIndex >= 0 && KneeIndex >= 0 && AnkleIndex >= 0 && HipIndex != KneeIndex && KneeIndex != AnkleIndex;
}
