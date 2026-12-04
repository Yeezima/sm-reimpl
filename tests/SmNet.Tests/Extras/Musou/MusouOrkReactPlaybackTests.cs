using System;
using System.Linq;
using SmNet.Extras.Musou;
using Xunit;
using Num = System.Numerics;

namespace SmNet.Tests.Extras.Musou;

/// <summary>
/// Item 7 (lead 43, owner 2026-12-01 "Build all five"): the Ork reaction played as the original plays it (<see cref="MusouOrkReactPlayback"/>, <see cref="MusouOrkReaction"/>): the clip chosen once by
/// the hit's side, never laid backwards, blended in and out, re-triggered only after its window, the pulse inside it, and the arm mask. Client presentation only; synthetic directions, no original bytes.
/// </summary>
public class MusouOrkReactPlaybackTests
{
    // The Boy rig's 1HM head leans as measured 2026-11-29 (directions only; synthetic stand-ins for the run-time measurement): High_L, High_R, Mid_L, Mid_R, Low_L, Low_R, Headshot.
    static readonly Num.Vector2[] Boy =
    [
        new(0.44f, 0.90f), new(-0.90f, 0.43f), new(-0.92f, -0.39f), new(-0.48f, -0.88f), new(-0.92f, 0.39f), new(1.00f, -0.06f), new(-0.81f, -0.59f),
    ];
    const int Headshot = 6;
    static bool Body(int i) => i != Headshot;

    static Num.Vector2 Dir(float deg) => new(MathF.Cos(deg * MathF.PI / 180f), MathF.Sin(deg * MathF.PI / 180f));

    [Theory]
    [InlineData(0f, -1f)]    // struck in front: pushed back
    [InlineData(-1f, 0f)]    // struck on the right: pushed left
    [InlineData(0f, 1f)]     // struck from behind: pushed forward
    [InlineData(1f, 0f)]     // struck on the left: pushed right
    public void The_clip_by_hit_side_leans_the_way_the_hit_pushes(float x, float y)
    {
        var away = new Num.Vector2(x, y);
        for (int id = 1; id < 40; id++)
        {
            int i = MusouOrkReactPlayback.Pick(away, Boy, id, Body);
            Assert.InRange(i, 0, Boy.Length - 1);
            Assert.NotEqual(Headshot, i);
            Assert.True(Num.Vector2.Dot(away, Boy[i]) >= MusouOrkReactPlayback.MinFit, $"({x},{y}) id {id}: clip {i} fits {Num.Vector2.Dot(away, Boy[i]):F2}");
        }
    }

    [Fact]
    public void No_clip_is_ever_taken_leaning_the_other_way()
    {
        for (int deg = 0; deg < 360; deg += 5)
            for (int id = 1; id < 12; id++)
            {
                var d = Dir(deg);
                int i = MusouOrkReactPlayback.Pick(d, Boy, id);
                if (i >= 0) Assert.True(Num.Vector2.Dot(d, Boy[i]) >= MusouOrkReactPlayback.MinFit - 1e-5f, $"{deg} deg: clip {i}");
            }
    }

    [Fact]
    public void A_direction_no_clip_fits_takes_the_procedural_lean()
    {
        var leftOnly = new[] { new Num.Vector2(-1f, 0f), new Num.Vector2(-0.9f, 0.43f) };
        Assert.Equal(-1, MusouOrkReactPlayback.Pick(new Num.Vector2(1f, 0f), leftOnly, 3));   // pushed right: nothing leans right
        Assert.Equal(-1, MusouOrkReactPlayback.Pick(Num.Vector2.Zero, leftOnly, 3));
        Assert.Equal(-1, MusouOrkReactPlayback.Pick(new Num.Vector2(1f, 0f), [Num.Vector2.Zero], 3));
    }

    [Fact]
    public void The_same_Ork_takes_the_same_clip_and_a_wave_spreads_over_the_close_fits()
    {
        var away = new Num.Vector2(-1f, 0f);   // Mid_L, Low_L and High_R all fit within the spread
        Assert.Equal(MusouOrkReactPlayback.Pick(away, Boy, 17, Body), MusouOrkReactPlayback.Pick(away, Boy, 17, Body));
        var picks = Enumerable.Range(1, 60).Select(id => MusouOrkReactPlayback.Pick(away, Boy, id, Body)).Distinct().Count();
        Assert.True(picks >= 2, $"{picks} clips over 60 Orks");
    }

    [Fact]
    public void Weights_are_never_negative_and_never_past_the_cap()
    {
        foreach (float size in new[] { 0f, 0.1f, 0.5f, 1f, 2f, 2.5f, 10f })
            foreach (float len in new[] { 0.05f, 0.15f, 0.41f, 1f })
            {
                float w = MusouOrkReactPlayback.Weight(size, 0.414f, len);
                Assert.InRange(w, 0f, MusouOrkReactPlayback.WeightMax);
            }
        Assert.Equal(0f, MusouOrkReactPlayback.Weight(-1f, 0.414f, 0.4f));
        Assert.Equal(0f, MusouOrkReactPlayback.Weight(1f, 0.414f, 0f));
        // a light hit on a strong clip lies under its authored size (the twist of 2026-11-29 came from a weight near 1 and over)
        Assert.InRange(MusouOrkReactPlayback.Weight(1f, 0.414f, 0.41f), 0.5f, 0.8f);
    }

    [Fact]
    public void A_clip_too_weak_to_read_is_left_out()
    {
        Assert.True(MusouOrkReactPlayback.Strong(0.41f, 0.414f));
        Assert.False(MusouOrkReactPlayback.Strong(0.075f, 0.414f));   // the Boy's headshot and the gun Boy's High_L at weight 1
        float edge = MusouOrkReactPlayback.MinTravelShare * 0.414f / MusouOrkReactPlayback.WeightMax;
        Assert.True(MusouOrkReactPlayback.Strong(edge + 1e-4f, 0.414f));
        Assert.False(MusouOrkReactPlayback.Strong(edge - 1e-4f, 0.414f));
    }

    [Fact]
    public void The_blend_rises_and_falls_over_the_graphs_0_167_s_and_stays_in_0_to_1()
    {
        const float len = 0.633f;
        Assert.Equal(0f, MusouOrkReactPlayback.Blend(0f, len));
        Assert.Equal(0f, MusouOrkReactPlayback.Blend(len, len));
        Assert.Equal(1f, MusouOrkReactPlayback.Blend(MusouOrkReactPlayback.BlendSeconds, len), 4);
        Assert.Equal(1f, MusouOrkReactPlayback.Blend(len - MusouOrkReactPlayback.BlendSeconds, len), 4);
        float prev = 0f;
        for (float t = 0f; t <= MusouOrkReactPlayback.BlendSeconds; t += 1f / 30f) { float b = MusouOrkReactPlayback.Blend(t, len); Assert.True(b >= prev - 1e-6f); prev = b; }
        for (float t = -1f; t < 2f; t += 0.01f) Assert.InRange(MusouOrkReactPlayback.Blend(t, len), 0f, 1f);
        Assert.InRange(MusouOrkReactPlayback.Blend(0.05f, 0.08f), 0f, 1f);   // a clip shorter than two blends
    }

    [Fact]
    public void A_hit_inside_the_window_pulses_and_one_after_it_restarts()
    {
        var r = new MusouOrkReaction();
        Assert.True(r.Hit(new Num.Vector2(0f, -1f), 1f, 0f, false));
        r.Choose(3, 0.633f, 0.65f, MusouOrkReactPlayback.RetriggerShare);
        float dt = 1f / 30f, t = 0f;
        int restarts = 0;
        int clipAtStart = r.Clip;
        // automatic fire at 12 a second from the left: the clip in play keeps its slot until the window, then restarts
        for (int k = 0; k < 36; k++)
        {
            t += dt; r.Step(dt);
            float before = r.ClipAge;
            if (k % 3 == 0)
            {
                bool restarted = r.Hit(new Num.Vector2(1f, 0f), 1f, 0f, false);
                if (restarted) { restarts++; Assert.True(before >= 0.667f * 0.633f - 1e-4f, $"restart at {before:F3} s"); r.Choose(5, 0.633f, 0.65f, MusouOrkReactPlayback.RetriggerShare); clipAtStart = r.Clip; }
                else Assert.Equal(clipAtStart, r.Clip);   // inside the window: the clip in play is kept
            }
            Assert.True(r.WeightNow >= 0f && r.FromWeightNow >= 0f);
        }
        Assert.InRange(restarts, 1, 4);   // 1.2 s of fire: about one restart per 0.42 s window, never one per shot (12)
        Assert.True(r.Pulse.Active);
    }

    [Fact]
    public void Two_attackers_inside_the_window_never_switch_the_clip()
    {
        var r = new MusouOrkReaction();
        r.Hit(new Num.Vector2(0f, -1f), 1f, 0f, false);
        r.Choose(3, 0.633f, 0.65f, MusouOrkReactPlayback.RetriggerShare);
        float dt = 1f / 30f;
        var prevPulse = Num.Vector2.Zero;
        float worstStep = 0f;
        for (int k = 0; k < 12; k++)   // 0.4 s, inside the window (0.42 s): front and left alternating every frame
        {
            r.Step(dt);
            Assert.False(r.Hit(k % 2 == 0 ? new Num.Vector2(0f, -1f) : new Num.Vector2(1f, 0f), 1.3f, 0f, false));
            Assert.Equal(3, r.Clip);
            worstStep = MathF.Max(worstStep, (r.Pulse.Value - prevPulse).Length());
            prevPulse = r.Pulse.Value;
        }
        // the pulse follows smoothly: never more than a third of its size in one frame (the old track jumped a full size)
        Assert.True(worstStep <= MusouOrkReactPlayback.PulseShare * 1.3f * 0.4f, $"pulse step {worstStep:F3}");
    }

    [Fact]
    public void A_restart_crossfades_the_leaving_clip_out_over_the_blend()
    {
        var r = new MusouOrkReaction();
        r.Hit(new Num.Vector2(0f, -1f), 1f, 0f, false);
        r.Choose(3, 0.633f, 0.65f, MusouOrkReactPlayback.RetriggerShare);
        for (int k = 0; k < 15; k++) r.Step(1f / 30f);   // 0.5 s: past the window
        float shareBefore = r.Share;
        Assert.True(r.Hit(new Num.Vector2(1f, 0f), 1f, 0f, false));
        Assert.Equal(3, r.FromClip);
        Assert.True(r.FromWeightNow > 0f);
        Assert.Equal(shareBefore, r.Share, 4);   // the far tier's lean does not drop to nothing at the restart
        r.Choose(5, 0.633f, 0.65f, MusouOrkReactPlayback.RetriggerShare);
        for (int k = 0; k < 6; k++) r.Step(1f / 30f);
        Assert.Equal(-1, r.FromClip);
        Assert.Equal(0f, r.FromWeightNow);
    }

    [Fact]
    public void A_procedural_lean_restarted_under_sustained_fire_never_drops_in_one_frame()
    {
        // review M2 (review 2 M3: hits every 12 frames, clear of the 10-frame window's edge; the lean is checked to be drawn before each restart): the procedural lean (no clip fits)
        // re-triggered under sustained fire; the share and the drawn lean, whole and procedural part, stay continuous at every restart
        var r = new MusouOrkReaction();
        var away = new Num.Vector2(0f, -1f);
        r.Hit(away, 1f, 0f, false);
        r.Choose(-1, 0f, 0f, MusouOrkReactPlayback.RetriggerShare);
        const float dt = 1f / 30f;
        float lastShare = r.Share, worstShare = 0f, worstLean = 0f, worstProc = 0f;
        var lastLean = r.Lean;
        var lastProc = r.ProceduralLean;
        int restarts = 0;
        for (int k = 1; k <= 96; k++)
        {
            r.Step(dt);
            if (k % 12 == 0)
            {
                Assert.True(r.Lean.Length() > 0.2f, $"frame {k}: the lean is drawn before the restart ({r.Lean.Length():F3})");
                Assert.True(r.Hit(away, 1f, 0f, false), $"frame {k}: past the window, the hit restarts");
                r.Choose(-1, 0f, 0f, MusouOrkReactPlayback.RetriggerShare);
                restarts++;
            }
            worstShare = MathF.Max(worstShare, MathF.Abs(r.Share - lastShare));
            worstLean = MathF.Max(worstLean, (r.Lean - lastLean).Length());
            worstProc = MathF.Max(worstProc, (r.ProceduralLean - lastProc).Length());
            lastShare = r.Share; lastLean = r.Lean; lastProc = r.ProceduralLean;
        }
        Assert.Equal(8, restarts);
        Assert.True(worstShare < 0.4f, $"share stepped {worstShare:F3} in one frame");
        Assert.True(worstLean < 0.4f, $"lean stepped {worstLean:F3} in one frame");
        Assert.True(worstProc < 0.4f, $"procedural lean stepped {worstProc:F3} in one frame");
    }

    [Theory]
    [InlineData(true)]    // a procedural lean replaced by a clip
    [InlineData(false)]   // a clip replaced by a procedural lean
    public void A_restart_between_clip_and_procedural_fades_the_procedural_part_and_never_doubles_it(bool fromProcedural)
    {
        // review 2 M2/M3: the skinned tier lays only the procedural part; it eases out under a clip that took over, and a procedural lean replacing a clip starts from nothing (the clip crossfades itself)
        var r = new MusouOrkReaction();
        var away = new Num.Vector2(0f, -1f);
        r.Hit(away, 1f, 0f, false);
        if (fromProcedural) r.Choose(-1, 0f, 0f, MusouOrkReactPlayback.RetriggerShare); else r.Choose(3, 0.633f, 0.65f, MusouOrkReactPlayback.RetriggerShare);
        for (int k = 0; k < 13; k++) r.Step(1f / 30f);   // 0.433 s: past either window (procedural 0.333 s, clip 0.422 s), the procedural lean still drawn
        var proc = r.ProceduralLean;
        if (fromProcedural) Assert.True(proc.Length() > 0.2f, $"procedural lean drawn before the restart ({proc.Length():F3})");
        else Assert.Equal(0f, proc.Length(), 4);
        Assert.True(r.Hit(away, 1f, 0f, false));
        Assert.Equal(fromProcedural, r.FromProcLean.Length() > 0f);   // only a procedural lean leaves a procedural part to fade
        Assert.Equal(proc.Length(), r.ProceduralLean.Length(), 4);   // the restart frame lays what was laid
        if (fromProcedural) r.Choose(3, 0.633f, 0.65f, MusouOrkReactPlayback.RetriggerShare); else r.Choose(-1, 0f, 0f, MusouOrkReactPlayback.RetriggerShare);
        var last = r.ProceduralLean;
        for (int k = 0; k < 6; k++)
        {
            r.Step(1f / 30f);
            Assert.True((r.ProceduralLean - last).Length() < 0.4f, $"frame {k}: procedural part stepped {(r.ProceduralLean - last).Length():F3}");
            last = r.ProceduralLean;
        }
        if (fromProcedural)
        {
            Assert.Equal(0f, r.ProceduralLean.Length(), 4);   // the clip has taken over: no procedural lean under it
            Assert.Equal(-1, r.FromClip);                     // and no clip to crossfade from a procedural lean
        }
        else Assert.True(r.FromWeightNow == 0f && r.ProceduralLean.Length() > 0f);   // the clip has crossfaded out; the procedural lean alone
    }

    [Fact]
    public void A_second_hit_before_the_pick_keeps_the_leaving_clip_fading()
    {
        // review 2 L6
        var r = new MusouOrkReaction();
        r.Hit(new Num.Vector2(0f, -1f), 1f, 0f, false);
        r.Choose(3, 0.633f, 0.65f, MusouOrkReactPlayback.RetriggerShare);
        for (int k = 0; k < 15; k++) r.Step(1f / 30f);
        Assert.True(r.Hit(new Num.Vector2(1f, 0f), 1f, 0f, false));
        Assert.Equal(3, r.FromClip);
        r.Step(1f / 30f);
        float fading = r.FromWeightNow;
        Assert.True(fading > 0f);
        Assert.True(r.Hit(new Num.Vector2(-1f, 0f), 1f, 0f, false));   // still unpicked: restarts at once
        Assert.Equal(3, r.FromClip);
        Assert.Equal(fading, r.FromWeightNow, 4);
    }

    [Fact]
    public void A_clip_picked_late_still_plays_from_its_start()
    {
        // review 2 L7: an Ork first drawn near a few frames after the hit
        var r = new MusouOrkReaction();
        r.Hit(new Num.Vector2(0f, -1f), 1f, 0f, false);
        for (int k = 0; k < 6; k++) r.Step(1f / 30f);   // 0.2 s unpicked
        r.Choose(3, 0.633f, 0.65f, MusouOrkReactPlayback.RetriggerShare);
        Assert.Equal(0f, r.ClipAge, 4);
        Assert.Equal(0f, r.WeightNow, 4);
        r.Step(1f / 30f);
        Assert.InRange(r.ClipAge, 0.03f, 0.04f);
    }

    [Fact]
    public void A_restart_from_the_other_side_turns_the_lean_over_the_blend_not_in_one_frame()
    {
        // review m3: two attackers on opposite sides; the far tier's lean eases from the old side to the new
        var r = new MusouOrkReaction();
        r.Hit(new Num.Vector2(1f, 0f), 1f, 0f, false);
        r.Choose(-1, 0f, 0f, MusouOrkReactPlayback.RetriggerShare);
        for (int k = 0; k < 12; k++) r.Step(1f / 30f);   // 0.4 s: past the window (0.667 of 0.5 s)
        var before = r.Lean;
        Assert.True(before.X > 0.3f);
        Assert.True(r.Hit(new Num.Vector2(-1f, 0f), 1f, 0f, false));
        Assert.Equal(before.X, r.Lean.X, 4);   // the restart frame draws what was drawn
        r.Choose(-1, 0f, 0f, MusouOrkReactPlayback.RetriggerShare);
        r.Step(1f / 30f);
        Assert.True(r.Lean.X > 0f, $"one frame after the restart the lean is still on the old side ({r.Lean.X:F3})");
        for (int k = 0; k < 10; k++) r.Step(1f / 30f);
        Assert.True(r.Lean.X < 0f, $"after the blend the lean is on the new side ({r.Lean.X:F3})");
    }

    [Fact]
    public void A_reaction_never_picked_expires_after_the_procedural_length()
    {
        // review m1: an Ork beyond the picking range (or dying, or knocked) never has its clip chosen; its reaction still ends
        var r = new MusouOrkReaction();
        Assert.True(r.Hit(new Num.Vector2(0f, -1f), 1f, 0f, false));
        Assert.Equal(MusouOrkReaction.Unpicked, r.Clip);
        int frames = 0;
        while (r.Step(1f / 30f) && frames < 1000) frames++;
        Assert.False(r.Active);
        Assert.InRange(frames, 1, (int)MathF.Ceiling(MusouOrkReaction.ProceduralSeconds * 30f) + 1);
    }

    [Theory]
    [InlineData(0.95f, true, 1.00f, 0.02f, 1.02f, MusouStaggerHit.None)]      // the report came before the Stagger started (not newer than the start)
    [InlineData(1.03f, true, 1.00f, 0.03f, 1.03f, MusouStaggerHit.Swap)]      // the staggering blow's own report, within 0.05 s: it chooses the side only
    [InlineData(1.40f, true, 1.00f, 0.40f, 1.40f, MusouStaggerHit.Restart)]   // a later heavy melee blow inside the Stagger: blend again
    [InlineData(1.40f, false, 1.00f, 0.40f, 1.40f, MusouStaggerHit.None)]     // a later shot: a shot never staggers
    [InlineData(1.03f, false, 1.00f, 0.03f, 1.03f, MusouStaggerHit.None)]     // a shot within 0.05 s does not choose the side either (review 3 L5)
    [InlineData(1.40f, true, 1.00f, 0.40f, 2.50f, MusouStaggerHit.None)]      // a stale report (1.1 s old)
    [InlineData(1.40f, true, 1.40f, 0.40f, 1.45f, MusouStaggerHit.None)]      // already taken into account
    [InlineData(1.50f, true, 1.00f, 0.05f, 1.50f, MusouStaggerHit.Restart)]   // exactly 0.05 s into the Stagger: a restart (review 4 nit)
    [InlineData(1.50f, true, 1.00f, 0.40f, 2.50f, MusouStaggerHit.Restart)]   // exactly 1 s old: still fresh (review 4 nit)
    public void A_hit_report_during_a_Stagger_swaps_restarts_or_does_nothing(float hitAt, bool staggers, float used, float staggerAge, float now, MusouStaggerHit expected)
    {
        // review 3 M2: the re-stagger decision as a pure rule (crowd clock, s)
        Assert.Equal(expected, MusouOrkReactPlayback.StaggerHit(hitAt, staggers, used, staggerAge, now));
    }

    [Theory]
    [InlineData(false, 0f, false, false, 1.0f, true)]    // nothing kept yet
    [InlineData(true, 1.0f, true, false, 1.2f, false)]   // review 4 Medium 1: the server's report of a blast 0.2 s after Blast()'s own staggering note keeps the blast's side
    [InlineData(true, 1.0f, true, false, 1.0f, false)]   // review 4 Low 2: a teammate's shot in the same batch (same clock) keeps the staggering report
    [InlineData(true, 1.0f, true, false, 1.6f, true)]    // the staggering note is 0.6 s old: the shot replaces it
    [InlineData(true, 1.0f, true, true, 1.2f, true)]     // a newer staggering report replaces it
    [InlineData(true, 1.0f, false, false, 1.0f, true)]   // shots replace shots
    public void A_non_staggering_report_never_erases_a_fresh_staggering_one(bool hasKept, float keptAt, bool keptStaggers, bool newStaggers, float now, bool replaces)
    {
        Assert.Equal(replaces, MusouOrkReactPlayback.ReplacesHit(hasKept, keptAt, keptStaggers, newStaggers, now));
    }

    [Fact]
    public void A_reaction_ends_once_its_clip_and_pulse_are_over()
    {
        var r = new MusouOrkReaction();
        r.Hit(new Num.Vector2(0f, -1f), 1f, 0f, false);
        r.Choose(3, 0.5f, 0.65f, MusouOrkReactPlayback.RetriggerShare);
        int frames = 0;
        while (r.Step(1f / 30f) && frames < 300) frames++;
        Assert.InRange(frames, 14, 16);
        Assert.False(r.Active);
    }

    [Fact]
    public void The_procedural_lean_blends_like_a_clip_and_a_blast_waits_its_delay()
    {
        var r = new MusouOrkReaction();
        r.Hit(new Num.Vector2(1f, 0f), 1f, 0.06f, false);
        r.Choose(-1, 0f, 0f, MusouOrkReactPlayback.RetriggerShare);
        Assert.Equal(MusouOrkReaction.ProceduralSeconds, r.Length);
        r.Step(0.03f);
        Assert.Equal(0f, r.Share);   // still in the blast's delay
        r.Step(0.06f);
        Assert.True(r.Share > 0f);
        Assert.True(r.Share < 0.2f);   // 30 ms into a 0.167 s blend, not the old 40 ms rise
    }

    [Fact]
    public void The_arm_mask_lays_spine_neck_and_head_whole_the_arms_at_a_quarter_and_never_the_legs()
    {
        // root 0, pelvis 1, spine1 2, spine2 3, spine3 4, neck 5, head 6, L clavicle 7, L upper arm 8, L hand 9, R clavicle 10, R hand 11, L thigh 12, R thigh 13, jaw 14 (under the head)
        int[] parents = [-1, 0, 1, 2, 3, 4, 5, 4, 7, 8, 4, 10, 1, 1, 6];
        var w = MusouOrkReactPlayback.MaskWeights(parents, spine1: 2, spine2: 3, spine3: 4, neck: 5);
        Assert.Equal(0f, w[0]); Assert.Equal(0f, w[1]); Assert.Equal(0f, w[12]); Assert.Equal(0f, w[13]);
        Assert.Equal(1f, w[2]); Assert.Equal(1f, w[3]); Assert.Equal(1f, w[4]); Assert.Equal(1f, w[5]); Assert.Equal(1f, w[6]); Assert.Equal(1f, w[14]);
        foreach (int arm in new[] { 7, 8, 9, 10, 11 }) Assert.Equal(MusouOrkReactPlayback.ArmShare, w[arm]);
        Assert.Equal(0.25f, MusouOrkReactPlayback.ArmShare);
    }

    [Theory]
    [InlineData(0f, -1f, "Front")]
    [InlineData(0f, 1f, "Back")]
    public void The_Stagger_clip_is_front_or_back_by_the_hit_side(float x, float y, string side)
    {
        for (int id = 1; id < 20; id++)
        {
            string name = MusouOrkReactPlayback.StaggerClip(new Num.Vector2(x, y), id);
            Assert.StartsWith($"BOY_1HM_REC_Lt_{side}_", name);
            Assert.EndsWith("_01", name);
        }
        Assert.EndsWith("_L_01", MusouOrkReactPlayback.StaggerClip(new Num.Vector2(1f, -1f), 3));
        Assert.EndsWith("_R_01", MusouOrkReactPlayback.StaggerClip(new Num.Vector2(-1f, -1f), 3));
        Assert.Contains("_Front_", MusouOrkReactPlayback.StaggerClip(new Num.Vector2(1f, 1e-6f), 3));   // a pure side hit: the front reaction
    }

    [Fact]
    public void The_graph_values_are_the_originals()
    {
        Assert.Equal(0.167f, MusouOrkReactPlayback.BlendSeconds);
        Assert.Equal(0.667f, MusouOrkReactPlayback.RetriggerShare);
        Assert.Equal(0.37f, MusouOrkReactPlayback.HeadshotRetriggerShare);
        Assert.Equal(0.4f, MusouOrkReactPlayback.NobLightRetriggerShare);
        Assert.Equal(0.52f, MusouOrkReactPlayback.NobBigRetriggerShare);
        Assert.InRange(MusouOrkReactPlayback.StaggerBlendSeconds, 0.15f, 0.2f);
    }
}
