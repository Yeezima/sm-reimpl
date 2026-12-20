using System.Reflection;
using System.Text.Json;
using SmSim;
using Xunit;

namespace SmNet.Tests;

/// <summary>
/// trust-first-1220 G2: class checks for the two tuning-panel M3 review blockers (m3-review-1 B1 and B2), written over the whole catalog so that a new row family cannot repeat them.
/// <list type="bullet">
/// <item>B1's class: the panel groups list rows by the first segment of their key (one item list per segment, <c>TuningPanelModel.ListOf</c>), so every list row that shares that segment must name
/// the same targets. Pickup types, per-weapon ammunition and per-item grenade amounts once shared <c>pickup/</c>.</item>
/// <item>B2's class: every perk-copy slot the Perks tab offers must change what a holder of that perk actually fires. The Kraken Bolts penetration rows once edited the base weapon's entry while
/// the holder fires the perk copy, which carries its own.</item>
/// </list>
/// Synthetic configs only, with every number made up. The perk copies are built the way the content loader builds them: a copy of a weapon that has perk penetration carries its own
/// <see cref="WeaponSpec.PerkPierces"/>.
/// </summary>
public class TuningCatalogClassTests
{
    static WeaponSpec Gun(string name, float damage) => new(name, WeaponSlot.Ranged, TriggerKind.FullAuto, damage, 0.1f, 30, 300, 1f, 250f, 50f, 200f, 0.5f, 2f, 1f, 2.5f, 0.7f);

    static readonly PierceSpec KrakenPierce = new(3f, 1f, null, false) { BodyCost = 1f };

    /// <summary>A bolter with Kraken-like perk penetration. As the loader builds it, the Kraken copy carries the perk entry too. A damage copy and a clip copy change other fields.</summary>
    static readonly WeaponSpec Bolter = Gun("sm_mp_ranged_classbolter", 20f) with
    {
        Pierce = new PierceSpec(10f, 4f, null, false),
        PerkPierces = [new UpgradePierce("u_kraken", KrakenPierce)],
        Variants =
        [
            new(["u_kraken"], Gun("sm_mp_ranged_classbolter", 20f) with { Pierce = new PierceSpec(12f, 4f, null, false), PerkPierces = [new UpgradePierce("u_kraken", KrakenPierce)] }),
            new(["u_dmg"], Gun("sm_mp_ranged_classbolter", 26f) with { Pierce = new PierceSpec(10f, 4f, null, false), PerkPierces = [new UpgradePierce("u_kraken", KrakenPierce)] }),
            new(["u_clip"], Gun("sm_mp_ranged_classbolter", 20f) with { ClipSize = 40, Pierce = new PierceSpec(10f, 4f, null, false), PerkPierces = [new UpgradePierce("u_kraken", KrakenPierce)] }),
        ],
    };

    /// <summary>A gun without penetration whose perk copy pierces (the copy has the field and the base does not).</summary>
    static readonly WeaponSpec Plain = Gun("sm_mp_ranged_classplain", 15f) with
    {
        Variants = [new(["u_pierceonly"], Gun("sm_mp_ranged_classplain", 15f) with { Pierce = new PierceSpec(2f, 1f, null, false) })],
    };

    static ProjectileSpec Grenade() => new("ebps/class_grenade", 15f, 0f, "rigidbody", 0f, [new(0f, 1f)], false, false, false, 3, 1f, 10f, 0, null,
        new SplashSpec(5f, new DamageSpec(80f, 40f, 1f, 1f, 1f, 1f, false), [new(0f, 1f)], true, false, "target_all"));

    /// <summary>A Favor-like copy of a grenade that carries more.</summary>
    static readonly ThrownSpec Frag = new("sm_mp_eq_classfrag", 3, 2, 1f, 20f, Grenade()) { Variants = [new(["u_favor"], new ThrownSpec("sm_mp_eq_classfrag", 4, 3, 1f, 20f, Grenade()))] };

    static readonly PerkSpec[] PerkList =
    [
        new("p_kraken", "u_kraken", PerkKind.Weapon, 1), new("p_dmg", "u_dmg", PerkKind.Weapon, 1), new("p_clip", "u_clip", PerkKind.Weapon, 1),
        new("p_pierceonly", "u_pierceonly", PerkKind.Weapon, 1), new("p_favor", "u_favor", PerkKind.Class, 1), new("p_none", null, PerkKind.Class, 1),
    ];

    /// <summary>Every list of the config is filled, with names no other list uses and counts that differ (3 weapons, 1 thrown item, 6 perks, the pickup test's pickup types).</summary>
    static readonly SimConfig Config = PickupTests.Config with
    {
        Weapons = [Bolter, Plain, Gun("sm_mp_ranged_classthird", 12f)],
        Thrown = [Frag],
        Perks = PerkList,
        Classes = [new ClassLoadout("classcheck", 0, -1, SimConfig.PlaceholderMeleeSteps) { PrimaryChoices = [0, 1, 2], EquipmentChoices = [0], PerkChoices = [0, 1, 2, 3, 4, 5] }],
    };

    /// <summary>The configs the list check runs on: the rich one above, with added content loaded, and the plain duel the tuning tests use.</summary>
    static IEnumerable<SimConfig> ListConfigs() => [Config, Config with { Extras = ContentExtras.All }, TuningEmptyTests.Duel, TuningEmptyTests.Duel with { Extras = ContentExtras.All }];

    /// <summary>The panel's list of a row: the first segment of a list row's key (what <c>TuningPanelModel.ListOf</c> returns), empty for a global row.</summary>
    static string ListOf(TuneRow row) => row.IsList ? row.Key[..Math.Max(0, row.Key.IndexOf('/'))] : "";

    // ---- B1's class: one target kind per list ----

    [Fact]
    [Trait("Category", "Guard")]
    public void Every_list_key_prefix_of_the_catalog_names_one_kind_of_target()
    {
        var failures = new List<string>();
        int compared = 0;
        foreach (var config in ListConfigs())
            foreach (var group in TuneCatalog.Default.Rows.Where(r => r.IsList).GroupBy(ListOf))
            {
                var rows = group.ToArray();
                var first = rows[0];
                var names = first.TargetNames!(config);
                foreach (var row in rows.Skip(1))
                {
                    var other = row.TargetNames!(config);
                    compared++;
                    if (!other.SequenceEqual(names, StringComparer.Ordinal))
                        failures.Add($"list '{group.Key}': row {row.Id} '{row.Key}' names [{string.Join(", ", other)}] but row {first.Id} '{first.Key}' names [{string.Join(", ", names)}]");
                }
            }
        Assert.True(compared > 50, $"only {compared} row pairs compared: the check no longer sees the catalog");
        Assert.True(failures.Count == 0, $"{failures.Count} list rows share a key prefix with a row over another kind of target (give each kind its own prefix):\n" + string.Join("\n", failures.Distinct().Take(20)));
    }

    // ---- B2's class: every perk-copy slot reaches the copy a holder fires ----

    /// <summary>One slot the Perks tab offers: a row at a target and variant, under a perk.</summary>
    sealed record Slot(int Perk, TuneRow Row, int Target, int Variant);

    /// <summary>
    /// The perk slots the Perks tab offers (<c>TunePerks.SlotsOf</c>, tuning-panel M3), read by reflection so that this check builds on main (before M3) as well as on M3. Null when this build has no
    /// Perks-tab slots. That is allowed only while the catalog has no perk-penetration row (<c>perkpierce/</c>), so the check cannot silently go empty once M3 is in.
    /// </summary>
    static IReadOnlyList<Slot>? OfferedSlots(SimConfig c)
    {
        var type = typeof(TuneCatalog).Assembly.GetType("SmSim.TunePerks");
        var slotsOf = type?.GetMethod("SlotsOf", BindingFlags.Public | BindingFlags.Static, [typeof(SimConfig), typeof(TuneCatalog), typeof(int)]);
        if (slotsOf is null) return null;
        var list = new List<Slot>();
        for (int p = 0; p < c.Perks.Count; p++)
            foreach (object s in (System.Collections.IEnumerable)slotsOf.Invoke(null, [c, TuneCatalog.Default, p])!)
            {
                var t = s.GetType();
                list.Add(new Slot(p, (TuneRow)t.GetProperty("Row")!.GetValue(s)!, Convert.ToInt32(t.GetProperty("Target")!.GetValue(s)), Convert.ToInt32(t.GetProperty("Variant")!.GetValue(s))));
            }
        return list;
    }

    static readonly JsonSerializerOptions Json = new() { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals, MaxDepth = 256 };

    /// <summary>A player of the test class holding <paramref name="weapon"/> (or the thrown item <paramref name="thrown"/>) with perk <paramref name="perk"/> in its first slot.</summary>
    static PlayerState Holder(SimConfig c, int perk, int weapon, int thrown)
    {
        var s = new PlayerState(1, default, default, 0f, true) { Class = 0 };
        int primary = weapon >= 0 ? Loadouts.Choices(c, 0, c.Weapons[weapon].Slot).ToList().IndexOf(weapon) : -1;
        int equipment = thrown >= 0 ? Loadouts.EquipmentChoices(c, 0).ToList().IndexOf(thrown) : -1;
        int perkChoice = Loadouts.PerkChoices(c, 0).ToList().IndexOf(perk);
        return Loadouts.Choose(c, s, primary, -1, -1, equipment, perkChoice);
    }

    /// <summary>
    /// What the holder fires, as text: the weapon spec its perks select (<see cref="Loadouts.Weapon(SimConfig, PlayerState, WeaponSlot)"/>) with the penetration a shot really uses
    /// (<see cref="Pierces.Of"/>) in place of the spec's own and perk entries, or the thrown item it throws (<see cref="Loadouts.Equipment"/>). Copies and perk tables are dropped: only the values in play count.
    /// </summary>
    static string Fired(SimConfig c, PlayerState holder, int weapon, int thrown)
    {
        if (weapon >= 0)
        {
            var spec = Loadouts.Weapon(c, holder, c.Weapons[weapon].Slot) ?? throw new InvalidOperationException("the holder has no weapon in the slot");
            var effective = spec with { Pierce = Pierces.Of(spec, 0, u => Pierces.HasUpgrade(c, holder, u)), PerkPierces = [], Variants = [] };
            return JsonSerializer.Serialize(effective, Json);
        }
        var item = Loadouts.Equipment(c, holder) ?? throw new InvalidOperationException("the holder has no thrown item");
        return JsonSerializer.Serialize(item with { Variants = [] }, Json);
    }

    /// <summary>A value the row accepts at the slot that differs from the current one (on its step, whole where it must be), or null.</summary>
    static TuneEntry? Edit(SimConfig c, Slot s)
    {
        var row = s.Row;
        float now = row.Get(c, s.Target, s.Variant);
        float[] tries = [now * 1.5f, now * 0.5f, now + 1f, now - 1f, now + 2f, row.Min, row.Max, (row.Min + row.Max) / 2f];
        foreach (float raw in tries)
        {
            float v = Math.Clamp(raw, row.Min, row.Max);
            if (row.Step > 0f) v = row.Min + MathF.Round((v - row.Min) / row.Step) * row.Step;
            if (row.Whole) v = MathF.Round(v);
            if (!float.IsFinite(v) || v == now) continue;
            var e = new TuneEntry(row.Id, (ushort)s.Target, (byte)s.Variant, v);
            if (TuningApply.Check(c, e) == TuneRefusal.None) return e;
        }
        return null;
    }

    [Fact]
    [Trait("Category", "Guard")]
    public void Every_perk_copy_slot_the_Perks_tab_offers_changes_what_a_holder_of_the_perk_fires()
    {
        var c = Config;
        var slots = OfferedSlots(c);
        if (slots is null)
        {
            // main before tuning-panel M3: no Perks-tab slots exist, so nothing is offered. Once the catalog has perk-penetration rows the slots must be found.
            Assert.DoesNotContain(TuneCatalog.Default.Rows, r => r.Key.StartsWith("perkpierce/", StringComparison.Ordinal));
            return;
        }
        var weaponNames = c.Weapons.Select(w => w.Name).ToArray();
        var thrownNames = c.Thrown.Select(t => t.Name).ToArray();
        var failures = new List<string>();
        int probed = 0;
        foreach (var s in slots)
        {
            var targets = s.Row.TargetNames!(c);
            bool isWeapon = targets.SequenceEqual(weaponNames), isThrown = !isWeapon && targets.SequenceEqual(thrownNames);
            if (!isWeapon && !isThrown)
            {
                // a blueprint upgrade's own row (at the base) edits the player's upgrade, not a copy; any other copy needs a probe here
                if (s.Variant != TuneEntry.BaseVariant) failures.Add($"perk {c.Perks[s.Perk].Name}: slot '{s.Row.Key}' is a perk copy of a kind this check cannot probe yet (extend Fired)");
                continue;
            }
            int weapon = isWeapon ? s.Target : -1, thrown = isThrown ? s.Target : -1;
            var holder = Holder(c, s.Perk, weapon, thrown);
            string label = $"perk {c.Perks[s.Perk].Name}: '{s.Row.KeyFor(targets[s.Target], s.Row.VariantNames?.Invoke(c, s.Target) is { } vn && s.Variant < vn.Count ? vn[s.Variant] : null)}'";
            if (Edit(c, s) is not { } e) { failures.Add($"{label}: no accepted value to try"); continue; }
            var after = TuningApply.Apply(c, TuningSet.FromEntries([e]));
            probed++;
            if (Fired(c, holder, weapon, thrown) == Fired(after, holder, weapon, thrown))
                failures.Add($"{label} = {e.Value}: the holder fires exactly what it fired before (the edit does not reach the copy in play)");
        }
        Assert.True(probed >= 3, $"only {probed} perk-copy slots probed: the fixture no longer exercises the Perks tab");
        Assert.True(failures.Count == 0, $"{failures.Count} perk slots do not reach play:\n" + string.Join("\n", failures));
    }
}
