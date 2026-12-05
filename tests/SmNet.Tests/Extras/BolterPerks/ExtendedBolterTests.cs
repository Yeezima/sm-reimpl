using SmContent;
using SmContent.Extras.BolterPerks;
using SmSim;

namespace SmNet.Tests.Extras.BolterPerks;

/// <summary>
/// The Extended profile's standard bolter (b4, owner 2026-12-05; <see cref="ExtendedBolter"/>): Bolter Targeter's scatter and Kraken Bolts' penetration built in, its own damage, cooldown and
/// shield multipliers kept, both perks out of every class's list, Extended only. Synthetic specs and configs (made-up numbers; the install's names only).
/// </summary>
public class ExtendedBolterTests(Xunit.Abstractions.ITestOutputHelper output)
{
    static ScatterSet Scatter(float initial, float perShot) => new(initial, initial, perShot, 1.5f, 1.5f, 2.4f, 0.1f);
    static SpreadSpec Sets(float hip, float aimed, float perShot) =>
        new(new SpreadStances([.. Enumerable.Range(0, 6).Select(k => new SpreadSet("s", Scatter(k < 3 ? hip : aimed, perShot), HandlingSet.None))]), []);

    static readonly SpreadSpec DataSpread = Sets(0.25f, 0.075f, 0.35f);
    static readonly SpreadSpec TargeterSpread = Sets(0.125f, 0.03f, 0.21f);

    /// <summary>A standard bolter shaped as the install's after the owner's balance: 25.4 a hit, 0.133 s, shield x0.505; the Targeter variant, the Kraken variant (0.155 s, x0.8) and its pierce entry.</summary>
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
                new([ExtendedBolter.Targeter, ExtendedBolter.Kraken], b with { Damage = 23.2f, ShotCooldown = 0.155f, ShieldBodyMultiplier = 0.8f, Spread = TargeterSpread }),
                new(["mp_perk_other"], b with { ClipSize = 45 }),
            ],
        };
    }

    [Fact]
    public void The_standard_bolter_takes_the_targeters_scatter_and_krakens_pierce_and_keeps_its_own_fire_rate_damage_and_shield_multiplier()
    {
        var notes = new List<string>();
        var data = Bolter();
        var built = ExtendedBolter.Built(data, notes);
        Assert.Empty(notes);
        Assert.Same(TargeterSpread, built.Spread);                 // first-shot and sustained scatter: the Targeter's sets in full
        Assert.Same(PierceTests.Kraken, built.Pierce);             // 2 points: passes players without the perk
        Assert.Same(PierceTests.Kraken, Pierces.Of(built, 0, _ => false));
        Assert.Equal((25.4f, 0.133f, 0.5f, 0.505f, 30, 2f), (built.Damage, built.ShotCooldown, built.ShieldHeadMultiplier, built.ShieldBodyMultiplier, built.ClipSize, built.ReloadTime));   // not Kraken's 23.2 / 0.155 s / x0.8
        Assert.Empty(built.PerkPierces);
        Assert.Equal(["mp_perk_other"], built.Variants.Select(v => string.Join("+", v.Upgrades)));   // every variant that needs either perk dropped; an unrelated one stays
        // A player who somehow held either upgrade string still gets the built bolter (no variant left to pick the 0.155 s cooldown).
        Assert.Same(built, built.With(new PerkUpgrades(ExtendedBolter.Kraken, ExtendedBolter.Targeter)));
    }

    [Fact]
    public void Missing_data_keeps_the_bolters_own_values_with_a_note()
    {
        var notes = new List<string>();
        var plain = Bolter() with { Variants = [], PerkPierces = [] };
        var built = ExtendedBolter.Built(plain, notes);
        Assert.Same(DataSpread, built.Spread);
        Assert.Null(built.Pierce);
        Assert.Equal(2, notes.Count(n => n.StartsWith(ExtendedBolter.Who)));
    }

    [Fact]
    public void Only_the_standard_bolters_and_their_gold_twins_change_not_the_true_grit_bolter()
    {
        Assert.True(ExtendedBolter.IsStandardBolter("sm_mp_ranged_bolter"));
        Assert.True(ExtendedBolter.IsStandardBolter("CSM_MP_RANGED_BOLTER_GOLD"));
        Assert.False(ExtendedBolter.IsStandardBolter("sm_mp_pistol_bolter"));
        Assert.False(ExtendedBolter.IsStandardBolter("csm_mp_pistol_bolter_gold"));
        var trueGrit = Bolter("sm_mp_pistol_bolter") with { Slot = WeaponSlot.Pistol };
        var c = new SimConfig { Weapons = [Bolter(), Bolter("csm_mp_ranged_bolter_gold"), trueGrit] };
        var built = ExtendedBolter.WithBolter(c, []);
        Assert.Same(TargeterSpread, built.Weapons[0].Spread);
        Assert.Same(TargeterSpread, built.Weapons[1].Spread);
        Assert.Same(trueGrit, built.Weapons[2]);
    }

    [Fact]
    public void It_applies_to_the_extended_profile_alone()
    {
        Assert.True(ExtendedBolter.Applies(ContentExtras.All));
        Assert.True(ExtendedBolter.Applies(ContentExtras.All & ~ContentExtras.Weather));   // weather is never part of the join check
        Assert.False(ExtendedBolter.Applies(ContentExtras.None));
        Assert.False(ExtendedBolter.Applies(ContentExtras.Musou));
        Assert.False(ExtendedBolter.Applies(ContentProfiles.WarfrontProfile));
        Assert.False(ExtendedBolter.Applies(ContentExtras.Orks | ContentExtras.Autocannon));
        Assert.False(ExtendedBolter.Applies(ContentExtras.All & ~ContentExtras.Orks));
        Assert.True(ContentProfiles.TryParse("extended", out var extended, out _) && ExtendedBolter.Applies(extended));
        Assert.True(ContentProfiles.TryParse("faithful", out var faithful, out _) && !ExtendedBolter.Applies(faithful));
    }

    [Fact]
    public void Both_perks_leave_every_class_list_and_the_server_drops_a_saved_pick()
    {
        var data = BotLoadoutsTests.Make() with { Extras = ContentExtras.All };
        int targeter = data.Perks.ToList().FindIndex(p => p.Name == ExtendedBolter.Targeter);
        Assert.True(targeter >= 0 && Loadouts.ValidPerk(data, 0, targeter));
        var c = ExtendedBolter.Apply(data, []);
        Assert.Equal(data.Perks, c.Perks);   // indices unchanged
        Assert.All(c.Classes, k => Assert.DoesNotContain(k.PerkChoices, i => ExtendedBolter.IsBuiltIn(c.Perks[i].Name)));
        Assert.Equal(data.Classes[0].PerkChoices.Count - 1, c.Classes[0].PerkChoices.Count);   // the synthetic Tactical lists Bolter Targeter only
        Assert.False(Loadouts.ValidPerk(c, 0, targeter));
        // A spawn with the perk asked in slot 2 plays without it (and the class default in slot 1).
        var s = Loadouts.Choose(c, new PlayerState(1, System.Numerics.Vector3.Zero, System.Numerics.Vector3.Zero, 0f, true) { Class = 0 }, -1, -1, -1, -1, -1,
            data.Classes[0].PerkChoices.ToList().IndexOf(targeter));
        Assert.NotEqual(targeter, Loadouts.PerkIndex(c, s, 2));
        Assert.False(Loadouts.HasPerk(c, s, ExtendedBolter.Targeter));
        Assert.NotEqual(data.Hash(), c.Hash());
    }

    [Fact]
    public void Bots_never_draw_a_preset_that_names_a_hidden_perk_in_extended_and_still_do_in_faithful()
    {
        var faithful = BotLoadoutsTests.Make();
        Assert.Contains("gunner", BotLoadouts.LegalFor(faithful, 0).Select(p => p.Preset.Key));   // plasma gun, bolter, Weapon Versatility, Bolter Targeter
        var extended = ExtendedBolter.Apply(faithful with { Extras = ContentExtras.All }, []);
        Assert.DoesNotContain("gunner", BotLoadouts.LegalFor(extended, 0).Select(p => p.Preset.Key));
        Assert.DoesNotContain("gunner", BotLoadouts.LegalFor(extended, 3).Select(p => p.Preset.Key));
        Assert.All(new[] { 0, 3 }.SelectMany(k => BotLoadouts.LegalFor(extended, k)), p =>
            Assert.DoesNotContain(new[] { p.Perk1, p.Perk2 }.Where(i => i >= 0), i => ExtendedBolter.IsBuiltIn(extended.Perks[Loadouts.PerkChoices(extended, p.PlayerClass)[i]].Name)));
    }

    [Fact]
    public void An_extended_bolter_shot_passes_two_players_without_the_perk_at_its_own_damage()
    {
        var armed = PierceTests.Armed(null);
        var bolter = armed.Weapons[0] with { Name = "sm_mp_ranged_bolter", PerkPierces = [new UpgradePierce(ExtendedBolter.Kraken, PierceTests.Kraken)] };
        var data = armed with { Weapons = [bolter], Extras = ContentExtras.All };
        var built = ExtendedBolter.Apply(data, []);
        var (_, _, plainHits) = PierceTests.Line(data, PierceTests.Level(), PierceTests.Row(4));
        var (_, _, builtHits) = PierceTests.Line(built, PierceTests.Level(), PierceTests.Row(4));
        Assert.Equal([2], plainHits.Select(h => h.Target));
        Assert.Equal([2, 3, 4], builtHits.Select(h => h.Target).Order());   // 2 points, a body costs 1: passes two, stops in the third
        Assert.All(builtHits, h => Assert.Equal(100f, h.HealthDamage));
    }

    /// <summary>The player's install, read-only (skipped without it; never in CI).</summary>
    [PerkValuesTests.InstallFact]
    public void On_the_install_extended_bolters_carry_both_perks_and_faithful_is_unchanged()
    {
        string dir = GameInstall.TryLocate()!.Dir;
        var faithful = GameplayTuning.LoadForMatch(dir, ContentExtras.None).Config;
        var extended = GameplayTuning.LoadForMatch(dir, ContentExtras.All).Config;
        WeaponSpec Of(SimConfig c, string name) => c.Weapons.Single(w => w.Name == name);
        foreach (var name in ExtendedBolter.Bolters)
        {
            var data = Of(faithful, name);
            var built = Of(extended, name);
            var targeter = data.With(new PerkUpgrades(ExtendedBolter.Targeter, null));
            Assert.NotSame(data, targeter);   // faithful keeps the Targeter variant
            Assert.Equal(SpreadBytes(targeter.Spread), SpreadBytes(built.Spread));
            Assert.Equal(2f, built.Pierce?.Points);
            Assert.Null(data.Pierce);
            Assert.Equal((data.Damage, data.ShotCooldown, data.ShieldHeadMultiplier, data.ShieldBodyMultiplier, data.ClipSize), (built.Damage, built.ShotCooldown, built.ShieldHeadMultiplier, built.ShieldBodyMultiplier, built.ClipSize));
            Assert.Equal(25.4f, built.Damage);   // the owner's balance, not Kraken's 23.2
            Assert.Contains(data.Variants, v => v.Upgrades.Contains(ExtendedBolter.Kraken) && v.Spec.ShotCooldown > data.ShotCooldown);   // faithful keeps Kraken's slower variant
        }
        foreach (var name in new[] { "sm_mp_pistol_bolter", "csm_mp_pistol_bolter", "sm_mp_pistol_bolter_gold", "csm_mp_pistol_bolter_gold" })
            Assert.Equal(Variants.Bytes(Of(faithful, name)), Variants.Bytes(Of(extended, name)));   // True Grit's bolter untouched
        for (int k = 0; k < faithful.Classes.Count && k < 6; k++)
            if (faithful.Classes[k].Role == "tactical")
            {
                Assert.Contains(faithful.Classes[k].PerkChoices, i => faithful.Perks[i].Name == ExtendedBolter.Kraken);
                Assert.Contains(faithful.Classes[k].PerkChoices, i => faithful.Perks[i].Name == ExtendedBolter.Targeter);
                Assert.DoesNotContain(extended.Classes[k].PerkChoices, i => ExtendedBolter.IsBuiltIn(extended.Perks[i].Name));
                Assert.Equal(faithful.Classes[k].PerkChoices.Count - 2, extended.Classes[k].PerkChoices.Count);
            }
    }

    /// <summary>
    /// The install's match configs in a world (read-only; skipped without it): the Tactical's bolter held down for 3 s at a far aim. Extended fires at the same cadence (its own rate), every round
    /// closer to the aim on average (first shot and sustained), and one round passes two players where Faithful's stops in the first.
    /// </summary>
    [PerkValuesTests.InstallFact]
    public void On_the_install_the_extended_bolter_fires_at_its_own_rate_tighter_and_through_two_players()
    {
        string dir = GameInstall.TryLocate()!.Dir;
        var results = new Dictionary<string, (string Gaps, double First, double Sustained, int[] Pierced)>();
        foreach (var (label, extras) in new[] { ("faithful", ContentExtras.None), ("extended", ContentExtras.All) })
        {
            var c = GameplayTuning.LoadForMatch(dir, extras).Config with { HealthRegenDelay = 1e6f, ShieldRegenDelay = 1e6f };
            int tactical = Enumerable.Range(0, c.Classes.Count).First(k => c.Classes[k].Name == "sm - tactical");
            int bolter = Loadouts.Choices(c, tactical, WeaponSlot.Ranged).ToList().FindIndex(i => c.Weapons[i].Name == "sm_mp_ranged_bolter");
            Assert.True(bolter >= 0);
            // Rate and scatter: alone on a floor, the trigger held 90 ticks along +Y.
            var world = new World(c, PierceTests.Level(), [new SpawnPoint(System.Numerics.Vector3.Zero, 0f)]);
            world.Spawn(1, tactical, primaryChoice: bolter);
            var angles = new List<double>();
            var ticks = new List<uint>();
            for (int t = 0; t < 90; t++)
            {
                world.Step(_ => new PlayerInput(world.Tick, 0, 0, 0f, InputButtons.Fire).WithShotDirection(System.Numerics.Vector3.UnitY));
                foreach (var shot in world.LastShots)
                {
                    ticks.Add(shot.Tick);
                    var d = System.Numerics.Vector3.Normalize(shot.End - shot.Origin);
                    angles.Add(Math.Acos(Math.Clamp(System.Numerics.Vector3.Dot(d, System.Numerics.Vector3.UnitY), -1f, 1f)) * 180.0 / Math.PI);
                }
            }
            // Pierce: three enemies on the line, one round.
            var targets = PierceTests.Row(3);
            var line = new World(c, PierceTests.Level(), [new SpawnPoint(System.Numerics.Vector3.Zero, 0f), .. targets.Select(p => new SpawnPoint(p, MathF.PI))]);
            line.Spawn(1, tactical, primaryChoice: bolter);
            for (int i = 0; i < targets.Length; i++) line.Spawn(i + 2, Enumerable.Range(0, c.Classes.Count).First(k => c.Classes[k].Name == "csm - tactical"));
            var eye = Combat.EyePosition(line.Players[1], c);
            int[] pierced = [];
            for (int t = 0; t < 30 && pierced.Length == 0; t++)
            {
                var to = new System.Numerics.Vector3(0f, 100f, eye.Z - 0.6f) - eye;
                line.Step(id => id == 1 ? new PlayerInput(line.Tick, 0, 0, 0f, t == 0 ? InputButtons.Fire : InputButtons.None).WithShotDirection(to) : new PlayerInput(line.Tick, 0, 0, MathF.PI, InputButtons.None));
                if (line.LastHits.Count > 0) pierced = [.. line.LastHits.Select(h => h.Target).Order()];
            }
            string gaps = string.Join(",", ticks.Zip(ticks.Skip(1), (a, b) => b - a).Distinct().Order());
            results[label] = (gaps, angles.Take(1).DefaultIfEmpty(0).Average(), angles.Skip(10).DefaultIfEmpty(0).Average(), pierced);
            output.WriteLine($"{label}: {angles.Count} rounds in 90 ticks, tick gaps between rounds {gaps}; first {angles.FirstOrDefault():0.###} deg, sustained mean {results[label].Sustained:0.###} deg (max {angles.DefaultIfEmpty(0).Max():0.###}); one round hit players [{string.Join(",", pierced)}]");
        }
        Assert.Equal(results["faithful"].Gaps, results["extended"].Gaps);   // the same cadence (Extended's first-shot rule fires the first round earlier, so a count would differ)
        Assert.True(results["extended"].Sustained < results["faithful"].Sustained);
        Assert.True(results["extended"].First <= results["faithful"].First + 1e-6);
        Assert.Equal([2], results["faithful"].Pierced);
        Assert.Equal([2, 3, 4], results["extended"].Pierced);
    }

    static byte[] SpreadBytes(SpreadSpec? s)
    {
        using var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream)) SpreadSpec.Write(w, s);
        return stream.ToArray();
    }

    [Fact]
    public void The_customizer_catalogue_of_a_profile_without_the_perks_is_the_same_object()
    {
        // The catalogue itself is covered on the synthetic install (SmFormats.Tests, ExtendedBolterCatalogueTests); here the predicate.
        Assert.True(ExtendedBolter.IsBuiltIn("MP_PERK_WEAP_BOLTER_ACCURACY"));
        Assert.True(ExtendedBolter.IsBuiltIn("mp_perk_weap_bolter_kraken_rounds"));
        Assert.False(ExtendedBolter.IsBuiltIn("mp_perk_weap_storm_bolter_hip_fire"));
        Assert.False(ExtendedBolter.IsBuiltIn("mp_perk_bolter_in_place_of_pistol"));
    }
}
