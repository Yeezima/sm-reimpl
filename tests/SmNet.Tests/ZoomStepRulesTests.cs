using SmClient;

namespace SmNet.Tests;

/// <summary>zoom-steps-1201 (owner 2026-12-01, "Second zoom step"): the scoped weapons' zoom steps, engine-free (client/Customizer/Model/ZoomStepRules.cs).</summary>
public class ZoomStepRulesTests
{
    // The wargear's zoom_levels (spec "Zoom levels of the scoped weapons"): fov_1 .. fov_<num_zoom_levels> and the spare fov_3.
    static readonly float[] StalkerLevels = [10f, 10f], StalkerSpare = [5f];
    static readonly float[] LascannonLevels = [5.75f, 2f], LascannonSpare = [5f];

    static IReadOnlyList<float> Stalker => ZoomStepRules.Steps(StalkerLevels, StalkerSpare, old: false)!;
    static IReadOnlyList<float> Lascannon => ZoomStepRules.Steps(LascannonLevels, LascannonSpare, old: false)!;

    [Fact]
    public void The_steps_are_10_and_5_for_the_stalker_and_5_75_and_2_for_the_lascannon()
    {
        Assert.Equal([10f, 5f], Stalker);           // fov_2 equals fov_1, so fov_3 is the second step (interpretation)
        Assert.Equal([5.75f, 2f], Lascannon);       // fov_1 and fov_2; the spare fov_3 is not used
        Assert.Null(ZoomStepRules.Steps(null, null, old: false));   // a weapon without zoom levels keeps its aim set's field of view
        Assert.Equal([12f], ZoomStepRules.Steps([12f], [], old: false));   // one level and no spare: one step, nothing to cycle
        Assert.Equal([12f], ZoomStepRules.Steps([12f, 12f], [12f], old: false));   // a spare equal to the level is no step
    }

    [Fact]
    public void Old_zoom_steps_keep_the_levels_as_read()
    {
        Assert.Equal([10f, 10f], ZoomStepRules.Steps(StalkerLevels, StalkerSpare, old: true));
        Assert.Equal([5.75f, 2f], ZoomStepRules.Steps(LascannonLevels, LascannonSpare, old: true));
    }

    [Fact]
    public void Zoom_cycle_flips_between_the_two_steps_only_while_aiming_alive()
    {
        var z = new ZoomStepState();
        z.Update(alive: true, aiming: true, "sm_mp_exotic_las_cannon");
        Assert.Equal(5.75f, z.Target(Lascannon));
        Assert.True(z.Cycle(alive: true, aiming: true, Lascannon.Count));
        Assert.Equal(2f, z.Target(Lascannon));
        Assert.True(z.Cycle(alive: true, aiming: true, Lascannon.Count));
        Assert.Equal(5.75f, z.Target(Lascannon));   // back to step 1: a flip, not a ratchet
        Assert.False(z.Cycle(alive: true, aiming: false, Lascannon.Count));   // not aiming: nothing
        Assert.False(z.Cycle(alive: false, aiming: true, Lascannon.Count));   // dead: nothing
        Assert.False(z.Cycle(alive: true, aiming: true, stepCount: 1));        // one step: nothing
        Assert.False(z.Cycle(alive: true, aiming: true, stepCount: 0));        // no zoom levels (every other weapon): nothing
        Assert.Equal(0, z.Index);
    }

    [Fact]
    public void Releasing_aim_returns_to_step_1()
    {
        var z = new ZoomStepState();
        z.Update(true, true, "sm_mp_ranged_sniper_rifle");
        z.Cycle(true, true, Stalker.Count);
        Assert.Equal(5f, z.Target(Stalker));
        z.Update(true, true, "sm_mp_ranged_sniper_rifle");
        Assert.Equal(5f, z.Target(Stalker));   // held aim keeps the step
        z.Update(true, false, "sm_mp_ranged_sniper_rifle");
        Assert.Equal(10f, z.Target(Stalker));
        z.Update(true, true, "sm_mp_ranged_sniper_rifle");
        Assert.Equal(10f, z.Target(Stalker));   // aiming again starts at step 1
    }

    [Fact]
    public void A_weapon_change_returns_to_step_1()
    {
        var z = new ZoomStepState();
        z.Update(true, true, "sm_mp_exotic_las_cannon");
        z.Cycle(true, true, Lascannon.Count);
        z.Update(true, true, "sm_mp_ranged_bolt_pistol");   // a swap while aim is held
        Assert.Equal(0, z.Index);
        z.Update(true, true, "sm_mp_exotic_las_cannon");
        Assert.Equal(5.75f, z.Target(Lascannon));
    }

    [Fact]
    public void Death_returns_to_step_1()
    {
        var z = new ZoomStepState();
        z.Update(true, true, "csm_mp_ranged_sniper_rifle");
        z.Cycle(true, true, Stalker.Count);
        z.Update(alive: false, aiming: true, "csm_mp_ranged_sniper_rifle");   // the aim bit may linger on a dead state
        Assert.Equal(0, z.Index);
    }

    [Fact]
    public void Old_mode_resets_only_when_aim_ends_and_counts_presses_like_the_pad_did()
    {
        var z = new ZoomStepState { Old = true };
        z.Update(true, true, "sm_mp_exotic_las_cannon");
        Assert.True(z.Cycle(true, true, 2));
        z.Update(true, true, "sm_mp_ranged_bolt_pistol");   // no swap reset before
        Assert.Equal(1, z.Index);
        z.Update(false, true, "sm_mp_ranged_bolt_pistol");  // no death reset before
        Assert.Equal(1, z.Index);
        z.Update(true, false, "sm_mp_ranged_bolt_pistol");
        Assert.Equal(0, z.Index);
        var steps = ZoomStepRules.Steps(StalkerLevels, StalkerSpare, old: true)!;
        z.Update(true, true, "sm_mp_ranged_sniper_rifle");
        z.Cycle(true, true, steps.Count);
        Assert.Equal(10f, z.Shown(steps, 0.016f, 0.05f));   // the stalker's second level is the first's: no visible change before
    }

    [Fact]
    public void A_step_change_blends_over_the_aim_blend_time_with_the_smoothstep()
    {
        var z = new ZoomStepState();
        z.Update(true, true, "sm_mp_exotic_las_cannon");
        Assert.Equal(5.75f, z.Shown(Lascannon, 0.016f, 0.05f));   // the first frame shows step 1 at once
        z.Cycle(true, true, Lascannon.Count);
        float half = z.Shown(Lascannon, 0.025f, 0.05f);           // half the blend time
        Assert.Equal(5.75f + (2f - 5.75f) * 0.5f, half, 3);       // smoothstep(0.5) = 0.5
        float quarter = z.Shown(Lascannon, 0.0125f, 0.05f);       // t = 0.75: smoothstep 0.84375
        Assert.Equal(5.75f + (2f - 5.75f) * 0.84375f, quarter, 3);
        Assert.Equal(2f, z.Shown(Lascannon, 0.05f, 0.05f), 4);     // done
        Assert.Equal(2f, z.Shown(Lascannon, 0.016f, 0.05f), 4);    // and stays
        // Back while a blend runs: it continues from what was shown, never jumps.
        z.Cycle(true, true, Lascannon.Count);
        float a = z.Shown(Lascannon, 0.02f, 0.05f);
        z.Cycle(true, true, Lascannon.Count);
        float b = z.Shown(Lascannon, 0.001f, 0.05f);
        Assert.InRange(MathF.Abs(b - a), 0f, 0.05f);
        Assert.Equal(2f, z.Shown(Lascannon, 1f, 0.05f), 4);
    }

    [Fact]
    public void Other_steps_after_a_weapon_change_show_at_once()
    {
        var z = new ZoomStepState();
        z.Update(true, true, "sm_mp_exotic_las_cannon");
        z.Shown(Lascannon, 0.016f, 0.05f);
        z.Cycle(true, true, Lascannon.Count);
        z.Shown(Lascannon, 1f, 0.05f);
        z.Update(true, true, "sm_mp_ranged_sniper_rifle");
        Assert.Equal(10f, z.Shown(Stalker, 0.001f, 0.05f));   // the camera's weapon-switch blend eases this change, not the step blend
    }

    [Fact]
    public void The_mouse_scales_with_the_tangent_of_the_shown_zoom()
    {
        Assert.Equal(1f, ZoomStepRules.MouseFactor(10f, 10f), 4);
        Assert.Equal(MathF.Tan(2.5f * MathF.PI / 180f) / MathF.Tan(5f * MathF.PI / 180f), ZoomStepRules.MouseFactor(5f, 10f), 4);   // stalker step 2: about 0.499
        Assert.Equal(0.3476f, ZoomStepRules.MouseFactor(2f, 5.75f), 3);   // lascannon step 2
        Assert.Equal(1f, ZoomStepRules.MouseFactor(20f, 10f));   // never faster than step 1
        Assert.Equal(1f, ZoomStepRules.MouseFactor(float.NaN, 10f));
        Assert.Equal(1f, ZoomStepRules.MouseFactor(5f, 0f));
    }
}
