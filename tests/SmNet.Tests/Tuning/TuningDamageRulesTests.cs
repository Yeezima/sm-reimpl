using SmSim;

namespace SmNet.Tests;

/// <summary>
/// tuning-panel M3d (plan m3-architect.md section 2 "M3d"): the Damage rules tab. Global rows over fields the config already has (the blind grenade's facing half-angle, the light-melee flinch,
/// the projectile owner grace, restitution and most projectiles) and the read-only mirror of the host rule Friendly fire. Synthetic configs only.
/// </summary>
public class TuningDamageRulesTests
{
    static TuneRow Row(string key) => TuneCatalog.Default.Find(key) ?? throw new ArgumentException(key);
    static TuneEntry At(string key, float value) => new(Row(key).Id, TuneEntry.GlobalTarget, TuneEntry.BaseVariant, value);
    static readonly SimConfig Duel = TuningEmptyTests.Duel;

    static readonly string[] Keys =
        ["damage/blind_view_half_angle", "damage/flinch_degrees", "damage/flinch_seconds", "damage/projectile_owner_grace", "damage/projectile_restitution", "damage/projectile_max"];

    [Fact]
    public void The_tab_has_its_global_rows_in_its_id_range_and_the_friendly_fire_mirror()
    {
        var tab = TuneCatalog.Default.InTab(TuneTab.DamageRules).ToList();
        Assert.Equal([.. Keys, "damage/friendly_fire"], tab.Select(r => r.Key));
        Assert.All(tab, r => Assert.InRange(r.Id, TuneCatalog.DamageRulesFirstId, (ushort)1299));
        Assert.All(tab, r => Assert.False(r.IsList));
        Assert.All(Keys, k => Assert.False(Row(k).ReadOnly));
        var ff = Row("damage/friendly_fire");
        Assert.True(ff.ReadOnly);
        Assert.Equal(RuleId.FriendlyFire, ff.Mirrors);
        Assert.Equal(TuneTiming.NextMatch, ff.Timing);
        Assert.Equal(TuningPanelModel.HostRulesHeading, TuningPanelModel.GroupOf(ff));
    }

    [Fact]
    public void The_rows_read_the_config_and_its_defaults()
    {
        var c = new SimConfig();
        float Get(string k) => Row(k).Get(c, TuneEntry.GlobalTarget, TuneEntry.BaseVariant);
        Assert.Equal([c.BlindViewHalfAngle, c.MeleeFlinchDegrees, c.MeleeFlinchSeconds, c.ProjectileOwnerGrace, c.ProjectileRestitution, c.MaxProjectiles], Keys.Select(Get));
        Assert.Equal(0f, Get("damage/friendly_fire"));   // off by default
        var on = RuleSet.Apply(Duel, RuleSet.Default.With(RuleId.FriendlyFire, 1));
        Assert.Equal(1f, Row("damage/friendly_fire").Get(on, TuneEntry.GlobalTarget, TuneEntry.BaseVariant));
    }

    [Fact]
    public void Edits_set_the_fields_and_an_empty_set_changes_nothing()
    {
        Assert.Same(Duel, TuningApply.Apply(Duel, TuningSet.Empty));
        var r = TuningApply.Resolve(Duel, TuningSet.FromEntries([At("damage/blind_view_half_angle", 180f), At("damage/flinch_degrees", 3f), At("damage/flinch_seconds", 1f),
            At("damage/projectile_owner_grace", 0.2f), At("damage/projectile_restitution", 0.8f), At("damage/projectile_max", 10f)]));
        Assert.Empty(r.Refused);
        var c = r.Config;
        Assert.Equal((180f, 3f, 1f, 0.2f, 0.8f, 10), (c.BlindViewHalfAngle, c.MeleeFlinchDegrees, c.MeleeFlinchSeconds, c.ProjectileOwnerGrace, c.ProjectileRestitution, c.MaxProjectiles));
        Assert.Equal(30, Spread.FlinchTicksOf(c));   // 1 s at 30 Hz: the flinch counter reads the edited seconds
    }

    [Fact]
    public void The_friendly_fire_mirror_refuses_an_edit()
    {
        Assert.Equal(TuneRefusal.ReadOnly, TuningApply.Check(Duel, At("damage/friendly_fire", 1f)));
        var r = TuningApply.Resolve(Duel, TuningSet.FromEntries([At("damage/friendly_fire", 1f), At("damage/flinch_degrees", 2f)]));
        Assert.Equal([TuneRefusal.ReadOnly], r.Refused.Select(x => x.Reason));
        Assert.Equal(2f, r.Config.MeleeFlinchDegrees);   // the rest of the batch applies
        Assert.Equal(Duel.Rules, r.Config.Rules);
    }

    [Fact]
    public void Limits_are_refused()
    {
        Assert.Equal(TuneRefusal.OutOfRange, TuningApply.Check(Duel, At("damage/blind_view_half_angle", 181f)));
        Assert.Equal(TuneRefusal.OutOfRange, TuningApply.Check(Duel, At("damage/projectile_restitution", 1.5f)));
        Assert.Equal(TuneRefusal.OutOfRange, TuningApply.Check(Duel, At("damage/projectile_max", 0f)));
        Assert.Equal(TuneRefusal.OutOfRange, TuningApply.Check(Duel, At("damage/projectile_max", World.MaxProjectilesLimit + 1)));
        Assert.Equal(TuneRefusal.NotWhole, TuningApply.Check(Duel, At("damage/projectile_max", 9.5f)));
        // the flinch counter is a u8 in the own record: past 255 ticks (8.5 s at 30 Hz) is refused as a relation
        var r = TuningApply.Resolve(Duel, TuningSet.FromEntries([At("damage/flinch_seconds", 9f)]));
        Assert.Equal([TuneRefusal.Relational], r.Refused.Select(x => x.Reason));
        Assert.Equal(Duel.MeleeFlinchSeconds, r.Config.MeleeFlinchSeconds);
        Assert.Empty(TuningApply.Resolve(Duel, TuningSet.FromEntries([At("damage/flinch_seconds", 8.5f)])).Refused);
    }
}
