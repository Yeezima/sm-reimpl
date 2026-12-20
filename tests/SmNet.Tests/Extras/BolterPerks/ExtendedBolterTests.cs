using System.Numerics;
using SmContent;
using SmContent.Extras.BolterPerks;
using SmSim;
using Xunit.Abstractions;

namespace SmNet.Tests.Extras.BolterPerks;

/// <summary>
/// The Extended profile's standard bolter (b4, owner 2026-12-05, rounds 2 and 3; <see cref="ExtendedBolter"/>): Bolter Targeter's scatter, Kraken Bolts' penetration and x1.2 vs armour built in; the
/// perks stack (a softened second step, one more player, x1.4 in all but never below the data's Kraken), keep the bolter's rate and damage and stay in every list; Extended only; the restore switch gives the data's config. Synthetic
/// specs and configs (made-up numbers; the install's names only), plus install facts (read-only; skipped without it, never in CI).
/// </summary>
public class ExtendedBolterTests(ITestOutputHelper output)
{
    static ScatterSet Scatter(float initial, float perShot, float decay = 2.4f) => new(initial, initial, perShot, 1.5f, 1.5f, decay, 0.1f);
    static SpreadSpec Sets(float hip, float aimed, float perShot, float aimedPerShot, float decay) =>
        new(new SpreadStances([.. Enumerable.Range(0, 6).Select(k => new SpreadSet("s", Scatter(k < 3 ? hip : aimed, k < 3 ? perShot : aimedPerShot, decay), HandlingSet.None))]), []);

    // The install's values (docs/customizer-and-perks-data.md 2.2): initial 0.25 -> 0.125 (aimed 0.075 -> 0.03), per shot 0.35 -> 0.21 (aimed 0.3 -> 0.17), decay 2.4 -> 2.6.
    static readonly SpreadSpec DataSpread = Sets(0.25f, 0.075f, 0.35f, 0.3f, 2.4f);
    static readonly SpreadSpec TargeterSpread = Sets(0.125f, 0.03f, 0.21f, 0.17f, 2.6f);

    /// <summary>A standard bolter shaped as the install's after the owner's balance: 25.4 a hit, 0.133 s, shield x0.5 / x0.505; the Targeter variant, the Kraken variant (23.2, 0.155 s, x0.8) and its pierce entry.</summary>
    static WeaponSpec Bolter(string name = "sm_mp_ranged_bolter")
    {
        var b = new WeaponSpec(name, WeaponSlot.Ranged, TriggerKind.FullAuto, 25.4f, 0.133f, 30, 120, 2f, 250f, 245f, 250f, 1f, 2f, 1f, 0.5f, 0.505f) { Spread = DataSpread };
        return b with
        {
            PerkPierces = [new UpgradePierce(ExtendedBolter.Kraken, PierceTests.Kraken)],
            Variants =
            [
                new([ExtendedBolter.Targeter], b with { Spread = TargeterSpread }),
                new([ExtendedBolter.Kraken], b with { Damage = 23.2f, ShotCooldown = 0.155f, ShieldHeadMultiplier = 0.8f, ShieldBodyMultiplier = 0.8f }),
            ],
        };
    }

    static PerkUpgrades Up(string? a, string? b = null) => new(a, b);
    static float Round(float v) => MathF.Round(v, 4);

    [Fact]
    public void The_built_in_bolter_has_the_targeters_scatter_krakens_pierce_and_more_shield_damage_at_its_own_rate_and_damage()
    {
        var notes = new List<string>();
        var built = ExtendedBolter.Built(Bolter(), notes);
        Assert.Empty(notes);
        Assert.Same(TargeterSpread, built.Spread);
        Assert.Same(PierceTests.Kraken, built.Pierce);
        Assert.Same(PierceTests.Kraken, Pierces.Of(built, 0, _ => false));   // 2 points, its exit cone through props
        Assert.Equal((25.4f, 0.133f, 30, 2f, 1f), (built.Damage, built.ShotCooldown, built.ClipSize, built.ReloadTime, built.BodyMultiplier));
        Assert.Equal((0.6f, 0.606f), (Round(built.ShieldHeadMultiplier), Round(built.ShieldBodyMultiplier)));
        Assert.Equal(["mp_perk_weap_bolter_accuracy", "mp_perk_weap_bolter_kraken_rounds", "mp_perk_weap_bolter_accuracy+mp_perk_weap_bolter_kraken_rounds"],
            built.Variants.Select(v => string.Join("+", v.Upgrades)));
    }

    [Fact]
    public void Targeter_tightens_the_scatter_by_a_softened_second_step()
    {
        var built = ExtendedBolter.Built(Bolter(), []);
        var t = built.With(Up(ExtendedBolter.Targeter));
        var hip = t.Spread!.Basic.Sets[0]!.Scatter;
        var aim = t.Spread.Basic.Sets[3]!.Scatter;
        // perk x (perk / data)^0.2. hip: 0.125 x 0.5^0.2 = 0.1088; 0.21 x 0.6^0.2 = 0.1896; 2.6 x (2.6/2.4)^0.2 = 2.642. aim: 0.03 x 0.4^0.2 = 0.025; 0.17 x (0.17/0.3)^0.2 = 0.1517.
        // Max 1.5 (unchanged by the perk) stays.
        Assert.Equal(0.2f, ExtendedBolter.StepShare);
        Assert.Equal((0.1088f, 0.1896f, 2.642f, 1.5f), (Round(hip.InitialHorizontal), Round(hip.IncreasePerShot), Round(hip.DecreasePerSecond), hip.MaxHorizontal));
        Assert.Equal((0.025f, 0.1517f), (Round(aim.InitialHorizontal), Round(aim.IncreasePerShot)));
        Assert.Equal((25.4f, 0.133f, 0.6f), (t.Damage, t.ShotCooldown, Round(t.ShieldHeadMultiplier)));   // x1.2 still, no Kraken
        Assert.Same(PierceTests.Kraken, Pierces.Of(t, 0, _ => false));
        // A ratio is clamped before the power: a value cut to a tenth steps as if cut to a quarter (0.1 x 0.25^0.2 = 0.0758).
        var steep = ExtendedBolter.StepAgain(Sets(1f, 1f, 1f, 1f, 1f), Sets(0.1f, 1f, 1f, 1f, 1f))!;
        Assert.Equal(0.0758f, Round(steep.Basic.Sets[0]!.Scatter.InitialHorizontal));
    }

    [Fact]
    public void Kraken_pierces_one_more_player_and_takes_shield_to_forty_percent_more_never_below_the_datas_kraken_without_its_rate_or_damage()
    {
        var built = ExtendedBolter.Built(Bolter(), []);
        var k = built.With(Up(ExtendedBolter.Kraken));
        Assert.Equal((25.4f, 0.133f), (k.Damage, k.ShotCooldown));   // not the data's 23.2 / 0.155 s
        Assert.Equal((0.8f, 0.8f), (Round(k.ShieldHeadMultiplier), Round(k.ShieldBodyMultiplier)));   // x1.4 of 0.5 / 0.505 = 0.7 / 0.707, below the data Kraken's 0.8: the data's
        var weak = ExtendedBolter.Built(Bolter() with { Variants = [.. Bolter().Variants.Select(v => v.Upgrades[0] == ExtendedBolter.Kraken ? v with { Spec = v.Spec with { ShieldHeadMultiplier = 0.6f, ShieldBodyMultiplier = 0.6f } } : v)] }, []);
        Assert.Equal((0.7f, 0.707f), (Round(weak.With(Up(ExtendedBolter.Kraken)).ShieldHeadMultiplier), Round(weak.With(Up(ExtendedBolter.Kraken)).ShieldBodyMultiplier)));   // x1.4 when it is stronger
        Assert.Same(TargeterSpread, k.Spread);
        Assert.Equal(3f, Pierces.Of(k, 0, u => u == ExtendedBolter.Kraken)!.Points);
        Assert.Same(PierceTests.Kraken.Exit, Pierces.Of(k, 0, u => u == ExtendedBolter.Kraken)!.Exit);
        var both = built.With(Up(ExtendedBolter.Targeter, ExtendedBolter.Kraken));
        Assert.Equal((0.8f, 0.1088f), (Round(both.ShieldHeadMultiplier), Round(both.Spread!.Basic.Sets[0]!.Scatter.InitialHorizontal)));
        Assert.Same(both, built.With(Up(ExtendedBolter.Kraken, ExtendedBolter.Targeter)));
    }

    [Fact]
    public void Missing_data_keeps_the_bolters_own_values_with_a_note()
    {
        var notes = new List<string>();
        var built = ExtendedBolter.Built(Bolter() with { Variants = [], PerkPierces = [] }, notes);
        Assert.Same(DataSpread, built.Spread);
        Assert.Null(built.Pierce);
        Assert.Equal(2, notes.Count(n => n.StartsWith(ExtendedBolter.Who)));
    }

    [Fact]
    public void Only_the_standard_bolters_change_and_the_class_lists_stay_the_datas()
    {
        Assert.True(ExtendedBolter.IsStandardBolter("CSM_MP_RANGED_BOLTER_GOLD"));
        Assert.False(ExtendedBolter.IsStandardBolter("sm_mp_pistol_bolter"));
        Assert.False(ExtendedBolter.IsStandardBolter("csm_mp_pistol_bolter_gold"));
        var c = BotLoadoutsTests.Make() with { Extras = ContentExtras.All };
        c = c with { Weapons = [.. c.Weapons.Select(w => w.Name.EndsWith("_mp_ranged_bolter") ? Bolter(w.Name) : w.Name.EndsWith("_mp_pistol_bolter") ? Bolter(w.Name) with { Slot = WeaponSlot.Pistol } : w)] };
        var built = ExtendedBolter.Apply(c, []);
        Assert.Same(c.Classes, built.Classes);
        Assert.All(built.Weapons.Where(w => w.Name.EndsWith("_mp_pistol_bolter")), w => Assert.Same(c.Weapons.Single(x => x.Name == w.Name), w));   // True Grit: no built-ins
        Assert.All(built.Weapons.Where(w => w.Name.EndsWith("_mp_ranged_bolter")), w => Assert.Same(TargeterSpread, w.Spread));
        Assert.Contains("gunner", BotLoadouts.LegalFor(built, 0).Select(p => p.Preset.Key));   // the bot preset with Bolter Targeter is drawn
        Assert.Contains("gunner", BotLoadouts.LegalFor(built, 3).Select(p => p.Preset.Key));
        Assert.NotEqual(c.Hash(), built.Hash());
    }

    [Fact]
    public void It_applies_to_the_extended_profile_alone()
    {
        Assert.True(ExtendedBolter.Applies(ContentExtras.All));
        Assert.True(ExtendedBolter.Applies(ContentExtras.All & ~ContentExtras.Weather));
        Assert.False(ExtendedBolter.Applies(ContentExtras.None));
        Assert.False(ExtendedBolter.Applies(ContentExtras.Musou));
        Assert.False(ExtendedBolter.Applies(ContentProfiles.WarfrontProfile));
        Assert.False(ExtendedBolter.Applies(ContentExtras.Orks | ContentExtras.Autocannon));
    }

    [Fact]
    public void The_restore_switch_reaches_hosted_servers_and_their_bots()
    {
        var host = new HostOptions(ServerLaunch.ModeAnnihilation, 27999, true, "", OldBolterPerks: true);
        Assert.Contains(ServerLaunch.OldBolterPerksSwitch, ServerLaunch.Arguments(host));
        Assert.DoesNotContain(ServerLaunch.OldBolterPerksSwitch, ServerLaunch.Arguments(host with { OldBolterPerks = false }));
        var slot = new BotSlot(HostBots.Marines, "tactical");
        Assert.Contains(ServerLaunch.OldBolterPerksSwitch, HostBots.ClientArguments(27999, slot, "extended", oldBolterPerks: true));
        Assert.DoesNotContain(ServerLaunch.OldBolterPerksSwitch, HostBots.ClientArguments(27999, slot, "extended"));
        Assert.True(SmServer.ServerCommandLine.TryParse(["--old-bolter-perks"], out var cli, out _) && cli.OldBolterPerks);
    }

    [Fact]
    public void In_a_world_the_built_in_bolter_passes_two_players_kraken_three_and_shield_takes_the_factor()
    {
        var armed = PierceTests.Armed(null, shield: 1e6f);
        var bolter = armed.Weapons[0] with { Name = "sm_mp_ranged_bolter", ShieldBodyMultiplier = 0.5f, PerkPierces = [new UpgradePierce(ExtendedBolter.Kraken, PierceTests.Kraken)] };
        var data = armed with
        {
            Weapons = [bolter], Extras = ContentExtras.All,
            Perks = [new PerkSpec(ExtendedBolter.Kraken, ExtendedBolter.Kraken, PerkKind.Weapon, 1)], Classes = [armed.Classes[0] with { PerkChoices = [0] }],
        };
        var built = ExtendedBolter.Apply(data, []);
        int[] Hits(SimConfig c, int perk, out float shield)
        {
            var world = new World(c, PierceTests.Level(), [new SpawnPoint(Vector3.Zero, 0f), .. PierceTests.Row(5).Select(p => new SpawnPoint(p, MathF.PI))]);
            world.Spawn(1, 0, perk1Choice: perk); for (int i = 2; i <= 6; i++) world.Spawn(i);
            world.Step(id => id == 1 ? new PlayerInput(world.Tick, 0, 0, 0f, InputButtons.Fire).WithShotDirection(Vector3.UnitY) : new PlayerInput(world.Tick, 0, 0, MathF.PI, InputButtons.None));
            shield = world.LastHits.OrderBy(h => h.Distance).First().ShieldDamage;
            return [.. world.LastHits.Select(h => h.Target).Order()];
        }
        Assert.Equal([2], Hits(data, -1, out float s0));
        Assert.Equal([2, 3, 4], Hits(built, -1, out float s1));
        Assert.Equal([2, 3, 4, 5], Hits(built, 0, out float s2));
        Assert.Equal((50f, 60f, 70f), (MathF.Round(s0, 3), MathF.Round(s1, 3), MathF.Round(s2, 3)));   // 100 x 0.5, x1.2, x1.4
    }

    // ------------------------------------------------------------------------------------------------ the install

    /// <summary>The Extended config hash before the Extended bolter (ConfigHashPinTests.ExtendedHash on main fa38fe2c): the restore switch must give it back. Recapture with ExtendedHash when another change moves it.</summary>
    const ulong PreChangeExtendedHash = 0x669D164C23B5D7D4UL;   // fog-glow-1218 T6: the 5.85 m smoke cloud (equipment v6), previously 0x2E0C696AD816F17D. Smoke v2, 9 m cloud (equipment v5), previously 0xBE5BC64681230CA9. stims-1213 T5: the overshield (added-equipment block v4) (was 0xD42A55254ABDD7BDUL); stims-1213 merge of main 1bdfa854 (sprint ramp): was 0x9936F852036AA82FUL; // stims-1213 T4: the stealth field's rules (block v3; T3's value before); stims-1213 T3: the smoke grenade's sight rules in the added equipment's hash block (v2; was 0x61A77E591714FA0FUL); stims-1213 T2: the old load now carries the added equipment too (0xB180BF38832CD158UL before, still the tree before the Extended bolter until T2); plasma-vent-1206: the vent-anywhere-1206 line (0xADE5CB4C950EA934UL before); the merged batch 4 tree without the Extended bolter (test/merge-batch-4, cancel 12-05 merged; was 0x52F26D4D0CDF1EA3UL on fa38fe2c); barrel-shots-1213 recapture (was 0xE5C6DF1FDC897AB7); barrel-shots-1213 measured-table recapture (was 0x5C30FEE22B7B5747)

    [PerkValuesTests.InstallFact]
    public void On_the_install_the_four_bolters_carry_the_built_ins_true_grit_does_not_and_the_restore_switch_is_the_data()
    {
        string dir = GameInstall.TryLocate()!.Dir;
        var faithful = GameplayTuning.LoadForMatch(dir, ContentExtras.None).Config;
        var extended = GameplayTuning.LoadForMatch(dir, ContentExtras.All).Config;
        var old = GameplayTuning.LoadForMatch(dir, ContentExtras.All, oldBolterPerks: true, oldStimLifetime: true, vengeanceLauncher: true).Config;   // launcher-off (2026-12-21): its restore switch too   // stims-1213: with the stims' restore switch too, so the tree before the Extended bolter hashes as pinned
        WeaponSpec Of(SimConfig c, string name) => c.Weapons.Single(w => w.Name == name);
        foreach (var name in ExtendedBolter.Bolters)
        {
            var data = Of(faithful, name);
            // N1: the data's variants are Targeter's, Kraken's and the pair's; ours replace all three (no other variant).
            Assert.Equal(["mp_perk_weap_bolter_accuracy", "mp_perk_weap_bolter_accuracy+mp_perk_weap_bolter_kraken_rounds", "mp_perk_weap_bolter_kraken_rounds"], data.Variants.Select(v => string.Join("+", v.Upgrades)).Order());
            var built = Of(extended, name);
            Assert.Equal(["mp_perk_weap_bolter_accuracy", "mp_perk_weap_bolter_accuracy+mp_perk_weap_bolter_kraken_rounds", "mp_perk_weap_bolter_kraken_rounds"],
                built.Variants.Select(v => string.Join("+", v.Upgrades)).Order());
            Assert.Equal(SpreadBytes(data.With(Up(ExtendedBolter.Targeter)).Spread), SpreadBytes(built.Spread));
            Assert.Equal(2f, built.Pierce?.Points);
            Assert.Equal(3f, Pierces.Of(built, 0, u => u == ExtendedBolter.Kraken)?.Points);
            Assert.Equal((25.4f, data.ShotCooldown), (built.Damage, built.ShotCooldown));
            Assert.Equal(data.ShieldBodyMultiplier * 1.2f, built.ShieldBodyMultiplier, 5);
            var dataKraken = data.With(Up(ExtendedBolter.Kraken));   // round 3: Kraken equipped, the stronger of x1.4 and the data Kraken's own multipliers (per race)
            Assert.Equal(MathF.Max(data.ShieldBodyMultiplier * 1.4f, dataKraken.ShieldBodyMultiplier), built.With(Up(ExtendedBolter.Kraken)).ShieldBodyMultiplier, 5);
            Assert.Equal(MathF.Max(data.ShieldHeadMultiplier * 1.4f, dataKraken.ShieldHeadMultiplier), built.With(Up(ExtendedBolter.Kraken)).ShieldHeadMultiplier, 5);
            foreach (var up in new[] { Up(ExtendedBolter.Targeter), Up(ExtendedBolter.Kraken), Up(ExtendedBolter.Targeter, ExtendedBolter.Kraken) })
                Assert.Equal((25.4f, data.ShotCooldown), (built.With(up).Damage, built.With(up).ShotCooldown));
            Assert.Equal(Variants.Bytes(data), Variants.Bytes(Of(old, name)));   // the restore switch: the data's bolter
        }
        foreach (var name in new[] { "sm_mp_pistol_bolter", "csm_mp_pistol_bolter", "sm_mp_pistol_bolter_gold", "csm_mp_pistol_bolter_gold" })
            Assert.Equal(Variants.Bytes(Of(faithful, name)), Variants.Bytes(Of(extended, name)));
        Assert.Equal(PreChangeExtendedHash, old.Hash());
        Assert.NotEqual(PreChangeExtendedHash, extended.Hash());
    }

    /// <summary>
    /// B1 (review of 30f5f3a6d): the customizer's join config (<c>CustomizerServices</c>: the Orks profile) and the Extended match config name every class's choices alike, so a join's indices mean
    /// the same on both. The Extended heavy primaries are the join config's with Classic's autocannon appended after them (positions unchanged).
    /// </summary>
    [PerkValuesTests.InstallFact]
    public void On_the_install_the_customizers_join_config_and_the_extended_match_config_name_every_choice_alike()
    {
        string dir = GameInstall.TryLocate()!.Dir;
        var join = GameplayTuning.LoadForMatch(dir, ContentExtras.Orks).Config;
        var match = GameplayTuning.LoadForMatch(dir, ContentExtras.All).Config;
        Assert.Equal(join.Classes.Count, match.Classes.Count);
        for (int k = 0; k < join.Classes.Count; k++)
            foreach (var slot in new[] { "primary", "second", "pistol", "melee", "equipment", "perk" })
            {
                var a = LoadoutIndices.Names(join, k, slot);
                var b = LoadoutIndices.Names(match, k, slot);
                if (slot is "primary" or "second" or "equipment" && b.Count > a.Count) Assert.Equal(a, b.Take(a.Count));   // the autocannon appended; stims-1213 T2: the added equipment appended after the stims
                else Assert.Equal(a, b);
            }
        // Every weapon but the four standard bolters is the join config's, the Ork Shoota included (owner 2026-12-05: "Keep the Shoota as is": it copies the data's bolter, Ork balance runs before).
        foreach (var w in join.Weapons.Where(w => !ExtendedBolter.IsStandardBolter(w.Name)))
            Assert.Equal(Variants.Bytes(w), Variants.Bytes(match.Weapons.Single(x => x.Name == w.Name)));
        Assert.Contains(join.Weapons, w => w.Name.Contains("shoota", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// SF1 (review of bb93babe4): the class creator's and the picker's perk text on an Extended page says what plays (<see cref="GameplayTuning.ForPerkText"/> on the customizer's join config, and
    /// the Extended match config itself): Kraken one more pierce and the armour multiplier, no rate or damage; Targeter the softened scatter. Faithful's text is the data's, unchanged.
    /// </summary>
    [PerkValuesTests.InstallFact]
    public void On_the_install_the_perk_text_on_an_extended_page_describes_the_extended_bolter_and_faithful_stays()
    {
        string dir = GameInstall.TryLocate()!.Dir;
        var join = GameplayTuning.LoadForMatch(dir, ContentExtras.Orks).Config;
        var match = GameplayTuning.LoadForMatch(dir, ContentExtras.All).Config;
        string Text(SimConfig c, string perk) => PerkValues.Text(c, c.Perks.Single(p => p.Name == perk));
        foreach (var perk in new[] { ExtendedBolter.Targeter, ExtendedBolter.Kraken })
        {
            output.WriteLine($"faithful {perk}: {Text(join, perk).ReplaceLineEndings(" | ")}");
            output.WriteLine($"extended {perk}: {Text(GameplayTuning.ForPerkText(join, ContentExtras.All), perk).ReplaceLineEndings(" | ")}");
            Assert.Equal(Text(join, perk), Text(GameplayTuning.ForPerkText(join, ContentExtras.None), perk));   // Faithful: the data's text
            Assert.Equal(Text(join, perk), Text(GameplayTuning.ForPerkText(join, ContentExtras.All, oldBolterPerks: true), perk));   // the restore switch: the data's
            Assert.Equal(Text(match, perk), Text(GameplayTuning.ForPerkText(join, ContentExtras.All), perk));   // the page and the match say the same
        }
        string kraken = Text(GameplayTuning.ForPerkText(join, ContentExtras.All), ExtendedBolter.Kraken);
        Assert.Contains("Bolter: ", kraken);
        Assert.Contains("passes through up to 2 → 3 (+50%) bodies or crates", kraken);
        Assert.Contains("damage to armour x0.606 → x0.8", kraken);   // against the built-in bolter's x1.2
        Assert.DoesNotContain("damage 25.4", kraken);
        Assert.DoesNotContain("time between shots", kraken);
        Assert.DoesNotContain("Bolter (pistol slot)", kraken);   // True Grit's bolters: the data's
        string targeter = Text(GameplayTuning.ForPerkText(join, ContentExtras.All), ExtendedBolter.Targeter);
        Assert.Contains("hip spread 0.125° → 0.109° (−13%)", targeter);
        Assert.DoesNotContain("0.25°", targeter);
        string faithfulKraken = Text(join, ExtendedBolter.Kraken);
        Assert.Contains("passes through up to 2 bodies or crates", faithfulKraken);
        Assert.Contains("hip spread 0.25° → 0.125° (−50%)", Text(join, ExtendedBolter.Targeter));
    }

    [Fact]
    public void A_perk_variant_with_its_own_spread_keeps_it_and_a_kraken_variant_without_a_pierce_entry_still_takes_the_armour_rule()
    {
        var own = Sets(0.5f, 0.5f, 0.5f, 0.5f, 1f);
        var b = Bolter();
        var other = new UpgradeVariant<WeaponSpec>(["mp_perk_other"], b with { Spread = own, ClipSize = 40 });
        var same = new UpgradeVariant<WeaponSpec>(["mp_perk_same"], b with { ClipSize = 50 });
        var built = ExtendedBolter.Built(b with { Variants = [.. b.Variants, other, same] }, []);
        Assert.Same(own, built.With(new PerkUpgrades("mp_perk_other", null)).Spread);   // N4: its own spread stays
        Assert.Same(TargeterSpread, built.With(new PerkUpgrades("mp_perk_same", null)).Spread);   // the base's spread: the built-in
        var noEntry = ExtendedBolter.Built(b with { PerkPierces = [] }, []);
        Assert.Equal(0.8f, Round(noEntry.With(Up(ExtendedBolter.Kraken)).ShieldBodyMultiplier));   // N4: kept without a pierce entry
    }

    static byte[] SpreadBytes(SpreadSpec? s)
    {
        using var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream)) SpreadSpec.Write(w, s);
        return stream.ToArray();
    }

    /// <summary>
    /// The in-sim probe on the install's match configs (read-only): the SM Tactical's bolter, no perk / Targeter / Kraken / both, Faithful and Extended. Fire held 120 ticks along +Y on a floor:
    /// the gap between rounds, the angles of the rounds (every one within its own set's maxima: S3, bounds rather than two random draws compared), and the spec's own hip values (Extended's
    /// tighter); one round at five armoured enemies in a line (players hit) and the shield damage of the nearest hit.
    /// </summary>
    [PerkValuesTests.InstallFact]
    public void On_the_install_the_probe_numbers_for_each_loadout()
    {
        string dir = GameInstall.TryLocate()!.Dir;
        var rows = new Dictionary<(string, string), (uint Gap, float Hip, int Pierced, float Shield, double Mean)>();
        foreach (var (label, extras) in new[] { ("faithful", ContentExtras.None), ("extended", ContentExtras.All) })
        {
            var c = GameplayTuning.LoadForMatch(dir, extras).Config with { HealthRegenDelay = 1e6f, ShieldRegenDelay = 1e6f };
            int tactical = Enumerable.Range(0, c.Classes.Count).First(k => c.Classes[k].Name == "sm - tactical");
            int chaos = Enumerable.Range(0, c.Classes.Count).First(k => c.Classes[k].Name == "csm - tactical");
            int bolter = Loadouts.Choices(c, tactical, WeaponSlot.Ranged).ToList().FindIndex(i => c.Weapons[i].Name == "sm_mp_ranged_bolter");
            var perks = Loadouts.PerkChoices(c, tactical).ToList();
            int P(string name) => perks.FindIndex(i => c.Perks[i].Name == name);
            foreach (var (load, p1, p2) in new[] { ("none", -1, -1), ("targeter", P(ExtendedBolter.Targeter), -1), ("kraken", P(ExtendedBolter.Kraken), -1), ("both", P(ExtendedBolter.Targeter), P(ExtendedBolter.Kraken)) })
            {
                var world = new World(c, PierceTests.Level(), [new SpawnPoint(Vector3.Zero, 0f)]);
                world.Spawn(1, tactical, primaryChoice: bolter, perk1Choice: p1, perk2Choice: p2);
                var weapon = Loadouts.InHand(c, world.Players[1])!;
                var set = weapon.Spread!.Basic.SetFor(SpreadStance.Standing, SpreadMovement.Idle)!.Scatter;
                float bound = MathF.Sqrt(set.MaxHorizontal * set.MaxHorizontal + set.MaxVertical * set.MaxVertical) + 0.01f;
                var angles = new List<double>(); var ticks = new List<uint>();
                for (int t = 0; t < 120; t++)
                {
                    world.Step(_ => new PlayerInput(world.Tick, 0, 0, 0f, InputButtons.Fire).WithShotDirection(Vector3.UnitY));
                    foreach (var shot in world.LastShots)
                    {
                        ticks.Add(shot.Tick);
                        var d = Vector3.Normalize(shot.End - shot.Origin);
                        angles.Add(Math.Acos(Math.Clamp(Vector3.Dot(d, Vector3.UnitY), -1f, 1f)) * 180.0 / Math.PI);
                    }
                }
                Assert.All(angles, a => Assert.InRange(a, 0, bound));   // S3: every round inside its own set's bounds
                uint gap = ticks.Zip(ticks.Skip(1), (a, b) => b - a).Distinct().Single();
                var targets = PierceTests.Row(5);
                var line = new World(c, PierceTests.Level(), [new SpawnPoint(Vector3.Zero, 0f), .. targets.Select(p => new SpawnPoint(p, MathF.PI))]);
                line.Spawn(1, tactical, primaryChoice: bolter, perk1Choice: p1, perk2Choice: p2);
                for (int i = 0; i < targets.Length; i++) line.Spawn(i + 2, chaos);
                var eye = Combat.EyePosition(line.Players[1], c);
                int pierced = 0; float shield = 0f;
                for (int t = 0; t < 30 && pierced == 0; t++)
                {
                    var to = new Vector3(0f, 100f, eye.Z - 0.6f) - eye;
                    line.Step(id => id == 1 ? new PlayerInput(line.Tick, 0, 0, 0f, t == 0 ? InputButtons.Fire : InputButtons.None).WithShotDirection(to) : new PlayerInput(line.Tick, 0, 0, MathF.PI, InputButtons.None));
                    if (line.LastHits.Count > 0) { pierced = line.LastHits.Count; shield = line.LastHits.OrderBy(h => h.Distance).First().ShieldDamage; }
                }
                rows[(label, load)] = (gap, set.InitialHorizontal, pierced, shield, angles.Average());
                output.WriteLine($"{label,-9} {load,-8}: gap {gap} ticks; hip set initial {set.InitialHorizontal:0.####} per shot {set.IncreasePerShot:0.####} decay {set.DecreasePerSecond:0.####}; "
                    + $"rounds {angles.Count}, angle mean {angles.Average():0.###} max {angles.Max():0.###} (bound {bound:0.###}); players hit by one round {pierced}; shield damage nearest hit {shield:0.##}");
            }
        }
        foreach (var load in new[] { "none", "targeter", "kraken", "both" }) Assert.Equal(rows[("faithful", "none")].Gap, rows[("extended", load)].Gap);   // the bolter's own rate every time
        Assert.True(rows[("extended", "none")].Hip < rows[("faithful", "none")].Hip);
        Assert.True(rows[("extended", "targeter")].Hip < rows[("extended", "none")].Hip);
        Assert.InRange(rows[("extended", "targeter")].Mean, 0.1, 0.35);   // round 3: "about 0.2° average ... not a laser"
        Assert.Equal((1, 3, 4, 4), (rows[("faithful", "none")].Pierced, rows[("extended", "none")].Pierced, rows[("extended", "kraken")].Pierced, rows[("extended", "both")].Pierced));
        Assert.Equal(rows[("faithful", "none")].Shield * 1.2f, rows[("extended", "none")].Shield, 1);
        Assert.True(rows[("extended", "kraken")].Shield >= rows[("faithful", "kraken")].Shield);   // round 3: never below Faithful's Kraken
        Assert.Equal(rows[("extended", "kraken")].Shield, rows[("extended", "both")].Shield);
    }
}
