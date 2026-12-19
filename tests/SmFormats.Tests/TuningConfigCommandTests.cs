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
    public void The_repositorys_default_file_is_empty_and_reads()
    {
        string root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "SmReimpl.slnx"))) root = Path.GetDirectoryName(root)!;
        Assert.NotNull(root);
        var doc = TuningFile.Parse(File.ReadAllText(Path.Combine(root!, "config", "tuning-default.json")));
        Assert.Empty(doc.Changes);
    }
}
