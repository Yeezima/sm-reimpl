using SmSim;
using SmTool;

namespace SmFormats.Tests;

/// <summary>
/// tuning-panel M1-T2: <c>smtool tuning apply</c> validates an export before it becomes the build default: the changed values only, keys and values this build takes, nothing written for a file with
/// any change it cannot take. Synthetic config (no install); files in a private temp folder.
/// </summary>
public class TuningConfigCommandTests
{
    static string Folder() => Path.Combine(Path.GetTempPath(), "sm-tuning-tool-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Apply_writes_a_validated_copy_with_changed_values_only()
    {
        string folder = Folder();
        Directory.CreateDirectory(folder);
        try
        {
            var join = new SimConfig();
            string export = Path.Combine(folder, "tuning-20261219-120000.json");
            File.WriteAllText(export, $$"""{ "format": 1, "catalog": 1, "name": "owner try", "profile": "extended", "build": "abc1234", "changes": [ { "key": "body/marine/health_max", "value": 260 }, { "key": "body/marine/armour_regen_delay", "value": {{join.ShieldRegenDelay.ToString(System.Globalization.CultureInfo.InvariantCulture)}} } ] }""");
            string output = Path.Combine(folder, "config", "tuning-default.json");
            Assert.True(TuningConfigCommand.Apply(export, output, join, out string report), report);
            var doc = TuningFile.Parse(File.ReadAllText(output));
            Assert.Single(doc.Changes);                                    // the value equal to the build's own is dropped
            Assert.Equal(("body/marine/health_max", 260f), (doc.Changes[0].Key, doc.Changes[0].Value));
            Assert.Equal("owner try", doc.Name);
            Assert.Contains("health_max -> 260", report);
            // what was written is the same set when read back
            var set = TuningFile.Resolve(doc, join, out var problems);
            Assert.Empty(problems);
            Assert.Equal(TuningFile.Resolve(TuningFile.Parse(File.ReadAllText(export)), join, out _).Hash, set.Hash);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void A_file_with_a_change_this_build_cannot_take_is_refused_and_nothing_is_written()
    {
        string folder = Folder();
        Directory.CreateDirectory(folder);
        try
        {
            var join = new SimConfig();
            string output = Path.Combine(folder, "out.json");
            foreach (var bad in new[]
            {
                """{ "format": 1, "changes": [ { "key": "body/marine/health_max", "value": 260 }, { "key": "no/such/row", "value": 1 } ] }""",
                """{ "format": 1, "changes": [ { "key": "body/marine/health_max", "value": 0 } ] }""",           // below the row's minimum
                """{ "format": 1, "changes": [ { "key": "scoring/respawn_time", "value": 3 } ] }""",             // a read-only mirror of a host rule
                """{ "format": 2, "changes": [] }""",
                "not json",
            })
            {
                string file = Path.Combine(folder, "bad.json");
                File.WriteAllText(file, bad);
                Assert.False(TuningConfigCommand.Apply(file, output, join, out string report), bad);
                Assert.False(File.Exists(output), bad);
                Assert.False(string.IsNullOrWhiteSpace(report));
            }
            Assert.False(TuningConfigCommand.Check(Path.Combine(folder, "missing.json"), join, out string missing));
            Assert.Contains("not found", missing);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Apply_onto_an_existing_default_keeps_its_entries_and_replace_writes_the_file_alone()
    {
        string folder = Folder();
        Directory.CreateDirectory(folder);
        try
        {
            var join = new SimConfig();
            string Inv(float f) => f.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string output = Path.Combine(folder, "config", "tuning-default.json");
            string first = Path.Combine(folder, "first.json"), second = Path.Combine(folder, "second.json");
            File.WriteAllText(first, """{ "format": 1, "name": "first", "changes": [ { "key": "body/marine/health_max", "value": 260 }, { "key": "body/marine/armour_max", "value": 80 } ] }""");
            Assert.True(TuningConfigCommand.Apply(first, output, join, out string r1), r1);
            // a second promotion (an export taken on a build that already has the first: it lists only its new edit, plus armour set back to the data's value)
            File.WriteAllText(second, $$"""{ "format": 1, "name": "second", "changes": [ { "key": "body/marine/armour_regen_rate", "value": 11 }, { "key": "body/marine/armour_max", "value": {{Inv(join.ShieldMax)}} } ] }""");
            Assert.True(TuningConfigCommand.Apply(second, output, join, out string r2), r2);
            var merged = TuningFile.Parse(File.ReadAllText(output)).Changes.ToDictionary(c => c.Key, c => c.Value);
            Assert.Equal(2, merged.Count);
            Assert.Equal(260f, merged["body/marine/health_max"]);          // the first promotion's entry is kept (review R1)
            Assert.Equal(11f, merged["body/marine/armour_regen_rate"]);    // the new one is added
            Assert.False(merged.ContainsKey("body/marine/armour_max"));    // set back to the data's value: the default's change of it is gone
            Assert.Contains("merged with the default", r2);
            // --replace: the file's changes alone
            Assert.True(TuningConfigCommand.Apply(second, output, join, out string r3, replace: true), r3);
            var replaced = TuningFile.Parse(File.ReadAllText(output)).Changes;
            Assert.Equal(("body/marine/armour_regen_rate", 11f), (Assert.Single(replaced).Key, replaced[0].Value));
            // an existing default that is not a tuning file: refused, nothing written
            File.WriteAllText(output, "not json");
            Assert.False(TuningConfigCommand.Apply(second, output, join, out string r4));
            Assert.Equal("not json", File.ReadAllText(output));
            Assert.Contains("--replace", r4);
            // an empty default (the repository's) is simply replaced
            File.WriteAllText(output, """{ "format": 1, "catalog": 1, "name": "", "profile": "default", "build": "", "changes": [] }""");
            Assert.True(TuningConfigCommand.Apply(first, output, join, out string r5), r5);
            Assert.Equal(2, TuningFile.Parse(File.ReadAllText(output)).Changes.Count);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void The_repositorys_default_file_is_empty_and_reads()
    {
        string root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "SmReimpl.slnx"))) root = Path.GetDirectoryName(root)!;
        Assert.NotNull(root);
        var doc = TuningFile.Parse(File.ReadAllText(Path.Combine(root!, "config", "tuning-default.json")));
        Assert.Empty(doc.Changes);
    }

    /// <summary>tuning-panel M3-P (review N17): smtool reads the panel's own export folder, so a test run's <c>SM_TUNING_CONFIGS</c> moves both.</summary>
    [Fact]
    public void The_tool_reads_the_panels_export_folder_and_follows_the_test_run_variable()
    {
        string? before = Environment.GetEnvironmentVariable("SM_TUNING_CONFIGS");
        try
        {
            Environment.SetEnvironmentVariable("SM_TUNING_CONFIGS", null);
            Assert.EndsWith(Path.Combine("sm-reimpl", "tuning-configs"), TuningConfigCommand.Folder());
            string mine = Folder();
            Environment.SetEnvironmentVariable("SM_TUNING_CONFIGS", mine);
            Assert.Equal(Path.GetFullPath(mine), TuningConfigCommand.Folder());
        }
        finally { Environment.SetEnvironmentVariable("SM_TUNING_CONFIGS", before); }
    }
}
