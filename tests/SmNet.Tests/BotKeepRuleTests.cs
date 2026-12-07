using System.Numerics;
using SmBots;
using SmContent;
using SmSim;

namespace SmNet.Tests;

/// <summary>
/// The Classic bot overhaul M0 (the owner, 2026-12-01; ours): the loadout keep rule (three deaths in a row without a kill change the preset at the next respawn; a kill resets the count; the state
/// carries over between matches and rotations in one bot process), the skill steps (a kill, a capture or a defend one step up, any death back to step 1, at most 5), the draw of a bot without
/// <c>--class</c>, and the skill step's effect on the aim error and the reaction delays. Engine-free: a brain on a scripted world.
/// </summary>
public class BotKeepRuleTests
{
    sealed class MpWorld : IBotWorldView
    {
        public PlayerState Me = Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true), new SimConfig()) with { Team = Team.SpaceMarines };
        public List<PlayerState> OthersList = [];
        public ControlPointView[] PointViews = [];
        public SeizeGroundInfo? Layout;
        public string Map = "mp_test";
        public int PlayerId => 1;
        public PlayerState Predicted => Me;
        public IReadOnlyList<PlayerState> Others => OthersList;
        public double ConnectedFor => 0;
        public SimConfig? Config { get; init; } = BotLoadoutsTests.Make();
        public CollisionWorld? Collision => null;
        public MatchView Match => new(MatchState.Playing, Team.None, 1000, 0, 0);
        public IReadOnlyList<ControlPointView> Points => PointViews;
        public SeizeGroundInfo? SeizeLayout => Layout;
        public bool SeizeGround => Layout is not null;
        public string MapName => Map;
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

    static ClassicBotBrain Brain(MpWorld world, BotLoadoutMemory? memory = null, int seed = 7, BotArgs? args = null) =>
        new(world, args ?? BotArgs.None, new ClassicBotOptions { PresetSeed = seed, LoadoutMemory = memory }, BotLog.None);

    [Fact]
    public void Three_deaths_without_a_kill_ask_for_a_change_and_a_kill_resets_the_count()
    {
        var m = new BotLoadoutMemory();
        Assert.False(m.NoteDeath());
        Assert.False(m.NoteDeath());
        m.NoteKill();   // the count starts again
        Assert.Equal(0, m.DeathsWithoutKill);
        Assert.False(m.NoteDeath());
        Assert.False(m.NoteDeath());
        Assert.True(m.NoteDeath());   // the third in a row without a kill
        m.Changed("breacher");
        Assert.Equal(("breacher", 0, 1), (m.Key, m.DeathsWithoutKill, m.Changes));
    }

    [Fact]
    public void Skill_steps_up_on_kill_capture_and_defend_reset_on_any_death_and_stop_at_five()
    {
        var m = new BotLoadoutMemory();
        Assert.Equal(1, m.Step);
        m.NoteKill(); Assert.Equal(2, m.Step);
        m.NoteCapture(); Assert.Equal(3, m.Step);
        m.NoteDefend(); Assert.Equal(4, m.Step);
        m.NoteKill(); m.NoteKill(); m.NoteKill();
        Assert.Equal(BotSkillSteps.Max, m.Step);
        m.NoteDeath();
        Assert.Equal(1, m.Step);   // ANY death: back to step 1 (even with kills since the last death)
    }

    [Fact]
    public void The_skill_table_is_moderate_and_step_one_changes_nothing()
    {
        Assert.Equal(1f, BotSkillSteps.ErrorScale(1));
        Assert.Equal(0f, BotSkillSteps.ReactionShift(1));
        Assert.Equal(1f / 1.25f, BotSkillSteps.ErrorScale(5), 5);
        Assert.Equal(0.16f, BotSkillSteps.ReactionShift(5), 5);
        Assert.Equal(0.04f, BotSkillSteps.ReactionShift(2), 5);
        Assert.Equal(BotSkillSteps.ErrorScale(5), BotSkillSteps.ErrorScale(9));   // clamped
        for (int s = 2; s <= 5; s++) Assert.True(BotSkillSteps.ErrorScale(s) < BotSkillSteps.ErrorScale(s - 1) && BotSkillSteps.Cover(s) > BotSkillSteps.Cover(s - 1) && BotSkillSteps.Sound(s) > BotSkillSteps.Sound(s - 1));

        // The reaction shift shortens the fire discipline's first delay, never below the floor.
        int TicksToFire(float shift)
        {
            var d = new BotFireDiscipline(11) { ReactionShift = shift };
            for (int t = 1; t < 100; t++) if (d.Step(1f / 30f, 4)) return t;
            return -1;
        }
        Assert.True(TicksToFire(0.16f) < TicksToFire(0f));
        Assert.True(TicksToFire(5f) >= 1);   // MinReaction: never instant
        var melee = new BotMeleeReaction(3) { ReactionShift = 0.16f };
        int k = 0; while (!melee.Step(1f / 30f, 9) && k < 100) k++;
        Assert.InRange(k * (1f / 30f), BotFireDiscipline.MinReaction - 0.04f, BotMeleeReaction.ReactionMax - 0.16f + 0.04f);
    }

    [Fact]
    public void A_bot_without_a_class_draws_a_role_and_gets_a_preset()
    {
        var roles = new HashSet<string>();
        for (int seed = 1; seed <= 40; seed++)
        {
            var world = new MpWorld();
            var brain = Brain(world, seed: seed);
            var revised = brain.BotPresetOnMap("mp_test", new ClientOptions { RequestedClass = Protocol.ServerDefaultClass, RequestedSide = Team.Chaos });
            Assert.NotEqual(Protocol.ServerDefaultClass, revised.RequestedClass);
            var cls = world.Config!.Classes[revised.RequestedClass];
            Assert.Equal(Team.Chaos, cls.Side);   // its requested side's class of the role
            Assert.NotNull(brain.Preset);
            Assert.True(brain.Preset!.Legal);
            Assert.Equal(cls.Role, brain.Preset.Preset.Role);
            roles.Add(cls.Role);
        }
        Assert.Equal(["assault", "heavy", "tactical"], roles.Order());
        // Not on a Musou or Warfront map.
        var musou = Brain(new MpWorld());
        var kept = new ClientOptions { RequestedClass = Protocol.ServerDefaultClass };
        Assert.Same(kept, musou.BotPresetOnMap("tfw_war", kept));
    }

    [Fact]
    public void A_forced_preset_takes_its_name_or_old_letter_and_turns_the_keep_rule_off()
    {
        var world = new MpWorld();
        var brain = Brain(world, args: new BotArgs(["--bot-preset", "anchor"]));
        brain.BotPresetOnMap("mp_test", new ClientOptions { RequestedClass = 2 });
        Assert.Equal("anchor", brain.Preset!.Preset.Key);
        for (int i = 0; i < 4; i++) Assert.Null(Die(world, brain));
        Assert.Equal("anchor", brain.Preset!.Preset.Key);
        var old = Brain(new MpWorld(), args: new BotArgs(["--bot-preset", "c"]));
        old.BotPresetOnMap("mp_test", new ClientOptions { RequestedClass = 1 });
        Assert.Equal("crusher", old.Preset!.Preset.Key);
    }

    /// <summary>One death and respawn of the bot, a frame each; returns the loadout sent at the death, if any.</summary>
    static BotLoadoutSend? Die(MpWorld world, ClassicBotBrain brain)
    {
        world.Me = world.Me with { Alive = true };
        Assert.Null(brain.LoadoutFrame(world.Me));
        world.Me = world.Me with { Alive = false };
        var sent = brain.LoadoutFrame(world.Me);
        world.Me = world.Me with { Alive = true };
        brain.LoadoutFrame(world.Me);
        return sent;
    }

    [Fact]
    public void The_third_death_without_a_kill_sends_another_preset_and_the_rule_survives_a_rotation()
    {
        var memory = new BotLoadoutMemory();
        var world = new MpWorld { Me = new MpWorld().Me with { Class = 0 } };
        var brain = Brain(world, memory);
        brain.BotPresetOnMap("mp_test", new ClientOptions { RequestedClass = 0 });
        string first = brain.Preset!.Preset.Key;
        Assert.Equal(first, brain.Status.Key);
        Assert.Null(Die(world, brain));
        brain.NoteOwnKills(1);   // a kill: the count starts again
        Assert.Null(Die(world, brain));
        Assert.Null(Die(world, brain));
        var change = Die(world, brain);   // third in a row without a kill
        Assert.NotNull(change);
        Assert.Equal(-1, change!.Value.Choice.Class);   // a Setup for the class it plays (applied at the next respawn)
        string second = brain.Preset!.Preset.Key;
        Assert.NotEqual(first, second);
        Assert.Equal(BotLoadouts.Resolve(world.Config!, 0, brain.Preset.Preset).Choice(-1), change.Value.Choice);
        Assert.Equal((second, 1), (memory.Key, memory.Changes));
        Assert.Equal(second, brain.Status.Key);   // the key the server renames it by at that respawn
        Assert.Contains("keep rule", brain.LoadoutReason);

        // A rotation: a new view and brain in the same process keeps the preset and the count.
        Assert.Null(Die(world, brain));
        var next = Brain(new MpWorld { Me = world.Me }, memory, seed: 99);
        next.BotPresetOnMap("mp_test", new ClientOptions { RequestedClass = 0 });
        Assert.Equal(second, next.Preset!.Preset.Key);
        Assert.Equal(1, memory.DeathsWithoutKill);
        // A restarted bot (a new memory) starts fresh.
        var fresh = new BotLoadoutMemory();
        Assert.Null(fresh.Key);
    }

    [Fact]
    public void Kills_deaths_captures_and_defends_move_the_skill_step_only_on_a_classic_map()
    {
        var info = new ControlPointInfo("cp_a", new Vector3(0f, 0f, 0f), 5f, 3f);
        var world = new MpWorld { Layout = new SeizeGroundInfo(10f, 10f, 1, 5f, [info]), PointViews = [new ControlPointView(Team.None, Team.None, 0f, false)] };
        var brain = Brain(world);
        brain.BotPresetOnMap("mp_test", new ClientOptions { RequestedClass = 0 });
        brain.LoadoutFrame(world.Me);   // first frame: the points' owners are learnt
        Assert.Equal(1, brain.SkillStep);
        world.PointViews = [new ControlPointView(Team.SpaceMarines, Team.SpaceMarines, 1f, false)];
        brain.LoadoutFrame(world.Me);   // the point the bot stands on became its side's: a capture
        Assert.Equal(2, brain.SkillStep);
        var enemy = new PlayerState(2, new Vector3(1f, 1f, 0f), Vector3.Zero, 0f, true) { Team = Team.Chaos, Alive = true };
        world.OthersList = [enemy];
        brain.LoadoutFrame(world.Me);
        Assert.Equal(2, brain.SkillStep);
        world.OthersList = [enemy with { Alive = false }];
        brain.LoadoutFrame(world.Me);   // the enemy on its owned point died and the point stayed its side's: a defend
        Assert.Equal(3, brain.SkillStep);
        Assert.Equal(3, brain.Status.Step);
        brain.NoteOwnKills(1);
        Assert.Equal(4, brain.SkillStep);
        world.Me = world.Me with { Alive = false };
        brain.LoadoutFrame(world.Me);
        Assert.Equal(1, brain.SkillStep);   // any death
        // Off a Classic map the step is 1 and nothing is reported.
        world.Map = "tfw_war";
        Assert.Equal((("", 0)), brain.Status);
        Assert.Equal(1, brain.SkillStep);
    }

    [Fact]
    public void An_enemy_leaving_a_point_the_bot_does_not_stand_on_is_no_defend()
    {
        var info = new ControlPointInfo("cp_a", new Vector3(50f, 0f, 0f), 5f, 3f);
        var world = new MpWorld { Layout = new SeizeGroundInfo(10f, 10f, 1, 5f, [info]), PointViews = [new ControlPointView(Team.SpaceMarines, Team.SpaceMarines, 1f, false)] };
        var brain = Brain(world);
        brain.BotPresetOnMap("mp_test", new ClientOptions { RequestedClass = 0 });
        brain.LoadoutFrame(world.Me);
        world.OthersList = [new PlayerState(2, new Vector3(51f, 0f, 0f), Vector3.Zero, 0f, true) { Team = Team.Chaos, Alive = true }];
        brain.LoadoutFrame(world.Me);
        world.OthersList = [];
        brain.LoadoutFrame(world.Me);
        Assert.Equal(1, brain.SkillStep);
    }

    [Fact]
    public void A_classless_bot_keeps_its_kept_presets_role_across_rotations()
    {
        // Fable review M1: a bot without --class used to redraw its role at every join, so a rotation dropped the kept preset whenever the new role differed.
        var memory = new BotLoadoutMemory();
        var seen = new HashSet<string>();
        for (int rotation = 0; rotation < 12; rotation++)
        {
            var brain = Brain(new MpWorld(), memory, seed: 100 + rotation * 13);   // a new view and brain each rotation, a different seed each time
            var revised = brain.BotPresetOnMap("mp_test", new ClientOptions { RequestedClass = Protocol.ServerDefaultClass, RequestedSide = Team.SpaceMarines });
            seen.Add($"{revised.RequestedClass}/{brain.Preset!.Preset.Key}");
            if (rotation > 0) Assert.Equal("kept (keep rule)", brain.LoadoutReason);
        }
        Assert.Single(seen);   // the same class and the same preset every rotation
        Assert.Equal(seen.Single().Split('/')[1], memory.Key);
    }

    [Fact]
    public void Bot_no_skill_keeps_step_one_and_the_pre_m0_aim()
    {
        // Fable review M2: --bot-no-skill (measurement bots with --bot-accuracy) keeps the step at 1, where the aim error scale is 1 and the reaction shift 0.
        var world = new MpWorld();
        var brain = Brain(world, args: new BotArgs(["--bot-no-skill", "--bot-accuracy", "0.5"]));
        brain.BotPresetOnMap("mp_test", new ClientOptions { RequestedClass = 0 });
        brain.LoadoutFrame(world.Me);
        brain.NoteOwnKills(4);
        Assert.Equal(1, brain.SkillStep);
        Assert.Equal(1, brain.Status.Step);
        Assert.Equal(1f, BotSkillSteps.ErrorScale(brain.SkillStep));
        Assert.Equal(0f, BotSkillSteps.ReactionShift(brain.SkillStep));
        Assert.NotNull(brain.Preset);   // loadouts and the keep rule stay on
        var plain = Brain(new MpWorld());
        plain.BotPresetOnMap("mp_test", new ClientOptions { RequestedClass = 0 });
        plain.LoadoutFrame(world.Me);
        plain.NoteOwnKills(4);
        Assert.Equal(5, plain.SkillStep);
    }

    [Fact]
    public void An_enemy_walking_off_an_owned_point_is_no_defend_only_a_death_is()
    {
        // Fable review L3 (lead ruling): strafing across the point's edge cannot farm defends.
        var info = new ControlPointInfo("cp_a", new Vector3(0f, 0f, 0f), 5f, 3f);
        var world = new MpWorld { Layout = new SeizeGroundInfo(10f, 10f, 1, 5f, [info]), PointViews = [new ControlPointView(Team.SpaceMarines, Team.SpaceMarines, 1f, false)] };
        var brain = Brain(world);
        brain.BotPresetOnMap("mp_test", new ClientOptions { RequestedClass = 0 });
        brain.LoadoutFrame(world.Me);
        var on = new PlayerState(2, new Vector3(1f, 1f, 0f), Vector3.Zero, 0f, true) { Team = Team.Chaos, Alive = true };
        for (int i = 0; i < 5; i++)
        {
            world.OthersList = [on];
            brain.LoadoutFrame(world.Me);
            world.OthersList = [on with { Position = new Vector3(8f, 0f, 0f) }];   // stepped off, alive
            brain.LoadoutFrame(world.Me);
        }
        Assert.Equal(1, brain.SkillStep);
        world.OthersList = [on];
        brain.LoadoutFrame(world.Me);
        world.OthersList = [];   // left the match: no defend either
        brain.LoadoutFrame(world.Me);
        Assert.Equal(1, brain.SkillStep);
        world.OthersList = [on];
        brain.LoadoutFrame(world.Me);
        world.OthersList = [on with { Alive = false }];
        brain.LoadoutFrame(world.Me);
        Assert.Equal(2, brain.SkillStep);
    }

    [Fact]
    public void Kill_credit_arriving_after_the_bots_death_is_ignored()
    {
        // Fable review L7: a late credit (a trade, a projectile in flight) never undoes the death it follows: the keep count and the step stay where the death put them.
        var world = new MpWorld();
        var brain = Brain(world);
        brain.BotPresetOnMap("mp_test", new ClientOptions { RequestedClass = 0 });
        brain.LoadoutFrame(world.Me);
        world.Me = world.Me with { Alive = false };
        brain.LoadoutFrame(world.Me);
        brain.NoteOwnKills(1);
        Assert.Equal(1, brain.SkillStep);
        world.Me = world.Me with { Alive = true };
        brain.LoadoutFrame(world.Me);
        brain.NoteOwnKills(1);   // alive again: counted
        Assert.Equal(2, brain.SkillStep);
    }

    [Fact]
    public void A_Mapmaker_map_gets_the_same_Classic_bot_rules_as_an_original_map()
    {
        // bot-custommap (owner, 2026-12-07): bots added on a custom map loaded through F6 played the old way, because only mp_ names counted as Classic maps.
        Assert.True(BotNavigation.ClassicBotMap("mp_tdm_09"));
        Assert.True(BotNavigation.ClassicBotMap("cm_arena"));
        Assert.False(BotNavigation.ClassicBotMap("tfw_war"));
        Assert.False(BotNavigation.ClassicBotMap(""));
        Assert.True(BotNavigation.ClassicBotMap("MP_TDM_09"));   // the original names in any case, as NewMapRules reads them
        Assert.False(BotNavigation.ClassicBotMap("CM_ARENA"));   // a Mapmaker wire name is lower case (CustomMap.IsCustomName)
        foreach (string map in new[] { "mp_test", "cm_test" })
        {
            var world = new MpWorld { Map = map };
            var brain = Brain(world);
            Assert.True(brain.IdleOn, map);
            Assert.True(brain.ProfilesOn, map);
            var revised = brain.BotPresetOnMap(map, new ClientOptions { RequestedClass = Protocol.ServerDefaultClass, RequestedSide = Team.SpaceMarines });
            Assert.NotEqual(Protocol.ServerDefaultClass, revised.RequestedClass);
            Assert.NotNull(brain.Preset);
            Assert.NotEqual("", brain.Status.Key);
            Assert.True(brain.Status.Step >= BotSkillSteps.Min, map);
        }
        // The skill step moves on a Mapmaker map, and the client sends the bot status there too.
        var cmWorld = new MpWorld { Map = "cm_test" };
        var cm = Brain(cmWorld);
        cm.BotPresetOnMap("cm_test", new ClientOptions { RequestedClass = 0 });
        cm.LoadoutFrame(cmWorld.Me);
        cm.NoteOwnKills(1);
        Assert.Equal(2, cm.SkillStep);
        Assert.Equal(2, cm.Status.Step);
        string botBrain = File.ReadAllText(Path.Combine(HudRedrawTests.RepoRoot(), "client", "NetworkView.BotBrain.cs"));
        Assert.Contains("if (BotNavigation.ClassicBotMap(_client.MapName)) _client.SendBotStatus(", botBrain);
        var other = Brain(new MpWorld { Map = "tfw_war" });
        Assert.False(other.IdleOn);
        Assert.False(other.ProfilesOn);
        Assert.Equal(("", 0), other.Status);
    }
}
