using SmClient;
using SmSim;

namespace SmNet.Tests;

/// <summary>zoom-steps-1201 (owner 2026-12-01, "Second zoom step"; owner 2026-12-03: the Stalker's 5 degree step in Extended and Warfront only): the scoped weapons' zoom steps, engine-free (client/Customizer/Model/ZoomStepRules.cs).</summary>
public class ZoomStepRulesTests
{
    // The wargear's zoom_levels (spec "Zoom levels of the scoped weapons"): fov_1 .. fov_<num_zoom_levels> and the spare fov_3.
    static readonly float[] StalkerLevels = [10f, 10f], StalkerSpare = [5f];
    static readonly float[] LascannonLevels = [5.75f, 2f], LascannonSpare = [5f];

    // Extended's steps (the spare step on); the faithful game's are below.
    static IReadOnlyList<float> Stalker => ZoomStepRules.Steps(StalkerLevels, StalkerSpare, old: false, spareStep: true)!;
    static IReadOnlyList<float> Lascannon => ZoomStepRules.Steps(LascannonLevels, LascannonSpare, old: false, spareStep: true)!;

    [Fact]
    public void Extended_and_warfront_steps_are_10_and_5_for_the_stalker_and_5_75_and_2_for_the_lascannon()
    {
        Assert.Equal([10f, 5f], Stalker);           // fov_2 equals fov_1, so fov_3 is the second step (ours, owner decision)
        Assert.Equal([5.75f, 2f], Lascannon);       // fov_1 and fov_2 (num_zoom_levels 2, the original's data); the spare fov_3 is not used
        Assert.Null(ZoomStepRules.Steps(null, null, old: false, spareStep: true));   // a weapon without zoom levels keeps its aim set's field of view
        Assert.Equal([12f], ZoomStepRules.Steps([12f], [], old: false, spareStep: true));   // one level and no spare: one step, nothing to cycle
        Assert.Equal([12f], ZoomStepRules.Steps([12f, 12f], [12f], old: false, spareStep: true));   // a spare equal to the level is no step
    }

    [Fact]
    public void The_faithful_game_has_one_stalker_step_and_the_lascannons_two()
    {
        Assert.Equal([10f], ZoomStepRules.Steps(StalkerLevels, StalkerSpare, old: false, spareStep: false));       // its two 10s are one step: nothing to cycle
        Assert.Equal([5.75f, 2f], ZoomStepRules.Steps(LascannonLevels, LascannonSpare, old: false, spareStep: false));
    }

    [Fact]
    public void The_spare_step_is_on_in_extended_and_warfront_only()
    {
        Assert.True(ZoomStepRules.SpareStepOn(ContentExtras.All));
        Assert.True(ZoomStepRules.SpareStepOn(ContentProfiles.WarfrontProfile));
        Assert.False(ZoomStepRules.SpareStepOn(ContentExtras.None));                          // faithful
        Assert.False(ZoomStepRules.SpareStepOn(ContentExtras.Musou));                         // Musou Mode alone
        Assert.False(ZoomStepRules.SpareStepOn(ContentExtras.Orks | ContentExtras.Autocannon));   // a hand-made list is not Extended
    }

    [Fact]
    public void A_step_is_at_least_1_degree()
    {
        Assert.Equal([1f, 5f], ZoomStepRules.Steps([0.2f, 5f], [], old: false, spareStep: true));
        Assert.Equal([10f, 1f], ZoomStepRules.Steps([10f, 10f], [0.01f], old: false, spareStep: true));
        Assert.Equal([1f], ZoomStepRules.Steps([0.5f, 1f], [], old: false, spareStep: true));   // both read as 1: one step
        Assert.Null(ZoomStepRules.Steps([float.NaN, 0f], [], old: false, spareStep: true));    // nothing plausible: the aim set's own field of view
        Assert.Equal(ZoomStepRules.MouseFactor(1f, 10f), ZoomStepRules.MouseFactor(0.1f, 10f));   // the mouse factor reads a narrower view as 1 degree
        Assert.Equal([0.2f, 5f], ZoomStepRules.Steps([0.2f, 5f], [], old: true, spareStep: true));   // the restore switch keeps the data as read
    }

    [Fact]
    public void Old_zoom_steps_keep_the_levels_as_read_in_every_profile()
    {
        foreach (bool spare in new[] { true, false })
        {
            Assert.Equal([10f, 10f], ZoomStepRules.Steps(StalkerLevels, StalkerSpare, old: true, spareStep: spare));
            Assert.Equal([5.75f, 2f], ZoomStepRules.Steps(LascannonLevels, LascannonSpare, old: true, spareStep: spare));
        }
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
        // The real flow: the rig camera (and so Update) does not run while dead; NetworkView.FollowCamera calls Reset on every dead frame, before any dead view (lead 44 L1).
        var z = new ZoomStepState();
        z.Update(true, true, "csm_mp_ranged_sniper_rifle");
        z.Shown(Stalker, 0.016f, 0.05f);
        z.Cycle(true, true, Stalker.Count);
        z.Shown(Stalker, 1f, 0.05f);
        Assert.Equal(1, z.Index);
        z.Reset();                                                            // dead frames
        Assert.Equal(0, z.Index);
        z.Update(true, true, "csm_mp_ranged_sniper_rifle");                   // respawned with aim held at once
        Assert.Equal(10f, z.Target(Stalker));
        Assert.False(z.Shown(Stalker, 0.016f, 0.05f) < 5f);                   // blends out from the shown step 2 toward step 1, never below it
        Assert.Equal(10f, z.Shown(Stalker, 0.05f, 0.05f), 4);                 // and is at step 1 once the blend time has passed
        Assert.Equal(10f, z.Shown(Stalker, 0.016f, 0.05f), 4);                // and stays
        // And should the rig see a dead state (the aim bit may linger on it), Update resets too.
        z.Cycle(true, true, Stalker.Count);
        z.Update(alive: false, aiming: true, "csm_mp_ranged_sniper_rifle");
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
        var steps = ZoomStepRules.Steps(StalkerLevels, StalkerSpare, old: true, spareStep: true)!;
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
