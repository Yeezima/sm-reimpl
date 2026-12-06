using System.Numerics;
using System.Reflection;
using SmBots;
using SmSim;
using Xunit.Abstractions;
using static SmNet.Tests.BotMeleeComboTests;
using static SmNet.Tests.Extras.FirstShot.MoveFireKit;

namespace SmNet.Tests;

/// <summary>
/// Bot rollback R1 (owner 2026-12-06, agent-coordination decisions/2026-12-06-bot-rollback.md): bot tactics M1 (fireteams, cover bounds, overwatch peeks, holds) is gone,
/// <c>--bot-no-fireteams</c> is accepted as a no-op, and the M1 hold's A/D strafe runs in every ranged fight of a Classic PvP bot (<c>ClassicBotBrain.BotFightSwing</c>).
/// </summary>
public class BotRollbackTests(ITestOutputHelper output)
{
    [Fact]
    public void The_fireteam_layer_is_gone_from_the_simulation_the_bots_and_the_strategy_seams()
    {
        var sim = typeof(SimConfig).Assembly;
        foreach (var name in new[] { "SmSim.BotFireteam", "SmSim.BotBound", "SmSim.BotCoverMap", "SmSim.BotCoverPick" })
            Assert.Null(sim.GetType(name));
        var seams = typeof(IBotStrategy).GetMethods().Select(m => m.Name).ToHashSet();
        foreach (var name in new[] { "FightGoal", "HoldStill", "FightStrafe" }) Assert.DoesNotContain(name, seams);
        var brain = typeof(ClassicBotBrain).GetMembers(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Select(m => m.Name);
        Assert.DoesNotContain(brain, n => n.StartsWith("Fireteam", StringComparison.Ordinal) || n.StartsWith("_ft", StringComparison.Ordinal) || n.StartsWith("Ft", StringComparison.Ordinal));
        // The profiles stay as data for the re-homing (milestone R2).
        Assert.NotNull(sim.GetType("SmSim.BotProfiles"));
    }

    static List<PlayerInput> Inputs(string[] args, int cls, float enemyAt, int ticks = 300)
    {
        var c = CancelGateTests.Plays(Faithful, CancelData.Shipped);
        var world = DuelWorld.Make(c, cls, enemyAt);
        var brain = new ClassicBotBrain(world, new BotArgs(args), new ClassicBotOptions(), BotLog.None);
        var sent = new List<PlayerInput>();
        for (int k = 0; k < ticks; k++)
        {
            sent.Add(Tick(brain, world, c, k));
            world.Enemy = world.Enemy with { Position = world.Me.Position + new Vector3(0f, enemyAt, 0f) };
        }
        return sent;
    }

    [Theory]
    [InlineData(Tactical, 2.5f)]
    [InlineData(Tactical, 35f)]
    [InlineData(Devastator, 20f)]
    public void Bot_no_fireteams_is_accepted_and_changes_nothing(int cls, float enemyAt)
    {
        // The VM bots are started with the flag until the rollback ships: it must not stop them, and it must not change what they do.
        Assert.Equal(Inputs([], cls, enemyAt), Inputs(["--bot-no-fireteams"], cls, enemyAt));
    }

    [Fact]
    public void A_bot_fighting_at_range_strafes_A_and_D_round_a_spot_instead_of_standing_still()
    {
        // A Tactical 35 m from its target (no graph: no advance; out of the jump and charge ranges): left and right across the line to the enemy, within the swing's 1.5 m of the spot.
        var c = CancelGateTests.Plays(Faithful, CancelData.Shipped);
        var world = DuelWorld.Make(c, Tactical, 35f);
        var brain = new ClassicBotBrain(world, BotArgs.None, new ClassicBotOptions(), BotLog.None);
        int flips = 0, still = 0, fight = 0;
        float last = 0f, widest = 0f;
        for (int k = 0; k < 450; k++)
        {
            bool wasEvading = world.Me.EvadeTicks > 0;
            var sent = Tick(brain, world, c, k);
            world.Enemy = world.Enemy with { Position = world.Me.Position with { Y = world.Enemy.Position.Y } };   // the enemy keeps level across: the line stays along +Y
            if (wasEvading || world.Me.EvadeTicks > 0 || (sent.Buttons & InputButtons.Jump) != 0) continue;   // the evade roll every ~6 s is the old rule (a new spot after it)
            fight++;
            if (sent.MoveX == 0f) still++;
            if (sent.MoveX != 0f && last != 0f && MathF.Sign(sent.MoveX) != MathF.Sign(last)) flips++;
            if (sent.MoveX != 0f) last = sent.MoveX;
            var (spot, _) = brain.BotSwingState;
            widest = MathF.Max(widest, MathF.Abs(world.Me.Position.X - spot.X));
        }
        output.WriteLine($"fight ticks {fight}, flips {flips}, still {still}, widest {widest:F2} m from the spot");
        Assert.True(flips >= 4, $"only {flips} A/D turns in 15 s");
        Assert.True(still <= fight / 20, $"{still} of {fight} ticks without a strafe");
        Assert.True(widest <= ClassicBotBrain.BotSwingRespot + 0.3f, $"strayed {widest:F2} m from the swing spot");   // turns back at 1.5 m (plus the stop), a new spot past 2 m (after a roll)
    }
}
