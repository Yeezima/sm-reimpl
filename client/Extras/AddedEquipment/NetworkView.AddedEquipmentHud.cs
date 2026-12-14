using SmSim;
using SmSim.Extras.AddedEquipment;

namespace SmClient;

/// <summary>
/// The equipment column's added states (stims-1213 T6; the owner-approved mockups equip-ui-1213 06, stims-1213 t6-mockups 01-03 and the cards of 2026-12-14: a stealth kill ends the field and
/// the item shows ready; a shot-off overshield empties the column at once; labels 17 px), worked out once a frame for the own player and handed to the HUD (<see cref="Hud.AddedEquipmentColumn"/>):
/// <list type="bullet">
/// <item>Smoke Grenades: our picture once per grenade held.</item>
/// <item>Stealth Field: our picture when ready; while the own field runs (the server's kind 1 list) <b>STEALTH</b> and its seconds (the item's 30 s cooldown less the 22 s it outlasts the field),
/// the picture dimmed; then <b>RECHARGE</b> and the cooldown, dimmed, until it is ready again.</item>
/// <item>Overshield: our picture when ready; while the own layer lasts (the server's kind 3 list) <b>SHIELD</b> and its seconds (its 10 s cooldown runs with the layer), dimmed; then nothing until
/// a respawn (one per life).</item>
/// <item>Combat stims (Classic Extended's 10 s ones): the movie's own picture as before, and <b>STIMS</b> with the seconds left while a stim runs.</item>
/// </list>
/// </summary>
public partial class NetworkView
{
    /// <summary>A running or recharging item's picture alpha (the approved mockup's dimmed picture).</summary>
    const float DimmedPicture = 0.35f;

    void AddedEquipmentHudFrame(PlayerState me)
    {
        if (_hudView is null) return;
        _hudView.AddedEquipmentColumn = _config is { } c && _client is { } client && me.Alive ? ColumnFor(c, client.PlayerId, me) : null;
    }

    (Godot.Texture2D?, int, string?, float, float)? ColumnFor(SimConfig c, int own, in PlayerState me)
    {
        var item = Loadouts.Equipment(c, me);
        if (item is null) return null;
        if (item.Stim is not null) return me.StimLeft > 0f ? (null, me.Grenades, "STIMS", me.StimLeft, 1f) : null;
        var picture = AddedEquipmentPictures.For(item.Name);
        if (picture is null) return null;
        if (AddedEquipmentRules.IsSmoke(item)) return (picture, me.Grenades, null, 0f, 1f);
        if (AddedEquipmentRules.IsStealth(item))
        {
            if (OwnStealthed) return (picture, 1, "STEALTH", me.GrenadeCooldown - (AddedEquipmentRules.StealthCooldown - AddedEquipmentRules.StealthSeconds), DimmedPicture);
            if (me.Grenades <= 0 && me.GrenadeCooldown > 0f) return (picture, 1, "RECHARGE", me.GrenadeCooldown, DimmedPicture);
            return (picture, me.Grenades, null, 0f, 1f);
        }
        if (AddedEquipmentRules.IsOvershield(item))
        {
            if (AddedOvershieldOf(own) > 0f) return (picture, 1, "SHIELD", me.GrenadeCooldown, DimmedPicture);
            return (picture, me.Grenades, null, 0f, 1f);
        }
        return null;
    }
}
