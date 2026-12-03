using SmSim;

namespace SmServer;

/// <summary>
/// Host rules M2 (the mode-pick review's generalisation): the one converter between a Classic PvP mode and the words of <c>--mode</c>, the supervisor's pick file and its
/// <c>SM_DEV_HOME_MODE</c> variable. Before M2 three copies read and wrote them (<c>GameServer.ModeWord</c>, <c>RotationSupervisor.ModeFromWord</c>, <c>HomeModeFromEnvironment</c>).
/// </summary>
public static class ModeWords
{
    public const string Annihilation = "annihilation", Seize = "seize", Ffa = "ffa";

    /// <summary>A <c>--mode</c> word: <c>annihilation</c>, <c>seize</c> or <c>ffa</c> (Annihilation's rules without teams); false for anything else.</summary>
    public static bool TryParse(string? word, out GameMode mode, out bool teams)
    {
        (mode, teams) = word switch
        {
            Seize => (GameMode.SeizeGround, true),
            Annihilation => (GameMode.Annihilation, true),
            Ffa => (GameMode.Annihilation, false),
            _ => (GameMode.Annihilation, true),
        };
        return word is Seize or Annihilation or Ffa;
    }

    /// <summary>The Classic mode a word plays on (<c>ffa</c> plays on Annihilation's rules), else null.</summary>
    public static GameMode? Mode(string? word) => TryParse(word, out var mode, out _) ? mode : null;

    /// <summary>A mode a pick gives (<c>seize</c> or <c>annihilation</c>; never <c>ffa</c>: a pick always names a team mode), else null.</summary>
    public static GameMode? PickMode(string? word) => word is Seize or Annihilation ? Mode(word) : null;

    /// <summary>The <c>--mode</c> word of a Classic PvP team mode.</summary>
    public static string Word(GameMode mode) => mode == GameMode.SeizeGround ? Seize : Annihilation;

    /// <summary>A mode's name in the panel's and the log's words.</summary>
    public static string Name(GameMode mode) => mode == GameMode.SeizeGround ? "Seize Ground" : "Annihilation";
}
