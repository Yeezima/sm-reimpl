using Godot;
using SmClient.Extras.LowPoly;
using SmContent.Extras.LowPoly;

namespace SmClient;

public partial class MapView
{
    partial void ExtrasConfigureMapMesh(MultiMeshInstance3D instance, string sourceMap, string meshName, int block)
    {
        if (LowPolyRules.KeepsAuthoredMapMesh(sourceMap, meshName, block))
            instance.SetMeta(LowPolyRig.KeepAuthoredGeometryMeta, true);
    }
}
