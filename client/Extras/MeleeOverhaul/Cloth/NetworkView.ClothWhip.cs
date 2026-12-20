using SmSim;

namespace SmClient;

/// <summary>Melee overhaul M3: the match's content flags as the cloth whip's characters read them (no hook: a member of the networked view only).</summary>
public partial class NetworkView
{
    internal ContentExtras ClothWhipExtras => MatchExtras;
}
