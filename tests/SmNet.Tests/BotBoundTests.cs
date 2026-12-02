using SmSim;
using Role = SmSim.BotFireteam.Role;

namespace SmNet.Tests;

/// <summary>
/// Bot tactics M1 (test aids, ours): the bound cycle (<see cref="BotBound"/>): Overwatch with its peek cycle, the bound's starts and ends, the deadlock breaker, the heavy
/// displacement, the heavy bolters' hold rule, and a simulated pair that never has both partners moving for long.
/// </summary>
public class BotBoundTests
{
    static BotBound.Facts F(Role role = Role.Mover, bool mover = true, bool buddySet = true, double bothSet = 0, bool later = true, bool displace = false, bool soloMover = false,
        double dwell = 2, double patience = 6, bool hold = false, bool sight = false, bool heard = false) =>
        new(role, mover, buddySet, bothSet, later, displace, soloMover, dwell, patience, hold, sight, heard);

    [Fact]
    public void Overwatch_peeks_fire_then_hide_within_the_jitter_and_hides_early_on_a_reload_or_hit()
    {
        var b = new BotBound(1);
        Assert.Equal(BotBound.State.Idle, b.Now);
        Assert.False(b.Peek(0, false, 3, 1.5));                                // not in Overwatch
        b.Engage(0);
        Assert.Equal(BotBound.State.Overwatch, b.Now);
        Assert.True(b.Peek(0, false, 3, 1.5));
        // The phases alternate; each lasts its time times 0.75 to 1.25.
        var changes = new List<double>();
        bool last = true;
        for (double t = 0; t < 60; t += 0.05) { bool f = b.Peek(t, false, 3, 1.5); if (f != last) { changes.Add(t); last = f; } }
        Assert.True(changes.Count > 10);
        for (int i = 1; i < changes.Count; i++)
        {
            double phase = changes[i] - changes[i - 1];
            bool wasFiring = i % 2 == 0;   // changes[0] ends the first fire phase: then hide, fire, ...
            double nominal = wasFiring ? 3 : 1.5;
            Assert.InRange(phase, nominal * (1 - BotBound.PeekJitter) - 0.06, nominal * (1 + BotBound.PeekJitter) + 0.06);
        }
        // Hiding early: in a fire phase a reload ends it at once.
        var c = new BotBound(2);
        c.Engage(0);
        Assert.True(c.Peek(0.1, false, 3, 1.5));
        Assert.False(c.Peek(0.2, true, 3, 1.5));
        Assert.False(c.Peek(0.3, false, 3, 1.5));                              // the hide phase runs its time
        c.Disengage();
        Assert.Equal(BotBound.State.Idle, c.Now);
    }

    [Fact]
    public void A_bound_starts_after_the_dwell_on_the_movers_turn_a_solo_move_a_displacement_a_deadlock_or_lost_patience()
    {
        var b = new BotBound(3);
        b.Engage(0);
        Assert.False(b.WantsBound(1.9, F(), out _));                           // the dwell first
        Assert.True(b.WantsBound(2.0, F(), out string why)); Assert.Equal("turn", why);
        Assert.False(b.WantsBound(2.0, F(buddySet: false), out _));            // the buddy is not set yet
        Assert.False(b.WantsBound(2.0, F(role: Role.Cover, mover: false), out _));   // the cover partner stays
        Assert.True(b.WantsBound(2.0, F(role: Role.Cover, mover: false, displace: true), out why)); Assert.Equal("displace", why);
        Assert.True(b.WantsBound(2.0, F(role: Role.Solo, mover: true, buddySet: false, soloMover: true), out why)); Assert.Equal("solo", why);
        Assert.False(b.WantsBound(2.0, F(role: Role.Solo, mover: false, buddySet: false), out _));   // a solo cover job overwatches
        Assert.True(b.WantsBound(2.0, F(role: Role.Solo, mover: false, buddySet: false, displace: true), out why)); Assert.Equal("displace", why);
        // Deadlock: both set for the patience; the bot later in the order goes (both think they cover).
        Assert.False(b.WantsBound(2.0, F(role: Role.Cover, mover: false, bothSet: 5.9), out _));
        Assert.True(b.WantsBound(2.0, F(role: Role.Cover, mover: false, bothSet: 6.0), out why)); Assert.Equal("deadlock", why);
        Assert.False(b.WantsBound(2.0, F(role: Role.Cover, mover: false, bothSet: 9.0, later: false), out _));
        // Patience: the designated mover whose buddy never stood still goes after the dwell plus the patience.
        Assert.False(b.WantsBound(7.9, F(buddySet: false), out _));
        Assert.True(b.WantsBound(8.0, F(buddySet: false), out why)); Assert.Equal("patience", why);
        // The heavy bolters' rule: never with a target in sight (or heard approaching, the M2 hook).
        Assert.False(b.WantsBound(3.0, F(role: Role.Cover, mover: false, displace: true, hold: true, sight: true), out _));
        Assert.False(b.WantsBound(3.0, F(role: Role.Cover, mover: false, displace: true, hold: true, heard: true), out _));
        Assert.True(b.WantsBound(3.0, F(role: Role.Cover, mover: false, displace: true, hold: true), out _));
        Assert.True(b.WantsBound(3.0, F(role: Role.Cover, mover: false, displace: true, sight: true), out _));   // other loadouts may displace while firing
    }

    [Fact]
    public void A_bound_ends_on_arrival_timeout_a_seen_cell_or_yielding_and_counts_its_reasons()
    {
        var b = new BotBound(4);
        b.Engage(0);
        b.StartBound(2, "turn");
        Assert.Equal(BotBound.State.Bound, b.Now);
        Assert.False(b.WantsBound(3, F(), out _));                              // not from a bound
        Assert.Null(b.StepBound(3, false, false, false));
        Assert.Equal("arrived", b.StepBound(4, true, false, false));
        Assert.Equal(BotBound.State.Overwatch, b.Now);
        Assert.True(b.Firing);                                                   // a new overwatch starts in the fire phase
        b.StartBound(10, "deadlock");
        Assert.Null(b.StepBound(10 + BotBound.BoundTimeout, false, false, false));
        Assert.Equal("timeout", b.StepBound(10 + BotBound.BoundTimeout + 0.1, false, false, false));
        b.StartBound(20, "displace");
        Assert.Equal("seen", b.StepBound(21, false, true, false));
        b.StartBound(30, "patience");
        Assert.Equal("yield", b.StepBound(31, false, false, true));
        Assert.Equal((4, 1, 1, 1, 1), (b.Bounds, b.Arrivals, b.Timeouts, b.Seen, b.Yields));
        Assert.Equal((1, 1, 1), (b.Deadlocks, b.Displacements, b.Patiences));
    }

    /// <summary>M1 fix pass: a bound whose walk got stuck ends at once ("stuck", before the timeout and the seen check), back in Overwatch; arrival still wins.</summary>
    [Fact]
    public void A_stuck_bound_ends_at_once_and_is_counted()
    {
        var b = new BotBound(5);
        b.Engage(0);
        b.StartBound(2, "turn");
        Assert.Equal("stuck", b.StepBound(3, false, true, true, stuck: true));
        Assert.Equal(BotBound.State.Overwatch, b.Now);
        Assert.Null(b.StepBound(4, false, false, false, stuck: true));            // only from a bound
        b.StartBound(10, "turn");
        Assert.Equal("arrived", b.StepBound(11, true, false, false, stuck: true));
        Assert.Equal((2, 1, 1, 0, 0), (b.Bounds, b.Stucks, b.Arrivals, b.Seen, b.Yields));
    }

    /// <summary>
    /// Two partners on a line toward the enemy, driven only by the rules and what each observes of the other (set after 0.5 s still): a bound walks 12 m at 5 m/s. Both are
    /// moving at once only in the observation's lag, well under the plan's 15 % gate; an equal pair leapfrogs and an unequal pair keeps its mover.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_simulated_pair_almost_never_has_both_partners_moving(bool equal)
    {
        var bots = new[] { new BotBound(11), new BotBound(12) };
        var pos = new double[] { 0, 1 };              // metres along the line toward the enemy at 5 km (beyond the whole walk) (1 m apart: inside the rear margin, never at its edge)
        var target = new double?[] { null, null };
        var stillSince = new double[] { 0, 0 };
        var movesBy = new int[2];
        double both = 0, total = 0, dt = 0.05;
        var members = new BotFireteam.Member[2];
        for (double t = 0; t < 300; t += dt)
        {
            for (int i = 0; i < 2; i++)
            {
                members[i] = new BotFireteam.Member(i + 1, new System.Numerics.Vector3(0, (float)pos[i], 0), equal ? 1 : i == 0 ? 0 : 2, 0.5f);
                bots[i].Engage(t);
            }
            for (int i = 0; i < 2; i++)
            {
                int j = 1 - i;
                bool mover = BotFireteam.DesignatedMover(members[i], members[j], new System.Numerics.Vector3(0, 5000, 0));
                bool buddySet = target[j] is null && t - stillSince[j] >= BotFireteam.SetTime;
                bool meSet = target[i] is null && t - stillSince[i] >= BotFireteam.SetTime;
                if (bots[i].Now == BotBound.State.Overwatch)
                {
                    bots[i].Peek(t, false, 2, 1);
                    var f = F(role: mover ? Role.Mover : Role.Cover, mover: mover, buddySet: buddySet, bothSet: 0, later: i == 1, dwell: 2);
                    if (bots[i].WantsBound(t, f, out string why)) { bots[i].StartBound(t, why); target[i] = pos[i] + 12; movesBy[i]++; }
                }
                else if (target[i] is { } goal)
                {
                    pos[i] = Math.Min(goal, pos[i] + 5 * dt);
                    if (bots[i].StepBound(t, pos[i] >= goal, false, false) is not null) { target[i] = null; stillSince[i] = t; }
                }
            }
            total += dt;
            if (target[0] is not null && target[1] is not null) both += dt;
        }
        Assert.True(both / total < 0.15, $"both moving {both / total:P1}");
        Assert.True(movesBy[0] + movesBy[1] > 20, $"bounds {movesBy[0]} + {movesBy[1]}");
        if (equal) Assert.True(Math.Abs(movesBy[0] - movesBy[1]) <= 1, $"leapfrog: {movesBy[0]} / {movesBy[1]}");
        else Assert.Equal(0, movesBy[0]);                                       // the heavy (tier 0) stays the cover partner (no displacement in this run)
    }
}
