using System.Numerics;
using SmBots;
using SmContent;
using SmSim;
using Xunit.Abstractions;
using static SmNet.Tests.Extras.FirstShot.MoveFireKit;

namespace SmNet.Tests.Extras.FirstShot;

/// <summary>
/// Batch 4 cancel round 5 (lead 47, 2026-12-06): a bot lets go of a trigger locked by a roll (<see cref="ClassicBotBrain.BotReleaseLockedTrigger"/>, on the host's final input
/// <see cref="ClassicBotBrain.Hold"/>, so every path that ORs weapon buttons with the nav jump is covered). Classic only: Musou Mode's and Warfront's bots and the restore switch are untouched.
/// </summary>
public class BotTriggerLockTests(ITestOutputHelper output)
{
    /// <summary>A flat world holding the bot's own simulated state.</summary>
    sealed class LockWorld(SimConfig c) : IBotWorldView
    {
        public PlayerState Me;
        public int PlayerId => 1;
        public PlayerState Predicted => Me;
        public IReadOnlyList<PlayerState> Others => [];
        public double ConnectedFor => 0;
        public SimConfig? Config => c;
        public CollisionWorld? Collision => null;
        public MatchView Match => new(MatchState.Playing, Team.None, 1000, 0, 0);
        public IReadOnlyList<ControlPointView> Points => [];
        public SeizeGroundInfo? SeizeLayout => null;
        public bool SeizeGround => false;
        public string MapName => "";
        public TimeSpan CurrentInterpolationDelay => TimeSpan.Zero;
        public IEnumerable<ProjectileView> NewestProjectiles() => [];
        public IReadOnlyList<ProjectileView> Projectiles() => [];
        public float Yaw { get; set; }
        public float Pitch { get; set; }
        public float GrenadesOutFor => 0f;
        public int OwnShotsFired => 0;
        public ContentExtras MatchExtras => c.Extras;
        public StimSpec? StimOf(PlayerState s) => null;
        public float AimHeightOf(PlayerState target) => ClassicBotBrain.BotTargetHeight;
        public BotWork Work { get; } = new();
    }

    /// <summary>
    /// A full-auto Tactical whose brain holds Fire on every tick and presses Jump with the stick forward on tick 0 (a nav jump ORed with the weapon buttons), every input passed through
    /// the brain's final hold. Returns the roll's end (first tick with no evade), the ticks a shot left, the ticks whose input lost Fire, and the brain's release count.
    /// </summary>
    static (int End, List<int> Shots, List<int> Dropped, int Releases) RollWithFireHeld(SimConfig c, bool throughBrain = true)
    {
        var world = new LockWorld(c) { Me = Fresh(c, Tactical, WeaponSlot.Ranged) };
        var brain = new ClassicBotBrain(world, BotArgs.None, new ClassicBotOptions(), BotLog.None);
        var shots = new List<int>(); var dropped = new List<int>(); int end = -1;
        for (int k = 0; k < 90; k++)
        {
            var asked = new PlayerInput((uint)k, 0f, k == 0 ? 1f : 0f, 0f, k == 0 ? InputButtons.Jump | InputButtons.Fire : InputButtons.Fire);
            var sent = throughBrain ? brain.Hold(asked) : asked;
            if ((sent.Buttons & InputButtons.Fire) == 0) dropped.Add(k);
            bool wasEvading = world.Me.EvadeTicks > 0;
            world.Me = Combat.StepPlayer(world.Me, sent, c, out var e);
            if (e.Fired) shots.Add(k);
            if (wasEvading && world.Me.EvadeTicks == 0 && end < 0) end = k + 1;
        }
        return (end, shots, dropped, brain.TriggerReleases);
    }

    [Fact]
    public void A_full_auto_bot_that_rolled_with_fire_held_fires_again_within_two_ticks_of_the_roll_s_end()
    {
        var c = On;
        Assert.True(c.MoveFireNoEvadeShot);
        var raw = RollWithFireHeld(c, throughBrain: false);
        output.WriteLine($"without the release: roll ended on tick {raw.End}; shots after it: {string.Join(",", raw.Shots.Where(t => t >= raw.End))}");
        Assert.DoesNotContain(raw.Shots, t => t >= raw.End);                  // the lock: a steady trigger never fires again
        var bot = RollWithFireHeld(c);
        int first = bot.Shots.FirstOrDefault(t => t >= bot.End, -1);
        output.WriteLine($"bot: roll ended on tick {bot.End}; Fire dropped on {string.Join(",", bot.Dropped)}; first shot after the roll on tick {first}; releases {bot.Releases}");
        Assert.Equal(raw.End, bot.End);                                         // the roll itself is unchanged
        Assert.DoesNotContain(bot.Shots, t => t > 0 && t < bot.End);            // no shot in the roll
        Assert.Equal([bot.End], bot.Dropped);                                   // Fire let go for one tick, on the first tick after the roll, never inside it
        Assert.Equal(1, bot.Releases);
        Assert.InRange(first - bot.End, 0, 2);
        Assert.True(bot.Shots.Count(t => t >= bot.End) > 10, "the full-auto fire did not go on");
    }

    public static TheoryData<string> Untouched => ["musou", "warfront", "old-move-fire-evades", "faithful"];

    [Theory]
    [MemberData(nameof(Untouched))]
    public void Musou_Warfront_the_restore_switch_and_faithful_bots_keep_the_trigger_held(string which)
    {
        var c = which switch
        {
            "musou" => On with { Extras = ContentExtras.FirstShot | ContentExtras.Musou },
            "warfront" => On with { Extras = ContentExtras.FirstShot | ContentExtras.Musou | ContentExtras.Warfront },
            "old-move-fire-evades" => On1201,
            _ => Faithful,
        };
        var bot = RollWithFireHeld(c);
        var raw = RollWithFireHeld(c, throughBrain: false);
        Assert.Empty(bot.Dropped);
        Assert.Equal(0, bot.Releases);
        Assert.Equal(raw.Shots, bot.Shots);
    }
}
