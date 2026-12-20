using SmSim.Extras.MeleeOverhaul;

namespace SmSim;

public sealed partial class World
{
    // melee overhaul M1: every melee hit pushes (MeleeOverhaulRules.Push); nothing without the flag or with --old-melee.
    partial void ExtrasMeleePush(MeleeHitClass hit, float intensity, ref ReactionEntry entry)
    {
        if (MeleeOverhaulRules.On(Config)) entry = MeleeOverhaulRules.Push(Config.MeleeOverhaulTuning, hit, intensity, entry);
    }
}
