using SmSim;

namespace SmContent.Customization;

/// <summary>
/// The Classic bots' looks as appearance codes (the Classic bot overhaul M0; decision 2026-12-02-bot-chapters-armour): a <see cref="BotLookPick"/> (names) resolved with the install's customizer
/// catalogue through the customizer's own rules. A predefined set (a chapter set, Legion of the Damned) is worn whole with its own paint (<see cref="ProfileWire.ToCode"/> locks pieces,
/// paint and badges); an everyday set gives every slot that set's piece, then the chapter preset is applied as the customizer applies one (<see cref="ProfileWire.ApplyPreset"/>: its
/// colours, pattern and shoulder badges). The code is sanitised to the race's limits, the same check the server's appearance rules make.
/// </summary>
public static class BotLookBuilder
{
    /// <summary>The catalogue race of a side (Chaos: chaos; anything else: space_marine).</summary>
    public static string RaceOf(Team side) => side == Team.Chaos ? CustomizationCatalog.Chaos : CustomizationCatalog.SpaceMarine;

    /// <summary>The code of <paramref name="pick"/> for <paramref name="side"/>; the default look when the race, set or preset is not in the catalogue (with a reason in <paramref name="problem"/>).</summary>
    public static AppearanceCode Code(CustomizationCatalog catalog, Team side, BotLookPick pick, out string? problem)
    {
        problem = null;
        string raceName = RaceOf(side);
        if (catalog.Race(raceName) is not { } race) { problem = $"no race {raceName}"; return AppearanceCode.Default; }
        if (race.Set(pick.Set) is not { } set) { problem = $"{raceName}: no armour set {pick.Set}"; return AppearanceCode.Default; }
        var profile = AppearanceProfile.Empty("bot", raceName, "bot");
        if (!set.Customizable) return ProfileWire.ToCode(profile with { PredefinedSet = set.Name }, catalog);
        if (race.Presets.FirstOrDefault(p => p.Name.Equals(pick.Chapter, StringComparison.OrdinalIgnoreCase)) is not { } preset) { problem = $"{raceName}: no chapter preset {pick.Chapter}"; return AppearanceCode.Default; }
        var pieces = set.Pieces.ToDictionary(kv => kv.Key, kv => kv.Value.Name, StringComparer.Ordinal);
        var dressed = ProfileWire.ApplyPreset(profile with { Pieces = pieces }, preset, catalog);
        return ProfileWire.ToCode(dressed, catalog);
    }

    /// <summary>
    /// Every bot look against the catalogue: each loadout key's chapters are visible presets of its race; its chapter set, the everyday sets, the class sets and Legion of the Damned are
    /// sets of the race (everyday and class sets customizable; Legion predefined); every combination builds a code within the race's limits. Empty: all resolve.
    /// </summary>
    public static IReadOnlyList<string> Check(CustomizationCatalog catalog)
    {
        var problems = new List<string>();
        var presets = BotLoadouts.ClassicAll(new SimConfig { Extras = ContentExtras.Autocannon });
        foreach (var side in new[] { Team.SpaceMarines, Team.Chaos })
        {
            string raceName = RaceOf(side);
            if (catalog.Race(raceName) is not { } race) { problems.Add($"no race {raceName}"); continue; }
            var limits = catalog.LimitsFor(raceName);
            foreach (var preset in presets)
            {
                if (BotLooks.For(preset, side) is not { } look) { problems.Add($"{raceName} {preset.Key}: no look"); continue; }
                var sets = BotLooks.EverydayFor(side, preset.Role).ToList();
                if (look.ChapterSet is { } own) sets.Add(own);
                foreach (var chapter in look.Chapters)
                    foreach (var setName in sets)
                    {
                        var code = Code(catalog, side, new BotLookPick(chapter, setName), out var problem);
                        if (problem is not null) problems.Add($"{preset.Key}: {problem}");
                        else if (!code.IsWithin(limits)) problems.Add($"{raceName} {preset.Key} {chapter} {setName}: the code is outside the race's limits");
                        else if (code.IsDefault) problems.Add($"{raceName} {preset.Key} {chapter} {setName}: the default look");
                    }
            }
            foreach (var name in BotLooks.EverydayFor(side, "tactical").Concat(side == Team.Chaos ? BotLooks.ChaosClassSets.Keys : []))
                if (race.Set(name) is { Customizable: false }) problems.Add($"{raceName} {name}: an everyday or class set must be customizable");
            if (side == Team.SpaceMarines && race.Set(BotLooks.LegionSet) is not { Customizable: false }) problems.Add($"{BotLooks.LegionSet}: Legion of the Damned is not a predefined set here");
            else if (side == Team.SpaceMarines && !Code(catalog, side, BotLookPick.Legion, out _).HasPredefinedSet) problems.Add("Legion of the Damned does not build a set code");
        }
        return problems;
    }
}
