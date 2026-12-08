namespace SmMapmaker;

/// <summary>
/// How much memory a Mapmaker play test takes, and when to warn before starting one (docs/mapmaker.md "Play test memory", batch mapmaker-memory-1208). The owner and a tester ran out of
/// memory during a play test and a tester's game failed with Vulkan error -2 (out of device memory), Support 2026-12-04. Each bot is a whole background copy of the game, so the bots
/// are most of a play test's memory; the default is one a side (both teams present, routes and spawns exercised; F6 adds more in the game). The figures below are what one play test
/// was measured to take in a checkout (the bots there run on the Godot editor binary, a little heavier than the tester's exported game), rounded up. Added content: the Mapmaker only;
/// nothing here touches a match.
/// </summary>
public static class PlaytestMemory
{
    /// <summary>Bots a side a new play test starts with (the Test tab, the play test scripts and the launcher's PLAY TEST MAP). Was 3 a side until 2026-12-08.</summary>
    public const int DefaultBotsPerSide = 1;

    /// <summary>The most bots a side the play test scripts take.</summary>
    public const int MaxBotsPerSide = 6;

    const long MiB = 1024L * 1024;

    /// <summary>The server and the player's game window together (measured working set, rounded up).</summary>
    public const long GameBytes = 1800 * MiB;

    /// <summary>One bot (a headless copy of the game; measured working set, rounded up).</summary>
    public const long BotBytes = 350 * MiB;

    /// <summary>Kept free on top, for Windows and the editor's own growth while the game runs.</summary>
    public const long MarginBytes = 1024 * MiB;

    /// <summary>What a play test with <paramref name="botsPerSide"/> bots a side needs free before it starts: the game and server, every bot on both sides, and the margin.</summary>
    public static long NeededBytes(int botsPerSide) => GameBytes + 2L * Math.Clamp(botsPerSide, 0, MaxBotsPerSide) * BotBytes + MarginBytes;

    /// <summary>
    /// The warning to show before a play test, or null when there is room. <paramref name="availablePhysical"/> is the RAM Windows reports as available (Task Manager's "Available");
    /// <paramref name="availableCommit"/> is how much more can be committed before Windows refuses memory (commit limit minus commit charge). A negative value means "not known" and is
    /// not checked. The threshold is <see cref="NeededBytes"/>: below it the play test would push the PC into paging or out of memory.
    /// </summary>
    public static string? Warning(long availablePhysical, long availableCommit, int botsPerSide)
    {
        long need = NeededBytes(botsPerSide);
        bool lowRam = availablePhysical >= 0 && availablePhysical < need;
        bool lowCommit = availableCommit >= 0 && availableCommit < need;
        if (!lowRam && !lowCommit) return null;
        long have = lowRam && lowCommit ? Math.Min(availablePhysical, availableCommit) : lowRam ? availablePhysical : availableCommit;
        int bots = Math.Clamp(botsPerSide, 0, MaxBotsPerSide);
        string what = bots == 0 ? "a play test with no bots" : $"a play test with {bots} bot{(bots == 1 ? "" : "s")} a side ({2 * bots} background copies of the game)";
        string fewer = bots > 0 ? " or lower Bots a side on the Test tab" : "";
        return $"This PC has {Gb(have)} of memory free{(lowRam ? "" : " to commit")}, and {what} needs about {Gb(need)}. "
            + $"The game may run out of memory (a Vulkan error -2, or Windows closing programs). Close other programs{fewer}, "
            + "or close the Mapmaker and use the launcher's PLAY TEST MAP. The Mapmaker pauses its own 3D view during the play test to save memory.";
    }

    static string Gb(long bytes) => (bytes / (1024.0 * MiB)).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " GB";
}
