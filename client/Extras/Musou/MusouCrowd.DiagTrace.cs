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
    public System.Numerics.Vector2 DiagKick(int id) => _kick.TryGetValue(id, out var t) ? t.Current() : _reaction.TryGetValue(id, out var r) ? r.Away * (r.Size * r.Share) : default;
    /// <summary>The member's reaction in play (item 7): clip, set, seconds into it, weight now, leaving clip, pulse size; empty: none.</summary>
    public string DiagReaction(int id) => _reaction.TryGetValue(id, out var r) ? $"rx clip {r.Clip}/{r.Set} age {r.ClipAge:F3} len {r.Length:F3} wnow {r.WeightNow:F2} from {r.FromClip} fw {r.FromWeightNow:F2} pulse {r.Pulse.Value.Length():F2}" : "";
    /// <summary>The member's Stagger clip (item 7, P4), or empty.</summary>
    public string DiagStagger(int id) => _staggers.TryGetValue(id, out var st) ? $"stg {st.Name.Replace("BOY_1HM_REC_", "")} exit {st.Exit:F2}" : "";
}
