using SmNet;
using SmSim;
using Xunit;

namespace SmNet.Tests.Tuning;

/// <summary>
/// tuning-panel M1-T3: the panel model (<see cref="TuningPanelModel"/>) and the F7 tools menu (<see cref="ToolsMenuModel"/>), on synthetic configs and a synthetic catalog (no install data):
/// search, Changed only, Advanced hiding hit time and duration rows, the twin link writing both twins, read-only mirrors not editable, and the menu's F7 / Esc / pick / gating rules.
/// </summary>
public class TuningPanelModelTests
{
    static WeaponSpec Weapon(string name, float damage) =>
        new(name, WeaponSlot.Ranged, TriggerKind.SemiAuto, damage, 0.2f, 10, 20, 0.6f, 150f, 150f, 150f, 1f, 1f, 1f, 0f, 0f);

    /// <summary>A config with a Loyalist / Chaos twin pair, a relic twin and an unrelated weapon (synthetic names and values).</summary>
    static SimConfig Config() => new()
    {
        Weapons = [Weapon("sm_test_gun", 10f), Weapon("csm_test_gun", 10f), Weapon("sm_test_gun_gold", 10f), Weapon("sm_other_gun", 5f)],
    };

    static IReadOnlyList<string> Names(SimConfig c) => c.Weapons.Select(w => w.Name).ToArray();

    const ushort DamageId = 300, CooldownId = 301, SwingId = 302, HealthId = 1, MirrorId = 100;

    /// <summary>Body rows (global), a mirror, two weapon list rows and one Advanced weapon row.</summary>
    static TuneCatalog Catalog()
    {
        static SimConfig SetWeapon(SimConfig c, int t, Func<WeaponSpec, WeaponSpec> f)
        {
            var list = c.Weapons.ToArray();
            list[t] = f(list[t]);
            return c with { Weapons = list };
        }
        var core = TuneCatalog.Default.Rows.Where(r => r.Id is HealthId or 4 or MirrorId);
        TuneRow WeaponRow(ushort id, string field, string label, bool advanced, Func<WeaponSpec, float> get, Func<WeaponSpec, float, WeaponSpec> set) =>
            new(id, "weapon/{target}/" + field, TuneTab.Weapons, label, "s", 0f, 1000f, 0f, TuneTiming.NextAction)
            {
                Get = (c, t, _) => get(c.Weapons[t]),
                Set = (c, t, _, v) => SetWeapon(c, t, w => set(w, v)),
                TargetNames = Names,
                Advanced = advanced,
            };
        return TuneCatalog.Of(1, core.Concat(
        [
            WeaponRow(DamageId, "damage_per_round", "Damage per round", false, w => w.Damage, (w, v) => w with { Damage = v }),
            WeaponRow(CooldownId, "fire_cooldown", "Shot cooldown", false, w => w.ShotCooldown, (w, v) => w with { ShotCooldown = v }),
            WeaponRow(SwingId, "hit_time", "Hit time", true, w => w.ReloadTime, (w, v) => w with { ReloadTime = v }),
        ]));
    }

    // ---- panel model ----

    [Fact]
    public void Body_tab_lists_health_and_armour_groups_with_originals()
    {
        var c = Config();
        var m = new TuningPanelModel(Catalog()) { Tab = TuneTab.BodyRegen };
        var view = m.View(c, TuningSet.Empty);
        Assert.Equal(["HEALTH", "ARMOUR"], view.Select(g => g.Heading));
        var health = view[0].Rows.Single();
        Assert.Equal(c.HealthMax, health.Value);
        Assert.Equal(c.HealthMax, health.Original);
        Assert.False(health.Changed);
        Assert.Equal("NEXT SPAWN", TuningPanelModel.TimingTag(health.Row.Timing));
    }

    [Fact]
    public void Search_covers_every_tab_and_names_the_tab()
    {
        var c = Config();
        var m = new TuningPanelModel(Catalog()) { Tab = TuneTab.Scoring, Search = "armour" };
        var view = m.View(c, TuningSet.Empty);
        var g = Assert.Single(view);
        Assert.StartsWith("BODY & REGEN - ARMOUR", g.Heading);
        m.Search = "damage per";   // a list row: every target matches, not only the selected item
        Assert.Equal(4, m.View(c, TuningSet.Empty).SelectMany(x => x.Rows).Count());
        m.Search = "no such value";
        Assert.Empty(m.View(c, TuningSet.Empty));
    }

    [Fact]
    public void Changed_only_keeps_edited_rows_and_counts_them_per_tab()
    {
        var c = Config();
        var m = new TuningPanelModel(Catalog()) { Tab = TuneTab.BodyRegen, ChangedOnly = true };
        Assert.Empty(m.View(c, TuningSet.Empty));
        var live = TuningSet.Empty.With(new TuneEntry(HealthId, TuneEntry.GlobalTarget, TuneEntry.BaseVariant, c.HealthMax + 50f));
        var row = Assert.Single(m.View(c, live).SelectMany(g => g.Rows));
        Assert.True(row.Changed);
        Assert.Equal(c.HealthMax + 50f, row.Value);
        Assert.Equal(c.HealthMax, row.Original);
        Assert.Equal(1, m.ChangedIn(TuneTab.BodyRegen, live));
        Assert.Equal(0, m.ChangedIn(TuneTab.Weapons, live));
        Assert.Equal(1, TuningPanelModel.ChangedCount(live));
    }

    [Fact]
    public void Advanced_hides_hit_time_rows_until_switched_on_and_changed_only_still_lists_them()
    {
        var c = Config();
        var m = new TuningPanelModel(Catalog()) { Tab = TuneTab.Weapons, Item = 0 };
        Assert.DoesNotContain(m.View(c, TuningSet.Empty).SelectMany(g => g.Rows), r => r.Row.Id == SwingId);
        m.Advanced = true;
        var view = m.View(c, TuningSet.Empty);
        var adv = view.Last();
        Assert.True(adv.Advanced);
        Assert.EndsWith(TuningPanelModel.AdvancedHeading, adv.Heading);
        Assert.Equal(SwingId, Assert.Single(adv.Rows).Row.Id);
        Assert.All(view.SkipLast(1), g => Assert.False(g.Advanced));   // the Advanced box comes after the item's normal groups

        // an edit inside a hidden Advanced group still counts and is listed by Changed only
        m.Advanced = false;
        var live = TuningSet.Empty.With(new TuneEntry(SwingId, 0, TuneEntry.BaseVariant, 0.9f));
        Assert.Equal(1, m.ChangedIn(TuneTab.Weapons, live));
        m.ChangedOnly = true;
        Assert.Equal(SwingId, Assert.Single(m.View(c, live).SelectMany(g => g.Rows)).Row.Id);
    }

    [Fact]
    public void A_list_tab_shows_the_selected_item_only()
    {
        var c = Config();
        var m = new TuningPanelModel(Catalog()) { Tab = TuneTab.Weapons, Item = 3 };
        Assert.Equal(Names(c), m.Items(c));
        Assert.All(m.View(c, TuningSet.Empty).SelectMany(g => g.Rows), r => Assert.Equal((ushort)3, r.Target));
        m.Tab = TuneTab.BodyRegen;
        Assert.Empty(m.Items(c));
    }

    [Fact]
    public void Linked_edit_writes_every_twin_and_unlinked_edit_writes_one()
    {
        var c = Config();
        var m = new TuningPanelModel(Catalog()) { Tab = TuneTab.Weapons, Item = 0 };
        var group = m.View(c, TuningSet.Empty).First(g => g.Rows.Any(r => r.Row.Id == DamageId));
        Assert.True(group.Linked);
        Assert.Equal(["csm_test_gun", "sm_test_gun_gold"], group.Twins);
        var row = group.Rows.First(r => r.Row.Id == DamageId);

        var edits = m.EditsFor(row, 12f, c);
        Assert.Equal([(ushort)0, (ushort)1, (ushort)2], edits.Select(e => e.Target));
        Assert.All(edits, e => Assert.Equal(12f, e.Value));
        Assert.Equal(3, m.ResetsFor(row, c).Count);

        // unlinking keeps each twin's values (no edits) and the next edit is this side's only
        Assert.Empty(m.SetLinked(group, false, c, TuningSet.Empty));
        Assert.False(m.View(c, TuningSet.Empty).First(g => g.Rows.Any(r => r.Row.Id == DamageId)).Linked);
        Assert.Equal([(ushort)0], m.EditsFor(row, 12f, c).Select(e => e.Target));

        // the other weapon has no twins: always one entry
        m.Item = 3;
        var other = m.View(c, TuningSet.Empty).SelectMany(g => g.Rows).First(r => r.Row.Id == DamageId);
        Assert.Empty(TuningPanelModel.TwinNames(other, c));
        Assert.Single(m.EditsFor(other, 7f, c));
    }

    [Fact]
    public void Linking_again_copies_the_shown_side_to_its_twins()
    {
        var c = Config();
        var m = new TuningPanelModel(Catalog()) { Tab = TuneTab.Weapons, Item = 0 };
        var group = m.View(c, TuningSet.Empty).First(g => g.Rows.Any(r => r.Row.Id == DamageId));
        m.SetLinked(group, false, c, TuningSet.Empty);
        var live = TuningSet.Empty.With(new TuneEntry(DamageId, 0, TuneEntry.BaseVariant, 15f)).With(new TuneEntry(DamageId, 1, TuneEntry.BaseVariant, 20f));
        group = m.View(c, live).First(g => g.Rows.Any(r => r.Row.Id == DamageId));
        var copy = m.SetLinked(group, true, c, live);
        Assert.Equal([(1, 15f), (2, 15f)], copy.Where(e => e.Row == DamageId).Select(e => ((int)e.Target, e.Value)));
        Assert.DoesNotContain(copy, e => e.Row == CooldownId);   // equal already: nothing to send
        Assert.Empty(m.SetLinked(group, true, c, live));   // already linked
    }

    [Fact]
    public void Read_only_mirrors_cannot_be_edited_or_reset()
    {
        var c = Config();
        var m = new TuningPanelModel(Catalog()) { Tab = TuneTab.Scoring };
        var g = Assert.Single(m.View(c, TuningSet.Empty));
        Assert.Equal(TuningPanelModel.HostRulesHeading, g.Heading);
        var mirror = Assert.Single(g.Rows);
        Assert.False(mirror.Editable);
        Assert.Equal("NEXT MATCH", TuningPanelModel.TimingTag(mirror.Row.Timing));
        Assert.Throws<InvalidOperationException>(() => m.EditsFor(mirror, 1f, c));
        Assert.Empty(m.ResetsFor(mirror, c));
        Assert.Equal(TuneRefusal.ReadOnly, TuningPanelModel.Check(mirror, 1f, c));
    }

    [Fact]
    public void Values_are_checked_and_formatted()
    {
        var c = Config();
        var m = new TuningPanelModel(Catalog()) { Tab = TuneTab.BodyRegen };
        var health = m.View(c, TuningSet.Empty)[0].Rows[0];
        Assert.Equal(TuneRefusal.None, TuningPanelModel.Check(health, 150f, c));
        Assert.Equal(TuneRefusal.OutOfRange, TuningPanelModel.Check(health, 0f, c));
        Assert.Equal(TuneRefusal.NotFinite, TuningPanelModel.Check(health, float.NaN, c));
        Assert.Contains("outside", TuningPanelModel.Words(TuneRefusal.OutOfRange, health.Row));
        Assert.Equal("2.5", TuningPanelModel.Format(health.Row, 2.5f));
        Assert.Equal("0.333", TuningPanelModel.Format(health.Row, 1f / 3f));
    }

    [Fact]
    public void Default_catalog_body_tab_has_its_six_rows_and_scoring_only_mirrors()
    {
        var c = new SimConfig();
        var m = new TuningPanelModel(TuneCatalog.Default) { Tab = TuneTab.BodyRegen };
        Assert.Equal(6, m.View(c, TuningSet.Empty).Sum(g => g.Rows.Count));
        m.Tab = TuneTab.Scoring;
        Assert.All(m.View(c, TuningSet.Empty).SelectMany(g => g.Rows), r => Assert.False(r.Editable));
    }

    [Fact]
    public void Local_preview_link_holds_edits_without_sending()
    {
        var c = Config();
        var link = new LocalTuneLink(c);
        Assert.False(link.TuneLive);
        link.SendTuneApply([new TuneEntry(HealthId, TuneEntry.GlobalTarget, TuneEntry.BaseVariant, c.HealthMax + 1f), new TuneEntry(HealthId, TuneEntry.GlobalTarget, TuneEntry.BaseVariant, -5f)]);
        Assert.Equal(c.HealthMax + 1f, Assert.Single(link.TuneSet.Entries).Value);   // the out-of-range entry is dropped
        link.SendTuneReset([new TuneEntry(HealthId, TuneEntry.GlobalTarget, TuneEntry.BaseVariant, 0f)]);
        Assert.True(link.TuneSet.IsEmpty);
    }

    [Fact]
    public void File_store_exports_changed_values_only_and_imports_the_same_set()
    {
        var c = new SimConfig();
        string dir = Path.Combine(Path.GetTempPath(), "sm-tuning-store-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new TuneFileStore(dir, "test", "test");
            Assert.Empty(store.List());
            var set = TuningSet.Empty.With(new TuneEntry(HealthId, TuneEntry.GlobalTarget, TuneEntry.BaseVariant, c.HealthMax + 10f));
            string a = store.Export(set, c), b = store.Export(set, c);
            Assert.NotEqual(a, b);   // never overwrites
            Assert.Equal(2, store.List().Count);
            string text = File.ReadAllText(Path.Combine(dir, a));
            Assert.Contains("body/marine/health_max", text);
            Assert.DoesNotContain("armour", text);   // only the changed value, no original values
            var back = store.Import(a, c, out string note);
            Assert.NotNull(back);
            Assert.Equal(set.Hash, back!.Hash);
            Assert.Equal("", note);
            Assert.Null(store.Import("missing.json", c, out string why));
            Assert.NotEqual("", why);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    // ---- F7 tools menu ----

    static string? AllOpen(ToolWindow _) => null;
    static string? NoDevTools(ToolWindow w) => w == ToolWindow.Sound ? null : "needs a --dev-tools server";

    [Fact]
    public void F7_opens_the_menu_and_a_pick_shows_one_window()
    {
        var m = new ToolsMenuModel();
        Assert.False(m.TakesInput);
        m.PressF7(AllOpen);
        Assert.True(m.MenuOpen);
        Assert.True(m.TakesInput);
        Assert.True(m.Pick(ToolWindow.Cancel, AllOpen));
        Assert.False(m.MenuOpen);
        Assert.Equal(ToolWindow.Cancel, m.Shown);
        Assert.True(m.TakesInput);
        Assert.False(m.Pick(ToolWindow.Sound, AllOpen));   // the menu is closed: no pick
    }

    [Fact]
    public void F7_inside_a_window_returns_to_the_menu_and_F7_or_Esc_goes_back_to_that_window()
    {
        var m = new ToolsMenuModel();
        m.PressF7(AllOpen);
        m.Pick(ToolWindow.Tuning, AllOpen);
        m.PressF7(AllOpen);
        Assert.True(m.MenuOpen);
        Assert.Equal(ToolWindow.None, m.Shown);
        Assert.Equal(ToolWindow.Tuning, m.Behind);
        Assert.Equal("open", m.Status(ToolWindow.Tuning, AllOpen));
        Assert.Equal(0, m.Focus);
        m.PressF7(AllOpen);
        Assert.Equal(ToolWindow.Tuning, m.Shown);
        m.PressF7(AllOpen);
        m.PressEscape();
        Assert.Equal(ToolWindow.Tuning, m.Shown);
        Assert.False(m.MenuOpen);
        m.PressEscape();   // Esc in a window closes it
        Assert.Equal(ToolWindow.None, m.Shown);
        Assert.False(m.TakesInput);
        m.PressF7(AllOpen);
        Assert.Equal("last open", m.Status(ToolWindow.Tuning, AllOpen));
        m.PressEscape();   // Esc in a menu opened from the game: back to the game
        Assert.False(m.TakesInput);
    }

    [Fact]
    public void Picking_from_the_menu_over_a_window_switches_windows()
    {
        var m = new ToolsMenuModel();
        m.PressF7(AllOpen);
        m.Pick(ToolWindow.Sound, AllOpen);
        m.PressF7(AllOpen);
        Assert.True(m.Pick(ToolWindow.Cancel, AllOpen));
        Assert.Equal(ToolWindow.Cancel, m.Shown);
        Assert.Equal(ToolWindow.None, m.Behind);
        m.PressEscape();
        Assert.False(m.TakesInput);
    }

    [Fact]
    public void Without_dev_tools_only_sound_mix_can_be_picked_or_focused()
    {
        var m = new ToolsMenuModel();
        m.PressF7(NoDevTools);
        Assert.Equal(2, m.Focus);
        Assert.False(m.Pick(ToolWindow.Tuning, NoDevTools));
        Assert.False(m.Pick(ToolWindow.Cancel, NoDevTools));
        Assert.Equal("needs a --dev-tools server", m.Status(ToolWindow.Tuning, NoDevTools));
        m.MoveFocus(1, NoDevTools);
        Assert.Equal(2, m.Focus);   // nothing else can take the focus
        Assert.True(m.PickFocused(NoDevTools));
        Assert.Equal(ToolWindow.Sound, m.Shown);
    }

    [Fact]
    public void Focus_wraps_and_skips_blocked_rows()
    {
        var m = new ToolsMenuModel();
        string? CancelBlocked(ToolWindow w) => w == ToolWindow.Cancel ? "blocked" : null;
        m.PressF7(CancelBlocked);
        Assert.Equal(0, m.Focus);
        m.MoveFocus(1, CancelBlocked);
        Assert.Equal(2, m.Focus);
        m.MoveFocus(1, CancelBlocked);
        Assert.Equal(0, m.Focus);
        m.MoveFocus(-1, CancelBlocked);
        Assert.Equal(2, m.Focus);
    }

    /// <summary>
    /// The client's input guard sees the tools (lead 62's condition for folding them into <c>TunerOpen</c>): <c>PickerBusy</c> includes <c>TunerOpen</c>, <c>TunerOpen</c> includes
    /// <see cref="ToolsMenuModel.TakesInput"/>, F7 goes to the tools menu first, and F8 opens nothing in a match any more (only the Musou kit view's own F8 remains).
    /// </summary>
    [Fact]
    public void Client_input_guard_includes_the_tools_menu_and_F8_is_freed()
    {
        string client = Path.Combine(HudRedrawTests.RepoRoot(), "client");
        string loadout = File.ReadAllText(Path.Combine(client, "NetworkView.Loadout.cs"));
        string tuner = File.ReadAllText(Path.Combine(client, "NetworkView.SoundTuner.cs"));
        string cancel = File.ReadAllText(Path.Combine(client, "NetworkView.CancelEditor.cs"));
        Assert.Matches(@"bool busy = [^;]*\bTunerOpen\b", loadout);
        Assert.Matches(@"bool TunerOpen => [^;]*_tools\.TakesInput", tuner);
        Assert.Matches(@"bool SoundTunerInput\(InputEvent e\)\s*\{\s*if \(ToolsMenuInput\(e\)\) return true;", tuner);
        Assert.DoesNotContain("Key.F7", tuner);
        Assert.DoesNotContain("Key.F8", cancel);
        var f8 = Directory.EnumerateFiles(client, "*.cs", SearchOption.AllDirectories)
            .Where(f => File.ReadAllText(f).Contains("Key.F8", StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(client, f).Replace('\\', '/')).ToArray();
        Assert.All(f8, f => Assert.True(f.StartsWith("Extras/Musou/", StringComparison.Ordinal) || f == "NetworkView.ToolsMenu.cs", f));   // the Musou kit view's own key; the tools proof presses F8 to show it opens nothing
    }

    [Fact]
    public void Observe_follows_windows_closed_or_opened_on_their_own()
    {
        var m = new ToolsMenuModel();
        m.Observe(w => w == ToolWindow.Sound);   // --sound-tuner opened it at the start
        Assert.Equal(ToolWindow.Sound, m.Shown);
        Assert.True(m.TakesInput);
        m.Observe(_ => false);   // its CLOSE button
        Assert.Equal(ToolWindow.None, m.Shown);
        Assert.False(m.TakesInput);
        m.PressF7(AllOpen);
        m.Observe(w => w == ToolWindow.Cancel);   // while the menu is open nothing is adopted
        Assert.True(m.MenuOpen);
        Assert.Equal(ToolWindow.None, m.Shown);
    }
}
