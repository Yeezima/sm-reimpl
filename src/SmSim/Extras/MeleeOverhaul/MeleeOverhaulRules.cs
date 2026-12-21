namespace SmSim.Extras.MeleeOverhaul;

/// <summary>
/// Melee overhaul M1 (owner-approved brief melee-1221 v1, 2026-12-21; plan reports/lead61/melee-overhaul-plan.md; decisions 2026-12-20 "1.5x whole action" and 2026-12-21; docs/added-content.md
/// section 26): Extended and Warfront melee becomes superhuman. Every value here is ours (kind ours, no original evidence; the owner's ranges: light about 0.5-1 m, heavy and charged 2-4 m,
/// finishers, ground pound and stomp further).
/// <list type="bullet">
/// <item><b>Speed:</b> the melee clock runs <see cref="MeleeOverhaulTuning.Speed"/> (1.5) times as fast for the whole strike: wind-up, contact, recovery, the combo and branch windows, the
/// move-on time (on top of the Extended x0.7 move gate, <see cref="SimConfig.ActionLockScale"/>), the clip's end and the melee wait. The lunge covers its distance in the shorter time.</item>
/// <item><b>Knockback:</b> every melee hit pushes its target through the reaction push (<see cref="Reaction.Start"/>; server-authoritative, the own client predicts it from its record) along the
/// attacker-to-target line: a light strike <see cref="MeleeOverhaulTuning.LightPush"/>, a heavy strike or kick <see cref="MeleeOverhaulTuning.HeavyPush"/>, a string's last strike
/// <see cref="MeleeOverhaulTuning.FinisherPush"/> (a heavy string's; the light string's last <see cref="MeleeOverhaulTuning.LightFinisherPush"/>, repair g2: the owner's card 2026-12-21, 2 m), the charge <see cref="MeleeOverhaulTuning.ChargePush"/>, the stomp's and the ground pound's blast <see cref="MeleeOverhaulTuning.BlastPush"/>
/// x its intensity at the target. A hit whose data already pushes farther keeps the data's push. A light strike (its string's last too) starts no reaction (the light-melee-flinch rule of
/// 2026-11-01, lead 65's ruling 2026-12-21): its push rides the flinch as a push without a reaction (<see cref="LightPush"/>), refused on a player bracing, in the in-place stomp, in hyper armour or
/// in jump-pack flight (<see cref="LightPush.Protected"/>; the owner's card 2026-12-21). A heavy hit without a reaction kind of its own carries the push in the light interrupt. Where a reaction may
/// not start (<see cref="Reaction.CanReact"/>) a heavy hit pushes nothing, as before. The ledge rule is the reaction push's (walls stop it, ledges drop it).</item>
/// <item><b>Warfront</b> gets the 1.5x clock only of the simulation part: its enemies (the horde) are hit through Musou's melee and are never pushed (review-1 R3; the owner's card 2026-12-21,
/// "ship as is, follow-up later").</item>
/// <item>Gunfire, grenades and every other blast are unchanged. Restore switch <c>--old-melee</c> (<see cref="SimConfig.OldMelee"/>).</item>
/// </list>
/// </summary>
public static class MeleeOverhaulRules
{
    /// <summary>
    /// The overhaul's rules version in the config hash (raise it when a rule changes). 1: M1, the 1.5x clock and the push per hit class. 2: repair g2, the light string's last push (2 m), protected
    /// states refuse the light push, the steered strike and the lunge read the clock's whole step.
    /// </summary>
    public const int Version = 2;

    /// <summary>The melee clock's rate (the owner's card 2026-12-20: "1.5x whole action").</summary>
    public const float DefaultSpeed = 1.5f;
    /// <summary>A light strike's push, m (owner: about 0.5-1 m), and its time, s.</summary>
    public const float DefaultLightPush = 0.75f, DefaultLightPushTime = 0.15f;
    /// <summary>A heavy strike's (and the kick's) push, m (owner: 2-4 m), and its time, s.</summary>
    public const float DefaultHeavyPush = 3f, DefaultHeavyPushTime = 0.3f;
    /// <summary>A heavy string's last strike's push, m (owner: further than heavy), and its time, s.</summary>
    public const float DefaultFinisherPush = 5f, DefaultFinisherPushTime = 0.4f;
    /// <summary>The light string's last strike's push, m (the owner's card 2026-12-21: "2 m"), and its time, s (ours: 8 ticks, 8 m/s, below the heavy finisher's 12.5 m/s).</summary>
    public const float DefaultLightFinisherPush = 2f, DefaultLightFinisherPushTime = 0.25f;
    /// <summary>The charge's push, m (owner: heavy and charged 2-4 m), and its time, s.</summary>
    public const float DefaultChargePush = 3.5f, DefaultChargePushTime = 0.3f;
    /// <summary>The stomp's and the ground pound's push at full intensity, m (owner: further), and its time, s.</summary>
    public const float DefaultBlastPush = 6f, DefaultBlastPushTime = 0.45f;

    /// <summary>Whether the overhaul runs in a match of <paramref name="c"/>: its flag without the restore switch.</summary>
    public static bool On(SimConfig c) => c.Extras.HasFlag(ContentExtras.MeleeOverhaul) && !c.OldMelee;

    /// <summary>The overhaul's block of the config hash (only under its flag): its name, version, and the restore switch or the tunables.</summary>
    public static void Hash(BinaryWriter w, SimConfig c)
    {
        w.Write("melee-overhaul");
        w.Write(Version);
        if (c.OldMelee) { w.Write("old-melee"); return; }
        c.MeleeOverhaulTuning.Write(w);
    }

    /// <summary>
    /// The reaction of a melee hit of class <paramref name="hit"/> under the overhaul: <paramref name="entry"/> (the data's; none for a light strike) pushed at least the class's distance (a
    /// blast's x <paramref name="intensity"/>) over at least the class's time; a heavy hit without a reaction kind carries it in the light interrupt. A light strike's push (its string's last too) keeps its kind none (lead 65,
    /// 2026-12-21: the owner's 2026-11-01 rule stands): the world carries it during the flinch without a reaction (<see cref="LightPush"/>). An entry whose push is already as far is unchanged.
    /// </summary>
    public static ReactionEntry Push(MeleeOverhaulTuning t, MeleeHitClass hit, float intensity, ReactionEntry entry)
    {
        var (distance, time) = hit switch
        {
            MeleeHitClass.Light => (t.LightPush, t.LightPushTime),
            MeleeHitClass.Heavy => (t.HeavyPush, t.HeavyPushTime),
            MeleeHitClass.Finisher => (t.FinisherPush, t.FinisherPushTime),
            MeleeHitClass.LightFinisher => (t.LightFinisherPush, t.LightFinisherPushTime),
            MeleeHitClass.Charge => (t.ChargePush, t.ChargePushTime),
            _ => (t.BlastPush * Math.Clamp(float.IsFinite(intensity) ? intensity : 0f, 0f, 1f), t.BlastPushTime),
        };
        distance = MathF.Min(distance, Reaction.MaxPushDistance);
        if (!(distance > 0f) || entry.Backward >= distance) return entry;
        return entry with
        {
            Kind = entry.Kind == ReactionKind.None && hit is not (MeleeHitClass.Light or MeleeHitClass.LightFinisher) ? ReactionKind.Interrupt : entry.Kind,
            Backward = distance,
            Duration = MathF.Max(float.IsFinite(entry.Duration) ? entry.Duration : 0f, MathF.Max(time, 1e-3f)),
        };
    }
}
