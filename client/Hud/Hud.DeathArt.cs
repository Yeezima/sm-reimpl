using Godot;
using SmContent;
using SmSim;

namespace SmClient;

// Death screen redesign M3: the HUD's pictures the death screen's killer panel shows (the kill feed's weapon picture, the side emblem), handed out as textures so the panel draws them
// in its own place and size. Nothing here draws.
public sealed partial class Hud
{
    /// <summary>A picture out of the HUD's art: a texture, the region of it, and whether it is drawn mirrored.</summary>
    internal readonly record struct ArtPiece(Texture2D Texture, Rect2 Region, bool FlipX = false, bool FlipY = false);

    /// <summary>The kill feed's picture for a weapon (the feed movie's white silhouette with blood), else the weapon's HUD silhouette; null when neither is here.</summary>
    internal ArtPiece? FeedPiece(string wargear)
    {
        if (wargear.Length == 0 || _art is null) return null;
        if (_art.Art is { } art)
        {
            if (!_feedIcons.TryGetValue(wargear, out var icon))
                _feedIcons[wargear] = icon = art.FeedLabel(wargear) is { } label ? FeedIcons.Find(label) : null;
            if (icon is not null && _art.Texture(icon.Sprite.Texture) is { } sheet)
                return new ArtPiece(sheet, new Rect2(icon.Sprite.X, icon.Sprite.Y, icon.Sprite.Width, icon.Sprite.Height), icon.FlipX, icon.FlipY);
        }
        if (_art.WeaponIcon(wargear) is { } name && _art.Silhouette(name) is { } tex) return new ArtPiece(tex, new Rect2(Vector2.Zero, tex.GetSize()));
        return null;
    }

    /// <summary>
    /// M4: a perk's own front-end picture from the install (the file's <c>ui_data/icon_path</c>, as the armoury's perk tiles show it; <see cref="HudArt.Picture"/>), or null while the art
    /// loads or when the install has none (the panel then shows the engraved glyph).
    /// </summary>
    internal Texture2D? PerkPicture(string perk, bool chaos) => perk.Length == 0 ? null : _art?.Picture(perk, chaos);

    /// <summary>The side's gold emblem (the Chaos star or the aquila) from the HUD's art; null without the art.</summary>
    internal ArtPiece? SidePiece(Team team)
    {
        var s = team == Team.Chaos ? HudSprites.ChaosStar : HudSprites.Aquila;
        return _art?.Texture(s.Texture) is { } tex ? new ArtPiece(tex, new Rect2(s.X, s.Y, s.Width, s.Height)) : null;
    }
}
