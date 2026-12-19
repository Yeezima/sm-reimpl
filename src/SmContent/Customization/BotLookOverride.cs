using SmSim;

namespace SmContent.Customization;

/// <summary>
/// Test aid (lowpoly-shapes-1218 C2, ours): <c>--bot-chapter &lt;preset&gt;</c> and optional <c>--bot-armour-set &lt;set&gt;</c> on a bot client replace the drawn <see cref="BotLookPick"/>, so a
/// bot wears a chosen visible chapter / warband preset (the customizer's 31 Space Marine and 16 Chaos presets). The preset is named by its key (<c>sm_ultramarines</c>), its display name
/// (<c>Ultramarines</c>, case ignored) or its key without the race prefix. A name that is not a visible preset (or set) of the race the look is built for is reported and ignored, so one
/// argument dresses one race and the other race keeps its drawn look. With a chapter and no usable set, a drawn predefined set (it wears its own paint, so the preset would not show) gives way
/// to the race's default customizable set. Without either argument there is no override (<see cref="From"/> is null) and nothing changes.
/// </summary>
public sealed record BotLookOverride(string? Chapter, string? Set)
{
    public const string ChapterArg = "--bot-chapter", SetArg = "--bot-armour-set";

    /// <summary>The aid from a command line; null when neither argument is given.</summary>
    public static BotLookOverride? From(IReadOnlyList<string> args)
    {
        string? chapter = Value(args, ChapterArg), set = Value(args, SetArg);
        return chapter is null && set is null ? null : new BotLookOverride(chapter, set);
    }

    static string? Value(IReadOnlyList<string> args, string name)
    {
        for (int i = 0; i + 1 < args.Count; i++)
            if (args[i] == name && args[i + 1].Trim() is { Length: > 0 } v) return v;
        return null;
    }

    /// <summary>
    /// <paramref name="drawn"/> with the aid applied for <paramref name="race"/>; <paramref name="note"/> says what the bot wears and why (one log line). Unresolved names leave their part of
    /// the pick as drawn.
    /// </summary>
    public BotLookPick Apply(RaceCatalog race, BotLookPick drawn, out string note)
    {
        var parts = new List<string>();
        string chapter = drawn.Chapter, set = drawn.Set;
        PaintPreset? preset = null;
        if (Chapter is not null)
        {
            preset = FindPreset(race, Chapter);
            if (preset is null) parts.Add($"{ChapterArg} {Chapter} is not a visible preset of {race.Race}: ignored");
            else chapter = preset.Name;
        }
        bool setGiven = false;
        if (Set is not null)
        {
            if (race.Set(Set) is { } s) { set = s.Name; setGiven = true; }
            else parts.Add($"{SetArg} {Set} is not an armour set of {race.Race}: ignored");
        }
        if (preset is not null && !setGiven && race.Set(set) is not { Customizable: true })
        {
            var fallback = race.DefaultSet is { Customizable: true } d ? d : race.CustomizableSets.FirstOrDefault();
            if (fallback is not null) { parts.Add($"the drawn set {set} is predefined (own paint): wears {fallback.Name}"); set = fallback.Name; }
        }
        else if (preset is not null && setGiven && race.Set(set) is { Customizable: false }) parts.Add($"{set} is predefined: it wears its own paint, not {preset.Name}");
        var pick = new BotLookPick(chapter, set);
        string wears = pick == drawn ? "keeps the drawn look" : $"wears {(chapter.Length > 0 ? chapter : "(set only)")}{(preset is not null ? $" ({preset.DisplayName})" : "")} {set}";
        note = $"{race.Race} {wears}, drawn {(drawn.Chapter.Length > 0 ? drawn.Chapter + " " : "")}{drawn.Set}{(parts.Count > 0 ? "; " + string.Join("; ", parts) : "")}";
        return pick;
    }

    /// <summary>A visible preset of <paramref name="race"/> by key, display name, or key without the race prefix (<c>sm_</c> / <c>csm_</c>); spaces count as underscores.</summary>
    public static PaintPreset? FindPreset(RaceCatalog race, string name)
    {
        string key = name.Trim().Replace(' ', '_');
        return race.Presets.FirstOrDefault(p => p.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
            ?? race.Presets.FirstOrDefault(p => p.DisplayName.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? race.Presets.FirstOrDefault(p => p.Name.Equals("sm_" + key, StringComparison.OrdinalIgnoreCase) || p.Name.Equals("csm_" + key, StringComparison.OrdinalIgnoreCase));
    }
}
