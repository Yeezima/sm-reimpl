using Godot;
using SmClient.Extras.MeleeOverhaul.Cloth;

namespace SmClient;

/// <summary>Melee overhaul M3: a piece with decoded cloth gets the cloth whip in a networked match whose content turns it on (<see cref="ClothTuning.On"/>).</summary>
public partial class CharacterViewer
{
    partial void ExtrasPieceInstance(MeshInstance3D instance, AssetPiece piece)
    {
        if (_skeleton is null || !ClothParts.TryGet(piece.Mesh, out var parts) || !ClothWhipWanted()) return;
        instance.AddChild(new ClothWhip(_skeleton, instance, parts, piece.Skin));
    }

    /// <summary>Whether this character is in a networked match with the whip on (the front end's and the test views' characters stay rigid).</summary>
    bool ClothWhipWanted()
    {
        for (Node? n = GetParent(); n is not null; n = n.GetParent())
            if (n is NetworkView view) return ClothTuning.On(view.ClothWhipExtras, ClothWhip.Rollback);
        return false;
    }
}
