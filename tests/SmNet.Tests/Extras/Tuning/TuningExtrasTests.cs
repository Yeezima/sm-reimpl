using System.Numerics;
using SmClient;
using SmContent.Extras.AddedEquipment;
using SmSim;
using SmSim.Extras.AddedEquipment;

namespace SmNet.Tests.Extras.Tuning;

/// <summary>
/// tuning-panel M3e (brief tuning-panel v1; architect plan M3 section 2 "M3e"): the added-content rows of the tuning catalog (<c>src/SmSim/Extras/Tuning/</c>). The smoke cloud's, stealth
/// field's and overshield's eleven tunables moved from constants into the Extras-owned <see cref="AddedEquipmentTuning"/> record on <see cref="SimConfig"/> (defaults the old constants, the
/// added-equipment hash block byte-identical at the defaults), the self-use items' and the Ork body's rows, every one hidden and refused under <c>--content faithful</c>. Synthetic configs only.
/// </summary>
public class TuningExtrasTests
{
    static readonly ThrownSpec Frag = GrenadeTests.Frag with { Name = AddedEquipmentItems.FragFile };

    static readonly BodySpec OrkBody = new("ork - boy (test)", 4f, 3.5f, 3f, 7f, 1.5f, 2f, 2f, 2f, 180f, 4f, 30f, 60f, 2f, 40f);

    /// <summary>Classic Extended: the stim config with the Space Marine frag, the three added items appended and an Ork body.</summary>
    static SimConfig Extended => AddedEquipmentItems.Append(StimTests.Config with { Thrown = [StimTests.Config.Thrown[0], Frag] }, null) with
    {
        Extras = ContentExtras.All, Bodies = [OrkBody],
    };

    /// <summary>The same content under <c>--content faithful</c> (no flag: nothing added plays).</summary>
    static SimConfig Faithful => Extended with { Extras = ContentExtras.None };

    static TuneRow Row(string key) => TuneCatalog.Default.Find(key) ?? throw new ArgumentException(key);
    static TuneEntry At(string key, float value) => new(Row(key).Id, TuneEntry.GlobalTarget, TuneEntry.BaseVariant, value);
    static TuneEntry At(string key, int target, float value) => new(Row(key).Id, (ushort)target, TuneEntry.BaseVariant, value);
    static SimConfig Apply(SimConfig c, params TuneEntry[] entries) => TuningApply.Apply(c, TuningSet.FromEntries(entries));
    static TuningResult Resolve(SimConfig c, params TuneEntry[] entries) => TuningApply.Resolve(c, TuningSet.FromEntries(entries));

    static readonly string[] GlobalKeys =
    [
        "equipment/smoke_radius", "equipment/smoke_lift", "equipment/smoke_grow_time", "equipment/smoke_opaque_until", "equipment/smoke_lasts",
        "equipment/smoke_core_share", "equipment/smoke_block_opacity", "equipment/smoke_close_sight",
        "equipment/stealth_lasts", "equipment/stealth_kill_window", "equipment/overshield_lasts",
    ];

    static readonly string[] SelfUseKeys = ["selfuse/{target}/count", "selfuse/{target}/initial_count", "selfuse/{target}/cooldown", "selfuse/{target}/use_release", "selfuse/{target}/use_duration"];

    /// <summary>melee-1221 M1 (2026-12-21): the melee overhaul's rows (0x8060..0x806A, Melee &amp; actions tab).</summary>
    static readonly string[] MeleeOverhaulKeys =
    [
        "melee_overhaul/speed", "melee_overhaul/light_push", "melee_overhaul/light_push_time", "melee_overhaul/heavy_push", "melee_overhaul/heavy_push_time", "melee_overhaul/finisher_push", "melee_overhaul/finisher_push_time", "melee_overhaul/charge_push", "melee_overhaul/charge_push_time", "melee_overhaul/blast_push", "melee_overhaul/blast_push_time",
        "melee_overhaul/light_finisher_push", "melee_overhaul/light_finisher_push_time",   // repair g2: the light string's last (the owner's card 2026-12-21)
    ];

    static readonly string[] OrkBodyKeys =
    [
        "orkbody/{target}/health_max", "orkbody/{target}/health_regen_delay", "orkbody/{target}/health_regen_rate",
        "orkbody/{target}/armour_max", "orkbody/{target}/armour_regen_delay", "orkbody/{target}/armour_regen_rate",
        "orkbody/{target}/speed_run", "orkbody/{target}/speed_strafe", "orkbody/{target}/speed_back", "orkbody/{target}/speed_sprint", "orkbody/{target}/speed_walk",
        "orkbody/{target}/speed_aim_run", "orkbody/{target}/speed_aim_strafe", "orkbody/{target}/speed_aim_back",
    ];

    // ---- EMPTY: the defaults are the old constants; no hash moves ----

    [Fact]
    public void The_defaults_are_the_old_constants()
    {
        var d = AddedEquipmentTuning.Default;
        Assert.Equal((5.85f, 1.2f, 1f, 14f, 15f), (d.SmokeRadius, d.SmokeLift, d.SmokeGrowSeconds, d.SmokeOpaqueSeconds, d.SmokeSeconds));
        Assert.Equal((0.85f, 0.5f, 1.5f), (d.SmokeCoreFraction, d.SmokeBlockOpacity, d.SmokeCloseSight));
        Assert.Equal((8f, 8f, 10f), (d.StealthSeconds, d.StealthKillWindow, d.OvershieldSeconds));
        Assert.Equal((AddedEquipmentRules.DefaultSmokeRadius, AddedEquipmentRules.DefaultSmokeLift, AddedEquipmentRules.DefaultSmokeGrowSeconds, AddedEquipmentRules.DefaultSmokeOpaqueSeconds,
            AddedEquipmentRules.DefaultSmokeSeconds), (d.SmokeRadius, d.SmokeLift, d.SmokeGrowSeconds, d.SmokeOpaqueSeconds, d.SmokeSeconds));
        Assert.Equal((AddedEquipmentRules.DefaultSmokeCoreFraction, AddedEquipmentRules.DefaultSmokeBlockOpacity, AddedEquipmentRules.DefaultSmokeCloseSight),
            (d.SmokeCoreFraction, d.SmokeBlockOpacity, d.SmokeCloseSight));
        Assert.Equal((AddedEquipmentRules.DefaultStealthSeconds, AddedEquipmentRules.DefaultStealthKillWindow, AddedEquipmentRules.DefaultOvershieldSeconds),
            (d.StealthSeconds, d.StealthKillWindow, d.OvershieldSeconds));
        Assert.Equal(d, new AddedEquipmentTuning());
        Assert.Same(AddedEquipmentTuning.Default, new SimConfig().AddedEquipmentTuning);
        // the constants that stay: the wire list, the items' cooldown seeds and the fallback use
        Assert.Equal((16, 30f, 10f), (AddedEquipmentRules.MaxSmokeClouds, AddedEquipmentRules.StealthCooldown, AddedEquipmentRules.OvershieldCooldown));
    }

    [Fact]
    public void The_added_equipment_hash_block_is_byte_identical_at_the_defaults_and_follows_an_edit()
    {
        var c = Extended;
        // the block as it was written from the constants (main ed66ad9f), in its order
        byte[] Old()
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write("added-equipment"); w.Write(AddedEquipmentRules.Version);
            w.Write(5.85f); w.Write(1.2f); w.Write(1f); w.Write(14f); w.Write(15f); w.Write(16);
            w.Write(0.85f); w.Write(0.5f); w.Write(1.5f);
            w.Write(8f); w.Write(30f); w.Write(8f);
            w.Write(10f); w.Write(10f);
            w.Flush();
            return ms.ToArray();
        }
        byte[] Now(SimConfig config)
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            AddedEquipmentRules.Hash(w, config);
            w.Flush();
            return ms.ToArray();
        }
        Assert.Equal(Old(), Now(c));
        Assert.Equal(c.Hash(), (c with { AddedEquipmentTuning = new AddedEquipmentTuning() }).Hash());
        var edited = c with { AddedEquipmentTuning = c.AddedEquipmentTuning with { SmokeRadius = 7f } };
        Assert.NotEqual(Old(), Now(edited));
        Assert.NotEqual(c.Hash(), edited.Hash());
        // under faithful the block is not written: the record cannot move the faithful hash
        Assert.Equal(Faithful.Hash(), (Faithful with { AddedEquipmentTuning = Faithful.AddedEquipmentTuning with { SmokeRadius = 7f } }).Hash());
    }

    // ---- the rows ----

    [Fact]
    public void The_catalog_has_the_added_content_rows_in_the_extras_range()
    {
        var cat = TuneCatalog.Default;
        var extras = cat.Rows.Where(r => r.Scope == TuneScope.Extras).ToList();
        Assert.Equal([.. GlobalKeys, .. SelfUseKeys, .. OrkBodyKeys, .. MeleeOverhaulKeys], extras.Select(r => r.Key));
        Assert.All(MeleeOverhaulKeys, k => Assert.Equal(TuneTab.MeleeActions, Row(k).Tab));
        Assert.All(extras, r => Assert.True(r.Id >= TuneCatalog.ExtrasFirstId && r.Loaded is not null && !r.ReadOnly, r.Key));
        Assert.All(GlobalKeys.Concat(SelfUseKeys), k => Assert.Equal(TuneTab.Equipment, Row(k).Tab));
        Assert.All(OrkBodyKeys, k => Assert.Equal(TuneTab.BodyRegen, Row(k).Tab));
        // every row's value on Classic Extended is inside its own range, and an edit of it reads back
        var c = Extended;
        foreach (var r in extras)
            foreach (int t in r.IsList ? Enumerable.Range(0, r.TargetNames!(c).Count).Where(t => r.Applies(c, t)) : [TuneEntry.GlobalTarget])
            {
                float v = r.Get(c, t, TuneEntry.BaseVariant);
                Assert.True(v >= r.Min && v <= r.Max, $"{r.Key}[{t}]: {v} outside {r.Min}..{r.Max}");
                Assert.Equal(v, r.Get(r.Set!(c, t, TuneEntry.BaseVariant, v), t, TuneEntry.BaseVariant));
            }
        // the self-use rows list the stealth field and the overshield, not the frag, the smoke grenade or the stim
        var selfUse = Row("selfuse/{target}/cooldown");
        var names = selfUse.TargetNames!(c);
        Assert.Equal([AddedEquipmentRules.StealthName, AddedEquipmentRules.OvershieldName], Enumerable.Range(0, names.Count).Where(t => selfUse.Applies(c, t)).Select(t => names[t]));
        Assert.Equal([OrkBody.Name], Row("orkbody/{target}/health_max").TargetNames!(c));
    }

    [Fact]
    public void Under_faithful_every_added_row_is_hidden_and_refused_as_not_loaded()
    {
        var faithful = Faithful;
        var extras = TuneCatalog.Default.Rows.Where(r => r.Scope == TuneScope.Extras).ToList();
        Assert.NotEmpty(extras);
        foreach (var r in extras)
        {
            Assert.False(TuningPanelModel.Visible(r, faithful), r.Key);
            Assert.True(TuningPanelModel.Visible(r, Extended), r.Key);
            var e = new TuneEntry(r.Id, r.IsList ? (ushort)0 : TuneEntry.GlobalTarget, TuneEntry.BaseVariant, r.Min);
            Assert.Equal(TuneRefusal.NotLoaded, TuningApply.Check(faithful, e));
        }
        // a config without an Ork body: the Ork rows are not loaded, the rest are
        var noOrk = Extended with { Bodies = [] };
        Assert.All(OrkBodyKeys, k => Assert.False(TuningPanelModel.Visible(Row(k), noOrk)));
        Assert.All(GlobalKeys, k => Assert.True(TuningPanelModel.Visible(Row(k), noOrk)));
        // a hand-made list without the added equipment (the Orks alone): the Ork rows only
        var orksOnly = Extended with { Extras = ContentExtras.Orks };
        Assert.All(OrkBodyKeys, k => Assert.True(TuningPanelModel.Visible(Row(k), orksOnly)));
        Assert.All(GlobalKeys.Concat(SelfUseKeys), k => Assert.False(TuningPanelModel.Visible(Row(k), orksOnly)));
        var r2 = Resolve(faithful, At("equipment/smoke_radius", 7f));
        Assert.Same(faithful, r2.Config);
        Assert.Equal(TuneRefusal.NotLoaded, Assert.Single(r2.Refused).Reason);
    }

    [Fact]
    public void Each_global_row_sets_its_field_of_the_record()
    {
        (string Key, float Value, Func<AddedEquipmentTuning, float> Field)[] rows =
        [
            ("equipment/smoke_radius", 7f, t => t.SmokeRadius), ("equipment/smoke_lift", 2f, t => t.SmokeLift), ("equipment/smoke_grow_time", 2.5f, t => t.SmokeGrowSeconds),
            ("equipment/smoke_opaque_until", 10f, t => t.SmokeOpaqueSeconds), ("equipment/smoke_lasts", 20f, t => t.SmokeSeconds), ("equipment/smoke_core_share", 0.6f, t => t.SmokeCoreFraction),
            ("equipment/smoke_block_opacity", 0.25f, t => t.SmokeBlockOpacity), ("equipment/smoke_close_sight", 3f, t => t.SmokeCloseSight),
            ("equipment/stealth_lasts", 5f, t => t.StealthSeconds), ("equipment/stealth_kill_window", 4f, t => t.StealthKillWindow), ("equipment/overshield_lasts", 6f, t => t.OvershieldSeconds),
        ];
        foreach (var (key, value, field) in rows)
        {
            var c = Apply(Extended, At(key, value));
            Assert.Equal(value, field(c.AddedEquipmentTuning));
            Assert.Equal(AddedEquipmentTuning.Default, c.AddedEquipmentTuning with
            {
                SmokeRadius = 5.85f, SmokeLift = 1.2f, SmokeGrowSeconds = 1f, SmokeOpaqueSeconds = 14f, SmokeSeconds = 15f, SmokeCoreFraction = 0.85f, SmokeBlockOpacity = 0.5f,
                SmokeCloseSight = 1.5f, StealthSeconds = 8f, StealthKillWindow = 8f, OvershieldSeconds = 10f,
            });
            Assert.NotEqual(Extended.Hash(), c.Hash());
        }
    }

    [Fact]
    public void The_relations_keep_the_cloud_and_the_own_HUD_consistent()
    {
        // opaque until at most lasts (each alone refused, together they pass)
        Assert.Equal(TuneRefusal.Relational, Assert.Single(Resolve(Extended, At("equipment/smoke_opaque_until", 16f)).Refused).Reason);
        Assert.Equal(TuneRefusal.Relational, Assert.Single(Resolve(Extended, At("equipment/smoke_lasts", 13f)).Refused).Reason);
        Assert.Empty(Resolve(Extended, At("equipment/smoke_opaque_until", 16f), At("equipment/smoke_lasts", 18f)).Refused);
        // the stealth field and the overshield last at most their item's cooldown (the own HUD times them by it)
        int stealth = AddedEquipmentRules.IndexOf(Extended, AddedEquipmentRules.StealthName), shield = AddedEquipmentRules.IndexOf(Extended, AddedEquipmentRules.OvershieldName);
        Assert.Equal(TuneRefusal.Relational, Assert.Single(Resolve(Extended, At("equipment/stealth_lasts", 31f)).Refused).Reason);
        Assert.Equal(TuneRefusal.Relational, Assert.Single(Resolve(Extended, At("equipment/overshield_lasts", 11f)).Refused).Reason);
        Assert.Equal(TuneRefusal.Relational, Assert.Single(Resolve(Extended, At("selfuse/{target}/cooldown", stealth, 7f)).Refused).Reason);
        Assert.Equal(TuneRefusal.Relational, Assert.Single(Resolve(Extended, At("selfuse/{target}/cooldown", shield, 9f)).Refused).Reason);
        Assert.Empty(Resolve(Extended, At("equipment/overshield_lasts", 15f), At("selfuse/{target}/cooldown", shield, 15f)).Refused);
        // the use's release within the use
        Assert.Equal(TuneRefusal.Relational, Assert.Single(Resolve(Extended, At("selfuse/{target}/use_release", stealth, 5f)).Refused).Reason);
    }

    // ---- the readers follow the config ----

    [Fact]
    public void A_smoke_edit_reaches_the_server_rules_and_the_clients_drawing_path_alike()
    {
        var c = Apply(Extended, At("equipment/smoke_radius", 8f), At("equipment/smoke_lift", 2f), At("equipment/smoke_core_share", 0.5f), At("equipment/smoke_close_sight", 0.5f));
        var t = c.AddedEquipmentTuning;
        // the server makes the cloud with the config's lift and end
        var cloud = SmokeRules.CloudAt(1, Vector3.Zero, 300, c);
        Assert.Equal(new Vector3(0f, 0f, 2f), cloud.Centre);
        Assert.Equal(300u + 15u * (uint)c.TickRate, cloud.EndTick);
        // size and core: the same functions the client draws with (NetworkView.Smoke, NetworkView.SmokeVolume) and the bots' sight reads
        Assert.Equal(8f, SmokeRules.Radius(1f, t));
        Assert.Equal(4f, SmokeRules.CoreRadius(5f, SmokeRules.Lasts(cloud, c.TickRate), t), 4);
        Assert.NotEqual(SmokeRules.Radius(1f, AddedEquipmentTuning.Default), SmokeRules.Radius(1f, t));
        double tick = 300 + 5 * c.TickRate;
        // 4.5 m from the centre: outside the edited core (4 m), inside the default one (4.97 m)
        var a = new Vector3(-10f, 4.5f, 2f); var b = new Vector3(10f, 4.5f, 2f);
        Assert.False(SmokeRules.Blocks(cloud, a, b, tick, c.TickRate, t));
        Assert.True(SmokeRules.Blocks(cloud, a, b, tick, c.TickRate, AddedEquipmentTuning.Default));
        Assert.Equal(1f, SmokeRules.Inside(cloud, cloud.Centre + new Vector3(3.9f, 0f, 0f), tick, c.TickRate, t));
        // close sight: 1 m inside the cloud is blocked once arm's length is 0.5 m
        Assert.True(SmokeRules.Blocks(cloud, cloud.Centre, cloud.Centre + new Vector3(1f, 0f, 0f), tick, c.TickRate, t));
        Assert.False(SmokeRules.Blocks(cloud, cloud.Centre, cloud.Centre + new Vector3(1f, 0f, 0f), tick, c.TickRate, AddedEquipmentTuning.Default));
    }

    [Fact]
    public void A_cloud_in_the_air_keeps_its_own_end_and_thins_to_it()
    {
        var c = Extended;
        var cloud = SmokeRules.CloudAt(1, Vector3.Zero, 0, c);   // 15 s
        var longer = Apply(c, At("equipment/smoke_lasts", 30f)).AddedEquipmentTuning;
        float lasts = SmokeRules.Lasts(cloud, c.TickRate);
        Assert.Equal(15f, lasts);
        // the edit of lasts does not stretch a cloud made before it: it still thins from 14 s to its own 15 s end
        Assert.Equal(0.5f, SmokeRules.Opacity(14.5f, lasts, longer), 4);
        Assert.Equal(0f, SmokeRules.Opacity(15f, lasts, longer));
        // the next cloud takes the new end
        var next = SmokeRules.CloudAt(2, Vector3.Zero, 0, Apply(c, At("equipment/smoke_lasts", 30f)));
        Assert.Equal(30f, SmokeRules.Lasts(next, c.TickRate));
        // opaque until is read live, within the cloud's own lifetime
        var shorter = Apply(c, At("equipment/smoke_opaque_until", 10f)).AddedEquipmentTuning;
        Assert.Equal(0.5f, SmokeRules.Opacity(12.5f, lasts, shorter), 4);
        // and at the defaults nothing changed: 1 to 14 s, half at 14.5 s, gone at 15 s
        Assert.Equal((1f, 1f, 0.5f, 0f), (SmokeRules.Opacity(0f, lasts, c.AddedEquipmentTuning), SmokeRules.Opacity(14f, lasts, c.AddedEquipmentTuning),
            SmokeRules.Opacity(14.5f, lasts, c.AddedEquipmentTuning), SmokeRules.Opacity(15f, lasts, c.AddedEquipmentTuning)));
    }

    [Fact]
    public void The_stealth_kill_window_reads_the_config()
    {
        var c = Extended;
        var field = new StealthField(1, 300, 300 + 8u * (uint)c.TickRate);
        uint at6 = 300 + 6u * (uint)c.TickRate;
        Assert.True(StealthRules.InKillWindow(field, at6, c));
        Assert.False(StealthRules.InKillWindow(field, at6, Apply(c, At("equipment/stealth_kill_window", 5f))));
    }

    [Fact]
    public void The_own_stealth_timeline_uses_the_configs_times()
    {
        var me = new PlayerState(2, Vector3.Zero, Vector3.Zero, 0f, true) { Alive = true, GrenadeCooldown = 28f };
        // defaults: cooldown 30, field 8 -> 6 s left from the cooldown
        Assert.Equal(6f, AddedEquipmentTimeline.OwnStealthSeconds(true, 8f, me, 30f, 8f));
        // an edited field (4 s) and cooldown (20 s): 18 - (20 - 4) = 2 s left (the constants would give 0); 25 - 16 = 9, capped by the end tick's 3 s
        Assert.Equal(2f, AddedEquipmentTimeline.OwnStealthSeconds(true, 3f, me with { GrenadeCooldown = 18f }, 20f, 4f));
        Assert.Equal(0f, AddedEquipmentTimeline.OwnStealthSeconds(true, 3f, me with { GrenadeCooldown = 18f }, 30f, 8f));
        Assert.Equal(3f, AddedEquipmentTimeline.OwnStealthSeconds(true, 3f, me with { GrenadeCooldown = 25f }, 20f, 4f));
        // the remote's hidden keep follows the field's length
        var view = new AddedEquipmentTimeline();
        view.Advance(300, 30, 3f);
        Assert.True(view.AcceptFlash(new SmNet.Extras.AddedEquipment.StealthFlash(2, Vector3.One, 300)));
        view.Advance(300 + 3.5 * 30, 30, 3f);
        Assert.True(view.KeepAbsent(2));
        view.Advance(300 + 4 * 30, 30, 3f);
        Assert.False(view.KeepAbsent(2));   // 3 s + 1 s, not the default 9 s
    }

    [Fact]
    public void The_self_use_rows_edit_the_stealth_field_and_the_overshield()
    {
        var c = Extended;
        int stealth = AddedEquipmentRules.IndexOf(c, AddedEquipmentRules.StealthName);
        var e = Apply(c, At("selfuse/{target}/count", stealth, 2f), At("selfuse/{target}/initial_count", stealth, 2f), At("selfuse/{target}/cooldown", stealth, 40f),
            At("selfuse/{target}/use_release", stealth, 0.1f), At("selfuse/{target}/use_duration", stealth, 0.5f));
        var item = e.Thrown[stealth];
        Assert.Equal((2, 2, 40f), (item.Count, item.InitialCount, item.Cooldown));
        Assert.Equal((0.1f, 0.5f), (item.SelfUse!.Release, item.SelfUse.Duration));
        Assert.Equal(c.Thrown.Count, e.Thrown.Count);
        // the frag is not a self-use item: refused as an unknown target here (its rows are the core Equipment rows)
        int frag = c.Thrown.ToList().FindIndex(t => t.Name == AddedEquipmentItems.FragFile);
        Assert.Equal(TuneRefusal.UnknownTarget, TuningApply.Check(c, At("selfuse/{target}/cooldown", frag, 5f)));
        // and the core thrown rows still skip a self-use item
        Assert.Equal(TuneRefusal.UnknownTarget, TuningApply.Check(c, At("thrown/{target}/cooldown", stealth, 5f)));
    }

    [Fact]
    public void The_ork_body_rows_edit_the_class_body_and_not_the_marines()
    {
        var c = Extended;
        var e = Apply(c, At("orkbody/{target}/health_max", 0, 250f), At("orkbody/{target}/armour_regen_rate", 0, 10f), At("orkbody/{target}/speed_sprint", 0, 9f));
        var b = Assert.Single(e.Bodies);
        Assert.Equal((250f, 10f, 9f), (b.HealthMax, b.ShieldRegenRate, b.SprintSpeed));
        Assert.Equal((c.HealthMax, c.ShieldRegenRate, c.SprintSpeed), (e.HealthMax, e.ShieldRegenRate, e.SprintSpeed));
        Assert.True(b.IsValid);
        Assert.Equal(TuneRefusal.OutOfRange, TuningApply.Check(c, At("orkbody/{target}/speed_run", 0, 0f)));   // a body needs a speed
        Assert.Equal(TuneRefusal.OutOfRange, TuningApply.Check(c, At("orkbody/{target}/health_max", 0, 0f)));
    }

    // ---- the boundary ----

    [Fact]
    public void No_core_file_names_the_extras_record()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "SmReimpl.slnx"))) d = d.Parent;
        Assert.NotNull(d);
        var offenders = new List<string>();
        foreach (var top in new[] { "src", "client" })
            foreach (var f in Directory.EnumerateFiles(Path.Combine(d!.FullName, top), "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(d.FullName, f).Replace('\\', '/');
                if (rel.Contains("/Extras/", StringComparison.Ordinal) || rel.Contains("/bin/", StringComparison.Ordinal) || rel.Contains("/obj/", StringComparison.Ordinal) || rel.Contains("/.godot/", StringComparison.Ordinal)) continue;
                if (File.ReadAllText(f).Contains("AddedEquipmentTuning", StringComparison.Ordinal)) offenders.Add(rel);
            }
        Assert.Empty(offenders);
    }
}
