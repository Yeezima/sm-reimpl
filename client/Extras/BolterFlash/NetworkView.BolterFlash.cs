using System.Collections.Generic;
using System.Linq;
using Godot;
using SmClient.Extras.BolterFlash;

namespace SmClient;

/// <summary>
/// b4-bolter-flash (owner, 2026-12-05; rules and values in <see cref="BolterFlashRules"/>): the loyalist bolter, bolt pistol, Stalker Bolter and heavy bolter fire the bolter's own data flash
/// (<c>bolter_muzzle</c>) recoloured hot yellow, sprites and light, at 1, 0.85, 1.15 and 1.5 times the bolter's size, in Classic PvP Extended and Warfront. The faithful game, Musou Mode, the Chaos files,
/// a weapon shown with another file's effects and <c>--old-bolter-flash</c> play the data's flashes as before. Client presentation only.
/// </summary>
public partial class NetworkView
{
    bool? _oldBolterFlash;
    bool OldBolterFlash => _oldBolterFlash ??= CmdFlag(BolterFlashRules.RestoreFlag);
    float? _bolterFlashBase;

    partial void ExtrasFireEffect(string shooterWargear, string effectsWargear, ref string effect, ref float scale, ref Color? tint)
    {
        if (_config is null || _catalogue is null || OldBolterFlash || !BolterFlashRules.On(_config.Extras)) return;   // at once unless the profile has it (added-content section 3)
        // The bolter's own play scale of its flash (the data's x0.8; the catalogue's names compare ignoring case); 0 without a bolter, and then nothing is changed.
        _bolterFlashBase ??= BolterFlashRules.BaseScaleOf(_catalogue.Weapons.TryGetValue(BolterFlashRules.BaseWargear, out var bolter) ? bolter.Fire.Select(p => (p.Name, p.Scale)) : null);
        if (BolterFlashRules.Resolve(shooterWargear, effectsWargear, effect, _config.Extras, OldBolterFlash, _bolterFlashBase.Value) is not { } flash) return;
        effect = flash.Effect;
        scale = flash.Scale;
        tint = new Color(BolterFlashRules.Colour.R, BolterFlashRules.Colour.G, BolterFlashRules.Colour.B);
    }
}
