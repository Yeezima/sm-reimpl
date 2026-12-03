using System.Text.Json;
using System.Text.Json.Nodes;
using SmSim;

namespace SmContent;

/// <summary>One saved host-rules preset: a name and its rules (stored as the share code, <see cref="RuleShareCode"/>). <see cref="BuiltIn"/>: Original or Lethal, never saved or deleted.</summary>
public sealed record RulePreset(string Name, RuleSet Rules, bool BuiltIn = false);

/// <summary>
/// Host rules M1 (engine-free; the UI comes in M3): the host's named rule presets in <c>rule-presets.json</c> in a directory the caller gives (the client passes its user settings
/// folder, tests a temp folder; never the repo or the game install). The file is <c>{"schema":1,"presets":[{"name":..,"code":"SMR1-.."}]}</c>, written atomically (temp file
/// and rename). <see cref="List"/> starts with the built-ins (<see cref="RulePresets.BuiltIn"/>: Original, Lethal), which cannot be saved over or deleted (owner, mockup round 1).
/// A bad file never throws: unreadable entries are skipped, an unreadable file reads as no saved presets and is left alone.
/// </summary>
public sealed class RulePresetStore
{
    public const string FileName = "rule-presets.json";
    public const int Schema = 1;
    /// <summary>Longest preset name (characters, after trimming).</summary>
    public const int MaxNameLength = 32;
    /// <summary>Most saved presets (the built-ins aside).</summary>
    public const int MaxPresets = 64;
    /// <summary>A preset file larger than this is not read (64 presets are a few KB).</summary>
    public const long MaxFileBytes = 262_144;

    public RulePresetStore(string directory) => Directory = directory ?? throw new ArgumentNullException(nameof(directory));

    public string Directory { get; }
    public string FilePath => Path.Combine(Directory, FileName);

    /// <summary>The built-ins, then the saved presets in the order they were first saved.</summary>
    public IReadOnlyList<RulePreset> List() => [.. RulePresets.BuiltIn.Select(b => new RulePreset(b.Name, b.Rules, BuiltIn: true)), .. ReadSaved()];

    /// <summary>The preset with this name (case-insensitive, trimmed; built-ins included), or null.</summary>
    public RulePreset? Find(string name) => List().FirstOrDefault(p => string.Equals(p.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Saves <paramref name="rules"/> under <paramref name="name"/> (a saved preset of that name is replaced in place); false with <paramref name="error"/> for an empty or too long
    /// name, a built-in's name, a full list, or a file that could not be written.
    /// </summary>
    public bool Save(string name, RuleSet rules, out string error)
    {
        ArgumentNullException.ThrowIfNull(rules);
        string trimmed = (name ?? "").Trim();
        if (trimmed.Length == 0) { error = "a preset needs a name"; return false; }
        if (trimmed.Length > MaxNameLength) { error = $"a preset name has at most {MaxNameLength} characters"; return false; }
        if (trimmed.Any(char.IsControl)) { error = "a preset name cannot hold control characters"; return false; }
        if (RulePresets.IsBuiltIn(trimmed)) { error = $"'{trimmed}' is a built-in preset; pick another name"; return false; }
        var saved = ReadSaved().ToList();
        int at = saved.FindIndex(p => string.Equals(p.Name, trimmed, StringComparison.OrdinalIgnoreCase));
        if (at >= 0) saved[at] = new RulePreset(trimmed, rules);
        else if (saved.Count >= MaxPresets) { error = $"at most {MaxPresets} saved presets"; return false; }
        else saved.Add(new RulePreset(trimmed, rules));
        return Write(saved, out error);
    }

    /// <summary>Deletes a saved preset; false with <paramref name="error"/> for a built-in, an unknown name or a failed write.</summary>
    public bool Delete(string name, out string error)
    {
        string trimmed = (name ?? "").Trim();
        if (RulePresets.IsBuiltIn(trimmed)) { error = $"'{trimmed}' is a built-in preset and cannot be deleted"; return false; }
        var saved = ReadSaved().ToList();
        if (saved.RemoveAll(p => string.Equals(p.Name, trimmed, StringComparison.OrdinalIgnoreCase)) == 0) { error = $"no preset named '{trimmed}'"; return false; }
        return Write(saved, out error);
    }

    IEnumerable<RulePreset> ReadSaved()
    {
        JsonNode? root;
        try
        {
            var info = new FileInfo(FilePath);
            if (!info.Exists || info.Length > MaxFileBytes) return [];
            root = JsonNode.Parse(File.ReadAllText(FilePath));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return []; }
        // Review F3: only an object with a "presets" array of objects is read; any other shape ([], 5, {"presets":[1]}) reads as no or fewer presets, never a throw.
        if ((root as JsonObject)?["presets"] is not JsonArray items) return [];
        var list = new List<RulePreset>();
        foreach (var node in items)
        {
            if (node is not JsonObject item) continue;
            string? name = item["name"] is JsonValue nv && nv.TryGetValue<string>(out var n) ? n.Trim() : null;
            string? code = item["code"] is JsonValue cv && cv.TryGetValue<string>(out var c) ? c : null;
            if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength || RulePresets.IsBuiltIn(name) || code is null) continue;
            if (list.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))) continue;
            if (!RuleShareCode.TryDecode(code, out var rules, out _)) continue;
            list.Add(new RulePreset(name, rules));
            if (list.Count >= MaxPresets) break;
        }
        return list;
    }

    bool Write(List<RulePreset> saved, out string error)
    {
        var root = new JsonObject
        {
            ["schema"] = Schema,
            ["presets"] = new JsonArray([.. saved.Select(p => (JsonNode)new JsonObject { ["name"] = p.Name, ["code"] = RuleShareCode.Encode(p.Rules) })]),
        };
        string temp = FilePath + ".tmp";
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            File.WriteAllText(temp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, FilePath, overwrite: true);
            error = "";
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            error = $"the presets could not be saved ({e.Message})";
            return false;
        }
    }
}
