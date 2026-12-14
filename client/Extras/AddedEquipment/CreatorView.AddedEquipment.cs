using Godot;

namespace SmClient.Customizer;

/// <summary>The added equipment's pictures in the Armoury (stims-1213 T6; rows, SLOTS tile and the CHOOSE LOADOUT line): ours (<see cref="AddedEquipmentPictures"/>), the install has none.</summary>
public sealed partial class CreatorView
{
    partial void ExtrasItemPicture(string id, ref Texture2D? picture) => picture ??= AddedEquipmentPictures.For(id);
}
