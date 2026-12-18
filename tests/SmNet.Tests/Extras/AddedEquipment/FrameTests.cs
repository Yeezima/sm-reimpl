using System.Numerics;
using SmBots;
using SmContent;
using SmContent.Extras.AddedEquipment;
using SmNet.Extras.AddedEquipment;
using SmSim;
using SmSim.Extras.AddedEquipment;
using Xunit.Abstractions;

namespace SmNet.Tests.Extras.AddedEquipment;

/// <summary>
/// stims-1213 T2: the added equipment's shared frame (smoke grenade, stealth field, overshield in Classic Extended; docs/added-content.md section 21). The gate, the synthetic items and where
/// they are offered, the self-use throw (spent, cooled down, nothing launched, the stim's cancel row), the config hash block, the tag-54 wire and the reserved names. Synthetic configs (items
/// shaped like the install's: <see cref="StimTests.Config"/>, <see cref="GrenadeTests.Frag"/>), plus an install fact (read-only; skipped without it, never in CI).
/// </summary>
public class FrameTests(ITestOutputHelper output)
{
    static readonly ThrownSpec Frag = GrenadeTests.Frag with
    {
        Name = AddedEquipmentItems.FragFile,
        Variants = [new(["mp_perk_equipment_double"], GrenadeTests.Frag with { Name = AddedEquipmentItems.FragFile, Count = 4, InitialCount = 2 }),
                    new(["mp_perk_equipment_effectiveness"], GrenadeTests.Frag with { Name = AddedEquipmentItems.FragFile, Projectile = GrenadeTests.Frag.Projectile with { Blueprint = "ebps\\test\\frag_big" } })],
    };

    /// <summary>The stim config with the Space Marine frag at index 1, an Ork-like class (no side) and a drop that refills the frag by 1.</summary>
    static SimConfig Data => StimTests.Config with
    {
        Thrown = [StimTests.Config.Thrown[0], Frag],
        Classes = [.. StimTests.Config.Classes, new ClassLoadout("ork", 0, -1, StimTests.Config.Classes[0].Melee) { PrimaryChoices = [0], EquipmentChoices = [1], Side = Team.None }],
        Pickups = new PickupSpec([new PickupType("test_drop_grenades", PickupKind.Grenades, 1, 4f, 25f, [0], [0, 1])]),
    };

    static SimConfig Extended => AddedEquipmentItems.Append(Data, null) with { Extras = ContentExtras.All };

    [Fact]
    public void Only_the_Classic_Extended_profile_plays_the_added_equipment()
    {
        Assert.True(AddedEquipmentRules.On(ContentExtras.All));
        Assert.True(AddedEquipmentRules.On(ContentExtras.All & ~ContentExtras.Weather));   // the weather bit either way
        Assert.False(AddedEquipmentRules.On(ContentExtras.None));
        Assert.False(AddedEquipmentRules.On(ContentExtras.Orks));
        Assert.False(AddedEquipmentRules.On(ContentExtras.All & ~ContentExtras.FirstShot));   // a hand-made list
        Assert.False(AddedEquipmentRules.On(ContentExtras.Musou));
        Assert.False(AddedEquipmentRules.On(ContentProfiles.WarfrontProfile));   // phase 1: Warfront later
        Assert.False(AddedEquipmentRules.On(ContentExtras.All | ContentExtras.Musou));
    }

    [Fact]
    public void The_three_items_follow_the_stims_in_every_marine_and_chaos_list_and_the_ork_keeps_his()
    {
        var c = Extended;
        Assert.Equal([StimTests.Config.Thrown[0].Name, AddedEquipmentItems.FragFile, .. AddedEquipmentRules.Names], c.Thrown.Select(t => t.Name));
        Assert.Equal([0, 1, 2, 3, 4], c.Classes[0].EquipmentChoices);
        Assert.Equal([0, 1, 2, 3, 4], c.Classes[1].EquipmentChoices);
        Assert.Equal([1], c.Classes[2].EquipmentChoices);   // no side: unchanged
        Assert.Same(Data.Thrown[0], c.Thrown[0]);
        Assert.Equal(Data.Thrown[1], c.Thrown[1]);
        Assert.Equal(c.Thrown.Count, AddedEquipmentItems.Append(c, null).Thrown.Count);   // appended once
        Assert.Equal(2, AddedEquipmentRules.IndexOf(c, AddedEquipmentRules.SmokeName));
        Assert.True(AddedEquipmentRules.IsSmoke(c.Thrown[2]) && AddedEquipmentRules.IsStealth(c.Thrown[3]) && AddedEquipmentRules.IsOvershield(c.Thrown[4]));
        // Drops: the smoke grenade as the frag (1), the self-use items nothing.
        var drop = c.Pickups!.Types[0];
        Assert.Equal((1, 1, 0, 0), (drop.ThrownAmount(1), drop.ThrownAmount(2), drop.ThrownAmount(3), drop.ThrownAmount(4)));
    }

    [Fact]
    public void The_smoke_grenade_is_the_frags_flight_with_no_blast_and_keeps_favor_of_the_armory_only()
    {
        var smoke = Extended.Thrown[2];
        Assert.Equal((Frag.Count, Frag.InitialCount, Frag.Cooldown, Frag.MaxRange), (smoke.Count, smoke.InitialCount, smoke.Cooldown, smoke.MaxRange));
        Assert.Equal(Frag.Projectile with { Splash = null, ExtraSplashes = [], DetonateDamage = null }, smoke.Projectile);
        Assert.Empty(smoke.Projectile.AllSplashes);
        Assert.Null(smoke.Projectile.DetonateDamage);
        Assert.Equal(Frag.Projectile.Blueprint, smoke.Projectile.Blueprint);   // the frag's model and flight
        Assert.False(smoke.LaunchesNothing);
        Assert.False(smoke.IsBlindGrenade);
        Assert.Equal((4, 2), (smoke.With(new PerkUpgrades("mp_perk_equipment_double", null)).Count, smoke.With(new PerkUpgrades("mp_perk_equipment_double", null)).InitialCount));
        Assert.Equal(Frag.Projectile.Blueprint, smoke.With(new PerkUpgrades("mp_perk_equipment_effectiveness", null)).Projectile.Blueprint);   // no blueprint swap
        Assert.Null(smoke.UpgradedProjectile);
    }

    [Fact]
    public void The_self_use_items_borrow_the_stims_use_and_launch_nothing()
    {
        var stim = StimTests.Config.Thrown[0].Stim!;
        foreach (var (item, cooldown) in new[] { (Extended.Thrown[3], AddedEquipmentRules.StealthCooldown), (Extended.Thrown[4], AddedEquipmentRules.OvershieldCooldown) })
        {
            Assert.Equal(new SelfUseSpec(stim.UseRelease, stim.UseDuration, stim.Animation), item.SelfUse);
            Assert.Null(item.Stim);
            Assert.True(item.LaunchesNothing);
            Assert.Equal((1, 1, 1, cooldown), (item.Count, item.InitialCount, item.SpawnCount, item.Cooldown));
            Assert.Equal((stim.UseRelease, stim.UseDuration), (item.ReleaseAt(Extended), item.DurationOf(Extended)));
            Assert.Empty(item.Variants);
        }
        // Without a stim in the config: the fallback times.
        var noStim = AddedEquipmentItems.Append(Data with { Thrown = [Frag] }, null);
        Assert.Equal(new SelfUseSpec(AddedEquipmentRules.FallbackRelease, AddedEquipmentRules.FallbackDuration, ""), noStim.Thrown[2].SelfUse);
        // Without the frag: no smoke grenade, the two others.
        var notes = new List<string>();
        var noFrag = AddedEquipmentItems.Append(Data with { Thrown = [StimTests.Config.Thrown[0]], Pickups = null }, notes);
        Assert.Equal([StimTests.Config.Thrown[0].Name, AddedEquipmentRules.StealthName, AddedEquipmentRules.OvershieldName], noFrag.Thrown.Select(t => t.Name));
        Assert.Contains(notes, n => n.Contains("no smoke grenade"));
    }

    static World Arena(SimConfig c, int equipment)
    {
        var w = new World(c, null, [new SpawnPoint(Vector3.Zero, 0f), new SpawnPoint(new Vector3(0f, 50f, 0f), 0f)]);
        w.Spawn(1, 0, equipmentChoice: equipment);
        w.Spawn(2, 1, equipmentChoice: 0);
        return w;
    }

    static void Press(World w, int ticks)
    {
        for (int k = 0; k < ticks; k++)
        {
            int tick = k;
            uint view = w.Tick;
            w.Step(id => new PlayerInput(0, 0f, 0f, id == 2 ? MathF.PI : 0f, id == 1 && tick == 0 ? InputButtons.Grenade : InputButtons.None) with { ViewTick = view });
        }
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void A_self_use_item_is_spent_and_cools_down_at_its_release_and_launches_nothing(int equipment)
    {
        var c = Extended;
        var item = c.Thrown[equipment];
        var w = Arena(c, equipment);
        Assert.Equal((equipment, 1), (Loadouts.EquipmentIndex(c, w.Players[1]), w.Players[1].Grenades));
        Press(w, 1);
        Assert.True(w.Players[1].Throwing);
        Assert.Equal(CancelRow.Stim, CancelGate.ActiveRow(c, w.Players[1], default));   // the stim's clip, the stim's cancel row
        Press(w, 12);   // past the 0.3 s release
        Assert.Equal(0, w.Players[1].Grenades);
        Assert.InRange(w.Players[1].GrenadeCooldown, item.Cooldown - 0.4f, item.Cooldown);
        Assert.Empty(w.Projectiles);   // nothing launched
        Assert.Equal(0f, w.Players[1].StimLeft);   // no stim
        Press(w, 30);
        Assert.False(w.Players[1].Throwing);
    }

    [Fact]
    public void The_smoke_grenade_is_thrown_as_a_projectile()
    {
        var w = Arena(Extended, 2);
        Press(w, 20);
        Assert.Single(w.Projectiles);
        Assert.Equal(0, w.Players[1].Grenades);   // starts with the frag's 1
    }

    [Fact]
    public void The_config_hash_carries_the_items_and_the_block_only_under_the_gate()
    {
        var c = Extended;
        Assert.NotEqual((Data with { Extras = ContentExtras.All }).Hash(), c.Hash());   // the Extended hash moves
        Assert.NotEqual((c with { Extras = ContentExtras.All & ~ContentExtras.FirstShot }).Hash(), c.Hash());
        // A self-use item hashes its times; one without hashes as before (the clip name is not hashed).
        var stealth = c.Thrown[3];
        Assert.NotEqual(Hash(c, stealth), Hash(c, stealth with { SelfUse = stealth.SelfUse! with { Release = 0.5f } }));
        Assert.Equal(Hash(c, stealth), Hash(c, stealth with { SelfUse = stealth.SelfUse! with { Animation = "other" } }));
        Assert.NotEqual(Hash(c, stealth), Hash(c, stealth with { SelfUse = null }));
        static ulong Hash(SimConfig c, ThrownSpec item) => (c with { Thrown = [.. c.Thrown.Take(3), item, c.Thrown[4]] }).Hash();
    }

    [Fact]
    public void Faithful_musou_and_warfront_loads_are_unchanged_on_the_install()
    {
        string? dir = GameInstall.TryLocate()?.Dir;
        if (dir is null) { output.WriteLine("no install; skipped"); return; }
        foreach (var profile in new[] { ContentExtras.None, ContentExtras.Musou, ContentProfiles.WarfrontProfile })
        {
            var c = GameplayTuning.LoadForMatch(dir, profile).Config;
            Assert.DoesNotContain(c.Thrown, t => AddedEquipmentRules.IsAdded(t.Name) || t.SelfUse is not null);
        }
        var extended = GameplayTuning.LoadForMatch(dir, ContentExtras.All).Config;
        int smoke = AddedEquipmentRules.IndexOf(extended, AddedEquipmentRules.SmokeName);
        Assert.True(smoke > 0);
        Assert.Equal([smoke, smoke + 1, smoke + 2], AddedEquipmentRules.Names.Select(n => AddedEquipmentRules.IndexOf(extended, n)));
        foreach (var k in extended.Classes)
        {
            output.WriteLine($"{k.Name} ({k.Side}): {string.Join(", ", k.EquipmentChoices.Select(i => extended.Thrown[i].Name))}");
            if (k.Side is Team.SpaceMarines or Team.Chaos) Assert.Equal([smoke, smoke + 1, smoke + 2], k.EquipmentChoices.TakeLast(3));
            else Assert.DoesNotContain(smoke, k.EquipmentChoices);
        }
        var frag = extended.Thrown.First(t => t.Name == AddedEquipmentItems.FragFile);
        Assert.Equal(frag.Projectile.Speed, extended.Thrown[smoke].Projectile.Speed);
        Assert.Equal(0.3f, extended.Thrown[smoke + 1].ReleaseAt(extended), 3);   // the install stim's use
    }

    [Fact]
    public void The_wire_round_trips_each_kind_and_refuses_bad_payloads()
    {
        StealthEntry[] stealth = [new(3, 900), new(7, 1200)];
        Assert.True(AddedEquipmentWire.TryDecode(AddedEquipmentWire.Encode(stealth), out StealthEntry[] s) && s.SequenceEqual(stealth));
        Assert.True(AddedEquipmentWire.TryDecode(AddedEquipmentWire.Encode(Array.Empty<StealthEntry>()), out s) && s.Length == 0);
        SmokeCloud[] clouds = [new(1, new Vector3(1.5f, -2f, 3.25f), 100, 550), new(2, new Vector3(-40f, 12f, 0f), 120, 570)];
        Assert.True(AddedEquipmentWire.TryDecode(AddedEquipmentWire.Encode(clouds), out SmokeCloud[] c) && c.SequenceEqual(clouds));
        OvershieldShare[] shares = [new(4, 255), new(9, 1)];
        Assert.True(AddedEquipmentWire.TryDecode(AddedEquipmentWire.Encode(shares), out OvershieldShare[] o) && o.SequenceEqual(shares));
        var flash = new StealthFlash(5, new Vector3(10f, 20f, 0.5f), 4242);
        Assert.True(AddedEquipmentWire.TryDecode(AddedEquipmentWire.Encode(flash), out StealthFlash f) && f == flash);
        Assert.Equal([AddedEquipmentWire.StealthKind, AddedEquipmentWire.SmokeKind, AddedEquipmentWire.OvershieldKind, AddedEquipmentWire.FlashKind],
            new[] { AddedEquipmentWire.Encode(stealth), AddedEquipmentWire.Encode(clouds), AddedEquipmentWire.Encode(shares), AddedEquipmentWire.Encode(flash) }.Select(b => AddedEquipmentWire.KindOf(b)));
        Assert.Equal(54, AddedEquipmentWire.Tag);   // 53 is the lascannon laser sight's (claude/laser-sight-1213)
        // Malformed: a wrong kind, a short list, a zero fraction, a cloud that ends before it starts, a non-finite position, a count above the cap.
        Assert.False(AddedEquipmentWire.TryDecode(AddedEquipmentWire.Encode(shares), out s));
        Assert.False(AddedEquipmentWire.TryDecode(AddedEquipmentWire.Encode(stealth)[..^1], out s));
        Assert.False(AddedEquipmentWire.TryDecode(AddedEquipmentWire.Encode([new OvershieldShare(4, 0)]), out o));
        Assert.False(AddedEquipmentWire.TryDecode(AddedEquipmentWire.Encode([new SmokeCloud(1, Vector3.Zero, 500, 100)]), out c));
        Assert.False(AddedEquipmentWire.TryDecode(AddedEquipmentWire.Encode(new StealthFlash(1, new Vector3(float.NaN, 0f, 0f), 1)), out f));
        var tooMany = AddedEquipmentWire.Encode(Array.Empty<StealthEntry>()); tooMany[1] = AddedEquipmentWire.MaxEntries + 1;
        Assert.False(AddedEquipmentWire.TryDecode(tooMany, out s));
        Assert.Throws<ArgumentException>(() => AddedEquipmentWire.Encode(Enumerable.Range(0, AddedEquipmentWire.MaxEntries + 1).Select(i => new StealthEntry((ushort)i, 1)).ToArray()));
        Assert.Equal(0, AddedEquipmentWire.KindOf([]));
        Assert.Equal(0, AddedEquipmentWire.KindOf([9]));
        Assert.Equal((0, 1, 255, 128), (AddedEquipmentWire.Fraction(0f, 100f), AddedEquipmentWire.Fraction(0.01f, 100f), AddedEquipmentWire.Fraction(100f, 100f), AddedEquipmentWire.Fraction(50f, 100f)));
    }

    [Fact]
    public void The_reserved_names_are_the_items_names_in_the_equipment_slot_and_bots_see_through_by_default()
    {
        Assert.Equal(AddedEquipmentRules.Names.Order(), CustomizationCatalog.ReservedAddedItems.Keys.Order());
        Assert.All(CustomizationCatalog.ReservedAddedItems.Values, slot => Assert.Equal("equipment", slot));
        Assert.All(AddedEquipmentRules.Names, n => Assert.Equal(n, LoadoutIndices.Neutral(n)));   // race-neutral as written
        Assert.False(((IBotWorldView)new BotMeleeComboTests.DuelWorld(StimTests.Config)).SightBlocked(Vector3.Zero, Vector3.One));   // the seam's default: nothing blocks
    }
}
