using System.Text.RegularExpressions;
using SmMapmaker;

namespace SmMapmaker.Tests;

/// <summary>Play test memory (batch mapmaker-memory-1208, docs/mapmaker.md "Play test memory"): the low-memory threshold, the warning's words, and one default bot count everywhere.</summary>
public sealed class PlaytestMemoryTests
{
    const long MiB = 1024L * 1024;
    const long GiB = 1024 * MiB;

    static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "SmReimpl.slnx"))) return d.FullName;
        throw new InvalidOperationException("repository root not found");
    }

    static string Read(params string[] parts) => File.ReadAllText(Path.Combine([RepoRoot(), .. parts]));

    [Fact]
    public void The_threshold_is_the_game_every_bot_on_both_sides_and_the_margin()
    {
        Assert.Equal(PlaytestMemory.GameBytes + PlaytestMemory.MarginBytes, PlaytestMemory.NeededBytes(0));
        Assert.Equal(PlaytestMemory.GameBytes + 2 * PlaytestMemory.BotBytes + PlaytestMemory.MarginBytes, PlaytestMemory.NeededBytes(1));
        Assert.Equal(PlaytestMemory.NeededBytes(1) + 4 * PlaytestMemory.BotBytes, PlaytestMemory.NeededBytes(3));
        Assert.Equal(PlaytestMemory.NeededBytes(PlaytestMemory.MaxBotsPerSide), PlaytestMemory.NeededBytes(40));   // clamped like the scripts' range
        Assert.Equal(PlaytestMemory.NeededBytes(0), PlaytestMemory.NeededBytes(-2));
    }

    [Fact]
    public void No_warning_when_there_is_room_or_the_free_memory_is_unknown()
    {
        long need = PlaytestMemory.NeededBytes(1);
        Assert.Null(PlaytestMemory.Warning(need, need, 1));                // exactly enough is enough
        Assert.Null(PlaytestMemory.Warning(16 * GiB, 32 * GiB, 1));
        Assert.Null(PlaytestMemory.Warning(-1, -1, 6));                    // not known: never a false alarm
    }

    [Fact]
    public void Low_ram_or_low_commit_warns_with_the_numbers_and_what_to_do()
    {
        long need = PlaytestMemory.NeededBytes(3);
        string? ram = PlaytestMemory.Warning(1500 * MiB, 32 * GiB, 3);
        Assert.NotNull(ram);
        Assert.Contains("1.5 GB of memory free", ram);
        Assert.Contains("3 bots a side (6 background copies of the game)", ram);
        Assert.Contains($"about {need / (double)GiB:0.0} GB".Replace(',', '.'), ram);
        Assert.Contains("lower Bots a side", ram);
        Assert.Contains("PLAY TEST MAP", ram);

        string? commit = PlaytestMemory.Warning(16 * GiB, 2 * GiB, 1);
        Assert.NotNull(commit);
        Assert.Contains("2.0 GB of memory free to commit", commit);
        Assert.Contains("1 bot a side (2 background copies", commit);

        string? none = PlaytestMemory.Warning(500 * MiB, -1, 0);
        Assert.NotNull(none);
        Assert.Contains("a play test with no bots", none);
        Assert.DoesNotContain("lower Bots a side", none);                  // nothing to lower
        Assert.Null(PlaytestMemory.Warning(PlaytestMemory.NeededBytes(0), -1, 0));
    }

    [Fact]
    public void Every_play_test_starts_with_the_same_default_bot_count()
    {
        int d = PlaytestMemory.DefaultBotsPerSide;
        Assert.Equal(1, d);
        // both play test scripts (the checkout's and the tester install's)
        foreach (var script in new[] { Read("tools", "mapmaker-playtest.ps1"), Read("mapmaker", "playtest.ps1") })
        {
            Assert.Matches(new Regex(@"\[int\]\$Bots = " + d + @"\b"), script);
            Assert.Contains($"[-Bots {d}]", script);
            Assert.Matches(new Regex(@"\$Bots -lt 0 -or \$Bots -gt " + PlaytestMemory.MaxBotsPerSide + @"\b"), script);
        }
        // the launcher's PLAY TEST MAP (SmLauncher.Core does not reference the Mapmaker core, so its constant is checked here)
        Assert.Contains($"public const int DefaultBots = {d};", Read("src", "SmLauncher.Core", "MapPlaytest.cs"));
        Assert.Contains($"public const int MaxBots = {PlaytestMemory.MaxBotsPerSide};", Read("src", "SmLauncher.Core", "MapPlaytest.cs"));
        // the Test tab's spin box reads the constants
        Assert.Contains("Value = PlaytestMemory.DefaultBotsPerSide", Read("mapmaker", "addons", "sm_mapmaker", "MapmakerDock.Start.cs"));
    }

    [Fact]
    public void The_play_test_pauses_the_editor_views_and_brings_them_back()
    {
        string flow = Read("mapmaker", "addons", "sm_mapmaker", "MapmakerPlugin.Flow.cs");
        string mem = Read("mapmaker", "addons", "sm_mapmaker", "MapmakerPlugin.PlayMemory.cs");
        string plugin = Read("mapmaker", "addons", "sm_mapmaker", "MapmakerPlugin.cs");
        string dock = Read("mapmaker", "addons", "sm_mapmaker", "MapmakerDock.Start.cs");
        // on at the start of a play test, off at its end and when the plugin leaves (the views belong to the editor)
        Assert.Contains("EnterPlayMemorySaving();", flow);
        Assert.Contains("LeavePlayMemorySaving();", flow);
        Assert.Contains("LeavePlayMemorySaving();", plugin);
        // a stretched container owns its view's size: stretch off before shrinking, back on to restore
        Assert.True(mem.IndexOf("container.Stretch = false", StringComparison.Ordinal) < mem.IndexOf("vp.Size = new Vector2I(2, 2)", StringComparison.Ordinal));
        Assert.Contains("h.Container.Stretch = true", mem);
        Assert.Contains("NotificationApplicationFocusIn", mem);
        // started from a dialog the editor may not report the focus yet: no pause at the start itself, only a re-check half a second later (batch 6 review F1)
        string enter = mem[mem.IndexOf("void EnterPlayMemorySaving()", StringComparison.Ordinal)..mem.IndexOf("void LeavePlayMemorySaving()", StringComparison.Ordinal)];
        Assert.Contains("DropRebuildableCaches();", enter);
        Assert.DoesNotContain("if (!DisplayServer.WindowIsFocused()) PauseViews();", enter);
        Assert.Contains("CreateTimer(0.5).Timeout += () => { if (PlayMemorySaving && PlayRunning && !DisplayServer.WindowIsFocused()) PauseViews(); }", enter);
        // the warning comes before the play test, and only "Play test anyway" starts it
        Assert.Contains("PlayMemoryWarning((int)_playBots.Value) is { } warning) { ShowLowMemory(file, warning); return; }", dock);
        Assert.Contains("_lowMemory.Confirmed += () => StartPicked(_lowMemoryFile);", dock);
    }
}
