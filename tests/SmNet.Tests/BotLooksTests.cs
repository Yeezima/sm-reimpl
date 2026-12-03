using System.Numerics;
using SmBots;
using SmContent;
using SmSim;

namespace SmNet.Tests;

/// <summary>
/// The Classic bots' chapter colours and armour sets (the Classic bot overhaul M0; decision 2026-12-02-bot-chapters-armour, <see cref="BotLooks"/>): name-only checks against the install's customizer
/// names (pinned here from <c>smtool bot-looks auto --list</c>; the install check itself is <c>smtool bot-looks auto</c> and <c>BotLookBuilder.Check</c>), the weights, the class sets, and the
/// brain's look flow: a look per loadout, kept with it, redrawn by the keep rule, Legion of the Damned at skill step 5 reverting at the next death.
/// </summary>
public class BotLooksTests
{
    /// <summary>The install's visible chapter presets (31) and warband presets (16).</summary>
    static readonly string[] MarinePresets = ["sm_angels_of_redemption", "sm_angels_sanguine", "sm_black_templars", "sm_blood_angels", "sm_blood_ravens", "sm_celestial_lions", "sm_crimson_fists",
        "sm_dark_angels", "sm_dark_hunters", "sm_doom_eagles", "sm_hawk_lords", "sm_imperial_fists", "sm_iron_hands", "sm_knights_of_gryphonne", "sm_marauders", "sm_omega_marines",
        "sm_praetors_of_orpheus", "sm_raven_guard", "sm_red_scorpions", "sm_red_templars", "sm_relictors", "sm_revilers", "sm_salamanders", "sm_scythes_of_the_emperor", "sm_sons_of_medusa",
        "sm_space_wolves", "sm_storm_giants", "sm_storm_lords", "sm_taurans", "sm_ultramarines", "sm_white_scars"];
    static readonly string[] ChaosPresets = ["csm_alpha_legion", "csm_angels_of_ecstasy", "csm_black_legion", "csm_blood_disciples", "csm_chosen_of_nemeroth", "csm_death_guard",
        "csm_emperors_children", "csm_flawless_host", "csm_iron_warriors", "csm_knights_of_blood", "csm_red_corsairs", "csm_skyrars_dark_wolves", "csm_the_faithless", "csm_the_purge",
        "csm_word_bearers", "csm_world_eaters"];
    /// <summary>The install's sets: (name, predefined).</summary>
    static readonly (string Name, bool Predefined)[] MarineSets = [("battle_damaged", false), ("black_templars_dlc", true), ("blood_raven_dlc", true), ("dlc1_set1", true), ("dlc2_set1", true),
        ("dlc2_set2", true), ("dlc3_set1", true), ("master_crafted", false), ("mk_4_maximus", false), ("mk_6_corvus", false), ("mk_7_aquila", false), ("mk_8_errant", false), ("relic", false),
        ("space_wolves_dlc", true), ("ultramarines_champion", true), ("veteran", false)];
    static readonly (string Name, bool Predefined)[] ChaosSets = [("black_crusader_havoc_1", false), ("blood_disciples_raptor_3", false), ("chaos_default", false), ("daemon_havok_2", false),
        ("dlc1_set2", true), ("dlc2_set3", true), ("dlc3_set2", true), ("dlc3_set3", true), ("emperors_children_dlc", true), ("iron_warriors_dlc", true), ("khornate_berserker_1", false),
        ("khorne_berserker_berserker_3", false), ("raptor_1", true), ("raptor_shock_raptor_2", false), ("spiked_havok_3", false), ("world_eaters_berserker_2", false)];

    static IReadOnlyList<BotPreset> All => BotLoadouts.ClassicAll(new SimConfig { Extras = ContentExtras.Autocannon });

    [Fact]
    public void Every_loadout_key_has_valid_chapters_and_sets_for_its_race_and_every_preset_is_used()
    {
        foreach (var (side, presets, sets) in new[] { (Team.SpaceMarines, MarinePresets, MarineSets), (Team.Chaos, ChaosPresets, ChaosSets) })
        {
            var used = new HashSet<string>();
            foreach (var preset in All)
            {
                var look = BotLooks.For(preset, side);
                Assert.NotNull(look);
                Assert.Equal(2, look!.Chapters.Count);
                Assert.All(look.Chapters, c => Assert.Contains(c, presets));
                Assert.Equal(look.Chapters.Count, look.Chapters.Distinct().Count());
                if (look.ChapterSet is { } set) Assert.Contains(set, sets.Select(s => s.Name));
                used.UnionWith(look.Chapters);
            }
            Assert.Equal(presets.Order(), used.Order());   // every install preset is used at least once
            foreach (var role in new[] { "tactical", "assault", "heavy" })
                Assert.All(BotLooks.EverydayFor(side, role), s => Assert.Contains(sets, x => x.Name == s && !x.Predefined));   // everyday and class sets are customizable
        }
        Assert.Contains(MarineSets, s => s.Name == BotLooks.LegionSet && s.Predefined);
        Assert.Equal(8, BotLooks.MarineEveryday.Count);
        // The decision's table, spot checks.
        BotPreset P(string key) => All.Single(p => p.Key == key);
        Assert.Equal(["sm_raven_guard", "sm_doom_eagles"], BotLooks.For(P("sniper"), Team.SpaceMarines)!.Chapters);
        Assert.Equal("mk_6_corvus", BotLooks.For(P("sniper"), Team.SpaceMarines)!.ChapterSet);
        Assert.Equal("dlc1_set2", BotLooks.For(P("marksman"), Team.Chaos)!.ChapterSet);   // Daemon Eye: Alpha Legion Champion
        if (!ContentExtras.Compiled) return;   // Fable review L8: the Outrider exists only in a build with the Extras folders
        Assert.Equal(["sm_storm_lords", "sm_white_scars"], BotLooks.For(P("outrider"), Team.SpaceMarines)!.Chapters);   // added content's own, on its preset
        Assert.Equal("spiked_havok_3", BotLooks.For(P("outrider"), Team.Chaos)!.ChapterSet);
    }

    [Fact]
    public void Class_named_chaos_sets_go_only_to_their_class()
    {
        Assert.Equal(["black_crusader_havoc_1", "chaos_default", "daemon_havok_2", "spiked_havok_3"], BotLooks.EverydayFor(Team.Chaos, "heavy").Order());
        Assert.Equal(["black_crusader_havoc_1", "blood_disciples_raptor_3", "chaos_default", "khornate_berserker_1", "khorne_berserker_berserker_3", "raptor_shock_raptor_2", "world_eaters_berserker_2"],
            BotLooks.EverydayFor(Team.Chaos, "assault").Order());
        Assert.Equal(["black_crusader_havoc_1", "chaos_default"], BotLooks.EverydayFor(Team.Chaos, "tactical").Order());
        Assert.Equal(BotLooks.MarineEveryday, BotLooks.EverydayFor(Team.SpaceMarines, "heavy"));
        // Drawn: a Raptor never wears a Havoc set, a Havoc never a Raptor set (apart from the loadout's own chapter set).
        var random = new Random(4);
        var raptor = All.Single(p => p.Key == "duelist");
        for (int i = 0; i < 500; i++)
        {
            var set = BotLooks.Draw(raptor, Team.Chaos, random)!.Value.Set;
            Assert.DoesNotContain(set, new[] { "daemon_havok_2", "spiked_havok_3" });
        }
    }

    [Fact]
    public void The_main_chapter_is_drawn_about_sixty_percent_and_the_signature_set_always()
    {
        var random = new Random(11);
        var gunner = All.Single(p => p.Key == "gunner");
        int n = 20_000, main = 0, own = 0;
        for (int i = 0; i < n; i++)
        {
            var pick = BotLooks.Draw(gunner, Team.SpaceMarines, random)!.Value;
            if (pick.Chapter == "sm_ultramarines") main++;
            if (pick.Set == "ultramarines_champion") own++;
        }
        Assert.InRange(main / (double)n, 0.58, 0.62);
        Assert.Equal(n, own);   // owner 2026-12-03: always the signature set (was about 35 %)
        // No chapter set: always an everyday set, each about an eighth.
        var raider = All.Single(p => p.Key == "raider");
        var counts = BotLooks.MarineEveryday.ToDictionary(s => s, _ => 0);
        for (int i = 0; i < n; i++) counts[BotLooks.Draw(raider, Team.SpaceMarines, random)!.Value.Set]++;
        Assert.All(counts.Values, c => Assert.InRange(c / (double)n, 0.11, 0.14));
    }

    sealed class LookWorld : IBotWorldView
    {
        public PlayerState Me = Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true), new SimConfig()) with { Team = Team.SpaceMarines };
        public int PlayerId => 1;
        public PlayerState Predicted => Me;
        public IReadOnlyList<PlayerState> Others => [];
        public double ConnectedFor => 0;
        public SimConfig? Config { get; init; } = BotLoadoutsTests.Make();
        public CollisionWorld? Collision => null;
        public MatchView Match => new(MatchState.Playing, Team.None, 1000, 0, 0);
        public IReadOnlyList<ControlPointView> Points => [];
        public SeizeGroundInfo? SeizeLayout => null;
        public bool SeizeGround => false;
        public string MapName => "mp_test";
        public TimeSpan CurrentInterpolationDelay => TimeSpan.Zero;
        public IEnumerable<ProjectileView> NewestProjectiles() => [];
        public IReadOnlyList<ProjectileView> Projectiles() => [];
        public float Yaw { get; set; }
        public float Pitch { get; set; }
        public float GrenadesOutFor => 0f;
        public int OwnShotsFired => 0;
        public ContentExtras MatchExtras => ContentExtras.None;
        public StimSpec? StimOf(PlayerState s) => null;
        public BotWork Work { get; } = new();
    }

    /// <summary>A fake code per look: the set's index in a list as the predefined-set byte, so tests can tell looks apart without the catalogue.</summary>
    static readonly List<string> Codes = [];
    static AppearanceCode? FakeCode(Team side, BotLookPick pick)
    {
        string id = $"{side}:{pick.Chapter}:{pick.Set}";
        lock (Codes) { if (!Codes.Contains(id)) Codes.Add(id); return AppearanceCode.Default.WithPredefinedSet((byte)(Codes.IndexOf(id) % 200)); }
    }

    [Fact]
    public void The_join_carries_both_looks_and_legion_at_step_five_reverts_at_the_next_death()
    {
        var memory = new BotLoadoutMemory();
        var world = new LookWorld();
        var brain = new ClassicBotBrain(world, BotArgs.None, new ClassicBotOptions { PresetSeed = 3, LoadoutMemory = memory, LookCode = FakeCode, LegionChance = 1.0 }, BotLog.None);
        var options = brain.BotPresetOnMap("mp_test", new ClientOptions { RequestedClass = 0 });
        Assert.NotNull(memory.MarineLook);
        Assert.NotNull(memory.ChaosLook);
        Assert.Equal(FakeCode(Team.SpaceMarines, memory.MarineLook!.Value), options.SpaceMarineAppearance);   // the Hello carries both races' looks
        Assert.Equal(FakeCode(Team.Chaos, memory.ChaosLook!.Value), options.ChaosAppearance);
        Assert.Null(brain.LoadoutFrame(world.Me));
        var own = memory.MarineLook;

        // Four kills: skill step 5; Legion of the Damned (chance forced to 1 here), sent with the look-now flag.
        brain.NoteOwnKills(4);
        Assert.Equal(5, brain.SkillStep);
        var legion = brain.LoadoutFrame(world.Me);
        Assert.NotNull(legion);
        Assert.Equal(FakeCode(Team.SpaceMarines, BotLookPick.Legion), legion!.Value.SpaceMarineLook);
        Assert.True(brain.LookNow);
        Assert.Null(brain.LoadoutFrame(world.Me));   // rolled once per reach of step 5

        // The next death reverts it with the loadout's own look (applied at the respawn); the flag is off.
        world.Me = world.Me with { Alive = false };
        var revert = brain.LoadoutFrame(world.Me);
        Assert.NotNull(revert);
        Assert.Equal(FakeCode(Team.SpaceMarines, own!.Value), revert!.Value.SpaceMarineLook);
        Assert.False(brain.LookNow);
        Assert.Equal(own, memory.MarineLook);   // the loadout's look is unchanged

        // A Chaos bot never takes the Legion look.
        var chaosWorld = new LookWorld { Me = new LookWorld().Me with { Team = Team.Chaos, Class = 3 } };
        var chaos = new ClassicBotBrain(chaosWorld, BotArgs.None, new ClassicBotOptions { PresetSeed = 3, LookCode = FakeCode, LegionChance = 1.0 }, BotLog.None);
        chaos.BotPresetOnMap("mp_test", new ClientOptions { RequestedClass = 3 });
        chaos.LoadoutFrame(chaosWorld.Me);
        chaos.NoteOwnKills(4);
        Assert.Null(chaos.LoadoutFrame(chaosWorld.Me));
        Assert.False(chaos.LookNow);
    }

    [Fact]
    public void The_look_stays_with_the_loadout_across_a_rotation_and_the_keep_rule_redraws_it()
    {
        var memory = new BotLoadoutMemory();
        var world = new LookWorld();
        var brain = new ClassicBotBrain(world, BotArgs.None, new ClassicBotOptions { PresetSeed = 8, LoadoutMemory = memory, LookCode = FakeCode, LegionChance = 0 }, BotLog.None);
        brain.BotPresetOnMap("mp_test", new ClientOptions { RequestedClass = 0 });
        var look = (memory.MarineLook, memory.ChaosLook);
        var next = new ClassicBotBrain(new LookWorld(), BotArgs.None, new ClassicBotOptions { PresetSeed = 99, LoadoutMemory = memory, LookCode = FakeCode }, BotLog.None);
        next.BotPresetOnMap("mp_test", new ClientOptions { RequestedClass = 0 });
        Assert.Equal(look, (memory.MarineLook, memory.ChaosLook));   // a rotation keeps the look with the kept loadout

        BotLoadoutSend? sent = null;
        for (int death = 0; death < 3; death++)
        {
            world.Me = world.Me with { Alive = true };
            brain.LoadoutFrame(world.Me);
            world.Me = world.Me with { Alive = false };
            sent = brain.LoadoutFrame(world.Me);
        }
        Assert.NotNull(sent);   // the third death without a kill: a new loadout with a newly drawn look
        var preset = brain.Preset!.Preset;
        Assert.Contains(memory.MarineLook!.Value.Chapter, BotLooks.For(preset, Team.SpaceMarines)!.Chapters);
        Assert.Contains(memory.ChaosLook!.Value.Chapter, BotLooks.For(preset, Team.Chaos)!.Chapters);
        Assert.Equal(FakeCode(Team.SpaceMarines, memory.MarineLook.Value), sent!.Value.SpaceMarineLook);
        Assert.Equal(FakeCode(Team.Chaos, memory.ChaosLook.Value), sent.Value.ChaosLook);
    }
}
