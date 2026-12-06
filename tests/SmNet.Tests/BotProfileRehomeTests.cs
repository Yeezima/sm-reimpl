using System.Numerics;
using SmBots;
using SmSim;
using Xunit.Abstractions;
using static SmNet.Tests.BotMeleeComboTests;
using static SmNet.Tests.Extras.FirstShot.MoveFireKit;

namespace SmNet.Tests;

/// <summary>
/// Bot rollback R2 (owner 2026-12-06, agent-coordination decisions/2026-12-06-bot-rollback.md "Profiles: Approved" and "Seize sync"; owner cards 2026-12-06): the approved behaviour
/// profile items re-homed into the normal brain (<c>ClassicBotBrain.BotProfile.cs</c>, <see cref="BotProfileRules"/>), target choice not re-homed, and the Seize sync
/// (<see cref="BotSeizeSync"/>, <c>ClassicBotBrain.SeizeSync.cs</c>).
/// </summary>
public class BotProfileRehomeTests(ITestOutputHelper output)
{
    // ---- the table ----

    [Fact]
    public void Every_Classic_preset_has_a_profile_and_the_pair_only_and_target_fields_are_gone()
    {
        foreach (var p in BotLoadouts.OriginalPresets.Concat(BotLoadouts.AddedPresets)) Assert.True(BotProfiles.Known(p.Key), p.Key);
        Assert.True(BotProfiles.Known("outrider"));
        var fields = typeof(BotProfile).GetProperties().Select(p => p.Name).ToHashSet();
        foreach (var gone in new[] { "Job", "Patience", "PeekFire", "PeekHide", "Target" }) Assert.DoesNotContain(gone, fields);
        Assert.Null(typeof(BotProfile).Assembly.GetType("SmSim.BotTargetPriority"));   // target choice is not approved: bots keep shooting the nearest
        Assert.Null(typeof(BotProfile).Assembly.GetType("SmSim.BotPairJob"));
        // The heavy bolters' peek window lives on as their 5-6 s burst under the brace item.
        Assert.Equal((5f, 6f), (BotProfiles.For("suppressor", "heavy").BurstFire, BotProfiles.For("anchor", "heavy").BurstFire));
        Assert.True(BotProfiles.For("anchor", "heavy") is { HoldWhileTarget: true, Brace: true });
        Assert.Same(BotProfiles.Assault, BotProfiles.For("a", "assault"));   // an unknown key: the role default
    }

    [Theory]
    [InlineData("Breacher", "breacher")]
    [InlineData("Breacher II", "breacher")]
    [InlineData("Scorcher III", "breacher")]
    [InlineData("Daemon Eye", "marksman")]
    [InlineData("Daemon Eye IV", "marksman")]
    [InlineData("Player", null)]
    [InlineData("", null)]
    public void A_teammates_profile_is_read_from_its_bot_name(string name, string? key) => Assert.Equal(key, BotProfiles.KeyFromName(Faithful, name));

    // ---- the rules ----

    [Fact]
    public void The_engine_free_rules_give_the_owners_values()
    {
        Assert.True(BotProfileRules.Opening(true, false, false));
        Assert.True(BotProfileRules.Opening(false, true, false));
        Assert.True(BotProfileRules.Opening(false, false, true));
        Assert.False(BotProfileRules.Opening(false, false, false));
        Assert.Equal(0.25, BotProfileRules.BoldChance(1), 6);   // about 1 in 4
        Assert.Equal(0.5, BotProfileRules.BoldChance(5), 6);    // about 1 in 2 at step 5
        Assert.True(BotProfileRules.HeavyMovesUp(36f, 0));
        Assert.True(BotProfileRules.HeavyMovesUp(0f, 6.1));
        Assert.False(BotProfileRules.HeavyMovesUp(20f, 3));
        Assert.True(BotProfileRules.Overwhelmed(3, 1));
        Assert.False(BotProfileRules.Overwhelmed(2, 1));
        Assert.Equal(30f, BotProfileRules.HearRange(1, true, false, 0f), 3);          // 75 % of the moderate 40 m gunfire at step 1
        Assert.Equal(45f, BotProfileRules.HearRange(5, true, false, 0f), 3);          // a little better than moderate at step 5
        Assert.Equal(0f, BotProfileRules.HearRange(5, false, false, 2f));               // a walking enemy is not heard
        Assert.True(BotProfileRules.HearDelay(1) > BotProfileRules.HearDelay(5));
        Assert.Equal(0, BotProfileRules.TeamPushWindow(5, false));
        Assert.Equal(-1, BotProfileRules.TeamPushWindow(5, true));
        Assert.Equal(-1, BotProfileRules.TeamPushWindow(20, false));
        Assert.Equal(1, BotProfileRules.TeamPushWindow(95, true));
        int joined = Enumerable.Range(0, 2000).Count(w => BotProfileRules.JoinsPush(7, w, 0.3f));
        Assert.InRange(joined, 500, 700);
        Assert.Equal(BotProfileRules.JoinsPush(3, 9, 0.5f), BotProfileRules.JoinsPush(3, 9, 0.5f));   // deterministic per bot and window
    }

    [Fact]
    public void Melee_eagerness_sets_the_push_chance_and_a_bold_push_ignores_being_shot()
    {
        var never = new BotPush(1);
        var always = new BotPush(1) { BoldChanceNext = 1 };
        bool sawNever = false, sawAlways = false;
        double now = 0;
        for (; now < 200 && !sawAlways; now += 0.1) sawAlways = always.Step(now, "heavy", 2, 10f, true, false, chance: 1.0);
        for (double t = 0; t < 200; t += 0.1) sawNever |= never.Step(t, "assault", 2, 10f, true, false, chance: 0.0);
        Assert.True(sawAlways);
        Assert.False(sawNever);
        Assert.True(always.Bold);
        Assert.True(always.Step(now + 1, "heavy", 2, 10f, true, false, sinceDamage: 0.1, chance: 1.0));   // hit: a bold push goes on
        always.End(now + 2);
        Assert.False(always.Bold);
    }

    [Fact]
    public void Being_overwhelmed_starts_a_retreat_at_full_health_with_a_cooldown()
    {
        var r = new BotRetreat();
        Assert.False(r.Step(0, 1f, 1f));
        Assert.True(r.Step(1, 1f, 1f, overwhelmed: true));
        Assert.False(r.Step(BotRetreat.MinHold + 1.5, 1f, 1f));   // healthy again after the shortest hold
        Assert.False(r.Step(BotRetreat.MinHold + 2, 1f, 1f, overwhelmed: true));   // within the cooldown
        Assert.True(r.Step(1 + BotProfileRules.OverwhelmCooldown + 0.1, 1f, 1f, overwhelmed: true));
        Assert.Equal(2, r.Overwhelms);
    }

    [Fact]
    public void The_forward_idle_line_moves_the_hold()
    {
        var roamer = new BotRoamer(3) { HoldShift = h => h + new Vector3(12f, 0f, 0f) };
        // The plan's constructor is private (Build makes it from a graph): one hold at the origin, set the same way.
        var plan = (BotMapPlan)Activator.CreateInstance(typeof(BotMapPlan), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null,
            [Vector3.Zero, new Vector3(100, 0, 0), null], null)!;
        typeof(BotMapPlan).GetProperty(nameof(BotMapPlan.CentreHolds))!.SetValue(plan, new List<Vector3> { Vector3.Zero });
        var goal = roamer.IdleGoal(plan, 0, new Vector3(-30, 0, 0), 0, out _);
        Assert.Equal(new Vector3(12f, 0f, 0f), goal);
    }

    // ---- Seize sync ----

    static BotSeizeSync.Mate Bot(int id, float weight, int point = 0, float x = -30f) => new(id, true, new Vector3(x, 0, 0), weight, point);
    static BotSeizeSync.Mate Human(int id, float x) => new(id, false, new Vector3(x, 0, 0), 0.5f, -1);

    [Fact]
    public void At_most_two_capture_a_point_by_capture_eagerness_and_the_rest_cover_or_push()
    {
        var team = new[] { Bot(1, 0.1f), Bot(2, 0.7f), Bot(3, 0.5f), Bot(4, 0.65f), Bot(5, 0.2f) };
        var jobs = team.ToDictionary(m => m.Id, m => BotSeizeSync.JobFor(m.Id, 0, Vector3.Zero, 5f, team));
        Assert.Equal(2, jobs.Values.Count(j => j.Job == BotSeizeSync.Job.Capture));
        Assert.Equal(BotSeizeSync.Job.Capture, jobs[2].Job);   // the eager ones (Raider 0.7, Breacher 0.65)
        Assert.Equal(BotSeizeSync.Job.Capture, jobs[4].Job);
        Assert.Equal((BotSeizeSync.Job.Cover, 0), jobs[3]);
        Assert.Equal((BotSeizeSync.Job.Push, 1), jobs[5]);
        Assert.Equal((BotSeizeSync.Job.Cover, 2), jobs[1]);   // the long-range bot last
        // Bots heading for another point do not take this one's slots.
        var split = new[] { Bot(1, 0.5f, 1), Bot(2, 0.5f, 0), Bot(3, 0.5f, 0), Bot(4, 0.5f, 1) };
        Assert.All(split, m => Assert.Equal(BotSeizeSync.Job.Capture, BotSeizeSync.JobFor(m.Id, m.Point, Vector3.Zero, 5f, split).Job));
    }

    [Fact]
    public void Humans_on_the_point_count_toward_the_cap_and_a_small_team_may_all_capture()
    {
        var withHumans = new[] { Human(9, 1f), Human(8, -2f), Bot(1, 0.7f), Bot(2, 0.6f), Bot(3, 0.5f) };
        Assert.All(new[] { 1, 2, 3 }, id => Assert.NotEqual(BotSeizeSync.Job.Capture, BotSeizeSync.JobFor(id, 0, Vector3.Zero, 5f, withHumans).Job));
        var oneHuman = new[] { Human(9, 1f), Bot(1, 0.7f), Bot(2, 0.6f), Bot(3, 0.5f) };
        Assert.Equal(1, new[] { 1, 2, 3 }.Count(id => BotSeizeSync.JobFor(id, 0, Vector3.Zero, 5f, oneHuman).Job == BotSeizeSync.Job.Capture));
        var humanAway = new[] { Human(9, 40f), Bot(1, 0.7f), Bot(2, 0.6f), Bot(3, 0.5f) };
        Assert.Equal(2, new[] { 1, 2, 3 }.Count(id => BotSeizeSync.JobFor(id, 0, Vector3.Zero, 5f, humanAway).Job == BotSeizeSync.Job.Capture));
        var small = new[] { Human(9, 1f), Human(8, 0f), Bot(1, 0.1f), Bot(2, 0.1f) };   // owner card: with only 1-2 bots both may capture
        Assert.All(new[] { 1, 2 }, id => Assert.Equal(BotSeizeSync.Job.Capture, BotSeizeSync.JobFor(id, 0, Vector3.Zero, 5f, small).Job));
    }

    [Fact]
    public void Support_spots_fan_out_round_the_point_outside_it_and_push_spots_lie_toward_the_enemy()
    {
        var enemy = new Vector3(0, 100, 0);
        var spots = Enumerable.Range(0, 4).Select(k => BotSeizeSync.SupportSpot(Vector3.Zero, 6f, enemy, k % 2 == 0 ? BotSeizeSync.Job.Cover : BotSeizeSync.Job.Push, k)).ToList();
        foreach (var s in spots) Assert.True(new System.Numerics.Vector2(s.X, s.Y).Length() > 6f + 5f, $"{s} inside or at the point");
        for (int i = 0; i < spots.Count; i++) for (int j = i + 1; j < spots.Count; j++) Assert.True(Vector3.Distance(spots[i], spots[j]) > 5f, "stacked support spots");
        var push = BotSeizeSync.SupportSpot(Vector3.Zero, 6f, enemy, BotSeizeSync.Job.Push, 2);
        Assert.True(push.Y > 6f + BotSeizeSync.PushRing - 0.1f);   // straight toward the enemy's side
    }

    // ---- the brain ----

    static List<(PlayerInput Sent, PlayerState Me)> Fight(BotProfile? profile, int cls, float enemyAt, int ticks, params string[] args)
    {
        var c = CancelGateTests.Plays(Faithful, CancelData.Shipped);
        var world = DuelWorld.Make(c, cls, enemyAt);
        var brain = new ClassicBotBrain(world, new BotArgs(args), new ClassicBotOptions(), BotLog.None) { ProfileOverride = profile };
        var run = new List<(PlayerInput, PlayerState)>();
        for (int k = 0; k < ticks; k++)
        {
            var sent = Tick(brain, world, c, k);
            run.Add((sent, world.Me));
            world.Enemy = world.Enemy with { Position = world.Me.Position + new Vector3(0f, enemyAt, 0f) };
        }
        return run;
    }

    [Fact]
    public void A_heavy_bolter_with_a_target_stands_and_fires_long_bursts_while_the_switch_restores_the_strafe()
    {
        var anchor = BotProfiles.For("anchor", "heavy");
        var held = Fight(anchor, Devastator, 30f, 300);
        int moving = held.Count(r => r.Sent.MoveX != 0f || r.Sent.MoveY != 0f);
        int rest = held.Skip(30).Count(r => (r.Sent.Buttons & InputButtons.Fire) == 0);
        output.WriteLine($"moving {moving} of {held.Count}, ticks without Fire {rest}");
        Assert.Equal(0, moving);
        Assert.True(rest >= 30, $"no burst rest ({rest} ticks without Fire in 9 s)");   // 1.5 s rest after 6 s of fire
        var old = Fight(anchor, Devastator, 30f, 300, "--bot-old-profiles");
        Assert.True(old.Count(r => r.Sent.MoveX != 0f) > 100, "the restore switch keeps the A/D swing");
    }

    [Fact]
    public void A_Tactical_nearer_than_its_band_backs_off_while_strafing_and_target_choice_stays_the_nearest()
    {
        var keepAway = new BotProfile("test", 20f, 40f);
        var run = Fight(keepAway, Tactical, 15f, 150);
        int back = run.Count(r => r.Sent.MoveY <= -0.99f);
        output.WriteLine($"backing ticks {back} of {run.Count}");
        Assert.True(back >= run.Count / 2, $"only {back} ticks backing off");
        var inBand = Fight(keepAway, Tactical, 25f, 150);
        Assert.True(inBand.Count(r => r.Sent.MoveY <= -0.99f) < 20, $"{inBand.Count(r => r.Sent.MoveY <= -0.99f)} full back ticks in the band");
        Assert.Equal(Fight(null, Tactical, 25f, 150).Select(r => r.Sent), Fight(keepAway, Tactical, 25f, 150, "--bot-old-profiles").Select(r => r.Sent));   // the restore switch
    }

    [Fact]
    public void A_bot_in_melee_reach_finishes_its_strings()
    {
        // BR-05: a string ends on its light third or, for a class with three heavies, on the heavy after the second light attack (X X Y; the live log's "X X Y finishers").
        var run = Fight(null, Tactical, 2.5f, 600);
        int finishers = 0;
        for (int k = 1; k < run.Count; k++)
            if (run[k].Me.MeleeHeavy && run[k].Me.MeleeStep > 0 && !run[k - 1].Me.MeleeHeavy && run[k - 1].Me.MeleeStep == 2) finishers++;
        int thirds = 0; for (int k = 1; k < run.Count; k++) if (run[k].Me.MeleeStep == 3 && !run[k].Me.MeleeHeavy && !(run[k - 1].Me.MeleeStep == 3 && !run[k - 1].Me.MeleeHeavy)) thirds++;
        output.WriteLine($"X X Y finishers in 20 s: {finishers}, light thirds {thirds}, steps {string.Join(",", run.Select(r => (r.Me.MeleeHeavy ? "H" : "") + r.Me.MeleeStep).Distinct())}");
        Assert.True(finishers + thirds >= 3, $"only {finishers + thirds} strings finished");   // the kit's Tactical has fewer than three heavies: its strings end on the light third
    }

    [Fact]
    public void The_profiles_never_apply_off_a_Classic_map_or_to_another_strategy()
    {
        var c = CancelGateTests.Plays(Faithful, CancelData.Shipped);
        var world = DuelWorld.Make(c, Tactical, 20f);
        var brain = new ClassicBotBrain(world, BotArgs.None, new ClassicBotOptions(), BotLog.None);
        Assert.False(brain.ProfilesOn);   // the duel world's map is not an mp_ map and no test profile is set
        brain.ProfileOverride = BotProfiles.Tactical;
        Assert.True(brain.ProfilesOn);
    }
}
