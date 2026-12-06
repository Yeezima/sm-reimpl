using System.Numerics;
using SmBots;
using SmContent;
using SmSim;
using Xunit.Abstractions;

namespace SmNet.Tests;

/// <summary>
/// Bot rollback R2 (2026-12-06): the Classic PvP bots' close-range turn limit (<see cref="BotTurnLimit"/>; the owner's "Moderate" and card "Scale cap with skill steps"; ours, estimates).
/// The pure model (caps per skill step, the re-track pause and its ranges, the re-arm, determinism) and the brain's use of it (Classic strategy on an <c>mp_*</c> map only; <c>--bot-old-turn</c>).
/// </summary>
public class BotTurnLimitTests(ITestOutputHelper output)
{
    const float Dt = 1f / 30f;
    const float Deg = MathF.PI / 180f;

    [Fact]
    public void The_cap_scales_with_the_skill_step_from_160_through_200_to_240_deg_per_s()
    {
        Assert.Equal([160f, 180f, 200f, 220f, 240f], BotTurnLimit.CapDegreesPerSecond);
        Assert.Equal(160f * Deg, BotTurnLimit.CapRadiansPerSecond(0), 5);   // below the range: step 1
        Assert.Equal(240f * Deg, BotTurnLimit.CapRadiansPerSecond(9), 5);   // above: step 5
        Assert.Equal(10f, BotTurnLimit.CloseRange);
        Assert.Equal((0.25f, 0.40f), BotTurnLimit.PauseRange(4));
        Assert.Equal((0.15f, 0.25f), BotTurnLimit.PauseRange(5));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    public void With_an_enemy_close_the_view_turns_no_faster_than_the_cap_and_gets_there(int step)
    {
        var limit = new BotTurnLimit(1);
        double t = 0;
        limit.Step(t, Dt, 0f, 0f, 7, 0f, step);
        float last = 0f, cap = BotTurnLimit.CapRadiansPerSecond(step) * Dt;
        int ticks = 0;
        // the brain wants to face straight behind; the enemy stays where it is (no bearing jump)
        while (true)
        {
            t += Dt;
            var (yaw, _) = limit.Step(t, Dt, MathF.PI * 0.999f, 0f, 7, 0f, step);
            Assert.True(MathF.Abs(BotTurnLimit.Wrap(yaw - last)) <= cap + 1e-5f, $"step {step}: turned {MathF.Abs(yaw - last) / Dt / Deg:F0} deg/s");
            last = yaw;
            ticks++;
            if (yaw == MathF.PI * 0.999f) break;
            Assert.True(ticks < 200);
        }
        float seconds = ticks * Dt, expected = 180f / BotTurnLimit.CapDegreesPerSecond[step - 1];
        output.WriteLine($"step {step}: 180 deg in {seconds:F2} s");
        Assert.InRange(seconds, expected - 2 * Dt, expected + 2 * Dt);
    }

    [Fact]
    public void No_enemy_within_10_m_passes_the_wanted_aim_unchanged()
    {
        var limit = new BotTurnLimit(1);
        for (int i = 0; i < 30; i++)
        {
            float want = i % 2 == 0 ? 3f : -2.5f;
            Assert.Equal((want, 0.3f), limit.Step(i * Dt, Dt, want, 0.3f, null, 0f, 1));
        }
        Assert.Equal(0, limit.Pauses);
    }

    /// <summary>The enemy jumps over the bot: its bearing swings 180 deg in 0.4 s; returns the longest run of ticks the view was held and whether it re-tracked after it.</summary>
    static (int Held, bool Tracked) JumpOver(BotTurnLimit limit, int step)
    {
        double t = 0;
        for (int i = 0; i < 10; i++) limit.Step(t += Dt, Dt, 0f, 0f, 7, 0f, step);   // in front, in the crosshair
        int held = 0, run = 0;
        bool tracked = false;
        float yaw = 0f;
        for (int i = 1; i <= 60; i++)
        {
            float bearing = MathF.Min(i, 12) * (MathF.PI / 12f);   // over in 12 ticks, then stays behind
            var (y, _) = limit.Step(t += Dt, Dt, bearing, 0f, 7, bearing, step);
            if (y == yaw && y != bearing) { run++; held = Math.Max(held, run); }
            else { if (run > 0 && held == run) tracked = true; run = 0; }
            yaw = y;
        }
        return (held, tracked);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(5)]
    public void A_jump_over_or_a_dash_across_holds_the_view_for_the_steps_pause_then_it_re_tracks(int step)
    {
        var (lo, hi) = BotTurnLimit.PauseRange(step);
        for (int seed = 0; seed < 100; seed++)
        {
            var limit = new BotTurnLimit(seed);
            var (held, tracked) = JumpOver(limit, step);
            Assert.Equal(1, limit.Pauses);
            Assert.True(tracked, $"seed {seed}: never re-tracked");
            Assert.InRange(held * Dt, lo - Dt, hi + Dt);
        }
    }

    [Fact]
    public void A_bearing_swing_of_a_target_under_1_5_m_is_the_bots_own_point_blank_motion_and_gives_no_pause()
    {
        // R2d (review polish 2): the same swing as a jump over, with the target 1 m away (no pause) and 3 m away (a pause).
        foreach (var (distance, pauses) in new[] { (1.0f, 0), (BotTurnLimit.PauseMinDistance, 1), (3f, 1) })
        {
            var limit = new BotTurnLimit(5);
            double t = 0;
            for (int i = 0; i < 10; i++) limit.Step(t += Dt, Dt, 0f, 0f, 7, 0f, 1, distance);
            for (int i = 1; i <= 30; i++)
            {
                float bearing = MathF.Min(i, 12) * (MathF.PI / 12f);
                limit.Step(t += Dt, Dt, bearing, 0f, 7, bearing, 1, distance);
            }
            Assert.Equal(pauses, limit.Pauses);
        }
    }

    [Fact]
    public void An_enemy_jumping_over_the_bot_counts_by_3d_distance_but_one_on_a_ledge_above_or_on_the_ground_by_flat()
    {
        // review 2 polish 2 (lead fix): overhead in a jump-pack move (2.5 m up, 0.3 m across) is not point-blank; the same spot on a ledge (no jump) is.
        var me = new Vector3(10f, 20f, 0f);
        var overhead = new Vector3(10.3f, 20f, 2.5f);
        Assert.True(BotTurnLimit.PauseDistance(me, overhead, enemyInJump: true) >= BotTurnLimit.PauseMinDistance);
        Assert.True(BotTurnLimit.PauseDistance(me, overhead, enemyInJump: false) < BotTurnLimit.PauseMinDistance);
        var lunge = new Vector3(11f, 20f, 0f);   // level-ground melee at 1 m
        Assert.Equal(1f, BotTurnLimit.PauseDistance(me, lunge, enemyInJump: false), 3);
        Assert.Equal(1f, BotTurnLimit.PauseDistance(me, lunge, enemyInJump: true), 3);
    }

    [Fact]
    public void A_target_moving_round_the_bot_at_a_run_or_still_in_the_crosshair_gives_no_pause()
    {
        var limit = new BotTurnLimit(3);
        double t = 0;
        float bearing = 0f;
        for (int i = 0; i < 300; i++)   // 60 deg/s round the bot: a sprint across at about 5 m
        {
            bearing += 60f * Deg * Dt;
            limit.Step(t += Dt, Dt, bearing, 0f, 7, bearing, 1);
        }
        Assert.Equal(0, limit.Pauses);
        // a fast but tiny swing that ends still within 30 deg of the view
        limit.Step(t += Dt, Dt, bearing + 20f * Deg, 0f, 7, bearing + 20f * Deg, 1);
        Assert.Equal(0, limit.Pauses);
    }

    [Fact]
    public void A_target_that_keeps_dashing_round_is_tracked_between_pauses_at_least_the_re_arm_apart()
    {
        var limit = new BotTurnLimit(9);
        double t = 0;
        float bearing = 0f;
        var pauseStarts = new List<double>();
        int tracking = 0;
        float last = 0f;
        for (int i = 0; i < 300; i++)   // 400 deg/s round the bot for 10 s
        {
            bearing = BotTurnLimit.Wrap(bearing + 400f * Deg * Dt);
            int before = limit.Pauses;
            var (y, _) = limit.Step(t += Dt, Dt, bearing, 0f, 7, bearing, 1);
            if (limit.Pauses != before) pauseStarts.Add(t);
            if (!limit.Paused && y != last) tracking++;
            last = y;
        }
        Assert.True(pauseStarts.Count >= 2);
        for (int i = 1; i < pauseStarts.Count; i++) Assert.True(pauseStarts[i] - pauseStarts[i - 1] >= BotTurnLimit.PauseMin + BotTurnLimit.Rearm - 2 * Dt);
        Assert.True(tracking > 100, $"{tracking} ticks tracking");
    }

    [Fact]
    public void The_same_seed_gives_the_same_turns_and_a_gap_in_play_starts_fresh()
    {
        var a = new BotTurnLimit(42);
        var b = new BotTurnLimit(42);
        Assert.Equal(JumpOver(a, 2), JumpOver(b, 2));
        // after a gap longer than FreshAfter (the bot was dead) the wanted view is taken at once
        var c = new BotTurnLimit(1);
        c.Step(0, Dt, 0f, 0f, 7, 0f, 1);
        c.Step(Dt, Dt, 3f, 0f, 7, 0f, 1);
        Assert.Equal((3f, 0f), c.Step(1.0, Dt, 3f, 0f, 7, 0f, 1));
    }

    // ---- the brain ----------------------------------------------------------------------------------------------------------------------------

    sealed class World(SimConfig config, string map) : IBotWorldView
    {
        public PlayerState Me = Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true) { Class = 1 }, config) with { Team = Team.SpaceMarines };
        public List<PlayerState> OthersList = [];
        public double Now;
        public int PlayerId => 1;
        public PlayerState Predicted => Me;
        public IReadOnlyList<PlayerState> Others => OthersList;
        public double ConnectedFor => Now;
        public SimConfig? Config { get; } = config;
        public CollisionWorld? Collision => null;
        public MatchView Match => new(MatchState.Playing, Team.None, 1000, 0, 0);
        public IReadOnlyList<ControlPointView> Points => [];
        public SeizeGroundInfo? SeizeLayout => null;
        public bool SeizeGround => false;
        public string MapName => map;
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

    /// <summary>A Chaos enemy dashes across the bot 2 m in front (left to right at 12 m/s) and back; returns the bot's fastest view turn (deg/s) while it is within 9.5 m.</summary>
    static float Dash(string map, string[] args)
    {
        var config = BotLoadoutsTests.Make();
        var world = new World(config, map);
        var brain = new ClassicBotBrain(world, new BotArgs(args), new ClassicBotOptions { SyncPlans = true }, BotLog.None, IBotHooks.None);
        float fastest = 0f, last = float.NaN;
        for (uint tick = 1; tick <= 240; tick++)
        {
            double t = tick / 30.0;
            float x = (float)(((t * 12.0) % 24.0) - 12.0);   // -12..12 m across, 2 m ahead
            var enemy = Combat.Respawned(new PlayerState(9, new Vector3(x, 2f, 0f), Vector3.Zero, 0f, true), config) with { Team = Team.Chaos };
            world.Now = t; world.OthersList.Clear(); world.OthersList.Add(enemy);
            brain.Hold(brain.Step(tick));
            if (!float.IsNaN(last) && MathF.Abs(x) < 9f) fastest = MathF.Max(fastest, MathF.Abs(BotTurnLimit.Wrap(world.Yaw - last)) / Dt / Deg);
            last = world.Yaw;
        }
        return fastest;
    }

    [Fact]
    public void A_Classic_bot_on_a_Classic_map_turns_at_most_the_cap_after_a_dash_across_and_the_restore_switch_turns_at_once()
    {
        var limited = Dash("mp_test", []);
        var old = Dash("mp_test", ["--bot-old-turn"]);
        var offMap = Dash("", []);
        output.WriteLine($"fastest view turn: limited {limited:F0} deg/s, --bot-old-turn {old:F0} deg/s, off a Classic map {offMap:F0} deg/s");
        Assert.True(limited <= BotTurnLimit.CapDegreesPerSecond[0] + 1f, $"{limited:F0} deg/s");
        Assert.True(old > 300f, $"--bot-old-turn: {old:F0} deg/s");
        Assert.True(offMap > 300f, $"off a Classic map: {offMap:F0} deg/s");
    }
}
