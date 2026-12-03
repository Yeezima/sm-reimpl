using SmContent;
using SmContent.Customization;
using SmSim;

namespace SmTool;

/// <summary>
/// <c>smtool bot-looks &lt;game-dir|auto&gt; [--list]</c> (the Classic bot overhaul M0, decision 2026-12-02-bot-chapters-armour): checks the bots' chapter and armour data (<see cref="BotLooks"/>) against
/// the install's customizer catalogue (<see cref="BotLookBuilder.Check"/>): every chapter of every loadout key is a visible preset of its race, every armour set a set of its race, and every
/// look builds a code within the race's limits. <c>--list</c> also prints the catalogue's presets and sets by name. Read-only. Exit 1 on a problem.
/// </summary>
static class BotLookCommands
{
    public static int Run(string gameDir, string[] rest)
    {
        if (gameDir == "auto") gameDir = GameInstall.Locate();
        var catalog = CustomizationCatalog.Load(gameDir);
        if (rest.Contains("--list"))
            foreach (var race in new[] { CustomizationCatalog.SpaceMarine, CustomizationCatalog.Chaos })
            {
                var r = catalog.Race(race)!;
                foreach (var p in r.Presets) Console.WriteLine($"{race} preset {p.Name} | {p.DisplayName} | badge {p.Scheme.For("leftshoulder")?.Decal ?? "-"}");
                foreach (var s in r.Sets) Console.WriteLine($"{race} set {s.Name} | {s.DisplayName} | {(s.Customizable ? "customizable" : "predefined")} | scheme {s.Scheme ?? "-"}");
            }
        var problems = BotLookBuilder.Check(catalog);
        foreach (var p in problems) Console.WriteLine("PROBLEM " + p);
        Console.WriteLine(problems.Count == 0 ? $"all bot looks resolve ({BotLooks.Marines.Count} Space Marine and {BotLooks.Chaos.Count} Chaos loadout keys in core, the Outrider's on its preset)" : $"{problems.Count} problem(s)");
        return problems.Count == 0 ? 0 : 1;
    }
}
