using SmSim;
using static SmNet.Tests.Extras.FirstShot.FirstShotKit;

namespace SmNet.Tests.Extras.FirstShot;

/// <summary>
/// First shot: the faithful game and Musou Mode alone are untouched (config hash and behaviour), the extended and Warfront profiles carry the flag, and the restore switch
/// <c>--old-first-shot</c> plays tick for tick as the same config without the flag.
/// </summary>
public class FirstShotIsolationTests
{
    [Fact]
    public void The_faithful_and_musou_hashes_do_not_move()
    {
        // The pinned values (ConfigHashPins: None 0xE670FEA6CD4A06F3, Musou 0x4F982DFE8D7DFB35 for the default config) are unchanged; the restore switch alone moves nothing there.
        var d = new SimConfig();
        Assert.Equal(0x08270266E990517BUL, d.Hash());   // barrel-shots-1213 recapture (was 0x204E87BE4E1A3A1E); barrel-shots-1213 measured-table recapture (was 0x0804930E0864262E)
        Assert.Equal(0x4F982DFE8D7DFB35UL, (d with { Extras = ContentExtras.Musou }).Hash());
        Assert.Equal(d.Hash(), (d with { OldFirstShot = true }).Hash());
        Assert.Equal((d with { Extras = ContentExtras.Musou }).Hash(), (d with { Extras = ContentExtras.Musou, OldFirstShot = true }).Hash());
        Assert.Equal(Faithful.Hash(), (Faithful with { OldFirstShot = true }).Hash());
        Assert.False(Faithful.InstantFirstShot);
        Assert.False((d with { Extras = ContentExtras.Musou }).InstantFirstShot);
    }

    [Fact]
    public void The_extended_and_warfront_hashes_move_once()
    {
        var d = new SimConfig();
        Assert.Equal(0x7F662F7254C77AA1UL, (d with { Extras = ContentExtras.All }).Hash());   // melee-1221 M1: the MeleeOverhaul flag (was 0x9162B9EEB4423AA4);  fog-glow-1218 T6: the 5.85 m smoke cloud (equipment v6), previously 0x77897472C278D9B9. Smoke v2, 9 m cloud (equipment v5), previously 0xA4CE6C4F47AB77E3. stims-1213 T5: the overshield (added-equipment block v4) (was 0xDA759FD51AFDB2A5UL); stims-1213 T4: the stealth field's rules (block v3; T3's value before); stims-1213 T3: the smoke grenade's sight rules in the added equipment's hash block (v2; was 0xEE4282E206EB2C8EUL); stims-1213 T2: the added equipment's hash block (0x009B1D5C9042C41EUL before); plasma-vent-1206: the vent-anywhere-1206 line (0x83CD3088C14AC06CUL before); move fire (FirstShot.Version 2, 2026-12-01) on top of death screen M3b, recaptured on test/merge-batch-1203 (0xE04C2E8BCC56FC47 with M3b alone, 0x29E657BE51405239 with move fire alone); 0x141DC5B87E297792 before the flag; barrel-shots-1213 recapture (was 0x1EAED81BA03ADF43); barrel-shots-1213 measured-table recapture (was 0xD8406585E8797285)
        Assert.NotEqual((d with { Extras = ContentExtras.All & ~ContentExtras.FirstShot }).Hash(), (d with { Extras = ContentExtras.All }).Hash());
        Assert.NotEqual((d with { Extras = ContentProfiles.WarfrontProfile & ~ContentExtras.FirstShot }).Hash(), (d with { Extras = ContentProfiles.WarfrontProfile }).Hash());
        Assert.True((d with { Extras = ContentExtras.All }).InstantFirstShot);
        Assert.True((d with { Extras = ContentProfiles.WarfrontProfile }).InstantFirstShot);
    }

    [Fact]
    public void The_switch_is_hashed_only_under_the_flag()
    {
        Assert.NotEqual(Restored.Hash(), Flag.Hash());
        Assert.False(Restored.InstantFirstShot);
        Assert.Equal(Faithful.Hash(), (Faithful with { OldFirstShot = true }).Hash());
        var musou = Faithful with { Extras = ContentExtras.Musou };
        Assert.Equal(musou.Hash(), (musou with { OldFirstShot = true }).Hash());
    }

    [Theory]
    [InlineData(AssaultBolt)]
    [InlineData(AssaultPlasma)]
    [InlineData(Tactical)]
    [InlineData(TacticalBurst)]
    [InlineData(Devastator)]
    [InlineData(ReadyDevastator)]
    [InlineData(PlainPistol)]
    public void The_restore_switch_plays_tick_for_tick_as_faithful(int cls)
    {
        // Random scripts of taps, holds, sprints, swings, hops, throws and reloads: the restored config's states equal the faithful ones, state for state.
        var rng = new Random(500 + cls);
        InputButtons[] keys = [InputButtons.Fire, InputButtons.Sprint, InputButtons.Melee, InputButtons.MeleeHeavy, InputButtons.Jump, InputButtons.Grenade, InputButtons.Reload, InputButtons.Switch, InputButtons.Aim];
        for (int run = 0; run < 30; run++)
        {
            var a = Fresh(Restored, cls);
            var b = Fresh(Faithful, cls);
            var held = InputButtons.None;
            for (int k = 0; k < 200; k++)
            {
                if (rng.Next(5) == 0) held ^= keys[rng.Next(keys.Length)];
                var input = new PlayerInput((uint)k, 0f, rng.Next(4) == 0 ? 0f : 1f, 0.01f * k, held);
                a = Combat.StepPlayer(a, input, Restored, out var ea);
                b = Combat.StepPlayer(b, input, Faithful, out var eb);
                Assert.Equal(b, a);
                Assert.Equal(eb, ea);
            }
        }
    }

    [Fact]
    public void Musou_alone_never_has_the_flag()
    {
        Assert.True(ContentProfiles.TryParse("musou", out var musou, out _));
        Assert.False(musou.HasFlag(ContentExtras.FirstShot));
        Assert.False(ContentProfiles.TryParse("musou,tap", out _, out _));
        Assert.True(ContentProfiles.TryParse("faithful", out var faithful, out _));
        Assert.Equal(ContentExtras.None, faithful);
    }

    [Fact]
    public void Warfront_and_extended_have_it()
    {
        Assert.True(ContentProfiles.TryParse("extended", out var extended, out _));
        Assert.True(extended.HasFlag(ContentExtras.FirstShot));
        Assert.True(ContentProfiles.TryParse("warfront", out var warfront, out _));
        Assert.True(warfront.HasFlag(ContentExtras.FirstShot));
        Assert.True(ContentProfiles.TryParse("tap", out var alone, out _));
        Assert.Equal(ContentExtras.FirstShot, alone);
        Assert.Equal("tap", ContentProfiles.Name(ContentExtras.FirstShot));
    }
}
