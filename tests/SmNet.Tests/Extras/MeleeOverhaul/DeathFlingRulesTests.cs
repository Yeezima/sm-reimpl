using System;
using System.Numerics;
using SmClient.Extras.MeleeOverhaul;
using SmSim;

namespace SmNet.Tests;

/// <summary>melee-1221 M2, the death fling (client cosmetics): who flies, which way and how far; Faithful, gunfire and the rollback switch keep today's push.</summary>
public class DeathFlingRulesTests
{
    static readonly ContentExtras Extended = ContentExtras.All, Warfront = ContentProfiles.WarfrontProfile;
    static readonly DeathFlingTuning Tuning = DeathFlingTuning.Default;
    static readonly KillerStrike Light = default;

    [Fact]
    public void Faithful_and_Musou_alone_never_fling()
    {
        Assert.False(DeathFlingRules.Applies(ContentExtras.None, off: false));
        Assert.False(DeathFlingRules.Applies(ContentExtras.Musou, off: false));
        Assert.Equal(FlingKind.None, DeathFlingRules.Classify(ContentExtras.None, off: false, KillCause.Melee, blastWeapon: false, new KillerStrike(Heavy: true, Stomp: false, Charge: false)));
        Assert.Equal(FlingKind.None, DeathFlingRules.Classify(ContentExtras.None, off: false, KillCause.Thrown, blastWeapon: false, Light));
    }

    /// <summary>melee-1221 integration: the gate is M1's MeleeOverhaul flag, not the executions flag (off with Executions alone or with everything but MeleeOverhaul).</summary>
    [Fact]
    public void The_gate_is_the_melee_overhaul_flag_not_executions()
    {
        Assert.False(DeathFlingRules.Applies(ContentExtras.Executions, off: false));
        Assert.False(DeathFlingRules.Applies(Extended & ~ContentExtras.MeleeOverhaul, off: false));
        Assert.False(DeathFlingRules.Applies(Warfront & ~ContentExtras.MeleeOverhaul, off: false));
        Assert.True(DeathFlingRules.Applies(ContentExtras.MeleeOverhaul, off: false));
        Assert.True(Extended.HasFlag(ContentExtras.MeleeOverhaul) && Warfront.HasFlag(ContentExtras.MeleeOverhaul));
        Assert.Equal(FlingKind.None, DeathFlingRules.Classify(Extended & ~ContentExtras.MeleeOverhaul, off: false, KillCause.Melee, blastWeapon: false, Light));
    }

    [Fact]
    public void Extended_and_Warfront_fling_and_the_rollback_switch_turns_it_off()
    {
        Assert.True(DeathFlingRules.Applies(Extended, off: false));
        Assert.True(DeathFlingRules.Applies(Warfront, off: false));
        Assert.False(DeathFlingRules.Applies(Extended, off: true));
        Assert.Equal(FlingKind.None, DeathFlingRules.Classify(Extended, off: true, KillCause.Melee, blastWeapon: false, Light));
    }

    [Theory]
    [InlineData(KillCause.Melee, false, false, false, false, FlingKind.Melee)]
    [InlineData(KillCause.Melee, false, true, false, false, FlingKind.Heavy)]
    [InlineData(KillCause.Melee, false, false, false, true, FlingKind.Heavy)]     // the charge (bull rush) throws as a heavy strike
    [InlineData(KillCause.Melee, false, true, true, false, FlingKind.Stomp)]
    [InlineData(KillCause.JumpPack, false, false, false, false, FlingKind.Pound)]
    [InlineData(KillCause.Thrown, false, false, false, false, FlingKind.Blast)]
    [InlineData(KillCause.Perk, false, false, false, false, FlingKind.Blast)]
    [InlineData(KillCause.Weapon, true, false, false, false, FlingKind.Blast)]     // a rocket or a frag launcher's splash
    [InlineData(KillCause.Weapon, false, false, false, false, FlingKind.None)]     // gunfire: today's push
    [InlineData(KillCause.World, false, false, false, false, FlingKind.None)]
    public void Extended_classifies_each_cause(KillCause cause, bool blastWeapon, bool heavy, bool stomp, bool charge, FlingKind expected)
        => Assert.Equal(expected, DeathFlingRules.Classify(Extended, off: false, cause, blastWeapon, new KillerStrike(heavy, stomp, charge)));

    [Fact]
    public void Warfront_classes_a_players_melee_and_pound_kills_but_not_blasts()
    {
        // Review-1 R3 (the owner's card 2026-12-21, "ship as is, follow-up later"): the rule classes a player's melee or pound kill of a player in Warfront, but no such kill happens there in
        // practice (no PvP; the horde's kills on a Marine arrive as KillCause.World, and the horde's own bodies are not player ragdolls), so Warfront gets the 1.5x clock and the cloth only.
        Assert.Equal(FlingKind.Melee, DeathFlingRules.Classify(Warfront, off: false, KillCause.Melee, blastWeapon: false, Light));
        Assert.Equal(FlingKind.Pound, DeathFlingRules.Classify(Warfront, off: false, KillCause.JumpPack, blastWeapon: false, Light));
        Assert.Equal(FlingKind.None, DeathFlingRules.Classify(Warfront, off: false, KillCause.Thrown, blastWeapon: false, Light));   // the owner's blast rule is Classic PvP's
    }

    [Theory]
    [InlineData(FlingKind.Melee)]
    [InlineData(FlingKind.Heavy)]
    public void Melee_and_heavy_kills_fly_four_to_eight_metres_along_the_hit(FlingKind kind)
    {
        var hit = Vector3.Normalize(new Vector3(0.6f, -0.8f, 0.1f));
        var v = DeathFlingRules.Velocity(kind, hit, Vector3.UnitY, Tuning);
        var flat = Vector3.Normalize(new Vector3(v.X, v.Y, 0f));
        Assert.True(Vector3.Dot(flat, Vector3.Normalize(new Vector3(0.6f, -0.8f, 0f))) > 0.999f, "along the hit");
        Assert.True(v.Z > 0f, "a lift, so the body leaves the floor");
        float d = DeathFlingRules.FlightDistance(v);
        Assert.InRange(d, 4f, 8f);
    }

    [Fact]
    public void A_heavy_strike_throws_further_than_a_light_one()
    {
        var hit = new Vector3(1f, 0f, 0f);
        Assert.True(DeathFlingRules.FlightDistance(DeathFlingRules.Velocity(FlingKind.Heavy, hit, Vector3.UnitY, Tuning))
                  > DeathFlingRules.FlightDistance(DeathFlingRules.Velocity(FlingKind.Melee, hit, Vector3.UnitY, Tuning)));
    }

    [Theory]
    [InlineData(FlingKind.Pound)]
    [InlineData(FlingKind.Stomp)]
    public void Pound_and_stomp_kills_go_up_and_out(FlingKind kind)
    {
        var hit = Vector3.Normalize(new Vector3(0f, 1f, -0.3f));   // from the pound's centre to the body, a little down
        var v = DeathFlingRules.Velocity(kind, hit, Vector3.UnitX, Tuning);
        Assert.True(v.Z > new Vector2(v.X, v.Y).Length(), "more up than out");
        Assert.True(v.Y > 0f, "out, away from the centre");
        Assert.True(DeathFlingRules.PeakHeight(v) >= 1.5f);
    }

    [Fact]
    public void A_blast_kill_flies_away_from_the_blast_centre()
    {
        var hit = Vector3.Normalize(new Vector3(-1f, -1f, 0.5f));   // the server's direction: from the blast's point to the body
        var v = DeathFlingRules.Velocity(FlingKind.Blast, hit, Vector3.UnitY, Tuning);
        Assert.True(Vector3.Dot(new Vector3(v.X, v.Y, 0f), new Vector3(-1f, -1f, 0f)) > 0f);
        Assert.True(v.Z > 0f);
        Assert.InRange(DeathFlingRules.FlightDistance(v), 4f, 10f);
    }

    [Fact]
    public void A_hit_straight_down_or_up_uses_the_fallback_direction()
    {
        var v = DeathFlingRules.Velocity(FlingKind.Pound, new Vector3(0f, 0f, 1f), new Vector3(0f, -1f, 0f), Tuning);
        Assert.True(v.Y < 0f && MathF.Abs(v.X) < 1e-4f);
        var none = DeathFlingRules.Velocity(FlingKind.Melee, Vector3.Zero, Vector3.Zero, Tuning);
        Assert.True(float.IsFinite(none.X) && float.IsFinite(none.Y) && float.IsFinite(none.Z));
    }

    [Fact]
    public void None_gives_no_velocity_and_the_scale_multiplies_the_throw()
    {
        Assert.Equal(Vector3.Zero, DeathFlingRules.Velocity(FlingKind.None, Vector3.UnitX, Vector3.UnitY, Tuning));
        var one = DeathFlingRules.Velocity(FlingKind.Melee, Vector3.UnitX, Vector3.UnitY, Tuning);
        var half = DeathFlingRules.Velocity(FlingKind.Melee, Vector3.UnitX, Vector3.UnitY, Tuning with { Scale = 0.5f });
        Assert.Equal(one * 0.5f, half);
    }

    [Theory]
    [InlineData(null, 1f)]
    [InlineData("0.5", 0.5f)]
    [InlineData("2", 2f)]
    [InlineData("9", 3f)]       // clamped
    [InlineData("-1", 0f)]
    [InlineData("nan", 1f)]
    [InlineData("x", 1f)]
    public void The_scale_switch_parses_and_clamps(string? text, float expected)
        => Assert.Equal(expected, DeathFlingTuning.ParseScale(text));
}
