using System.Globalization;
using SmSim;
using Xunit.Abstractions;
using static SmNet.Tests.Extras.FirstShot.MoveFireKit;

namespace SmNet.Tests.Extras.FirstShot;

/// <summary>
/// Move fire (item 1b): the faithful game and Musou Mode alone replay exactly as before (their config hashes and a digest of every state and event over random scripts through rolls, hops,
/// dashes, charges, tackles, sprints, swings, throws and reloads), <c>--old-move-fire</c> replays exactly as item 1 did on main f6baceca (the same digest, captured there with the same scripts
/// on the flag), and the extended and Warfront hashes move once.
/// </summary>
public class MoveFireIsolationTests(ITestOutputHelper output)
{
    // Captured on main f6baceca (first shot merged, before move fire) with these scripts on this kit: MoveFireKit.Faithful, the same with Musou alone, and the flag (item 1's rules there).
    const ulong FaithfulDigest = 0x41E2D6B1802AD3A6UL, MusouDigest = 0x508859C647BC9DACUL, Item1Digest = 0xA68E6F06B431540AUL;

    /// <summary>FNV-1a over every state and event (their invariant text: every field, floats round-trip exact) of random scripts for every kit class with each weapon slot.</summary>
    internal static ulong Digest(SimConfig c)
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            ulong h = 14695981039346656037UL;
            void Mix(string text) { foreach (char ch in text) { h ^= ch; h *= 1099511628211UL; } }
            InputButtons[] keys = [InputButtons.Fire, InputButtons.Fire, InputButtons.Sprint, InputButtons.Melee, InputButtons.MeleeHeavy, InputButtons.Jump, InputButtons.Jump, InputButtons.Grenade,
                InputButtons.Reload, InputButtons.Switch, InputButtons.Aim];
            foreach (int cls in AllClasses)
                foreach (var slot in new[] { WeaponSlot.Pistol, WeaponSlot.Ranged })
                {
                    if (slot == WeaponSlot.Ranged && c.Classes[cls].Primary < 0) continue;
                    var rng = new Random(7000 + cls * 10 + (int)slot);
                    for (int run = 0; run < 6; run++)
                    {
                        var s = Fresh(c, cls, slot);
                        var held = InputButtons.None;
                        float mx = 0f, my = 0f;
                        for (int k = 0; k < 240; k++)
                        {
                            if (rng.Next(4) == 0) held ^= keys[rng.Next(keys.Length)];
                            if (rng.Next(6) == 0) (mx, my) = rng.Next(5) switch { 0 => (0f, 0f), 1 => (1f, 0f), 2 => (-1f, 0f), 3 => (0f, -1f), _ => (0f, 1f) };
                            var input = new PlayerInput((uint)k, mx, my, 0.013f * k, held, -0.05f);
                            s = Combat.StepPlayer(s, input, c, out var e);
                            Mix(s.ToString().Replace(", SprintRampTicks = 0 }", " }")); Mix(e.ToString());   // sprint-ramp-1213: the new field (always 0 here: the kit has no ramp) left out, so the pinned digests stand
                        }
                    }
                }
            return h;
        }
        finally { CultureInfo.CurrentCulture = culture; }
    }

    [Fact]
    public void The_faithful_and_musou_replays_are_unchanged()
    {
        ulong faithful = Digest(Faithful), musou = Digest(Faithful with { Extras = ContentExtras.Musou });
        output.WriteLine($"faithful 0x{faithful:X16}UL, musou 0x{musou:X16}UL");
        Assert.Equal(FaithfulDigest, faithful);
        Assert.Equal(MusouDigest, musou);
        Assert.False(Faithful.MoveFire);
        Assert.False((Faithful with { Extras = ContentExtras.Musou }).MoveFire);
    }

    [Fact]
    public void The_restore_switch_replays_item_1_tick_for_tick()
    {
        ulong item1 = Digest(Item1), on = Digest(On);
        output.WriteLine($"old move fire 0x{item1:X16}UL, move fire 0x{on:X16}UL");
        Assert.Equal(Item1Digest, item1);
        Assert.NotEqual(item1, on);   // move fire changes these scripts
        Assert.False(Item1.MoveFire);
        Assert.True(Item1.InstantFirstShot);
        // --old-first-shot turns move fire off too.
        Assert.False((On with { OldFirstShot = true }).MoveFire);
    }

    [Fact]
    public void The_switch_is_hashed_only_under_the_flag_and_the_faithful_and_musou_hashes_do_not_move()
    {
        var d = new SimConfig();
        Assert.Equal(0xCB9C7DB64109E9ACUL, d.Hash());   // death screen M3b's spawn-list timers (test/merge-batch-1203; 0x6F2F6B2B1A7A41F0 before); barrel-shots-1213 recapture (was 0x204E87BE4E1A3A1E); barrel-shots-1213 measured-table recapture (was 0x0804930E0864262E)
        Assert.Equal(0x4F982DFE8D7DFB35UL, (d with { Extras = ContentExtras.Musou }).Hash());
        Assert.Equal(d.Hash(), (d with { OldMoveFire = true }).Hash());
        Assert.Equal((d with { Extras = ContentExtras.Musou }).Hash(), (d with { Extras = ContentExtras.Musou, OldMoveFire = true }).Hash());
        Assert.Equal(Faithful.Hash(), (Faithful with { OldMoveFire = true }).Hash());
        Assert.NotEqual(On.Hash(), Item1.Hash());
        Assert.NotEqual((d with { Extras = ContentExtras.All }).Hash(), (d with { Extras = ContentExtras.All, OldMoveFire = true }).Hash());
        Assert.True((d with { Extras = ContentExtras.All }).MoveFire);
        Assert.True((d with { Extras = ContentProfiles.WarfrontProfile }).MoveFire);
        Assert.Equal(2, SmSim.FirstShot.Version);
        // Review M7 / MIN-4: --old-first-shot turns move fire off, so --old-move-fire beside it changes nothing and is not hashed (Extended and Warfront).
        foreach (var extras in new[] { ContentExtras.All, ContentProfiles.WarfrontProfile })
        {
            var oldFirst = d with { Extras = extras, OldFirstShot = true };
            Assert.Equal(oldFirst.Hash(), (oldFirst with { OldMoveFire = true }).Hash());
            Assert.NotEqual((d with { Extras = extras }).Hash(), oldFirst.Hash());
        }
    }
}
