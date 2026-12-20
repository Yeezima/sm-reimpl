using System.Text;
using SmNet;
using SmSim;
using Xunit;

namespace SmNet.Tests.Tuning;

/// <summary>
/// tuning-panel M3-P (plan m3-architect.md section 2 "M3-P"; decision 2026-12-20 "D-pad left/right"): the panel model for the M3 tabs on a synthetic catalog and synthetic configs (no install data):
/// several item lists on one tab (strikes and charges), the Perks tab's projection of perk copies (synthetic slots), the pad's item picking and its walk to UNLINK / LINK and the top bar, the
/// NEXT RELOAD / NEXT DEATH tags, the equipment labels under the game's names (N16), the private export folder for test runs (N17), the server's refusal text within the developer state (N12), and
/// the panel's own texts within the front end's five-word rule (the text audit, fixed rather than exempted).
/// </summary>
public class TuningPanelM3Tests
{
    // ---- a synthetic Melee & actions tab: strikes (composite targets) and charges, two lists on one tab, plus a global row ----

    static readonly string[] Strikes = [TuneTargets.Compose("sm_test_sword", "light1"), TuneTargets.Compose("sm_test_sword", "light2"), TuneTargets.Compose("csm_test_sword", "light1"), TuneTargets.Compose("csm_test_sword", "light2")];
    static readonly string[] Charges = ["sm_test_sword", "csm_test_sword"];

    const ushort StrikeDamage = 700, StrikeReach = 701, StrikeHit = 702, ChargeDamage = 720, KickPush = 750, GunDamage = 300;

    static TuneRow ListRow(ushort id, string kind, string field, string label, TuneTab tab, string[] names, float baseValue, bool advanced = false, TuneTiming timing = TuneTiming.NextAction) =>
        new(id, kind + "/{target}/" + field, tab, label, "health points", 0f, 1000f, 0f, timing)
        {
            Get = (_, t, v) => baseValue + t + (v == TuneEntry.BaseVariant ? 0f : 100f + v),
            Set = (c, _, _, _) => c,
            TargetNames = _ => names,
            VariantNames = (_, _) => ["up_a", "up_b"],
            Advanced = advanced,
        };

    static TuneCatalog MeleeCatalog() => TuneCatalog.Of(1,
    [
        ListRow(StrikeDamage, "strike", "damage_primary", "Damage", TuneTab.MeleeActions, Strikes, 60f),
        ListRow(StrikeReach, "strike", "reach_lunge", "Lunge distance", TuneTab.MeleeActions, Strikes, 1.5f),
        ListRow(StrikeHit, "strike", "hit_time", "Hit time", TuneTab.MeleeActions, Strikes, 0.3f, advanced: true),
        ListRow(ChargeDamage, "charge", "damage_primary", "Charge damage", TuneTab.MeleeActions, Charges, 200f),
        new TuneRow(KickPush, "melee/kick_push", TuneTab.MeleeActions, "Kick push", "x", 0f, 5f, 0f, TuneTiming.NextAction) { Get = (_, _, _) => 0.4f, Set = (c, _, _, _) => c },
        ListRow(GunDamage, "weapon", "fire_damage", "Damage per shot", TuneTab.Weapons, ["sm_test_gun", "csm_test_gun"], 20f, timing: TuneTiming.Live),
    ]);

    static readonly SimConfig C = new() { Perks = [new PerkSpec("perk_test_none", null, PerkKind.Class, 1), new PerkSpec("perk_test_rounds", "up_a", PerkKind.Weapon, 1)] };

    [Fact]
    public void A_tab_with_two_lists_lists_both_in_catalog_order_with_composite_labels()
    {
        var m = new TuningPanelModel(MeleeCatalog()) { Tab = TuneTab.MeleeActions };
        var items = m.ItemList(C);
        Assert.Equal(["strike", "strike", "charge", ""], items.Select(i => i.List));
        Assert.Equal([0, 1, 0, TuningPanelModel.GeneralItem], items.Select(i => i.Target));
        Assert.Equal(["Test sword: light 1", "Test sword: light 2", "Test sword", "All melee & actions"], items.Select(i => i.Label));
        Assert.Equal([2], items[0].Twins);   // the Chaos strike of the same part is the twin, not the Chaos sword's other strike
        Assert.Equal([1], items[2].Twins);
        Assert.Equal("TEST SWORD: LIGHT 1  (Loyalist; Chaos twin: Chaos test sword, light 1)", m.ItemHeading(items[0], C));
        Assert.Equal("TEST SWORD  (Loyalist; Chaos twin: Chaos test sword)", m.ItemHeading(items[2], C));
    }

    [Fact]
    public void The_view_shows_only_the_picked_lists_rows_and_counts_changes_per_list()
    {
        var m = new TuningPanelModel(MeleeCatalog()) { Tab = TuneTab.MeleeActions };
        var items = m.ItemList(C);
        m.Select(items[2]);   // the charge of target 0: the strike list also has a target 0
        var rows = m.View(C, TuningSet.Empty).SelectMany(g => g.Rows).ToList();
        Assert.Equal([ChargeDamage], rows.Select(r => r.Row.Id));
        m.Select(items[0]);
        Assert.Equal([StrikeDamage, StrikeReach], m.View(C, TuningSet.Empty).SelectMany(g => g.Rows).Select(r => r.Row.Id));
        Assert.Equal(["DAMAGE", "REACH"], m.View(C, TuningSet.Empty).Select(g => g.Heading));

        var live = TuningSet.Empty.With(new TuneEntry(StrikeDamage, 0, TuneEntry.BaseVariant, 75f)).With(new TuneEntry(StrikeDamage, 2, TuneEntry.BaseVariant, 75f));
        Assert.Equal(2, m.ChangedInItem(items[0], items, live, C));   // the strike and its Chaos twin, listed under one entry
        Assert.Equal(0, m.ChangedInItem(items[2], items, live, C));   // the charge of target 0 is another list
        Assert.Equal(0, m.ChangedInItem(items[3], items, live, C));
        Assert.Equal(2, m.ChangedIn(TuneTab.MeleeActions, live));

        // a selection that is no longer listed falls back to the first item
        m.Select(new TuneItem(9, "", "", []) { List = "strike" });
        Assert.Null(m.SelectedItem(C));
    }

    [Fact]
    public void Unlinking_a_strike_group_does_not_unlink_the_charge_of_the_same_wargear()
    {
        var m = new TuningPanelModel(MeleeCatalog()) { Tab = TuneTab.MeleeActions };
        var items = m.ItemList(C);
        m.Select(items[0]);
        var damage = m.View(C, TuningSet.Empty).First(g => g.Heading == "DAMAGE");
        Assert.True(damage.Linked);
        m.SetLinked(damage, false, C, TuningSet.Empty);
        items = m.ItemList(C);
        Assert.Equal(["Test sword: light 1", "Test sword: light 2", "Chaos test sword, light 1", "Test sword", "All melee & actions"], items.Select(i => i.Label));
        m.Select(items.Single(i => i.List == "charge"));
        var charge = m.View(C, TuningSet.Empty).Single();
        Assert.True(charge.Linked);
        var row = charge.Rows.Single();
        Assert.Equal(2, m.EditsFor(row, 250f, C).Count);   // still linked: the Chaos charge too
    }

    // ---- Perks: perk copies projected from the item rows (synthetic slots; TunePerks fills them in M3b) ----

    static TuningPanelModel PerksModel(TuneCatalog catalog) => new(catalog)
    {
        Tab = TuneTab.Perks,
        TunablePerks = (_, _) => [1],
        PerkSlots = (_, cat, perk) => perk == 1
            ? [new TunePerkSlot(cat.Row(GunDamage)!, 0, 0, "Test gun"), new TunePerkSlot(cat.Row(StrikeDamage)!, 0, 1, "Test sword: light 1")]
            : [],
    };

    [Fact]
    public void Perks_tab_lists_each_tunable_perk_and_shows_its_copies_by_item()
    {
        var catalog = MeleeCatalog();
        var m = PerksModel(catalog);
        var items = m.ItemList(C);
        var perk = Assert.Single(items);
        Assert.Equal(TuningPanelModel.PerkList, perk.List);
        Assert.Equal(1, perk.Target);
        Assert.Equal(Perks.NameOf(C.Perks[1]), perk.Label);
        m.Select(perk);
        var view = m.View(C, TuningSet.Empty);
        Assert.Equal(["TEST GUN", "TEST SWORD: LIGHT 1"], view.Select(g => g.Heading));
        var gun = view[0].Rows.Single();
        Assert.Equal((byte)0, gun.Variant);
        Assert.Equal(120f, gun.Value);   // the row's value at the variant (synthetic: 20 + 100)
        Assert.Equal(TuneTab.Perks, gun.ShownTab);
        Assert.Equal(["csm_test_gun"], view[0].Twins);   // the twin's copy for the same perk (TuneTwins.LinkedVariant, matched by upgrades)
        Assert.True(view[0].Linked);
        Assert.Equal([new TuneEntry(GunDamage, 0, 0, 130f), new TuneEntry(GunDamage, 1, 0, 130f)], m.EditsFor(gun, 130f, C));
        m.SetLinked(view[0], false, C, TuningSet.Empty);
        Assert.Equal([new TuneEntry(GunDamage, 0, 0, 130f)], m.EditsFor(m.View(C, TuningSet.Empty)[0].Rows.Single(), 130f, C));   // unlinked: this side alone
        var edited = TuningSet.Empty.With(new TuneEntry(GunDamage, 0, 0, 130f));
        Assert.Equal([new TuneEntry(GunDamage, 1, 0, 130f)], m.SetLinked(m.View(C, edited)[0], true, C, edited));   // linking again copies to the twin's copy

        var live = TuningSet.Empty.With(new TuneEntry(GunDamage, 0, 0, 130f));
        Assert.Equal(1, m.ChangedIn(TuneTab.Perks, live));
        Assert.Equal(0, m.ChangedIn(TuneTab.Weapons, live));   // a perk copy's edit counts under Perks, not under its item's tab
        Assert.Equal(1, m.ChangedInItem(perk, items, live, C));
        Assert.True(m.View(C, live)[0].Rows.Single().Changed);
    }

    [Fact]
    public void A_blueprint_upgrade_item_is_listed_under_its_perks_name()
    {
        var rows = TuneCatalog.Of(1, [ListRow(900, "upgrade", "taken_melee", "Melee damage taken", TuneTab.Perks, ["up_a", "up_unknown"], 1f)]);
        var m = new TuningPanelModel(rows) { Tab = TuneTab.Perks, TunablePerks = (_, _) => [] };
        var items = m.ItemList(C);
        Assert.Equal([Perks.NameOf(C.Perks[1]), TuningPanelModel.DefaultLabel("up_unknown")], items.Select(i => i.Label));
        Assert.Equal(Perks.NameOf(C.Perks[1]).ToUpperInvariant(), m.ItemHeading(items[0], C));
    }

    [Fact]
    public void Search_finds_perk_copies_and_names_the_perks_tab()
    {
        var m = PerksModel(MeleeCatalog());
        m.Tab = TuneTab.Weapons;
        m.Search = "damage per shot";
        var headings = m.View(C, TuningSet.Empty).Select(g => g.Heading).ToList();
        Assert.Contains(headings, h => h.StartsWith("PERKS - ", StringComparison.Ordinal));
        Assert.Contains(headings, h => h.StartsWith("WEAPONS - ", StringComparison.Ordinal));
    }

    [Fact]
    public void The_new_timing_tags_read_next_reload_and_next_death()
    {
        Assert.Equal("NEXT RELOAD", TuningPanelModel.TimingTag(TuneTiming.NextReload));
        Assert.Equal("NEXT DEATH", TuningPanelModel.TimingTag(TuneTiming.NextDeath));
    }

    // ---- P6: the pad (D-pad left/right picks the item; up/down walks rows, UNLINK / LINK and the top bar) ----

    [Fact]
    public void Dpad_left_and_right_step_through_every_item_of_every_list_and_wrap()
    {
        var m = new TuningPanelModel(MeleeCatalog()) { Tab = TuneTab.MeleeActions };
        var items = m.ItemList(C);
        var seen = new List<(string, int)>();
        m.Select(items[0]);
        for (int i = 0; i < items.Count; i++)
        {
            seen.Add((m.SelectedItem(C)!.List, m.SelectedItem(C)!.Target));
            Assert.True(m.StepItem(+1, C));
        }
        Assert.Equal(items.Select(i => (i.List, i.Target)), seen);
        Assert.Equal((items[0].List, items[0].Target), (m.SelectedItem(C)!.List, m.SelectedItem(C)!.Target));   // wrapped
        Assert.True(m.StepItem(-1, C));
        Assert.Equal((items[^1].List, items[^1].Target), (m.SelectedItem(C)!.List, m.SelectedItem(C)!.Target));
        m.Tab = TuneTab.BodyRegen;   // no item list: nothing to pick
        Assert.False(m.StepItem(+1, C));
    }

    [Fact]
    public void Picking_an_item_by_pad_puts_the_row_cursor_back()
    {
        var m = new TuningPanelModel(MeleeCatalog()) { Tab = TuneTab.MeleeActions };
        m.Select(m.ItemList(C)[0]);
        var stops = TunePad.Stops(m.View(C, TuningSet.Empty));
        m.Pad.Move(+1, stops);
        Assert.True(m.Pad.At >= 0);
        m.StepItem(+1, C);
        Assert.Equal(-1, m.Pad.At);
    }

    [Fact]
    public void The_up_down_walk_reaches_every_link_button_every_row_and_the_top_bar()
    {
        var m = new TuningPanelModel(MeleeCatalog()) { Tab = TuneTab.MeleeActions };
        m.Select(m.ItemList(C)[0]);
        var groups = m.View(C, TuningSet.Empty);
        var stops = TunePad.Stops(groups);
        Assert.Equal([TunePadKind.Export, TunePadKind.Import, TunePadKind.ResetAll, TunePadKind.Link, TunePadKind.Row, TunePadKind.Link, TunePadKind.Row], stops.Select(s => s.Kind));

        var pad = new TunePad();
        pad.Move(+1, stops);   // the first press lands on the first stop under the top bar
        Assert.Equal(new TunePadStop(TunePadKind.Link, 0, -1), pad.Current(stops));
        var reached = new HashSet<TunePadStop> { pad.Current(stops)!.Value };
        for (int i = 0; i < 10; i++) { pad.Move(+1, stops); reached.Add(pad.Current(stops)!.Value); }
        Assert.Equal(stops.Count - 1, pad.At);   // clamps at the last row
        for (int i = 0; i < 10; i++) { pad.Move(-1, stops); reached.Add(pad.Current(stops)!.Value); }
        Assert.Equal(0, pad.At);   // clamps at EXPORT
        Assert.Equal(stops.ToHashSet(), reached);

        var fresh = new TunePad();
        fresh.Move(-1, stops);   // the first press up lands on the top bar's last button
        Assert.Equal(TunePadKind.ResetAll, fresh.Current(stops)!.Value.Kind);

        var noTwins = TunePad.Stops(new TuningPanelModel(MeleeCatalog()) { Tab = TuneTab.MeleeActions, Item = TuningPanelModel.GeneralItem }.View(C, TuningSet.Empty));
        Assert.DoesNotContain(noTwins, s => s.Kind == TunePadKind.Link);   // a group without twins has no UNLINK / LINK stop
        Assert.Equal(TunePadKind.Row, noTwins[^1].Kind);

        for (int i = 0; i < 10; i++) pad.Move(+1, stops);
        pad.Clamp(TunePad.Stops([]));
        Assert.Equal(2, pad.At);   // only the top bar is left: the cursor stays on its last button
    }

    // ---- N16: the game's names for the blind grenade and the combat stims ----

    [Theory]
    [InlineData("sm_mp_eq_krak_grenade", "Blind grenade")]
    [InlineData("csm_mp_eq_krak_grenade", "Blind grenade")]
    [InlineData("sm_mp_eq_stimpack", "Combat stims")]
    [InlineData("csm_mp_eq_stimpack", "Combat stims")]
    [InlineData("sm_mp_eq_frag_grenade", "Frag grenade")]
    public void Equipment_labels_use_the_games_names(string name, string label) => Assert.Equal(label, TuningPanelModel.DefaultLabel(name));

    // ---- N17: a private export folder for test runs ----

    [Fact]
    public void The_export_folder_follows_the_test_run_variable()
    {
        string? before = Environment.GetEnvironmentVariable(TuneFileStore.FolderVariable);
        try
        {
            Environment.SetEnvironmentVariable(TuneFileStore.FolderVariable, null);
            string normal = TuneFileStore.DefaultFolder();
            Assert.EndsWith(Path.Combine("sm-reimpl", "tuning-configs"), normal);
            string mine = Path.Combine(Path.GetTempPath(), "sm-tuning-test-folder");
            Environment.SetEnvironmentVariable(TuneFileStore.FolderVariable, mine);
            Assert.Equal(Path.GetFullPath(mine), TuneFileStore.DefaultFolder());
            Environment.SetEnvironmentVariable(TuneFileStore.FolderVariable, "  ");
            Assert.Equal(normal, TuneFileStore.DefaultFolder());   // blank: the usual folder
        }
        finally { Environment.SetEnvironmentVariable(TuneFileStore.FolderVariable, before); }
    }

    // ---- N12: the server's refusal text fits the developer state and names every refused row ----

    static TuneRefusalPart Part(ushort row, string target, string field, string words = "conflicts with a related value") =>
        new(row, TuneEntry.BaseVariant, target, $"weapon/{target}/{field}", words);

    static readonly string[] PistolTwins = ["sm_mp_pistol_bolt_pistol", "csm_mp_pistol_bolt_pistol", "sm_mp_pistol_bolt_pistol_gold", "sm_mp_pistol_bolt_pistol_devastator"];

    [Fact]
    public void A_four_twin_refusal_is_one_part_per_row_within_the_state_text()
    {
        var parts = PistolTwins.Select(t => Part(230, t, "falloff_start")).ToList();
        string text = TuneRefusalText.Build("Not applied: ", parts, Protocol.MaxDevText);
        Assert.Equal("Not applied: weapon/sm_mp_pistol_bolt_pistol/falloff_start x4: conflicts with a related value", text);
        Assert.True(Encoding.UTF8.GetByteCount(text) <= Protocol.MaxDevText);
    }

    [Fact]
    public void Many_refused_rows_keep_the_and_more_tail_within_the_state_text()
    {
        var parts = new List<TuneRefusalPart>();
        string[] fields = ["falloff_start", "falloff_end", "fire_damage", "fire_cooldown", "ammo_clip", "ammo_reload", "hit_head"];
        for (int f = 0; f < fields.Length; f++) parts.AddRange(PistolTwins.Select(t => Part((ushort)(230 + f), t, fields[f], "outside 0 to 10")));
        string text = TuneRefusalText.Build("Not applied: ", parts, Protocol.MaxDevText);
        Assert.True(Encoding.UTF8.GetByteCount(text) <= Protocol.MaxDevText, text);
        int shown = text.Split("; ").Count(p => p.Contains(" x4: ", StringComparison.Ordinal));
        Assert.True(shown >= 1);
        Assert.EndsWith($"; and {fields.Length - shown} more", text);
        Assert.DoesNotContain("weapon/csm_", text);   // twins are folded, never listed one by one

        // two different weapons refused on one row are two parts (they are not twins)
        var two = new[] { Part(230, "sm_mp_ranged_bolter", "falloff_start"), Part(230, "sm_mp_pistol_plasma_pistol", "falloff_start") };
        Assert.Equal(2, TuneRefusalText.Build("Not applied: ", two, Protocol.MaxDevText).Split("; ").Length);
    }

    [Fact]
    public void The_panel_explains_a_folded_twin_part_by_label()
    {
        var c = new SimConfig { Weapons = [new WeaponSpec("sm_test_gun", WeaponSlot.Ranged, TriggerKind.SemiAuto, 10f, 0.2f, 10, 20, 0.6f, 150f, 150f, 150f, 1f, 1f, 1f, 0f, 0f)] };
        var catalog = TuneCatalog.Of(1, [ListRow(GunDamage, "weapon", "fire_damage", "Damage per shot", TuneTab.Weapons, ["sm_test_gun"], 20f) with { TargetNames = x => x.Weapons.Select(w => w.Name).ToArray() }]);
        Assert.Equal("Not applied: Damage per shot (Test gun) x4: outside 0 to 10; and 2 more",
            TuningPanelModel.ExplainRefusal("Not applied: weapon/sm_test_gun/fire_damage x4: outside 0 to 10; and 2 more", catalog, c));
    }

    // ---- the text audit (decision 2026-12-20: long lines fixed, not exempted) ----

    /// <summary>The front end's rule as <c>UiSelfTest.AuditBreaks</c> (client) states it: more than five words, "click" / "press" with four words or more, or five words with a bracket or colon.</summary>
    static bool AuditBreaks(string text)
    {
        int words = text.Split([' ', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries).Count(w => w.Any(char.IsLetterOrDigit));
        bool verbs = words >= 4 && System.Text.RegularExpressions.Regex.IsMatch(text.ToLowerInvariant(), @"\b(click|press)\b");
        return words > 5 || verbs || (words >= 5 && (text.Contains('(') || text.Contains(':')));
    }

    [Fact]
    public void A_charge_and_an_evade_cooldown_are_not_under_the_equipment_heading()
    {
        // M3 review P4
        Assert.Equal("CHARGE", TuningPanelModel.GroupOf(TuneCatalog.Default.Find("charge/{target}/cooldown")!));
        Assert.Equal("EVADE", TuningPanelModel.GroupOf(TuneCatalog.Default.Find("evade/{target}/cooldown_interval")!));
        Assert.Equal("CARRY AND USE", TuningPanelModel.GroupOf(TuneCatalog.Default.Find("thrown/{target}/cooldown")!));
    }

    [Fact]
    public void Every_row_label_and_group_heading_of_this_build_passes_the_text_audit_as_shown()
    {
        var bad = new List<string>();
        foreach (var row in TuneCatalog.Default.Rows)
        {
            string group = TuningPanelModel.GroupOf(row);
            string label = TuningPanelModel.ShortLabel(row, group);
            if (AuditBreaks(label)) bad.Add($"{row.Key}: label '{label}'");
            if (AuditBreaks(group)) bad.Add($"{row.Key}: group '{group}'");
            if (AuditBreaks(TuningPanelModel.ShortUnit(row.Unit))) bad.Add($"{row.Key}: unit '{row.Unit}'");
            if (TuningPanelModel.TimingTag(row.Timing) is { Length: > 0 } tag && AuditBreaks(tag)) bad.Add($"{row.Key}: tag '{tag}'");
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Theory]
    [InlineData("Hip fire: recoil (view climb per shot)", "SPREAD, HIP FIRE", "Recoil")]
    [InlineData("Charge stage 1: move speed while charging", "CHARGE STAGE 1", "Move speed while charging")]
    [InlineData("Stim: use blocks the weapon for", "STIM", "Use blocks the weapon for")]
    [InlineData("Damage per shot", "FIRE", "Damage per shot")]
    [InlineData("Braced: time between shots", "BRACED", "Time between shots")]
    // labels of the other M3 families (M3d, M3e) as their branches first wrote them (the fallback): within the rule whatever their heading
    [InlineData("Long Shot: a weapon kill from at least", "REWARDS", "Long Shot")]
    [InlineData("Savior: the opponent hurt a teammate within", "REWARDS", "Savior")]
    [InlineData("Rapid Deployment: spawn room and Teleport Homer time", "RAPID DEPLOYMENT", "Spawn room and Teleport Homer")]
    [InlineData("Rapid Deployment: control point time", "RAPID DEPLOYMENT", "Control point time")]
    [InlineData("Pickups: ground searched below a death", "PICKUPS", "Ground searched below a death")]
    [InlineData("Control point spawn: extra wait", "SPAWN", "Control point spawn")]
    // the M3d labels as reworded at integration (M3-P handoff): shown whole, no fallback
    [InlineData("Savior window", "REWARDS", "Savior window")]
    [InlineData("Long Shot distance", "REWARDS", "Long Shot distance")]
    [InlineData("Rapid Deployment: home and Homer spawn", "RAPID DEPLOYMENT", "Home and Homer spawn")]
    [InlineData("Control point extra wait", "SPAWN", "Control point extra wait")]
    [InlineData("Light melee flinch: extra scatter", "LIGHT MELEE FLINCH", "Extra scatter")]
    [InlineData("Smoke: cloud centre above the blast", "SMOKE", "Cloud centre above the blast")]
    public void A_row_label_drops_what_its_heading_says(string label, string group, string shown)
    {
        string got = TuningPanelModel.ShortLabel(new TuneRow(1, "x/y", TuneTab.Weapons, label, "", 0f, 1f, 0f, TuneTiming.Live) { Get = (_, _, _) => 0f }, group);
        Assert.Equal(shown, got);
        Assert.False(AuditBreaks(got));
    }

    [Theory]
    [InlineData("s (at most the respawn time)", "s")]
    [InlineData("x (respawn time + extra)", "x (respawn time + extra)")]
    [InlineData("health points", "health points")]
    public void A_unit_past_the_rule_loses_its_bracket(string unit, string shown) => Assert.Equal(shown, TuningPanelModel.ShortUnit(unit));

    [Fact]
    public void The_panels_own_texts_pass_the_text_audit()
    {
        var texts = new List<string>();
        texts.AddRange(TuningPanelModel.TitleParts);
        texts.AddRange(TuningPanelModel.FooterNotes);
        foreach (var tab in TuningPanelModel.Tabs)
        {
            texts.Add(TuningPanelModel.TabName(tab) + " (12)");
            texts.AddRange(TuningPanelModel.TabNote(tab));
        }
        texts.AddRange(TuningPanelModel.SearchNote);
        foreach (int n in new[] { 0, 1, 7 }) texts.Add(TuningPanelModel.CountText(n));
        foreach (var twins in new[] { new[] { "Chaos bolter" }, new[] { "Chaos bolt pistol devastator" }, new[] { "a", "b", "c" } })
            foreach (bool linked in new[] { true, false }) texts.Add(TuningPanelModel.LinkLine(twins, linked));
        var m = new TuningPanelModel(MeleeCatalog()) { Tab = TuneTab.MeleeActions };
        foreach (var item in m.ItemList(C))
        {
            var (head, side) = m.ItemHeadingShort(item, C);
            texts.Add(head);
            texts.Add(side);
            texts.Add(item.Label);   // the change count is its own label beside the name
        }
        foreach (bool inSync in new[] { true, false })
            foreach (bool live in new[] { true, false })
                foreach (bool edit in new[] { true, false })
                {
                    var parts = TuningPanelModel.FooterParts(new StubLink { Live = live, InSync = inSync, CanEdit = edit, Audience = "1 player and 3 bots", Status = "waiting for the beacon" });
                    texts.Add(parts.Sync);
                    texts.Add(parts.Audience);
                }
        var bad = texts.Where(t => t.Length > 0 && AuditBreaks(t)).ToList();
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    sealed class StubLink : ITuneLink
    {
        public bool Live { get; init; }
        public bool InSync { get; init; }
        public bool CanEdit { get; init; }
        public string Audience { get; init; } = "";
        public string Status { get; init; } = "";
        public bool TuneLive => Live;
        public SimConfig TuneBaseline { get; } = new();
        public TuningSet TuneSet => TuningSet.Empty;
        public bool TuneInSync => InSync;
        public string TuneStatus => Status;
        public string TuneRefusal => "";
        public string TuneAudience => Audience;
        public bool TuneCanEdit => CanEdit;
        public void SendTuneApply(IReadOnlyList<TuneEntry> entries) { }
        public void SendTuneReset(IReadOnlyList<TuneEntry> slots) { }
        public void SendTuneResetAll() { }
    }
}
