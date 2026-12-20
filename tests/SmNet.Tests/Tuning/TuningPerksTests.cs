using System.Reflection;
using SmSim;

namespace SmNet.Tests;

/// <summary>
/// tuning-panel M3b (plan m3-architect.md, task M3b): the Perks tab. Blueprint upgrades as rows, perk penetration (Kraken-like) as rows on the perk's copies, the Perks host-rule mirror,
/// <see cref="TunePerks"/> projecting item rows at a perk's variant, linked perk-copy edits across twins, and the M2 review's carried fixes N6 (a perk-copy entry checked against the copy
/// itself) and N7 (a base edit carried into a perk copy is relation-checked there), plus the list-aware "same item" of an edit's revert. Every number here is made up.
/// </summary>
public class TuningPerksTests
{
    const ushort G = TuneEntry.GlobalTarget;
    const byte B = TuneEntry.BaseVariant;
    static TuneRow Row(string key) => TuneCatalog.Default.Find(key) ?? throw new ArgumentException(key);

    static WeaponSpec Gun(string name, float damage) => new(name, WeaponSlot.Ranged, TriggerKind.FullAuto, damage, 0.1f, 30, 300, 1f, 250f, 50f, 200f, 0.5f, 2f, 1f, 2.5f, 0.7f);

    static readonly PierceSpec KrakenPierce = new(3f, 1f, null, false) { BodyCost = 1f };

    /// <summary>Loyalist: base pierces; "u_nopierce" copy lacks the pierce record (N6); "u_dmg" copy changes the damage; "u_falloff" changes the fall-off start (N7); Kraken-like perk pierce.</summary>
    static readonly WeaponSpec Bolter = Gun("sm_mp_ranged_testbolter", 20f) with
    {
        Pierce = new PierceSpec(10f, 4f, null, false),
        PerkPierces = [new UpgradePierce("u_kraken", KrakenPierce)],
        Variants =
        [
            new(["u_nopierce"], Gun("sm_mp_ranged_testbolter", 20f) with { ClipSize = 40 }),
            new(["u_dmg"], Gun("sm_mp_ranged_testbolter", 26f) with { Pierce = new PierceSpec(10f, 4f, null, false) }),
            new(["u_falloff"], Gun("sm_mp_ranged_testbolter", 20f) with { FallOffStart = 150f, Pierce = new PierceSpec(10f, 4f, null, false) }),
        ],
    };
    /// <summary>The Chaos twin: its "u_dmg" copy sits at a different index.</summary>
    static readonly WeaponSpec ChaosBolter = Bolter with
    {
        Name = "csm_mp_ranged_testbolter", PerkPierces = [],
        Variants = [new(["u_other"], Gun("csm_mp_ranged_testbolter", 21f) with { Pierce = new PierceSpec(10f, 4f, null, false) }), new(["u_dmg"], Gun("csm_mp_ranged_testbolter", 26f) with { Pierce = new PierceSpec(10f, 4f, null, false) })],
    };
    /// <summary>A gun without penetration whose perk copy pierces (the copy has the field, the base does not).</summary>
    static readonly WeaponSpec Plain = Gun("sm_mp_ranged_testplain", 15f) with
    {
        Variants = [new(["u_pierceonly"], Gun("sm_mp_ranged_testplain", 15f) with { Pierce = new PierceSpec(2f, 1f, null, false) })],
    };

    static ProjectileSpec Grenade() => new("ebps/test_grenade", 15f, 0f, "rigidbody", 0f, [new(0f, 1f)], false, false, false, 3, 1f, 10f, 0, null,
        new SplashSpec(5f, new DamageSpec(80f, 40f, 1f, 1f, 1f, 1f, false), [new(0f, 1f)], true, false, "target_all"));

    /// <summary>Favor-like: the copy carries more.</summary>
    static readonly ThrownSpec Frag = new("sm_mp_eq_testfrag", 3, 2, 1f, 20f, Grenade()) { Variants = [new(["u_favor"], new ThrownSpec("sm_mp_eq_testfrag", 4, 3, 1f, 20f, Grenade()))] };

    static readonly SplashSpec Boom = new(6f, new DamageSpec(90f, 50f, 1f, 1f, 1f, 1f, false), [new(0f, 1f)], true, false, "target_all");

    static readonly PlayerUpgrade[] Upgrades =
    [
        new("u_halo") { Shield = new ShieldInfo(150f, 7f, 33f) },
        new("u_fnp") { ReceivedMelee = 0.7f, ReceivedExplosive = 0.7f },
        new("u_larr") { HealthRegenRate = 45f, HealthRegenDelay = -1.5f },
        new("u_veng") { DeathBlasts = [Boom], DeathBlastDelay = 2.5f },
        new("u_react") { ShieldBreakBlasts = [Boom with { Radius = 4f }] },
    ];

    static readonly PerkSpec[] PerkList =
    [
        new("p_kraken", "u_kraken", PerkKind.Weapon, 1), new("p_favor", "u_favor", PerkKind.Class, 1), new("p_halo", "u_halo", PerkKind.Class, 1),
        new("p_dmg", "u_dmg", PerkKind.Weapon, 1), new("p_fnp", "u_fnp", PerkKind.Class, 1), new("p_none", null, PerkKind.Class, 1),
        new("p_larr", "u_larr", PerkKind.Class, 1), new("p_veng", "u_veng", PerkKind.Class, 1), new("p_react", "u_react", PerkKind.Class, 1),
    ];

    static readonly SimConfig Config = TuningEmptyTests.Duel with
    {
        Weapons = [Bolter, ChaosBolter, Plain],
        Thrown = [Frag],
        Perks = PerkList,
        PlayerUpgrades = Upgrades,
        Classes = [new ClassLoadout("test", 0, -1, SimConfig.PlaceholderMeleeSteps) { PrimaryChoices = [0, 2], EquipmentChoices = [0], PerkChoices = [0, 1, 2, 3, 4, 5, 6, 7, 8] }],
    };

    static int Perk(string name) => Array.FindIndex(PerkList, p => p.Name == name);
    static TuneEntry At(string key, int target, float value, byte variant = B) => new(Row(key).Id, (ushort)target, variant, value);

    // ---- N6: a perk-copy entry is checked against the copy ----

    [Fact]
    public void N6_a_perk_copy_without_the_nested_record_is_refused_on_every_path_without_an_exception()
    {
        var e = At("weapon/{target}/pierce_points", 0, 12f, variant: 0);   // the u_nopierce copy has no pierce record
        Assert.Equal(TuneRefusal.UnknownTarget, TuningApply.Check(Config, e));

        var r = TuningApply.Resolve(Config, TuningSet.FromEntries([e]));
        Assert.Same(Config, r.Config);
        Assert.Equal(TuneRefusal.UnknownTarget, Assert.Single(r.Refused).Reason);

        Assert.Same(Config, TuningApply.ApplyDefault(Config, TuningSet.FromEntries([e])));   // the promoted default's path

        // the server's start-up --tuning load and imports read a file through TuningFile.Resolve
        var doc = new TuningDoc(TuningFile.Format, TuneCatalog.CoreVersion, "test", "", "", [new TuningFileChange("weapon/sm_mp_ranged_testbolter/pierce_points@u_nopierce", 12f)]);
        var set = TuningFile.Resolve(doc, Config, out var problems);
        Assert.True(set.IsEmpty);
        Assert.Contains(problems, p => p.Contains("pierce_points@u_nopierce", StringComparison.Ordinal));
    }

    [Fact]
    public void N6_a_perk_copy_that_has_a_field_its_base_lacks_can_be_edited()
    {
        var e = At("weapon/{target}/pierce_points", 2, 5f, variant: 0);   // the plain gun has no penetration; its perk copy has
        Assert.Equal(TuneRefusal.None, TuningApply.Check(Config, e));
        var c = TuningApply.Apply(Config, TuningSet.FromEntries([e]));
        Assert.Equal(5f, c.Weapons[2].Variants[0].Spec.Pierce!.Points);
        Assert.Null(c.Weapons[2].Pierce);
        Assert.Equal(TuneRefusal.UnknownTarget, TuningApply.Check(Config, At("weapon/{target}/pierce_points", 2, 5f)));   // the base still has none
    }

    // ---- N7: a value carried into a perk copy is relation-checked ----

    [Fact]
    public void N7_a_base_edit_that_would_break_a_relation_in_a_perk_copy_is_refused()
    {
        // fall-off end 200 -> 100: the base (start 50) keeps start <= end, the u_falloff copy (start 150, end 200 carried to 100) would not
        var e = At("weapon/{target}/falloff_end", 0, 100f);
        var r = TuningApply.Resolve(Config, TuningSet.FromEntries([e]));
        Assert.Equal(TuneRefusal.Relational, Assert.Single(r.Refused).Reason);
        Assert.Same(Config, r.Config);

        // moving the copy's own start in the same batch makes it consistent
        var both = TuningSet.FromEntries([e, At("weapon/{target}/falloff_start", 0, 90f, variant: 2)]);
        var ok = TuningApply.Resolve(Config, both);
        Assert.Empty(ok.Refused);
        Assert.Equal((100f, 90f), (ok.Config.Weapons[0].FallOffEnd, ok.Config.Weapons[0].Variants[2].Spec.FallOffStart));

        // an end that keeps every copy consistent applies and carries
        var fine = TuningApply.Resolve(Config, TuningSet.FromEntries([At("weapon/{target}/falloff_end", 0, 180f)]));
        Assert.Empty(fine.Refused);
        Assert.All(fine.Config.Weapons[0].Variants, v => Assert.Equal(180f, v.Spec.FallOffEnd));
    }

    // ---- the Perks tab's rows ----

    [Fact]
    public void The_perks_rows_sit_in_their_id_range_on_the_perks_tab_and_cover_the_blueprint_upgrades()
    {
        var rows = TuneCatalog.Default.Rows.Where(r => r.Id is >= TuneCatalog.PerksFirstId and <= 999).ToList();
        Assert.All(rows, r => Assert.Equal(TuneTab.Perks, r.Tab));
        var fields = rows.Where(r => r.Key.StartsWith("upgrade/{target}/", StringComparison.Ordinal)).Select(r => r.Key["upgrade/{target}/".Length..]).ToHashSet();
        foreach (var f in new[] { "taken_ranged", "taken_melee", "taken_explosive", "regen_health_rate", "regen_health_delay", "regen_armour_rate", "regen_armour_delay",
            "shield_max", "shield_delay", "shield_rate", "deathblast_delay", "deathblast_radius", "deathblast_damage", "deathblast_armour", "breakblast_radius", "breakblast_damage", "breakblast_armour" })
            Assert.Contains(f, fields);
        Assert.Equal(TuneTiming.NextSpawn, Row("upgrade/{target}/shield_max").Timing);
        Assert.Equal(TuneTiming.NextDeath, Row("upgrade/{target}/deathblast_damage").Timing);
        Assert.Equal(TuneTiming.Live, Row("upgrade/{target}/taken_melee").Timing);
        Assert.Equal(TuneTiming.Live, Row("upgrade/{target}/breakblast_radius").Timing);
        Assert.NotNull(TuneCatalog.Default.Find("perkpierce/{target}/pierce_points"));
    }

    [Fact]
    public void A_blueprint_edit_changes_the_body_a_perk_holder_gets()
    {
        var halo = new PlayerState(1, default, default, 0f, true) { Perk1 = Perk("p_halo") };
        var fnp = new PlayerState(1, default, default, 0f, true) { Perk1 = Perk("p_fnp") };
        Assert.Equal(150f, Loadouts.Body(Config, halo).ShieldMax);
        var c = TuningApply.Apply(Config, TuningSet.FromEntries([At("upgrade/{target}/shield_max", 0, 175f), At("upgrade/{target}/taken_melee", 1, 0.5f)]));
        Assert.Equal(175f, Loadouts.Body(c, halo).ShieldMax);
        Assert.Equal(0.5f, Loadouts.Body(c, fnp).ReceivedMelee);
        Assert.Equal(1f, Loadouts.Body(c, halo).ReceivedMelee);   // the other upgrade is untouched
        // a field the upgrade does not have is refused (Iron Halo has no death blast)
        Assert.Equal(TuneRefusal.UnknownTarget, TuningApply.Check(Config, At("upgrade/{target}/deathblast_radius", 0, 3f)));
        // the death blast's first blast
        var v = TuningApply.Apply(Config, TuningSet.FromEntries([At("upgrade/{target}/deathblast_damage", 3, 120f), At("upgrade/{target}/deathblast_delay", 3, 1f)]));
        Assert.Equal((120f, 1f), (v.PlayerUpgrades[3].DeathBlasts[0].Damage.Damage, v.PlayerUpgrades[3].DeathBlastDelay));
        // an export key names the upgrade
        Assert.Equal("upgrade/u_halo/shield_max", TuneCatalog.Default.KeyOf(At("upgrade/{target}/shield_max", 0, 175f), Config));
    }

    [Fact]
    public void A_perk_penetration_is_edited_on_the_perks_copy_only()
    {
        var row = Row("perkpierce/{target}/pierce_points");
        Assert.Equal(TuneTab.Perks, row.Tab);
        Assert.False(row.Applies(Config, 0));   // no base value
        Assert.Equal(TuneRefusal.UnknownTarget, TuningApply.Check(Config, At("perkpierce/{target}/pierce_points", 0, 5f)));
        Assert.Equal(3f, row.Get(Config, 0, 0));
        var c = TuningApply.Apply(Config, TuningSet.FromEntries([At("perkpierce/{target}/pierce_points", 0, 5f, variant: 0)]));
        Assert.Equal(5f, c.Weapons[0].PerkPierces[0].Spec.Points);
        Assert.Equal(10f, c.Weapons[0].Pierce!.Points);
        Assert.Equal("perkpierce/sm_mp_ranged_testbolter/pierce_points@u_kraken", TuneCatalog.Default.KeyOf(At("perkpierce/{target}/pierce_points", 0, 5f, variant: 0), Config));
        Assert.Equal(TuneRefusal.UnknownTarget, TuningApply.Check(Config, At("perkpierce/{target}/pierce_points", 1, 5f, variant: 0)));   // the Chaos twin has none
    }

    [Fact]
    public void A_perk_penetration_edit_reaches_the_copy_a_holder_fires()
    {
        // M3 review B2: as the loader builds it, the Kraken holder fires a perk copy (its own WeaponSpec with its own PerkPierces), not the base weapon
        var copy = Gun("sm_mp_ranged_testbolter", 20f) with { Pierce = new PierceSpec(10f, 4f, null, false), PerkPierces = [new UpgradePierce("u_kraken", KrakenPierce)] };
        var bolter = Bolter with { Variants = [.. Bolter.Variants, new(["u_kraken"], copy)] };
        var c0 = Config with { Weapons = [bolter, ChaosBolter, Plain] };
        var holder = Loadouts.Choose(c0, new PlayerState(1, default, default, 0f, true) { Class = 0 }, 0, -1, -1, -1, Perk("p_kraken"));
        Assert.True(Pierces.HasUpgrade(c0, holder, "u_kraken"));
        PierceSpec? Fired(SimConfig c) => Pierces.Of(Loadouts.Weapon(c, holder, WeaponSlot.Ranged)!, 0, u => Pierces.HasUpgrade(c, holder, u));
        Assert.Equal(3f, Fired(c0)!.Points);
        var c = TuningApply.Apply(c0, TuningSet.FromEntries([At("perkpierce/{target}/pierce_points", 0, 5f, variant: 0), At("perkpierce/{target}/pierce_body_cost", 0, 2f, variant: 0)]));
        Assert.Equal(5f, Fired(c)!.Points);
        Assert.Equal(2f, Fired(c)!.BodyCost);
        Assert.Equal(5f, c.Weapons[0].PerkPierces[0].Spec.Points);   // the base entry (what the row shows) agrees
        Assert.Equal(10f, Fired(c with { Perks = [] })?.Points ?? 10f);   // without the perk: the weapon's own
        // the weapon row's penetration at the Kraken copy is not offered as a slot (Pierces.Of never reads the copy's own Pierce while its perk entry matches)
        Assert.DoesNotContain(TunePerks.SlotsOf(c0, TuneCatalog.Default, Perk("p_kraken")), sl => sl.Row.Key.StartsWith("weapon/", StringComparison.Ordinal) && sl.Row.Key.Contains("/pierce_"));
    }

    [Fact]
    public void A_blueprint_upgrade_perk_is_listed_once_on_the_panel_and_its_rows_once_in_search()
    {
        // M3 review P3: Iron Halo-like perks were an item of the upgrade list and a perk item with the same rows
        var m = new TuningPanelModel(TuneCatalog.Default) { Tab = TuneTab.Perks };
        var items = m.ItemList(Config);
        foreach (var name in new[] { "p_halo", "p_fnp", "p_larr", "p_veng", "p_react" })
            Assert.Single(items, i => i.Label == Perks.NameOf(PerkList[Perk(name)]));
        Assert.Contains(items, i => i.List == TuningPanelModel.PerkList && i.Target == Perk("p_kraken"));   // a perk with item copies keeps its perk item
        m.Search = "shield";
        Assert.Single(m.View(Config, TuningSet.Empty).SelectMany(g => g.Rows), r => r.Row.Key == "upgrade/{target}/shield_max");
        // the upgrade item counts its edits
        var halo = Assert.Single(items, i => i.List == "upgrade" && i.Target == 0);
        var live = TuningSet.FromEntries([At("upgrade/{target}/shield_max", 0, 175f)]);
        m.Search = "";
        Assert.Equal(1, m.ChangedInItem(halo, items, live, Config));
    }

    [Fact]
    public void The_perks_host_rule_mirror_shows_the_rule_and_refuses_an_edit()
    {
        var row = Row("perk/rule_perks");
        Assert.Equal(TuneTab.Perks, row.Tab);
        Assert.Equal(RuleId.Perks, row.Mirrors);
        Assert.True(row.ReadOnly);
        Assert.Equal(1f, row.Get(Config, G, B));
        Assert.Equal(TuneRefusal.ReadOnly, TuningApply.Check(Config, new TuneEntry(row.Id, G, B, 0f)));
    }

    // ---- TunePerks ----

    [Fact]
    public void Slots_of_a_kraken_like_perk_are_its_penetration()
    {
        var slots = TunePerks.SlotsOf(Config, TuneCatalog.Default, Perk("p_kraken"));
        Assert.NotEmpty(slots);
        Assert.All(slots, s => Assert.Equal((0, (byte)0), (s.Target, s.Variant)));
        Assert.Contains(slots, s => s.Row.Key == "perkpierce/{target}/pierce_points");
        Assert.DoesNotContain(slots, s => s.Row.Key == "perkpierce/{target}/pierce_head_cost");   // never passes a head: not offered
    }

    [Fact]
    public void Slots_of_a_favor_like_perk_are_the_fields_its_copy_changes()
    {
        var slots = TunePerks.SlotsOf(Config, TuneCatalog.Default, Perk("p_favor"));
        Assert.Equal(["thrown/{target}/count", "thrown/{target}/initial_count"], slots.Select(s => s.Row.Key).OrderBy(k => k, StringComparer.Ordinal));
        Assert.All(slots, s => Assert.Equal((0, (byte)0), (s.Target, s.Variant)));
    }

    [Fact]
    public void Slots_of_a_damage_perk_list_each_twin_copy_and_only_changed_fields()
    {
        var slots = TunePerks.SlotsOf(Config, TuneCatalog.Default, Perk("p_dmg"));
        Assert.Contains(slots, s => s.Row.Key == "weapon/{target}/fire_damage" && s.Target == 0 && s.Variant == 1);
        Assert.Contains(slots, s => s.Row.Key == "weapon/{target}/fire_damage" && s.Target == 1 && s.Variant == 1);
        Assert.DoesNotContain(slots, s => s.Row.Key == "weapon/{target}/fire_range");   // equal to the base: not the perk's
        Assert.All(slots, s => Assert.False(string.IsNullOrEmpty(s.ItemName)));
    }

    [Fact]
    public void Slots_of_an_iron_halo_like_perk_are_its_blueprint_shield_and_tunable_lists_every_perk_with_slots()
    {
        var slots = TunePerks.SlotsOf(Config, TuneCatalog.Default, Perk("p_halo"));
        Assert.Equal(["upgrade/{target}/shield_delay", "upgrade/{target}/shield_max", "upgrade/{target}/shield_rate"], slots.Select(s => s.Row.Key).OrderBy(k => k, StringComparer.Ordinal));
        Assert.All(slots, s => Assert.Equal((0, B), (s.Target, s.Variant)));

        var tunable = TunePerks.Tunable(Config, TuneCatalog.Default);
        Assert.Equal(new[] { "p_kraken", "p_favor", "p_halo", "p_dmg", "p_fnp", "p_larr", "p_veng", "p_react" }.Select(Perk), tunable);
        Assert.Empty(TunePerks.SlotsOf(Config, TuneCatalog.Default, Perk("p_none")));
        Assert.Empty(TunePerks.SlotsOf(Config, TuneCatalog.Default, 99));
    }

    [Fact]
    public void A_linked_perk_copy_edit_reaches_the_same_perks_copy_on_each_twin()
    {
        var row = Row("weapon/{target}/fire_damage");
        var linked = TuneTwins.LinkedVariant(At("weapon/{target}/fire_damage", 0, 30f, variant: 1), row, Config);
        Assert.Equal([(0, (byte)1), (1, (byte)1)], linked.Select(e => ((int)e.Target, e.Variant)));
        // a copy the twin does not have is left out
        var only = TuneTwins.LinkedVariant(At("weapon/{target}/fire_damage", 0, 30f, variant: 2), row, Config);
        Assert.Equal([(0, (byte)2)], only.Select(e => ((int)e.Target, e.Variant)));
        // a base entry is linked as before; a global entry alone
        Assert.Equal(2, TuneTwins.LinkedVariant(At("weapon/{target}/fire_damage", 0, 30f), row, Config).Count);
        var global = new TuneEntry(Row("body/marine/health_max").Id, G, B, 200f);
        Assert.Equal([global], TuneTwins.LinkedVariant(global, Row("body/marine/health_max"), Config));
    }

    [Fact]
    public void Every_item_record_with_perk_copies_has_rows_that_TunePerks_walks()
    {
        // every config record with a Variants list of perk copies
        var types = typeof(SimConfig).Assembly.GetTypes()
            .Where(t => t.GetProperty("Variants", BindingFlags.Public | BindingFlags.Instance) is { } p && p.PropertyType.IsGenericType
                && p.PropertyType.GetGenericArguments()[0] is { IsGenericType: true } a && a.GetGenericTypeDefinition() == typeof(UpgradeVariant<>))
            .Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(["JumpPackSpec", "MeleeCombo", "ThrownSpec", "WeaponSpec"], types);

        // weapons and thrown items: their copies are walked (rows over melee combos and jump packs come with M3a and M3c; TunePerks walks every list row with perk variants,
        // so they are walked as soon as they exist: the integration check below holds them to it)
        Assert.NotEmpty(TunePerks.SlotsOf(Config, TuneCatalog.Default, Perk("p_dmg")));
        Assert.NotEmpty(TunePerks.SlotsOf(Config, TuneCatalog.Default, Perk("p_favor")));
        var walked = TuneCatalog.Default.Rows.Where(r => r.IsList && r.VariantNames is not null).Select(r => r.Key.Split('/')[0]).ToHashSet();
        Assert.Contains("weapon", walked);
        Assert.Contains("thrown", walked);
        Assert.Contains("perkpierce", walked);
        // M3 integration: the melee combo (M3a) and jump-pack (M3c) rows are walked too
        Assert.Contains("strike", walked);
        Assert.Contains("charge", walked);
        Assert.Contains("jumppack", walked);
    }

    // ---- ResolveEdit: an item is its list and target ----

    [Fact]
    public void An_edit_reverts_only_the_slots_of_the_same_list_and_target_as_the_entry_it_would_lose()
    {
        // two lists on one tab over the same targets: alpha (damage, range: damage at most range / 10) and beta (cooldown)
        static TuneRow R(ushort id, string key, Func<WeaponSpec, float> get, Func<WeaponSpec, float, WeaponSpec> set) => new(id, key, TuneTab.Perks, key, "", 0f, 10000f, 0f, TuneTiming.Live)
        {
            Get = (c, t, _) => get(c.Weapons[t]),
            Set = (c, t, _, v) => c with { Weapons = c.Weapons.Select((w, i) => i == t ? set(w, v) : w).ToArray() },
            TargetNames = TuneCatalog.WeaponNames,
        };
        var alphaDamage = R(901, "alpha/{target}/damage", w => w.Damage, (w, v) => w with { Damage = v }) with { Relation = (c, t, _) => c.Weapons[t].Damage <= c.Weapons[t].MaxRange / 10f };
        var alphaRange = R(902, "alpha/{target}/range", w => w.MaxRange, (w, v) => w with { MaxRange = v });
        var beta = R(903, "beta/{target}/cooldown", w => w.ShotCooldown, (w, v) => w with { ShotCooldown = v });
        var cat = TuneCatalog.Of(1, [alphaDamage, alphaRange, beta]);
        var c = Config;

        var live = TuningSet.FromEntries([new TuneEntry(901, 0, B, 24f)]);   // range 250: damage at most 25
        var wanted = live.With(new TuneEntry(902, 0, B, 200f)).With(new TuneEntry(903, 0, B, 0.3f));   // range 200 would lose the damage entry; the cooldown is another list's
        var r = TuningApply.ResolveEdit(c, live, wanted, [(902, 0, B), (903, 0, B)], cat);
        Assert.Equal([(ushort)902], r.Dropped.Select(d => d.Entry.Row));
        Assert.True(r.Result.Applied.TryGet(903, 0, B, out float cd) && cd == 0.3f);
        Assert.True(r.Result.Applied.TryGet(901, 0, B, out float dmg) && dmg == 24f);
    }
}
