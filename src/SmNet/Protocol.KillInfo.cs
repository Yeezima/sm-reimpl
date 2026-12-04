using SmSim;

namespace SmNet;

/// <summary>
/// Server to client (protocol 96; death screen redesign M4, owner round 4 of 2026-12-01), sent only to the victim of death <paramref name="Sequence"/> (the kill entry's 16-bit
/// sequence, <see cref="KillView.Sequence"/>): his killer <paramref name="Killer"/> as he stood at the end of the kill tick (<see cref="KillerAtKill"/>). Health and armour are
/// points (the simulation's units) with the killer's maxima then; the perks are indices into <see cref="SimConfig.Perks"/> (-1 none); <paramref name="Equipment"/> his equipment slot,
/// an index into <see cref="SimConfig.Thrown"/> (-1 none; the original card lists it with the two perks); <paramref name="Distance"/> is metres. No level travels (Classic has none).
/// <paramref name="KillerAlive"/> false: the killer died at or before the kill tick (his points then read 0).
/// This is a narrow exception to "clients never learn other players' health": only the victim, only about his killer, only the state at the kill tick. The server repeats it with
/// every snapshot that still carries the kill entry for the victim (until acknowledged); the client keeps the first copy of each sequence.
/// 29 bytes with the kind byte (28 after it).
/// </summary>
public sealed record KillInfo(int Sequence, int Killer, float Health, float Shield, float HealthMax, float ShieldMax, int Perk1, int Perk2, float Distance, bool KillerAlive, int Equipment = -1) : Message;

public static partial class Protocol
{
    /// <summary>Bytes of a <see cref="KillInfo"/> message, the kind byte included.</summary>
    public const int KillInfoBytes = 29;
    const byte KillInfoAlive = 1, NoPerkByte = 255;

    /// <summary>A <see cref="KillInfo"/> from the simulation's record of a death (the sequence and killer cut to the wire's 16 bits).</summary>
    public static KillInfo KillInfoOf(KillerAtKill k) =>
        new(k.Sequence & 0xFFFF, k.Killer, k.Health, k.Shield, k.HealthMax, k.ShieldMax, k.Perk1, k.Perk2, k.Distance, k.Alive, k.Equipment);

    /// <summary>A <see cref="KillInfo"/> as it reads back: 16-bit ids, finite points from 0 to <see cref="KillInfoMaxValue"/>, perks and equipment outside 0..254 none.</summary>
    public static KillInfo Quantize(KillInfo k) => new(k.Sequence & 0xFFFF, k.Killer & 0xFFFF, Points(k.Health), Points(k.Shield), Points(k.HealthMax), Points(k.ShieldMax),
        FromPerk(ToPerk(k.Perk1)), FromPerk(ToPerk(k.Perk2)), Points(k.Distance), k.KillerAlive, FromPerk(ToPerk(k.Equipment)));

    /// <summary>The largest point or distance value a <see cref="KillInfo"/> carries; bigger finite values are clamped (lead 44 review nit, 2026-12-03).</summary>
    public const float KillInfoMaxValue = 1e6f;

    static float Points(float v) => float.IsFinite(v) && v > 0f ? MathF.Min(v, KillInfoMaxValue) : 0f;
    static byte ToPerk(int perk) => perk is >= 0 and < NoPerkByte ? (byte)perk : NoPerkByte;
    static int FromPerk(byte b) => b == NoPerkByte ? -1 : b;

    static void WriteKillInfo(Writer w, KillInfo k)
    {
        if (!PlayerId16(k.Killer)) throw new ArgumentException("A kill info names a killer 1..65535.");
        w.U8((byte)Kind.KillInfo); w.U16((ushort)(k.Sequence & 0xFFFF)); w.U16((ushort)k.Killer);
        w.F32(Points(k.Health)); w.F32(Points(k.Shield)); w.F32(Points(k.HealthMax)); w.F32(Points(k.ShieldMax));
        w.U8(ToPerk(k.Perk1)); w.U8(ToPerk(k.Perk2)); w.U8(ToPerk(k.Equipment)); w.F32(Points(k.Distance)); w.U8(k.KillerAlive ? KillInfoAlive : (byte)0);
    }

    static KillInfo? ReadKillInfo(ref Reader r)
    {
        int sequence = r.U16(), killer = r.U16();
        float health = r.F32(), shield = r.F32(), healthMax = r.F32(), shieldMax = r.F32();
        byte perk1 = r.U8(), perk2 = r.U8(), equipment = r.U8();
        float distance = r.F32();
        int flags = r.U8();
        if (killer == 0 || (flags & ~KillInfoAlive) != 0) return null;   // no killer; unknown flags
        foreach (float v in (ReadOnlySpan<float>)[health, shield, healthMax, shieldMax, distance]) if (!float.IsFinite(v) || v < 0f) return null;
        return new KillInfo(sequence, killer, Points(health), Points(shield), Points(healthMax), Points(shieldMax), FromPerk(perk1), FromPerk(perk2), Points(distance), (flags & KillInfoAlive) != 0, FromPerk(equipment));   // huge finite values clamp to KillInfoMaxValue
    }
}
