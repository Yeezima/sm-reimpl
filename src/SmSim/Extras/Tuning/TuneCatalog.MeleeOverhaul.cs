using SmSim.Extras.MeleeOverhaul;

namespace SmSim;

/// <summary>
/// Melee overhaul M1 (brief melee-1221 v1): its tunables on the Melee &amp; actions tab (global rows <c>melee_overhaul/...</c>, ids 0x8060..0x807F), scope <see cref="TuneScope.Extras"/>, loaded only
/// where the overhaul's flag is set (Extended, Warfront), so under <c>--content faithful</c> they are hidden and refused. Every value is ours (added content has no original value); ranges are generous
/// editing bounds. The speed applies from the next strike (a strike under way re-reads it each tick, so "next action" is approximate); the pushes from the next hit.
/// </summary>
public sealed partial class TuneCatalog
{
    /// <summary>The first id of the melee overhaul's rows (0x8060..0x807F).</summary>
    const ushort MeleeOverhaulFirstId = ExtrasFirstId + 0x60;

    static bool MeleeOverhaulLoaded(SimConfig c) => c.Extras.HasFlag(ContentExtras.MeleeOverhaul);

    static TuneRow Overhaul(ushort id, string field, string label, string unit, float min, float max, Func<MeleeOverhaulTuning, float> get,
        Func<MeleeOverhaulTuning, float, MeleeOverhaulTuning> set, string? note = null) =>
        new(id, "melee_overhaul/" + field, TuneTab.MeleeActions, label, unit, min, max, 0f, TuneTiming.NextAction)
        {
            Get = (c, _, _) => get(c.MeleeOverhaulTuning),
            Set = (c, _, _, v) => c with { MeleeOverhaulTuning = set(c.MeleeOverhaulTuning, v) },
            Scope = TuneScope.Extras, Loaded = MeleeOverhaulLoaded, Note = note,
        };

    static IEnumerable<TuneRow> MeleeOverhaulRows()
    {
        const string PushMax = "the push is 1/16 m in a byte of the own record";
        ushort id = MeleeOverhaulFirstId;
        yield return Overhaul(id++, "speed", "Melee overhaul: melee speed", "x the clips' speed", 0.25f, 4f, t => t.Speed, (t, v) => t with { Speed = v },
            "the whole strike (wind-up, contact, recovery, combo windows) on a faster clock (owner 2026-12-20: 1.5x); off with --old-melee");
        foreach (var (field, label, get, set, getTime, setTime) in new (string, string, Func<MeleeOverhaulTuning, float>, Func<MeleeOverhaulTuning, float, MeleeOverhaulTuning>,
                     Func<MeleeOverhaulTuning, float>, Func<MeleeOverhaulTuning, float, MeleeOverhaulTuning>)[]
                 {
                     ("light", "light strike", t => t.LightPush, (t, v) => t with { LightPush = v }, t => t.LightPushTime, (t, v) => t with { LightPushTime = v }),
                     ("heavy", "heavy strike and kick", t => t.HeavyPush, (t, v) => t with { HeavyPush = v }, t => t.HeavyPushTime, (t, v) => t with { HeavyPushTime = v }),
                     ("finisher", "a heavy string's last strike", t => t.FinisherPush, (t, v) => t with { FinisherPush = v }, t => t.FinisherPushTime, (t, v) => t with { FinisherPushTime = v }),
                     ("charge", "charge", t => t.ChargePush, (t, v) => t with { ChargePush = v }, t => t.ChargePushTime, (t, v) => t with { ChargePushTime = v }),
                     ("blast", "stomp and ground pound (full intensity)", t => t.BlastPush, (t, v) => t with { BlastPush = v }, t => t.BlastPushTime, (t, v) => t with { BlastPushTime = v }),
                     // repair g2 (the owner's card 2026-12-21): appended, so the earlier rows keep their ids
                     ("light_finisher", "the light string's last strike (no reaction)", t => t.LightFinisherPush, (t, v) => t with { LightFinisherPush = v }, t => t.LightFinisherPushTime,
                         (t, v) => t with { LightFinisherPushTime = v }),
                 })
        {
            yield return Overhaul(id++, field + "_push", $"Melee overhaul: push, {label}", "m", 0f, Reaction.MaxPushDistance, get, set,
                "0: the data's push alone (a light strike then only flinches)") with { WireMax = Reaction.MaxPushDistance, WireNote = PushMax };
            yield return Overhaul(id++, field + "_push_time", $"Melee overhaul: push time, {label}", "s", 0.01f, 2f, getTime, setTime);
        }
    }
}
