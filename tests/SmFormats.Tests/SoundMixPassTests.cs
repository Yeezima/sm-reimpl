using SmContent;
using Xunit;

namespace SmFormats.Tests;

/// <summary>sound/mix-and-reloads: the mix pass's values and the reload sounds' single source (no install needed).</summary>
public class SoundMixPassTests
{
    [Fact]
    public void Fire_and_hit_offsets_are_louder_and_hits_are_high_passed()
    {
        Assert.Equal(SoundMixPass.FireGainDb, SoundMixPass.Fire(false).GainDb);
        Assert.False(SoundMixPass.Fire(false).HighPass);
        var hit = SoundMixPass.Hit(false);
        Assert.True(hit.GainDb > 0f && hit.HighPass);
        Assert.True(SoundMixPass.Fire(true).IsNone && SoundMixPass.Hit(true).IsNone && SoundMixPass.JumpTail(true).IsNone);   // --sound-mix-classic
    }

    [Fact]
    public void An_offset_sum_keeps_the_high_pass_and_the_deepest_tail()
    {
        var sum = new VoiceOffset(0f, -400f, 40f).Plus(SoundMixPass.Hit(false));   // the deeper bolter impact, then the pass
        Assert.True(sum.HighPass);
        Assert.Equal(-400f, sum.PitchCents);
        Assert.Equal(SoundMixPass.HitGainDb, sum.GainDb);
        Assert.Equal(-15f, new VoiceOffset(TailDb: -15f).Plus(new VoiceOffset(TailDb: -6f)).TailDb);
        Assert.False(VoiceOffset.None.Plus(VoiceOffset.None).HighPass);
    }

    [Fact]
    public void The_master_is_ten_percent_up()
    {
        Assert.Equal(1.1f, MathF.Pow(10f, SoundMixPass.MasterBusDb(1f, false) / 20f), 3);
        Assert.Equal(0f, SoundMixPass.MasterBusDb(1f, true), 3);
        Assert.Equal(-80f, SoundMixPass.MasterBusDb(0f, false));   // muted stays muted
        Assert.Equal(1.1f * 0.5f, MathF.Pow(10f, SoundMixPass.MasterBusDb(0.5f, false) / 20f), 3);
    }

    [Fact]
    public void The_master_limiter_and_the_volume_after_it_never_leave_above_the_ceiling()
    {
        // hit-signatures P7: Godot applies a bus's volume after its effects, so the output peak is the limiter's ceiling plus the bus volume
        foreach (float slider in new[] { 1f, 0.95f, 0.91f, 0.9f, 0.5f, 0.05f })
        {
            float busDb = SoundMixPass.MasterBusDb(slider, false);
            float ceiling = SoundMixPass.MasterLimiterCeilingDb(busDb);
            Assert.True(ceiling + busDb <= SoundMixPass.MasterCeilingDb + 1e-4f, $"slider {slider}: output peak {ceiling + busDb:F3} dBFS");
            Assert.True(ceiling <= SoundMixPass.MasterCeilingDb);   // never a higher ceiling than before
        }
        Assert.Equal(SoundMixPass.MasterCeilingDb, SoundMixPass.MasterLimiterCeilingDb(SoundMixPass.MasterBusDb(1f, false)) + SoundMixPass.MasterBoostDb, 4);   // full slider: -1.13 dB, the Musou clip guard's
        Assert.Equal(SoundMixPass.MasterCeilingDb, SoundMixPass.MasterLimiterCeilingDb(SoundMixPass.MasterBusDb(0.5f, false)));   // a volume below 0 dB keeps -0.3 (it only lowers the peak)
        Assert.Equal(SoundMixPass.MasterCeilingDb, SoundMixPass.MasterLimiterCeilingDb(SoundMixPass.MasterBusDb(1f, false), old: true));   // --old-master-ceiling
        Assert.True(SoundMixPass.MasterCeilingDb + SoundMixPass.MasterBusDb(1f, false) > 0f);   // the old path's full-slider peak was over full scale (+0.53 dBFS)
    }

    [Fact]
    public void A_volume_change_updates_the_existing_master_limiter_and_the_clip_guard_owns_its_ceiling()
    {
        // Review F8 (2026-12-02): the wiring of SoundSystem.ApplyMasterVolume / SetClipGuard, engine-free.
        Assert.Equal(SoundMixPass.MasterLimiterStep.Update, SoundMixPass.MasterLimiterPlan(mixClassic: false, hasLimiter: true));   // an existing limiter is updated, not left
        Assert.Equal(SoundMixPass.MasterLimiterStep.Add, SoundMixPass.MasterLimiterPlan(false, false));
        Assert.Equal(SoundMixPass.MasterLimiterStep.None, SoundMixPass.MasterLimiterPlan(true, true));     // --sound-mix-classic: no limiter on Master
        Assert.Equal(SoundMixPass.MasterLimiterStep.None, SoundMixPass.MasterLimiterPlan(true, false));
        const float Guard = -1.13f;
        float full = SoundMixPass.MasterBusDb(1f, false), half = SoundMixPass.MasterBusDb(0.5f, false);
        // Guard off: the ceiling follows the slider (a full slider and a half one differ, so a stale ceiling would show).
        Assert.Equal(SoundMixPass.MasterLimiterCeilingDb(full), SoundMixPass.MasterLimiterCeilingFor(full, clipGuardOn: false, Guard));
        Assert.Equal(SoundMixPass.MasterCeilingDb, SoundMixPass.MasterLimiterCeilingFor(half, false, Guard));
        Assert.NotEqual(SoundMixPass.MasterLimiterCeilingFor(full, false, Guard), SoundMixPass.MasterLimiterCeilingFor(half, false, Guard));
        Assert.Equal(SoundMixPass.MasterCeilingDb, SoundMixPass.MasterLimiterCeilingFor(full, false, Guard, old: true));   // --old-master-ceiling
        // Guard on: its own ceiling whatever the slider.
        Assert.Equal(Guard, SoundMixPass.MasterLimiterCeilingFor(full, true, Guard));
        Assert.Equal(Guard, SoundMixPass.MasterLimiterCeilingFor(half, true, Guard));
        Assert.Equal(Guard, SoundMixPass.MasterLimiterCeilingFor(full, true, Guard, old: true));
    }

    [Fact]
    public void Musou_Mode_and_Warfront_keep_the_old_master_ceiling()
    {
        // Review finding 2 (2026-12-02; the brief: Musou Mode and Warfront unaffected): outside Classic PvP the old ceiling stays at every slider while the clip guard is off
        // (Musou's A/B "guard off" variant shows the old limiter again); Classic and the menus (the default) take the new one; the clip guard still owns its ceiling.
        const float Guard = -1.13f;
        float full = SoundMixPass.MasterBusDb(1f, false), half = SoundMixPass.MasterBusDb(0.5f, false);
        Assert.Equal(SoundMixPass.MasterCeilingDb, SoundMixPass.MasterLimiterCeilingFor(full, clipGuardOn: false, Guard, classicMatch: false));
        Assert.Equal(SoundMixPass.MasterCeilingDb, SoundMixPass.MasterLimiterCeilingFor(half, false, Guard, classicMatch: false));
        Assert.Equal(SoundMixPass.MasterLimiterCeilingDb(full), SoundMixPass.MasterLimiterCeilingFor(full, false, Guard, classicMatch: true));
        Assert.Equal(SoundMixPass.MasterLimiterCeilingDb(full), SoundMixPass.MasterLimiterCeilingFor(full, false, Guard));   // the default: Classic and the menus
        Assert.True(SoundMixPass.MasterLimiterCeilingFor(full, false, Guard) < SoundMixPass.MasterCeilingDb);   // so the two really differ at a full slider
        Assert.Equal(Guard, SoundMixPass.MasterLimiterCeilingFor(full, true, Guard, classicMatch: false));
        Assert.Equal(SoundMixPass.MasterCeilingDb, SoundMixPass.MasterLimiterCeilingFor(full, false, Guard, old: true, classicMatch: true));   // --old-master-ceiling in Classic
    }

    [Fact]
    public void The_sound_system_sets_the_master_limiter_through_the_pinned_rules()
    {
        // Review F8: a source guard that SoundSystem uses the rules above at both places (the engine calls themselves need Godot).
        string? root = null;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null && root is null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "SmReimpl.slnx"))) root = d.FullName;
        Assert.NotNull(root);
        string src = File.ReadAllText(Path.Combine(root!, "client", "SoundSystem.cs"));
        string Body(string signature)
        {
            int at = src.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, signature);
            int open = src.IndexOf('{', at), depth = 0;
            for (int i = open; i < src.Length; i++)
            {
                if (src[i] == '{') depth++;
                else if (src[i] == '}' && --depth == 0) return src[open..(i + 1)];
            }
            throw new InvalidOperationException(signature);
        }
        string apply = Body("public static void ApplyMasterVolume(float linear)");
        Assert.Contains("SoundMixPass.MasterLimiterPlan(MixClassic, existing is not null)", apply);
        Assert.Contains("existing!.CeilingDb = MasterLimiterCeiling(s_clipGuardOn)", apply);
        Assert.Contains("CeilingDb = MasterLimiterCeiling(s_clipGuardOn), PreGainDb = 0f", apply);
        string guard = Body("public void SetClipGuard(bool on)");
        Assert.Contains("s_clipGuardOn = on;", guard);
        Assert.Contains("limiter.CeilingDb = MasterLimiterCeiling(on)", guard);
        // Review finding 2: the match kind goes into the rule, and a change of kind re-sets the limiter at once (Musou Mode and Warfront keep the old ceiling).
        Assert.Contains("SoundMixPass.MasterLimiterCeilingFor(AudioServer.GetBusVolumeDb(0), clipGuardOn, MusouSoundscape.GuardMasterCeilingDb, OldMasterCeiling, s_classicMatch)", src);
        string kind = Body("public static void SetClassicMatch(bool classic)");
        Assert.Contains("s_classicMatch = classic;", kind);
        Assert.Contains("limiter.CeilingDb = MasterLimiterCeiling(s_clipGuardOn)", kind);
        // The network view sets it from its profile at the start (_Ready, so the loading screen already has it), from the match each frame, and puts the menus' kind back when it leaves.
        string view = File.ReadAllText(Path.Combine(root!, "client", "NetworkView.Sound.cs"));
        Assert.Contains("SoundSystem.SetClassicMatch(SmClient.ImpactRules.PlayerHitFxRules.Classic(MatchExtras));", view);
        string main = File.ReadAllText(Path.Combine(root!, "client", "NetworkView.cs"));
        Assert.Contains("SoundSystem.SetClassicMatch(true);", main);
        int ready = main.IndexOf("public override void _Ready()", StringComparison.Ordinal), exit = main.IndexOf("public override void _ExitTree()", StringComparison.Ordinal);
        int atStart = main.IndexOf("SoundSystem.SetClassicMatch(SmClient.ImpactRules.PlayerHitFxRules.Classic(MatchExtras));", StringComparison.Ordinal);
        Assert.True(ready >= 0 && atStart > ready && (exit < 0 || exit < ready || atStart < exit), "SetClassicMatch from the profile inside NetworkView._Ready");
    }

    [Fact]
    public void The_jump_pack_tail_keeps_the_first_burst_and_fades_after_it()
    {
        float tail = SoundMixPass.JumpTailDb;
        Assert.Equal(0f, SoundMixPass.TailGainDb(tail, 0.0));
        Assert.Equal(0f, SoundMixPass.TailGainDb(tail, SoundMixPass.JumpTailHoldSeconds));
        Assert.Equal(tail / 2f, SoundMixPass.TailGainDb(tail, SoundMixPass.JumpTailHoldSeconds + SoundMixPass.JumpTailFadeSeconds / 2), 3);
        Assert.Equal(tail, SoundMixPass.TailGainDb(tail, 3.0));
        Assert.Equal(0f, SoundMixPass.TailGainDb(0f, 3.0));   // a voice without the fade
    }

    [Theory]
    [InlineData("SM_RNG_Bolter_Reload_UB_S_01")]
    [InlineData("SM_RNG_StalkerBolter_Reload_UB_S_01")]
    [InlineData("SM_1HR_RNG_BoltPistol_Reload_UB_S_01")]
    [InlineData("BOY_2HR_RNG_Reload_S_01")]
    public void A_reload_clip_posts_no_tag_sounds_from_the_animation(string clip)
    {
        Assert.True(SoundTriggers.IsReloadClip(clip));
        Assert.False(SoundTriggers.ClipTagsPostSounds(clip));
    }

    [Theory]
    [InlineData("SM_MEL_Combo_A_01")]
    [InlineData("SM_2HR_RNG_GrenadeToss")]
    public void Other_clips_still_post_their_tag_sounds(string clip) => Assert.True(SoundTriggers.ClipTagsPostSounds(clip));

    // The bolter's reload tags (fractions of the reload, as in fix/camera-zoom-misc's notes: remove clip, load clip, pull bolt, release bolt), over a 2.2 s reload.
    static readonly (string, float)[] BolterTags = [("remove", 0f), ("load", 0.214f), ("pull", 0.543f), ("release", 0.614f)];

    [Fact]
    public void A_fresh_reload_schedules_every_sound_once_at_its_time()
    {
        var due = ReloadSoundGuard.Remaining(BolterTags, 2.2f, 0f, 0.05);
        Assert.Equal(new[] { "remove", "load", "pull", "release" }, due.Select(d => d.Tag));
        Assert.Equal(0.214 * 2.2, due[1].Delay, 3);
    }

    [Fact]
    public void A_reload_picked_up_again_plays_only_what_is_left()
    {
        // A prediction correction cancelled the reload and the next frame sees it again 1.0 s in: the clip and load sounds already played, only the bolt is left.
        var due = ReloadSoundGuard.Remaining(BolterTags, 2.2f, 1.0f, 0.05);
        Assert.Equal(new[] { "pull", "release" }, due.Select(d => d.Tag));
        Assert.Equal(0.543 * 2.2 - 1.0, due[0].Delay, 3);
    }

    [Fact]
    public void The_whole_reload_sequence_posts_each_sound_once()
    {
        // Simulated frames of one reload with a misprediction blip at 0.6 s (the reload left drops to 0 for one frame and comes back): every tag is posted exactly once.
        var guard = new ReloadSoundGuard();
        var posted = new List<string>();
        var pending = new List<(double Due, string Tag, int Instance)>();
        const float length = 2.2f, tick = 1f / 30f;
        float prevLeft = 0f;
        for (int frame = 0; frame <= 90; frame++)
        {
            double now = frame * tick;
            float left = frame == 18 ? 0f : Math.Max(0f, length - (float)now);   // blip
            if (prevLeft > 0f && left <= 0f && prevLeft > tick * 1.5f) guard.Cancel(1);
            if (left > 0f && prevLeft <= 0f && guard.Start(1, now, length) is int instance)
                foreach (var (tag, delay) in ReloadSoundGuard.Remaining(BolterTags, length, length - left, tick * 1.5))
                    pending.Add((now + delay, tag, instance));
            foreach (var p in pending.Where(p => p.Due <= now + 1e-9).ToList())
            {
                pending.Remove(p);
                if (left > 0f && guard.Current(1, p.Instance)) posted.Add(p.Tag);
            }
            prevLeft = left;
        }
        Assert.Equal(new[] { "remove", "load", "pull", "release" }, posted);
    }
}
