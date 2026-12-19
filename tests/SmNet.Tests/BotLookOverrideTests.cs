using SmContent;
using SmContent.Customization;
using SmSim;
using Xunit;

namespace SmNet.Tests;

/// <summary>
/// The C2 test aid <c>--bot-chapter &lt;preset&gt;</c> (optional <c>--bot-armour-set &lt;set&gt;</c>): a bot wears a chosen visible chapter / warband preset instead of the drawn one. Without the
/// arguments nothing changes; a name that is not a visible preset (or set) of the bot's race is reported and ignored. Synthetic catalogue only.
/// </summary>
public class BotLookOverrideTests
{
    static PaintColour C(string n) => new(n, [0.5f, 0.5f, 0.5f], [0.1f, 0.1f, 0.1f], true);
    static PaintPreset P(string name, string display, string race) =>
        new(name, display, race, false, new PaintScheme(name, race, new Dictionary<string, PaintSet>(), new PaintSet(C("a"), C("b"), C("c"), false, null)));
    static ArmourSet S(string name, string race, bool customizable) => new(name, name, race, customizable, name, "", new Dictionary<string, string>(), null);

    static RaceCatalog Marines() => Race(CustomizationCatalog.SpaceMarine,
        [P("sm_ultramarines", "Ultramarines", CustomizationCatalog.SpaceMarine), P("sm_relictors", "Relictors", CustomizationCatalog.SpaceMarine), P("sm_blood_angels", "Blood Angels", CustomizationCatalog.SpaceMarine)],
        [S("mk_4_maximus", CustomizationCatalog.SpaceMarine, true), S("mk_6_corvus", CustomizationCatalog.SpaceMarine, true), S("ultramarines_champion", CustomizationCatalog.SpaceMarine, false), S("dlc1_set1", CustomizationCatalog.SpaceMarine, false)],
        "mk_6_corvus");

    static RaceCatalog Chaos() => Race(CustomizationCatalog.Chaos,
        [P("csm_black_legion", "Black Legion", CustomizationCatalog.Chaos), P("csm_alpha_legion", "Alpha Legion", CustomizationCatalog.Chaos)],
        [S("chaos_default", CustomizationCatalog.Chaos, true), S("dlc1_set2", CustomizationCatalog.Chaos, false)],
        "chaos_default");

    static RaceCatalog Race(string race, IReadOnlyList<PaintPreset> presets, IReadOnlyList<ArmourSet> sets, string defaultSet) =>
        new(race, new Dictionary<string, IReadOnlyList<ArmourPiece>>(), sets, [], presets, sets.First(s => s.Name == defaultSet), presets[0].Name);

    [Fact]
    public void Without_the_arguments_there_is_no_override()
    {
        Assert.Null(BotLookOverride.From(["--bot", "--connect", "127.0.0.1:1", "--bot-preset", "grenadier"]));
    }

    [Fact]
    public void Bot_chapter_Ultramarines_makes_a_Space_Marine_bot_wear_that_preset()
    {
        var aid = BotLookOverride.From(["--bot", "--bot-chapter", "Ultramarines"]);
        Assert.NotNull(aid);
        var pick = aid!.Apply(Marines(), new BotLookPick("sm_relictors", "mk_6_corvus"), out var note);
        Assert.Equal(new BotLookPick("sm_ultramarines", "mk_6_corvus"), pick);
        Assert.Contains("sm_ultramarines", note);
    }

    [Theory]
    [InlineData("sm_ultramarines")]
    [InlineData("ULTRAMARINES")]
    [InlineData("ultramarines")]
    public void The_preset_is_named_by_key_display_name_or_key_without_the_race_prefix(string name)
    {
        var pick = BotLookOverride.From(["--bot-chapter", name])!.Apply(Marines(), new BotLookPick("sm_relictors", "mk_4_maximus"), out _);
        Assert.Equal("sm_ultramarines", pick.Chapter);
    }

    [Fact]
    public void A_drawn_predefined_set_gives_way_to_the_race_default_set_so_the_preset_shows()
    {
        // a predefined set wears its own paint (BotLookBuilder ignores the chapter), so the preset would never show on it
        var pick = BotLookOverride.From(["--bot-chapter", "sm_blood_angels"])!.Apply(Marines(), new BotLookPick("sm_ultramarines", "ultramarines_champion"), out var note);
        Assert.Equal(new BotLookPick("sm_blood_angels", "mk_6_corvus"), pick);
        Assert.Contains("ultramarines_champion", note);
        var legion = BotLookOverride.From(["--bot-chapter", "sm_relictors"])!.Apply(Marines(), BotLookPick.Legion, out _);
        Assert.Equal(new BotLookPick("sm_relictors", "mk_6_corvus"), legion);
    }

    [Fact]
    public void An_armour_set_of_the_race_is_worn_as_given()
    {
        var aid = BotLookOverride.From(["--bot-chapter", "Ultramarines", "--bot-armour-set", "mk_4_maximus"])!;
        Assert.Equal(new BotLookPick("sm_ultramarines", "mk_4_maximus"), aid.Apply(Marines(), new BotLookPick("sm_relictors", "mk_6_corvus"), out _));
        var setOnly = BotLookOverride.From(["--bot-armour-set", "MK_4_MAXIMUS"])!;
        Assert.Equal(new BotLookPick("sm_relictors", "mk_4_maximus"), setOnly.Apply(Marines(), new BotLookPick("sm_relictors", "mk_6_corvus"), out _));
    }

    [Fact]
    public void A_name_that_is_not_a_visible_preset_of_the_race_is_reported_and_ignored()
    {
        var aid = BotLookOverride.From(["--bot-chapter", "csm_black_legion"])!;
        var drawn = new BotLookPick("sm_relictors", "ultramarines_champion");
        var pick = aid.Apply(Marines(), drawn, out var note);
        Assert.Equal(drawn, pick);   // nothing changes on this race, not even the predefined set
        Assert.Contains("not a visible preset", note);
        Assert.Contains("ignored", note);
        // the same argument applies on the race that has it
        Assert.Equal(new BotLookPick("csm_black_legion", "chaos_default"), aid.Apply(Chaos(), new BotLookPick("csm_alpha_legion", "dlc1_set2"), out _));
    }

    [Fact]
    public void An_unknown_armour_set_is_reported_and_ignored()
    {
        var aid = BotLookOverride.From(["--bot-chapter", "Ultramarines", "--bot-armour-set", "no_such_set"])!;
        var pick = aid.Apply(Marines(), new BotLookPick("sm_relictors", "mk_4_maximus"), out var note);
        Assert.Equal(new BotLookPick("sm_ultramarines", "mk_4_maximus"), pick);
        Assert.Contains("no_such_set", note);
        Assert.Contains("ignored", note);
    }
}
