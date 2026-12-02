using SmNet;
using SmSim;

namespace SmClient;

/// <summary>
/// devtools-mode-pick (protocol 96; the owner 2026-12-01): the developer panel's MODE row and its <c>mode:</c> script word, engine-free so tests can pin them (linked into SmNet.Tests). The row offers
/// the two Classic PvP modes in this order; the wire carries the <see cref="GameMode"/> itself (<see cref="DevCommandKind.PickMode"/>).
/// </summary>
public static class DevModeWords
{
    /// <summary>The modes the MODE row offers, in its order, with their labels.</summary>
    public static readonly (GameMode Mode, string Label)[] Choices = [(GameMode.Annihilation, "ANNIHILATION"), (GameMode.SeizeGround, "SEIZE GROUND")];

    /// <summary>The mode of a <c>mode:</c> word's argument (<c>annihilation</c> or <c>seize</c>, any case), else null.</summary>
    public static GameMode? Parse(string word) => word.ToLowerInvariant() switch
    {
        "annihilation" => GameMode.Annihilation,
        "seize" => GameMode.SeizeGround,
        _ => null,
    };

    /// <summary>The request a script word asks for: <c>mode:annihilation</c> or <c>mode:seize</c> give <see cref="DevCommandKind.PickMode"/> with the mode; anything else false.</summary>
    public static bool TryCommand(string name, string arg, out DevCommandKind kind, out byte argument)
    {
        kind = DevCommandKind.PickMode; argument = 0;
        if (name != "mode" || Parse(arg) is not { } mode) return false;
        argument = (byte)mode;
        return true;
    }
}
