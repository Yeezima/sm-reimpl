namespace SmSim;

/// <summary>
/// A bot preset's look for one race (decision 2026-12-02-bot-chapters-armour, approved): its chapters (Space Marines) or warbands (Chaos) as the install's customizer preset names, the
/// first the main one, and its signature armour set, worn whenever the loadout is drawn (<see cref="BotLooks.ChapterSetChance"/>; a chapter's predefined set, or a favoured everyday set), null none.
/// </summary>
public sealed record BotLook(IReadOnlyList<string> Chapters, string? ChapterSet);

/// <summary>A drawn bot look: a chapter / warband preset and one whole armour set (names in the install's customizer catalogue).</summary>
public readonly record struct BotLookPick(string Chapter, string Set)
{
    /// <summary>Legion of the Damned: the set alone (a predefined set wears its own paint).</summary>
    public static BotLookPick Legion => new("", BotLooks.LegionSet);
}

/// <summary>
/// The Classic bots' chapter colours and armour sets (the Classic bot overhaul M0; decision 2026-12-02-bot-chapters-armour, approved by the owner as proposed; the matches are 40K
/// lore, ours; names only, engine-free; <c>SmContent.BotLookBuilder</c> turns a pick into an appearance code with the catalogue). Each time a bot draws a loadout it draws one of the
/// loadout's chapters (the first <see cref="MainChapterWeight"/>, the others share the rest) and one whole armour set, never mixed pieces: the loadout's signature (chapter) set
/// always when it has one (owner 2026-12-03: "Always the signature set"), else an everyday set of its race (Chaos: plus the sets named after its class). A Space Marine bot at skill step 5 wears
/// Legion of the Damned <see cref="LegionChance"/> of the time, until its next death. The look changes only with the loadout (the keep rule), at the next respawn.
/// </summary>
public static class BotLooks
{
    /// <summary>The main (first) chapter's share of the draws (the decision: "about 60 %").</summary>
    public const double MainChapterWeight = 0.6;
    /// <summary>
    /// How often a loadout with a signature (chapter) set wears it: always (owner 2026-12-03, decision 2026-12-03-owner-cards-lead45 item 5: "Always the signature set"; supersedes the
    /// "about 35 %" of decision 2026-12-02-bot-chapters-armour). A loadout without one keeps the everyday draw in its chapter colours.
    /// </summary>
    public const double ChapterSetChance = 1.0;
    /// <summary>Legion of the Damned at skill step 5, Space Marines only (the decision: "about 5 %"; ours, approved).</summary>
    public const double LegionChance = 0.05;
    /// <summary>The Legion of the Damned set (the install's <c>dlc1_set1</c>, a predefined set).</summary>
    public const string LegionSet = "dlc1_set1";

    /// <summary>Space Marine everyday sets (customizable): Mk4 Maximus, Mk6 Corvus, Mk7 Aquila, Mk8 Errant, Relic, Veteran, Master-Crafted, Battle-Damaged.</summary>
    public static readonly IReadOnlyList<string> MarineEveryday = ["mk_4_maximus", "mk_6_corvus", "mk_7_aquila", "mk_8_errant", "relic", "veteran", "master_crafted", "battle_damaged"];
    /// <summary>Chaos everyday sets (customizable): Chaos Armor, Black Crusader.</summary>
    public static readonly IReadOnlyList<string> ChaosEveryday = ["chaos_default", "black_crusader_havoc_1"];
    /// <summary>
    /// Chaos sets worn only by the class their file names (role): Daemon and Spiked Armor by the Havoc; Shock Armor, Blood Disciples and the Khorne berserker sets (Armor of Scorn, Rage,
    /// Hate) by the Raptor.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> ChaosClassSets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["daemon_havok_2"] = "heavy", ["spiked_havok_3"] = "heavy",
        ["raptor_shock_raptor_2"] = "assault", ["blood_disciples_raptor_3"] = "assault",
        ["khornate_berserker_1"] = "assault", ["khorne_berserker_berserker_3"] = "assault", ["world_eaters_berserker_2"] = "assault",
    };

    static BotLook L(string main, string second, string? set = null) => new([main, second], set);

    /// <summary>Space Marine looks by preset key (the decision's table; the Outrider's is added content's, on its preset).</summary>
    public static readonly IReadOnlyDictionary<string, BotLook> Marines = new Dictionary<string, BotLook>(StringComparer.OrdinalIgnoreCase)
    {
        ["sniper"] = L("sm_raven_guard", "sm_doom_eagles", "mk_6_corvus"),
        ["gunner"] = L("sm_ultramarines", "sm_praetors_of_orpheus", "ultramarines_champion"),
        ["raider"] = L("sm_white_scars", "sm_marauders"),
        ["shocktrooper"] = L("sm_crimson_fists", "sm_revilers"),
        ["breacher"] = L("sm_salamanders", "sm_taurans", "dlc2_set2"),
        ["marksman"] = L("sm_dark_hunters", "sm_hawk_lords"),
        ["grenadier"] = L("sm_relictors", "sm_imperial_fists"),
        ["duelist"] = L("sm_black_templars", "sm_red_templars", "black_templars_dlc"),
        ["berserker"] = L("sm_blood_angels", "sm_knights_of_gryphonne", "dlc2_set1"),
        ["crusher"] = L("sm_storm_giants", "sm_celestial_lions"),
        ["axeman"] = L("sm_space_wolves", "sm_revilers", "space_wolves_dlc"),
        ["gunslinger"] = L("sm_blood_ravens", "sm_omega_marines", "blood_raven_dlc"),
        ["hammerfall"] = L("sm_angels_sanguine", "sm_scythes_of_the_emperor", "dlc2_set1"),
        ["lancer"] = L("sm_iron_hands", "sm_sons_of_medusa", "dlc3_set1"),
        ["bombard"] = L("sm_dark_angels", "sm_angels_of_redemption"),
        ["suppressor"] = L("sm_red_scorpions", "sm_crimson_fists"),
        ["anchor"] = L("sm_imperial_fists", "sm_storm_lords"),
        ["tankhunter"] = L("sm_sons_of_medusa", "sm_iron_hands", "dlc3_set1"),
    };

    /// <summary>Chaos looks by preset key (the decision's table).</summary>
    public static readonly IReadOnlyDictionary<string, BotLook> Chaos = new Dictionary<string, BotLook>(StringComparer.OrdinalIgnoreCase)
    {
        ["sniper"] = L("csm_alpha_legion", "csm_the_faithless", "dlc1_set2"),
        ["gunner"] = L("csm_black_legion", "csm_the_faithless", "black_crusader_havoc_1"),
        ["raider"] = L("csm_red_corsairs", "csm_skyrars_dark_wolves"),
        ["shocktrooper"] = L("csm_world_eaters", "csm_blood_disciples", "world_eaters_berserker_2"),
        ["breacher"] = L("csm_the_purge", "csm_word_bearers"),
        ["marksman"] = L("csm_alpha_legion", "csm_flawless_host", "dlc1_set2"),
        ["grenadier"] = L("csm_iron_warriors", "csm_black_legion", "iron_warriors_dlc"),
        ["duelist"] = L("csm_emperors_children", "csm_angels_of_ecstasy", "emperors_children_dlc"),
        ["berserker"] = L("csm_blood_disciples", "csm_knights_of_blood", "blood_disciples_raptor_3"),
        ["crusher"] = L("csm_knights_of_blood", "csm_world_eaters", "khorne_berserker_berserker_3"),
        ["axeman"] = L("csm_world_eaters", "csm_skyrars_dark_wolves", "khornate_berserker_1"),
        ["gunslinger"] = L("csm_red_corsairs", "csm_the_faithless", "raptor_shock_raptor_2"),
        ["hammerfall"] = L("csm_chosen_of_nemeroth", "csm_flawless_host", "raptor_1"),
        ["lancer"] = L("csm_iron_warriors", "csm_black_legion", "iron_warriors_dlc"),
        ["bombard"] = L("csm_death_guard", "csm_the_purge", "dlc3_set3"),
        ["suppressor"] = L("csm_black_legion", "csm_word_bearers", "spiked_havok_3"),
        ["anchor"] = L("csm_iron_warriors", "csm_death_guard", "daemon_havok_2"),
        ["tankhunter"] = L("csm_word_bearers", "csm_iron_warriors", "daemon_havok_2"),
    };

    /// <summary>The look of <paramref name="preset"/> for <paramref name="side"/> (Chaos: the warbands; anything else the chapters): the preset's own (added content's) or the table's; null none.</summary>
    public static BotLook? For(BotPreset preset, Team side) =>
        side == Team.Chaos ? preset.ChaosLook ?? Chaos.GetValueOrDefault(preset.Key) : preset.Look ?? Marines.GetValueOrDefault(preset.Key);

    /// <summary>The everyday sets a bot of <paramref name="side"/> and class role <paramref name="role"/> may wear: Space Marines the eight; Chaos the two and its class's own.</summary>
    public static IReadOnlyList<string> EverydayFor(Team side, string role) => side == Team.Chaos
        ? [.. ChaosEveryday, .. ChaosClassSets.Where(kv => string.Equals(kv.Value, role, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).Order(StringComparer.Ordinal)]
        : MarineEveryday;

    /// <summary>
    /// A look for <paramref name="preset"/> on <paramref name="side"/>: the main chapter <see cref="MainChapterWeight"/> of the time, else one of the others; the signature set
    /// whenever the loadout has one (<see cref="ChapterSetChance"/>, 1), else an everyday set (<see cref="EverydayFor"/>). Null when the preset has no look for the side.
    /// </summary>
    public static BotLookPick? Draw(BotPreset preset, Team side, Random random)
    {
        if (For(preset, side) is not { Chapters.Count: > 0 } look) return null;
        string chapter = look.Chapters.Count == 1 || random.NextDouble() < MainChapterWeight ? look.Chapters[0] : look.Chapters[1 + random.Next(look.Chapters.Count - 1)];
        string set;
        if (look.ChapterSet is { } own && (ChapterSetChance >= 1 || random.NextDouble() < ChapterSetChance)) set = own;   // always since 2026-12-03 (no draw spent)
        else { var everyday = EverydayFor(side, preset.Role); set = everyday[random.Next(everyday.Count)]; }
        return new BotLookPick(chapter, set);
    }
}
