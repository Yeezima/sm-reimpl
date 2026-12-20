using System.Collections.Generic;
using SmClient.Extras.MeleeOverhaul.Cloth;
using SmContent;
using Num = System.Numerics;

namespace SmClient;

/// <summary>Melee overhaul M3: the piece cache's cloth-whip hooks. The cloth is decoded on the read's worker and its own mesh built with the piece; the piece's asset is unchanged.</summary>
public sealed partial class PieceCache
{
    CharacterPiece? _clothPiece;
    List<ClothParts.Surface>? _clothSurfaces;

    partial void ExtrasPieceRead(string path, CharacterPiece piece, List<string> notes) => ClothParts.Decode(path, piece, _rig.Rig.Skeleton, _bonePositions, notes);

    partial void ExtrasPieceSurface(CharacterPiece piece, int block, int surfaceIndex, int bind, Num.Vector3[] modelPositions, Godot.Collections.Array arrays)
    {
        if (!ClothParts.Has(piece, block)) return;
        if (!ReferenceEquals(_clothPiece, piece)) { _clothPiece = piece; _clothSurfaces = new(); }
        _clothSurfaces!.Add(new ClothParts.Surface(block, surfaceIndex, bind, modelPositions, arrays));
    }

    partial void ExtrasPieceBuilt(CharacterPiece piece, PieceAsset? asset)
    {
        var surfaces = ReferenceEquals(_clothPiece, piece) ? _clothSurfaces : null;
        _clothPiece = null; _clothSurfaces = null;
        if (asset is null || surfaces is null || surfaces.Count == 0) return;
        try { ClothParts.Build(piece, asset, surfaces); }
        catch (System.Exception ex) when (ex is not System.OutOfMemoryException) { AddNote($"{piece.Name}: cloth whip not built ({ex.GetType().Name}: {ex.Message}); drawn rigid"); }
    }
}
