using System.Collections.Generic;
using System.Linq;
using Godot;
using SmClient.Extras.BolterFlash;

namespace SmClient;

/// <summary>
/// b4-bolter-flash (owner, 2026-12-05; rules and values in <see cref="BolterFlashRules"/>): the loyalist bolter, bolt pistol, Stalker Bolter and heavy bolter fire the bolter's own data flash
/// (<c>bolter_muzzle</c>) recoloured hot yellow, sprites and light, at 1, 1, 1.15 and 1.5 times the bolter's size, in Classic PvP Extended and Warfront. The faithful game, Musou Mode, the Chaos files
/// and <c>--old-bolter-flash</c> play the data's flashes as before. Client presentation only.
/// </summary>
public partial class NetworkView
{
    bool? _oldBolterFlash;
    bool OldBolterFlash => _oldBolterFlash ??= CmdFlag(BolterFlashRules.RestoreFlag);
    float? _bolterFlashBase;

    partial void ExtrasFireEffect(string wargear, ref string effect, ref float scale, ref Color? tint)
    {
        if (_config is null || _catalogue is null || !BolterFlashRules.On(_config.Extras) || OldBolterFlash) return;
        if (BolterFlashRules.Factor(wargear, effect) is not { } factor) return;
        // The bolter's own play scale of its flash (the data's x0.8); without a bolter in the catalogue its flash is not loaded either, so the data's play stays.
        _bolterFlashBase ??= _catalogue.Weapons.GetValueOrDefault(BolterFlashRules.BaseWargear)?.Fire.FirstOrDefault(p => p.Name == BolterFlashRules.Effect)?.Scale ?? 0f;
        if (_bolterFlashBase is not > 0f) return;
        effect = BolterFlashRules.Effect;
        scale = BolterFlashRules.Scale(factor, _bolterFlashBase.Value);
        tint = new Color(BolterFlashRules.Colour.R, BolterFlashRules.Colour.G, BolterFlashRules.Colour.B);
    }
}
