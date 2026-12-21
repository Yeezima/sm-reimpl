using SmSim.Extras.MeleeOverhaul;

namespace SmSim.Extras.MeleeOverhaul
{
    /// <summary>
    /// Melee overhaul M1's tunables (every value ours; <see cref="MeleeOverhaulRules"/> has the defaults and the rules). Added content's own record: it lives under <c>Extras/</c>, sits on
    /// <see cref="SimConfig.MeleeOverhaulTuning"/> and is hashed inside the overhaul's block only (<see cref="MeleeOverhaulRules.Hash"/>), so an extras-off build has none of it and a faithful config
    /// hashes as before. The tuning panel edits it through the rows of <c>TuneCatalog.MeleeOverhaul.cs</c> (Melee &amp; actions tab).
    /// </summary>
    public sealed record MeleeOverhaulTuning
    {
        /// <summary>Every value at its default.</summary>
        public static readonly MeleeOverhaulTuning Default = new();

        /// <summary>The melee clock's rate (x; 1 plays the clips at their own speed).</summary>
        public float Speed { get; init; } = MeleeOverhaulRules.DefaultSpeed;
        /// <summary>A light strike's push (m) and the time it takes (s).</summary>
        public float LightPush { get; init; } = MeleeOverhaulRules.DefaultLightPush;
        public float LightPushTime { get; init; } = MeleeOverhaulRules.DefaultLightPushTime;
        /// <summary>A heavy strike's or kick's push (m) and its time (s).</summary>
        public float HeavyPush { get; init; } = MeleeOverhaulRules.DefaultHeavyPush;
        public float HeavyPushTime { get; init; } = MeleeOverhaulRules.DefaultHeavyPushTime;
        /// <summary>A heavy string's last strike's push (m) and its time (s).</summary>
        public float FinisherPush { get; init; } = MeleeOverhaulRules.DefaultFinisherPush;
        public float FinisherPushTime { get; init; } = MeleeOverhaulRules.DefaultFinisherPushTime;
        /// <summary>The light string's last strike's push (m; the owner's card 2026-12-21: 2 m) and its time (s); no reaction, as every light strike.</summary>
        public float LightFinisherPush { get; init; } = MeleeOverhaulRules.DefaultLightFinisherPush;
        public float LightFinisherPushTime { get; init; } = MeleeOverhaulRules.DefaultLightFinisherPushTime;
        /// <summary>The charge's push (m) and its time (s).</summary>
        public float ChargePush { get; init; } = MeleeOverhaulRules.DefaultChargePush;
        public float ChargePushTime { get; init; } = MeleeOverhaulRules.DefaultChargePushTime;
        /// <summary>The stomp's and the ground pound's push at full intensity (m) and its time (s).</summary>
        public float BlastPush { get; init; } = MeleeOverhaulRules.DefaultBlastPush;
        public float BlastPushTime { get; init; } = MeleeOverhaulRules.DefaultBlastPushTime;

        internal void Write(BinaryWriter w)
        {
            foreach (float f in new[] { Speed, LightPush, LightPushTime, HeavyPush, HeavyPushTime, FinisherPush, FinisherPushTime, ChargePush, ChargePushTime, BlastPush, BlastPushTime, LightFinisherPush, LightFinisherPushTime }) w.Write(f);
        }
    }
}

namespace SmSim
{
    public sealed partial record SimConfig
    {
        /// <summary>Melee overhaul M1's tunables (<see cref="SmSim.Extras.MeleeOverhaul.MeleeOverhaulTuning"/>); hashed in the overhaul's block, which only a match with its flag writes.</summary>
        public MeleeOverhaulTuning MeleeOverhaulTuning { get; init; } = MeleeOverhaulTuning.Default;

        // melee overhaul M1 (owner-approved 2026-12-21): Extended and Warfront run the whole melee action on a faster clock; --old-melee (OldMelee) restores the clips' own speed.
        partial void ExtrasMeleeClockScale(ref float scale)
        {
            if (MeleeOverhaulRules.On(this) && float.IsFinite(MeleeOverhaulTuning.Speed) && MeleeOverhaulTuning.Speed > 0f) scale = MeleeOverhaulTuning.Speed;
        }
    }
}
