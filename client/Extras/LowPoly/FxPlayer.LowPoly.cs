using SmClient.Extras.LowPoly;
using SmContent.Extras.LowPoly;

namespace SmClient;

/// <summary>
/// lowpoly-mode-1213 B1: the low-poly look's effect rules on the effect player (<see cref="LowPolyRules.Effect"/>, <see cref="LowPolyRules.DecalKept"/>,
/// <see cref="LowPolyRules.EffectLights"/>). Each returns at once unless the matching part is live (<see cref="LowPolyState.Live"/>).
/// </summary>
public sealed partial class FxPlayer
{
    partial void ExtrasEffectAllowed(string name, bool ambient, ref bool allowed)
    {
        if (!LowPolyState.Has(LowPolyParts.Fx)) return;
        var d = LowPolyRules.Effect(name, ambient);
        LowPolyState.Count(name, d);
        if (!d.Keep) allowed = false;
    }

    partial void ExtrasDecalAllowed(bool additive, ref bool allowed)
    {
        if (LowPolyState.Has(LowPolyParts.Fx) && !LowPolyRules.DecalKept(additive)) allowed = false;
    }

    partial void ExtrasFxLights(ref int count) => count = LowPolyRules.EffectLights(count, LowPolyState.Live);
}
