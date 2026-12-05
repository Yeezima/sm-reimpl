using SmSim;
using Xunit.Abstractions;
using static SmNet.Tests.Extras.FirstShot.FirstShotKit;

namespace SmNet.Tests.Extras.FirstShot;

/// <summary>
/// First shot: the commitment windows of the data are untouched. For each window the first legal tick is found by sweeping fresh taps under the faithful rules (the first tap tick that ever produces a
/// shot); under the flag every tap before it fires nothing at all (no early shot, nothing buffered) and the tap on it fires on that same tick.
/// </summary>
public class FirstShotWindowsTests(ITestOutputHelper output)
{
    const InputButtons F = InputButtons.Fire, N = InputButtons.None;

    /// <summary>The window's action on tick 0 (and what it holds after), the class, and the stick.</summary>
    public static TheoryData<string> Windows() =>
    [
        "light strike (rifle)", "chained light (rifle)", "light strike (bolt pistol)", "heavy stun strike (rifle)", "stomp (devastator)", "roll (tactical)", "heavy evade (devastator)",
        "throw (tactical)", "dash hop with the stick (assault)", "dash hop without the stick (assault)",
    ];

    static (int Cls, Func<int, InputButtons> Action, float My) Scenario(string name) => name switch
    {
        "light strike (rifle)" => (PlainRifle, k => k == 0 ? InputButtons.Melee : N, 0f),
        "chained light (rifle)" => (PlainRifle, k => k is 0 or 6 ? InputButtons.Melee : N, 0f),
        "light strike (bolt pistol)" => (PlainPistol, k => k == 0 ? InputButtons.Melee : N, 0f),
        "heavy stun strike (rifle)" => (PlainRifle, k => k == 0 ? InputButtons.MeleeHeavy : N, 0f),
        "stomp (devastator)" => (Devastator, k => k == 0 ? InputButtons.MeleeHeavy : N, 0f),
        "roll (tactical)" => (Tactical, k => k == 0 ? InputButtons.Jump : N, 1f),
        "heavy evade (devastator)" => (Devastator, k => k == 0 ? InputButtons.Jump : N, 1f),
        "throw (tactical)" => (Tactical, k => k == 0 ? InputButtons.Grenade : N, 0f),
        "dash hop with the stick (assault)" => (AssaultBolt, k => k == 0 ? InputButtons.Jump : N, 1f),
        "dash hop without the stick (assault)" => (AssaultBolt, k => k == 0 ? InputButtons.Jump : N, 0f),
        _ => throw new ArgumentException(name),
    };

    /// <summary>The shot ticks of a tap (pressed on <paramref name="tap"/>, released on the next) after the window's action.</summary>
    static List<int> Tap(SimConfig c, string name, int tap, int ticks = 110)
    {
        var (cls, action, my) = Scenario(name);
        var s = Fresh(c, cls);
        var shots = new List<int>();
        for (int k = 0; k < ticks; k++)
            if (Step(ref s, c, action(k) | (k == tap ? F : N), 0f, my).Fired) shots.Add(k);
        return shots;
    }

    [Theory]
    [MemberData(nameof(Windows))]
    public void A_locked_tap_fires_nothing_and_the_first_legal_tap_fires_on_its_tick(string window)
    {
        int first = -1;
        for (int t = 1; t < 90 && first < 0; t++) if (Tap(Faithful, window, t).Count > 0) first = t;
        Assert.True(first > 0, $"{window}: no legal tick found");
        // Move fire (item 1b): a pistol fires during the dash and its landing, so the dash windows are item 1's (--old-move-fire); the rifle and heavy windows hold under move fire too.
        // Batch 4 (2026-12-05, Classic): fire no longer ends the heavy hop at RangedAt under move fire (no shot at all in it: MoveFireNoEvadeShotTests), so its window is the 12-01 rules' (--old-move-fire-evades).
        var flag = window.Contains("assault") ? Item1 : window.Contains("heavy evade") ? Flag with { OldMoveFireEvades = true } : Flag;
        for (int t = 1; t < first; t++) Assert.Empty(Tap(flag, window, t));
        Assert.Equal(first, Assert.Single(Tap(flag, window, first)));
        var faithful = Tap(Faithful, window, first);
        output.WriteLine($"{window}: first legal tick {first} ({first * Dt:F3} s); faithful shot at {faithful[0]}, flag at {first}");
    }

    [Fact]
    public void Steady_jump_pack_flight_never_loses_a_tap()
    {
        // A full jump (Space held 13 ticks): take-off, ascent, hang, fall and landing; a tap on any tick fires on that tick.
        for (int t = 0; t < 45; t++)
        {
            var s = Fresh(Flag, AssaultBolt);
            var shots = new List<int>();
            for (int k = 0; k < 60; k++)
                if (Step(ref s, Flag, (k < 13 ? InputButtons.Jump : N) | (k == t ? F : N)).Fired) shots.Add(k);
            Assert.Equal([t], shots);
        }
    }
}
