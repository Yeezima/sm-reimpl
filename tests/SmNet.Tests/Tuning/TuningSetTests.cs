using System.Text.Json;
using SmSim;

namespace SmNet.Tests;

/// <summary>
/// tuning-panel M1-T1 (evidence SET): the deltas-only tuning set. Its hash does not depend on the order entries were made in; it round-trips through its canonical (wire) bytes and
/// through the export file; an entry equal to the build default is dropped; the file holds the changed values only, never an original or default value. Synthetic configs only.
/// </summary>
public class TuningSetTests
{
    static TuneRow Row(string key) => TuneCatalog.Default.Find(key) ?? throw new ArgumentException(key);
    static TuneEntry At(string key, float value) => new(Row(key).Id, TuneEntry.GlobalTarget, TuneEntry.BaseVariant, value);

    static readonly TuneEntry[] Three = [At("body/marine/health_max", 150f), At("body/marine/armour_regen_delay", 4f), At("body/marine/armour_max", 80f)];

    [Fact]
    public void The_hash_and_equality_do_not_depend_on_the_order_of_the_edits()
    {
        var a = TuningSet.FromEntries(Three);
        var b = TuningSet.FromEntries(Three.Reverse());
        var c = TuningSet.Empty.With(Three[1]).With(Three[2]).With(Three[0]);
        Assert.Equal(a, b); Assert.Equal(a, c);
        Assert.Equal(a.Hash, b.Hash); Assert.Equal(a.Hash, c.Hash);
        Assert.Equal(a.CanonicalBytes(), c.CanonicalBytes());
        Assert.Equal(3, a.Count);
        Assert.NotEqual(a.Hash, TuningSet.Empty.Hash);
        Assert.NotEqual(a.Hash, a.With(At("body/marine/health_max", 151f)).Hash);
    }

    [Fact]
    public void With_replaces_an_entry_and_reset_removes_it()
    {
        var s = TuningSet.FromEntries(Three);
        var replaced = s.With(At("body/marine/health_max", 90f));
        Assert.Equal(3, replaced.Count);
        Assert.True(replaced.TryGet(Row("body/marine/health_max").Id, TuneEntry.GlobalTarget, TuneEntry.BaseVariant, out float v));
        Assert.Equal(90f, v);
        var reset = replaced.Reset(Row("body/marine/health_max").Id, TuneEntry.GlobalTarget, TuneEntry.BaseVariant);
        Assert.Equal(2, reset.Count);
        Assert.False(reset.TryGet(Row("body/marine/health_max").Id, TuneEntry.GlobalTarget, TuneEntry.BaseVariant, out _));
        Assert.True(s.ResetAll().IsEmpty);
        Assert.Same(TuningSet.Empty, TuningSet.FromEntries([]));
        // the last of two entries for one key wins
        Assert.Equal(At("body/marine/health_max", 2f), Assert.Single(TuningSet.FromEntries([At("body/marine/health_max", 1f), At("body/marine/health_max", 2f)]).Entries));
        // minus zero is zero
        Assert.Equal(TuningSet.Empty.With(At("body/marine/armour_max", 0f)), TuningSet.Empty.With(At("body/marine/armour_max", -0f)));
    }

    [Fact]
    public void The_canonical_bytes_are_nine_per_entry_and_round_trip()
    {
        var s = TuningSet.FromEntries(Three);
        var bytes = s.CanonicalBytes();
        Assert.Equal(9 * 3, bytes.Length);
        Assert.True(TuningSet.TryFromCanonical(bytes, out var back));
        Assert.Equal(s, back);
        Assert.Equal(s.Hash, back.Hash);
        Assert.False(TuningSet.TryFromCanonical(bytes.AsSpan(0, 10).ToArray(), out _));   // not a whole number of entries
        Assert.True(TuningSet.TryFromCanonical([], out var none));
        Assert.True(none.IsEmpty);
    }

    [Fact]
    public void An_entry_equal_to_the_build_default_is_dropped()
    {
        var c = TuningEmptyTests.Duel;
        var s = TuningSet.FromEntries([.. Three, At("body/marine/health_regen_rate", c.HealthRegenRate)]);
        var dropped = s.WithoutDefaults(c);
        Assert.Equal(3, dropped.Count);
        Assert.Equal(TuningSet.FromEntries(Three), dropped);
        Assert.Equal(dropped, TuningApply.Resolve(c, s).Applied);
        // and editing a value back to the default removes it
        Assert.Equal(2, dropped.With(At("body/marine/health_max", c.HealthMax), c).Count);
    }

    [Fact]
    public void Export_and_import_give_the_same_set_and_hash()
    {
        var c = TuningEmptyTests.Duel;
        var s = TuningSet.FromEntries(Three);
        string json = TuningFile.Write(s, c, "evening test", "extended", "abc1234");
        var doc = TuningFile.Parse(json);
        Assert.Equal(TuningFile.Format, doc.Format);
        Assert.Equal(TuneCatalog.Default.Version, doc.Catalog);
        Assert.Equal("evening test", doc.Name);
        Assert.Equal("extended", doc.Profile);
        Assert.Equal("abc1234", doc.Build);
        Assert.Equal(3, doc.Changes.Count);
        var back = TuningFile.Resolve(doc, c, out var problems);
        Assert.Empty(problems);
        Assert.Equal(s, back);
        Assert.Equal(s.Hash, back.Hash);
        Assert.Equal(TuningApply.Apply(c, s).Hash(), TuningApply.Apply(c, back).Hash());
    }

    [Fact]
    public void The_export_holds_changed_values_only_and_no_original_value()
    {
        var c = TuningEmptyTests.Duel;
        var s = TuningSet.FromEntries([.. Three, At("body/marine/health_regen_rate", c.HealthRegenRate)]);
        string json = TuningFile.Write(s, c, "n", "faithful", "b");
        using var doc = JsonDocument.Parse(json);
        var top = doc.RootElement.EnumerateObject().Select(p => p.Name).ToHashSet();
        Assert.Equal(new HashSet<string> { "format", "catalog", "name", "profile", "build", "changes" }, top);
        var changes = doc.RootElement.GetProperty("changes").EnumerateArray().ToList();
        Assert.Equal(3, changes.Count);   // the default-equal entry is not written
        foreach (var ch in changes)
            Assert.Equal(new HashSet<string> { "key", "value", "note" }, ch.EnumerateObject().Select(p => p.Name).ToHashSet());
        foreach (string word in new[] { "original", "was", "default", "baseline" })
            Assert.DoesNotContain("\"" + word, json, StringComparison.OrdinalIgnoreCase);
        // the config's own values for the edited rows appear nowhere in the file
        foreach (float v in new[] { c.HealthMax, c.ShieldRegenDelay, c.ShieldMax })
            Assert.DoesNotContain(changes, ch => ch.GetProperty("value").GetSingle() == v);
    }

    [Fact]
    public void Import_reports_unknown_keys_bad_values_and_read_only_rows_and_keeps_the_rest()
    {
        var c = TuningEmptyTests.Duel;
        const string json = """
            { "format": 1, "catalog": 1, "name": "x", "profile": "faithful", "build": "b",
              "changes": [ { "key": "body/marine/health_max", "value": 120, "note": "" },
                           { "key": "body/marine/no_such_field", "value": 1, "note": "" },
                           { "key": "body/marine/armour_max", "value": -5, "note": "" },
                           { "key": "scoring/respawn_time", "value": 2, "note": "" } ] }
            """;
        var set = TuningFile.Resolve(TuningFile.Parse(json), c, out var problems);
        Assert.Equal(At("body/marine/health_max", 120f), Assert.Single(set.Entries));
        Assert.Equal(3, problems.Count);
        Assert.Contains(problems, p => p.Contains("no_such_field", StringComparison.Ordinal));
        Assert.Throws<FormatException>(() => TuningFile.Parse("{ \"format\": 2, \"changes\": [] }"));
        Assert.Throws<FormatException>(() => TuningFile.Parse("not json"));
    }

    [Fact]
    public void The_export_file_name_is_the_local_date_and_time()
    {
        var at = new DateTime(2026, 12, 19, 21, 5, 9);
        Assert.Equal("tuning-20261219-210509.json", TuningFile.ExportName(at));
    }
}
