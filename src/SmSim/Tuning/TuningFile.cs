using System.Globalization;
using System.Text;
using System.Text.Json;

namespace SmSim;

/// <summary>One change in an export file: the row's export key (<see cref="TuneRow.KeyFor"/>), the new value and the owner's note.</summary>
public readonly record struct TuningFileChange(string Key, float Value, string Note = "");

/// <summary>An export file as read: its format, the catalog version it was written with, its name, the content profile and build it came from, and the changes.</summary>
public sealed record TuningDoc(int Format, int Catalog, string Name, string Profile, string Build, IReadOnlyList<TuningFileChange> Changes);

/// <summary>
/// tuning-panel (architect notes section 3.6): the export and import file. Changed values only, never an original or default value:
/// <c>{ "format": 1, "catalog": N, "name": "...", "profile": "extended", "build": "&lt;short sha&gt;", "changes": [ { "key": "...", "value": 30, "note": "" } ] }</c>.
/// Exports go to <c>%LOCALAPPDATA%\sm-reimpl\tuning-configs\</c> as <see cref="ExportName"/> (never overwriting; the caller picks the folder). An import is checked against the catalog and
/// this config's names (<see cref="Resolve"/>): unknown keys and bad values are dropped and reported, the rest kept.
/// </summary>
public static class TuningFile
{
    /// <summary>The file format this build writes and reads.</summary>
    public const int Format = 1;

    /// <summary>The export's file name for local time <paramref name="at"/>: <c>tuning-YYYYMMDD-HHMMSS.json</c>.</summary>
    public static string ExportName(DateTime at) => "tuning-" + at.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".json";

    /// <summary>
    /// The file text for <paramref name="set"/> played on <paramref name="join"/>: one change per entry whose value differs from the join config's (an entry equal to it, or one this
    /// config cannot name, is left out). Nothing of the join config's own values is written.
    /// </summary>
    public static string Write(TuningSet set, SimConfig join, string name, string profile, string build, TuneCatalog? catalog = null)
    {
        catalog ??= TuneCatalog.Default;
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteNumber("format", Format);
            w.WriteNumber("catalog", catalog.Version);
            w.WriteString("name", name);
            w.WriteString("profile", profile);
            w.WriteString("build", build);
            w.WriteStartArray("changes");
            foreach (var e in set.WithoutDefaults(join, catalog).Entries)
            {
                if (catalog.KeyOf(e, join) is not { } key || !float.IsFinite(e.Value)) continue;
                w.WriteStartObject();
                w.WriteString("key", key);
                w.WriteNumber("value", e.Value);
                w.WriteString("note", "");
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    /// <summary>Reads a file's text. Throws <see cref="FormatException"/> for text that is not JSON, another format, or a change without a key or a number.</summary>
    public static TuningDoc Parse(string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }); }
        catch (JsonException ex) { throw new FormatException("not a tuning file: " + ex.Message, ex); }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new FormatException("not a tuning file: the top is not an object");
            int format = Int(root, "format") ?? throw new FormatException("not a tuning file: no format");
            if (format != Format) throw new FormatException($"tuning file format {format}: this build reads format {Format}");
            var changes = new List<TuningFileChange>();
            if (root.TryGetProperty("changes", out var list))
            {
                if (list.ValueKind != JsonValueKind.Array) throw new FormatException("tuning file: changes is not a list");
                foreach (var ch in list.EnumerateArray())
                {
                    if (ch.ValueKind != JsonValueKind.Object || !ch.TryGetProperty("key", out var k) || k.ValueKind != JsonValueKind.String
                        || !ch.TryGetProperty("value", out var v) || v.ValueKind != JsonValueKind.Number || !v.TryGetSingle(out float value))
                        throw new FormatException("tuning file: a change without a key and a number value");
                    string note = ch.TryGetProperty("note", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() ?? "" : "";
                    changes.Add(new TuningFileChange(k.GetString()!, value, note));
                }
            }
            return new TuningDoc(format, Int(root, "catalog") ?? 0, Str(root, "name"), Str(root, "profile"), Str(root, "build"), changes);
        }
    }

    static int? Int(JsonElement e, string name) => e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out int v) ? v : null;
    static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";

    /// <summary>
    /// The set a file gives on <paramref name="join"/>: each change whose key this catalog and config name and whose value <see cref="TuningApply.Check"/> accepts; a value equal to the
    /// join config's is dropped silently (deltas only). Every other change is dropped with a line in <paramref name="problems"/>. Relations are checked when the set is applied.
    /// </summary>
    public static TuningSet Resolve(TuningDoc doc, SimConfig join, out IReadOnlyList<string> problems, TuneCatalog? catalog = null)
    {
        catalog ??= TuneCatalog.Default;
        var issues = new List<string>();
        var entries = new List<TuneEntry>();
        foreach (var ch in doc.Changes)
        {
            if (!catalog.TryParseKey(ch.Key, join, out ushort row, out ushort target, out byte variant, out string reason)) { issues.Add(reason); continue; }
            var e = new TuneEntry(row, target, variant, ch.Value);
            var why = TuningApply.Check(join, e, catalog);
            if (why != TuneRefusal.None) { issues.Add($"{ch.Key}: {Words(why)}"); continue; }
            entries.Add(e);
        }
        problems = issues;
        return TuningSet.FromEntries(entries).WithoutDefaults(join, catalog);
    }

    /// <summary>A refusal in plain words (import reports, the panel's footer).</summary>
    public static string Words(TuneRefusal why) => why switch
    {
        TuneRefusal.None => "applied",
        TuneRefusal.UnknownRow => "not a tunable value of this build",
        TuneRefusal.ReadOnly => "read-only here (a host rule sets it)",
        TuneRefusal.UnknownTarget => "not in this match's content",
        TuneRefusal.NotLoaded => "its added content is not loaded",
        TuneRefusal.NotFinite => "not a number",
        TuneRefusal.OutOfRange => "outside the allowed range",
        TuneRefusal.NotWhole => "must be a whole number",
        TuneRefusal.OffStep => "not on the value's step",
        TuneRefusal.WireLimit => "larger than the network message holds",
        TuneRefusal.Relational => "conflicts with a related value",
        TuneRefusal.NotInThisMode => "this mode takes no tuning (Musou Mode, Warfront)",
        _ => why.ToString(),
    };
}
