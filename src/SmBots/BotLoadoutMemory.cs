using SmSim;

namespace SmBots;

/// <summary>
/// The Classic bot overhaul M0 (the owner, 2026-12-01; ours): what a Classic PvP bot remembers about its loadout and skill for as long as its process runs (a restarted bot starts fresh).
/// <list type="bullet">
/// <item><b>Keep rule:</b> the bot keeps its preset (<see cref="Key"/>) until it has died <see cref="KeepDeaths"/> times in a row without a kill; a kill sets the count back to 0. The third such death
/// asks for a new preset (<see cref="NoteDeath"/> returns true), which the brain draws (never the current one) and which takes effect at the next respawn.</item>
/// <item><b>Skill step</b> (<see cref="BotSkillSteps"/>): 1..5, step 1 today's bot; a kill, a point capture or a point defend moves it one step up, ANY death back to step 1.</item>
/// </list>
/// Engine-free and single-threaded (the client's main thread).
/// </summary>
public sealed class BotLoadoutMemory
{
    /// <summary>Deaths in a row without a kill that change the preset (the owner: "died 3 times in a row without a kill").</summary>
    public const int KeepDeaths = 3;

    /// <summary>The preset the bot plays (its key), or null before the first draw.</summary>
    public string? Key { get; set; }
    /// <summary>Deaths since the last kill (or since the last change), 0..<see cref="KeepDeaths"/>-1 between events.</summary>
    public int DeathsWithoutKill { get; private set; }
    /// <summary>The skill step, 1..5.</summary>
    public int Step { get; private set; } = BotSkillSteps.Min;
    /// <summary>The look drawn with the preset for each side (decision 2026-12-02-bot-chapters-armour: it changes only with the loadout), or null before the first draw.</summary>
    public BotLookPick? MarineLook { get; set; }
    public BotLookPick? ChaosLook { get; set; }
    /// <summary>The bot wears Legion of the Damned (skill step 5, Space Marines); its next death reverts it.</summary>
    public bool Legion { get; set; }
    /// <summary>Presets changed by the keep rule so far (the log).</summary>
    public int Changes { get; private set; }
    /// <summary>Kills, deaths, captures and defends seen (the log and tests).</summary>
    public int Kills { get; private set; }
    public int Deaths { get; private set; }
    public int Captures { get; private set; }
    public int Defends { get; private set; }

    /// <summary>A kill by the bot: the keep count back to 0, one skill step up.</summary>
    public void NoteKill() { Kills++; DeathsWithoutKill = 0; StepUp(); }

    /// <summary>A point the bot stood on became its side's: one skill step up.</summary>
    public void NoteCapture() { Captures++; StepUp(); }

    /// <summary>The bot defended a point (an interpretation, <c>ClassicBotBrain.BotLoadout.cs</c>): one skill step up.</summary>
    public void NoteDefend() { Defends++; StepUp(); }

    /// <summary>
    /// The bot died: the skill step back to 1, one more death without a kill. True when this death is the <see cref="KeepDeaths"/>-th in a row without a kill: the caller draws a new preset
    /// (<see cref="Changed"/>); the count then starts again.
    /// </summary>
    public bool NoteDeath()
    {
        Deaths++;
        Step = BotSkillSteps.Min;
        DeathsWithoutKill++;
        return DeathsWithoutKill >= KeepDeaths;
    }

    /// <summary>The keep rule changed the preset to <paramref name="key"/>: the count starts again.</summary>
    public void Changed(string key) { Key = key; DeathsWithoutKill = 0; Changes++; }

    void StepUp() => Step = Math.Min(BotSkillSteps.Max, Step + 1);
}
