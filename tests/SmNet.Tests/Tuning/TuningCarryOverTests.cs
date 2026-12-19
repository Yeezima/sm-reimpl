using System.Net;
using SmContent;
using SmNet;
using SmServer;
using SmSim;

namespace SmNet.Tests;

/// <summary>
/// tuning-panel M1-T2: the live set's files on the server side: the carry-over file a loopback <c>--dev-tools</c> server writes (changes only, by key), <c>--tuning FILE</c> reading it back to the
/// same set, the supervisor passing it to the next child only with <c>--dev-tools</c>, the start-up options' gate, and the promoted default (empty in this build: nothing changes; a non-empty one
/// moves the config hash and is skipped by Musou Mode, Warfront and the restore switch). Synthetic configs only; files in a private temp folder.
/// </summary>
public class TuningCarryOverTests
{
    static readonly LinkConditions Link = new(TimeSpan.FromMilliseconds(2), TimeSpan.Zero, 0);
    static TuneEntry E(ushort row, float value) => new(row, TuneEntry.GlobalTarget, TuneEntry.BaseVariant, value);

    static string TempFolder() => Path.Combine(Path.GetTempPath(), "sm-tuning-test-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void A_dev_server_writes_its_set_to_the_carry_file_with_changed_values_only_and_a_new_server_reads_it_back_to_the_same_set()
    {
        string folder = TempFolder();
        try
        {
            string carry = Path.Combine(folder, "carry.json");
            var options = new ServerOptions { DevTools = new DevToolsSetup(IPAddress.Loopback, null), TuningCarryFile = carry };
            var h = new Harness(Link, seed: 3, 1, new SimConfig(), options);
            h.Run(TimeSpan.FromSeconds(2));
            var join = h.Server.World.JoinConfig;
            // one real change, one equal to the match's own value (dropped: deltas only)
            h.Clients[0].SendTuneEdit(DevTuneOp.Apply, [E(1, 321f), E(5, join.ShieldRegenDelay)]);
            h.Run(TimeSpan.FromSeconds(1));
            Assert.True(File.Exists(carry));
            string text = File.ReadAllText(carry);
            var doc = TuningFile.Parse(text);
            Assert.Single(doc.Changes);
            Assert.Equal(("body/marine/health_max", 321f), (doc.Changes[0].Key, doc.Changes[0].Value));
            Assert.DoesNotContain("armour_regen_delay", text);
            foreach (var word in new[] { "was", "original", "default\"" }) Assert.DoesNotContain(word, text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(join.HealthMax.ToString(System.Globalization.CultureInfo.InvariantCulture), text);

            var next = new Harness(Link, seed: 4, 0, new SimConfig(), new ServerOptions { DevTools = new DevToolsSetup(IPAddress.Loopback, null) });
            Assert.True(next.Server.LoadTuningText(text, "carry.json", out string message));
            Assert.Contains("1 value(s) changed", message);
            Assert.Equal(h.Server.LiveTuning.Hash, next.Server.LiveTuning.Hash);   // import after export: the same set
            Assert.Equal(321f, next.Server.World.Config.HealthMax);

            // Reset all writes an empty file: the next match starts with none
            h.Clients[0].SendTuneEdit(DevTuneOp.ResetAll, []);
            h.Run(TimeSpan.FromSeconds(1));
            Assert.Empty(TuningFile.Parse(File.ReadAllText(carry)).Changes);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public void A_file_with_unknown_keys_and_bad_values_loads_the_rest_and_says_what_was_dropped_and_nonsense_is_refused()
    {
        var h = new Harness(Link, seed: 5, 0, new SimConfig(), new ServerOptions { DevTools = new DevToolsSetup(IPAddress.Loopback, null) });
        string text = """{ "format": 1, "catalog": 1, "name": "t", "profile": "faithful", "build": "", "changes": [ { "key": "body/marine/health_max", "value": 300 }, { "key": "no/such/row", "value": 1 }, { "key": "body/marine/armour_max", "value": -5 } ] }""";
        Assert.True(h.Server.LoadTuningText(text, "t.json", out string message));
        Assert.Equal(300f, h.Server.World.Config.HealthMax);
        Assert.Single(h.Server.LiveTuning.Entries);
        Assert.Contains("no/such/row", message);
        Assert.Contains("armour_max", message);
        Assert.False(h.Server.LoadTuningText("not json", "bad.json", out message));
        Assert.Contains("bad.json", message);
    }

    [Fact]
    public void The_supervisor_passes_the_carry_file_to_the_next_child_only_with_the_dev_tools()
    {
        string carry = Path.Combine("x", "sm-tuning-1-a.json");
        // no file yet (the first child): only where to write it
        var first = RotationSupervisor.WithTuningCarry(["--bind", "127.0.0.1", "--dev-tools", "--tuning", "mine.json"], carry, carryExists: false);
        Assert.Equal(["--bind", "127.0.0.1", "--dev-tools", "--tuning", "mine.json", "--tuning-carry", carry], first);
        // after a pick: the carry file replaces the given one, and an inherited carry argument is not doubled
        var next = RotationSupervisor.WithTuningCarry([.. first], carry, carryExists: true);
        Assert.Equal(["--bind", "127.0.0.1", "--dev-tools", "--tuning-carry", carry, "--tuning", carry], next);
        Assert.Single(next, a => a == "--tuning-carry");
        // a server without the tools: nothing added
        List<string> plain = ["--bind", "127.0.0.1", "--map", "m"];
        Assert.Equal(plain, RotationSupervisor.WithTuningCarry([.. plain], carry, carryExists: true));
        // the child's command line reads them
        Assert.True(ServerCommandLine.TryParse([.. next], out var cli, out _));
        Assert.Equal((carry, carry), (cli!.TuningFile, cli.TuningCarryFile));
        Assert.True(ServerCommandLine.TryParse(["--old-tuning"], out cli, out _));
        Assert.True(cli!.OldTuning);
    }

    [Fact]
    public void Stale_carry_files_of_gone_supervisors_are_swept_and_live_ones_and_strangers_kept()
    {
        string folder = TempFolder();
        Directory.CreateDirectory(folder);
        try
        {
            string gone = Path.Combine(folder, $"sm-tuning-111-{Guid.NewGuid():N}.json"), live = Path.Combine(folder, $"sm-tuning-222-{Guid.NewGuid():N}.json");
            string stranger = Path.Combine(folder, "notes.json"), temp = gone + ".tmp";
            foreach (var f in new[] { gone, live, stranger, temp }) File.WriteAllText(f, "{}");
            int removed = RotationSupervisor.SweepStaleTuningCarry(folder, pid => pid == 222);
            Assert.Equal(2, removed);   // the gone supervisor's file and its half-written temp
            Assert.False(File.Exists(gone));
            Assert.False(File.Exists(temp));
            Assert.True(File.Exists(live));
            Assert.True(File.Exists(stranger));
            Assert.Equal(0, RotationSupervisor.SweepStaleTuningCarry(Path.Combine(folder, "missing")));   // no folder: nothing to do
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void A_server_with_the_old_tuning_switch_gives_it_to_the_bots_it_starts()
    {
        var info = new System.Diagnostics.ProcessStartInfo("bot.exe");
        ProcessBotLauncher.ApplyRestoreEnvironment(info, oldTuning: true);
        Assert.Equal("1", info.Environment["SM_OLD_TUNING"]);
        var plain = new System.Diagnostics.ProcessStartInfo("bot.exe");
        plain.Environment.Remove("SM_OLD_TUNING");
        ProcessBotLauncher.ApplyRestoreEnvironment(plain, oldTuning: false);
        Assert.False(plain.Environment.ContainsKey("SM_OLD_TUNING"));
    }

    [Fact]
    public void The_shipped_default_is_empty_and_changes_no_config()
    {
        Assert.Null(GameplayTuning.TuningDefaultError);
        Assert.NotNull(GameplayTuning.TuningDefault);
        Assert.Empty(GameplayTuning.TuningDefault!.Changes);   // ships empty: every existing config hash is unchanged
        var t = new GameplayTuning(new SimConfig(), "test", [], []);
        Assert.Same(t, GameplayTuning.WithTuningDefault(t));
    }

    [Fact]
    public void A_promoted_default_changes_values_and_the_hash_except_under_the_restore_switch_and_in_Musou_and_Warfront()
    {
        var doc = TuningFile.Parse("""{ "format": 1, "catalog": 1, "name": "owner", "profile": "", "build": "", "changes": [ { "key": "body/marine/health_max", "value": 250 } ] }""");
        var t = new GameplayTuning(new SimConfig(), "test", [], []);
        var promoted = GameplayTuning.WithTuningDefault(t, doc: doc);
        Assert.Equal(250f, promoted.Config.HealthMax);
        Assert.Single(promoted.Config.TuningDefault.Entries);
        Assert.NotEqual(t.Config.Hash(), promoted.Config.Hash());                       // a build with a default meets only builds with the same one
        Assert.Equal(promoted.Config.Hash(), GameplayTuning.WithTuningDefault(t, doc: doc).Config.Hash());   // deterministic: server, client and bots agree
        Assert.Same(t, GameplayTuning.WithTuningDefault(t, oldTuning: true, doc: doc));   // --old-tuning / SM_OLD_TUNING=1
        foreach (var mode in new[] { ContentExtras.Musou, ContentExtras.Warfront })
        {
            var m = new GameplayTuning(new SimConfig { Extras = mode }, "test", [], []);
            Assert.Same(m, GameplayTuning.WithTuningDefault(m, doc: doc));
        }
        // a key this profile does not load is skipped with a note, the rest applies
        var partial = TuningFile.Parse("""{ "format": 1, "changes": [ { "key": "body/marine/health_max", "value": 250 }, { "key": "weapon/nothing/damage", "value": 3 } ] }""");
        var withNote = GameplayTuning.WithTuningDefault(t, doc: partial);
        Assert.Equal(250f, withNote.Config.HealthMax);
        Assert.Contains(withNote.Notes, n => n.Contains("skipped", StringComparison.Ordinal));
    }

    [Fact]
    public void The_live_set_never_reaches_the_handshake_hash_and_a_default_does()
    {
        var h = new Harness(Link, seed: 6, 0, new SimConfig(), new ServerOptions { DevTools = new DevToolsSetup(IPAddress.Loopback, null) });
        ulong before = h.Server.World.JoinConfig.Hash();
        h.Server.SetTuning(TuningSet.FromEntries([E(1, 321f)]));
        Assert.Equal(before, h.Server.World.JoinConfig.Hash());
        Assert.True(h.Server.World.Config.TuningDefault.IsEmpty);   // live edits are never recorded as a default
    }
}
