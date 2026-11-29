using Godot;

namespace SmClient;

/// <summary>DIAGNOSIS ONLY (diag/ork-reactions-1129; never merged as it is): read access for the reaction trace stage (<c>--react-trace</c>).</summary>
public partial class MusouCrowd
{
    /// <summary>The skeleton drawing member <paramref name="key"/> this frame (null: baked or not drawn).</summary>
    public Skeleton3D? DiagSkeleton(int key) => SkinnedOf(key)?.Skeleton;
    /// <summary>The root node drawing member <paramref name="key"/> this frame (null: baked or not drawn).</summary>
    public Node3D? DiagRoot(int key) => SkinnedOf(key)?.Root;
    /// <summary>The member's flinch displacement now (game frame, reference sizes; zero: none).</summary>
    public System.Numerics.Vector2 DiagKick(int id) => _kick.TryGetValue(id, out var t) ? t.Current() : default;
}
