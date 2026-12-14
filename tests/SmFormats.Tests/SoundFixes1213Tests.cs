using SmContent;

namespace SmFormats.Tests;

/// <summary>
/// sounds-bubble-1213 (owner 2026-12-13): instance limits ranked by audibility (A1, with a synthetic 16-player replay), the damage coverage audit (A0), the precise-direction rules and the
/// one-time reset of the saved mixer files. Synthetic data only.
/// </summary>
public class SoundFixes1213Tests
{
    static VoiceNode Node(uint id, InstanceLimit? limit = null) => new(id, 0, 0, 0, []) { Limit = limit };

    static InstanceLimiter.Playing Voice(int handle, ulong emitter, long post, float level, params VoiceNode[] chain) => new(handle, emitter, post, chain, level);

    // ---- A1: instance limits by audibility ----

    [Fact]
    public void A_near_hit_kills_the_quietest_far_instance_not_the_oldest()
    {
        var global = Node(0x10, new InstanceLimit(2, false, true, false));
        var playing = new[]
        {
            Voice(1, emitter: 1, post: 1, level: -20f, Node(0x20), global),   // oldest, loud
            Voice(2, emitter: 2, post: 2, level: -40f, Node(0x21), global),   // newer, far and quiet
        };
        var byAge = InstanceLimiter.Decide([Node(0x22), global], 3, 3, playing);
        Assert.Equal(new[] { 1 }, byAge.Kill);                                       // the data's rule: the oldest
        var byLevel = InstanceLimiter.Decide([Node(0x22), global], 3, 3, playing, newLevel: -10f);
        Assert.Equal(new[] { 2 }, byLevel.Kill);                                     // the quietest
        Assert.False(byLevel.DropNew);
        var same = InstanceLimiter.Decide([Node(0x22), global], 3, 3, playing, newLevel: null);   // no level: exactly the old decision
        Assert.Equal((byAge.DropNew, byAge.Reason), (same.DropNew, same.Reason));
        Assert.Equal(byAge.Kill, same.Kill);
    }

    [Fact]
    public void A_far_new_voice_quieter_than_every_instance_is_dropped_also_at_a_limit_of_one()
    {
        // Fable S2: a quiet newcomer never cuts a louder playing voice.
        var global = Node(0x10, new InstanceLimit(2, false, true, false));
        var playing = new[] { Voice(1, 1, 1, -12f, Node(0x20), global), Voice(2, 2, 2, -15f, Node(0x21), global) };
        var d = InstanceLimiter.Decide([Node(0x22), global], 3, 3, playing, newLevel: -40f);
        Assert.True(d.DropNew);
        Assert.Empty(d.Kill);
        var one = Node(0x11, new InstanceLimit(1, false, false, false));
        var near = new[] { Voice(5, 7, 4, -8f, Node(0x23), one) };
        Assert.True(InstanceLimiter.Decide([Node(0x24), one], 7, 9, near, newLevel: -30f).DropNew);     // limit 1: the far arrival goes, the near hit plays on
        Assert.Equal(new[] { 5 }, InstanceLimiter.Decide([Node(0x24), one], 7, 9, near, newLevel: -6f).Kill);   // a louder arrival takes it (the data's rule at a tie or above)
    }

    [Fact]
    public void Ties_fall_back_to_the_data_rule()
    {
        var oldest = Node(0x10, new InstanceLimit(2, false, true, false));
        var playing = new[] { Voice(1, 1, 1, -20f, Node(0x20), oldest), Voice(2, 2, 2, -20.5f, Node(0x21), oldest) };
        Assert.Equal(new[] { 1 }, InstanceLimiter.Decide([Node(0x22), oldest], 3, 3, playing, newLevel: -19f).Kill);   // all within the tie: the oldest
        var newest = Node(0x11, new InstanceLimit(2, true, true, false));
        var tied = playing.Select(p => p with { Chain = [p.Chain[0], newest] }).ToArray();
        Assert.True(InstanceLimiter.Decide([Node(0x22), newest], 3, 3, tied, newLevel: -19f).DropNew);   // kill-newest at a tie: the new one goes
        Assert.Equal(new[] { 2 }, InstanceLimiter.Decide([Node(0x22), newest], 3, 3, tied.Select(p => p.Handle == 2 ? p with { Level = -40f } : p).ToArray(), newLevel: -10f).Kill);   // clearly louder: the quietest goes
    }

    [Fact]
    public void Only_young_instances_are_shielded_at_a_kill_oldest_limit()
    {
        // Fable recheck 2: an instance that has sounded ShieldSeconds (0.25 s) follows the data's rule; younger ones keep the audibility ranking.
        var four = Node(0x10, new InstanceLimit(4, false, true, false));
        InstanceLimiter.Playing V(int h, long post, float age) => new(h, (ulong)h, post, [Node(0x20), four], -10f, age);
        var young = new[] { V(1, 1, 0.1f), V(2, 2, 0.1f), V(3, 3, 0.2f), V(4, 4, 0.05f) };
        Assert.True(InstanceLimiter.Decide([Node(0x22), four], 9, 9, young, newLevel: -40f).DropNew);   // four young louder: the quiet newcomer goes
        var oneSpent = young.Select(p => p.Handle == 3 ? p with { Age = 0.3f } : p).ToArray();
        var d = InstanceLimiter.Decide([Node(0x22), four], 9, 9, oneSpent, newLevel: -40f);
        Assert.False(d.DropNew);
        Assert.Equal(new[] { 3 }, d.Kill);                                                              // the spent one ends, the newcomer starts
        var twoSpent = young.Select(p => p.Handle is 2 or 4 ? p with { Age = 1.0f } : p).ToArray();
        Assert.Equal(new[] { 2 }, InstanceLimiter.Decide([Node(0x22), four], 9, 9, twoSpent, newLevel: -40f).Kill);   // the older (by post) of the spent
        Assert.True(InstanceLimiter.Decide([Node(0x22), four], 9, 0, twoSpent, newLevel: -40f).DropNew);   // a newcomer of an older post than the spent: dropped (the data's age rule)
        var newest = Node(0x11, new InstanceLimit(4, true, true, false));
        var spentNewest = twoSpent.Select(p => p with { Chain = [Node(0x20), newest] }).ToArray();
        Assert.True(InstanceLimiter.Decide([Node(0x22), newest], 9, 9, spentNewest, newLevel: -40f).DropNew);   // kill-newest unchanged
        var one = Node(0x12, new InstanceLimit(1, false, false, false));
        Assert.Equal(new[] { 5 }, InstanceLimiter.Decide([Node(0x24), one], 7, 9, [new(5, 7, 4, [Node(0x23), one], -8f, 0.5f)], newLevel: -30f).Kill);   // limit one: spent, it ends
        Assert.True(InstanceLimiter.Decide([Node(0x24), one], 7, 9, [new(5, 7, 4, [Node(0x23), one], -8f, 0.1f)], newLevel: -30f).DropNew);   // young: shielded
    }

    [Fact]
    public void Calls_with_no_voice_count_against_the_near_bar()
    {
        var c = new DamageCoverage();
        c.NoteLevel(-20f, -20f, false, "e", "", 5f);
        c.NoteUnstarted(10f);
        c.NoteUnstarted(40f);
        Assert.Equal((1, 1), c.Unstarted);
        Assert.Contains(c.Lines(1), l => l.Contains("calls 1, at 0.15 s >= -45 dB 1 (100.0%); with the 1 calls that got no voice: 50.0% (calls with no voice beyond 25 m 1)"));
    }

    [Fact]
    public void A_virtual_or_unknown_level_counts_as_the_least_audible()
    {
        var global = Node(0x10, new InstanceLimit(1, false, true, false));
        var playing = new[] { Voice(1, 1, 1, float.NaN, Node(0x20), global) };
        Assert.Equal(new[] { 1 }, InstanceLimiter.Decide([Node(0x22), global], 3, 3, playing, newLevel: -50f).Kill);
    }

    /// <summary>
    /// The 16-player check the local machine cannot run live (Godot cap): fifteen others' bolter impacts land across the map (30 to 70 m: quiet) at a combined 40 a second on a node with the
    /// data's global limit of 4, and one body hit lands 5 m from the listener. By age, the near hit is killed within milliseconds by the next far impact; by audibility it plays out its 0.4 s.
    /// </summary>
    [Fact]
    public void Synthetic_16_player_replay_keeps_the_near_hit_alive()
    {
        double Lifetime(bool byLevel)
        {
            var limit = Node(0x10, new InstanceLimit(4, false, true, false));
            var rng = new Random(16);
            var playing = new List<(InstanceLimiter.Playing Voice, double End)>();
            int handle = 0; long post = 0;
            double nearStart = 1.0, nearEnd = double.NaN;
            int nearHandle = -1;
            bool nearPosted = false;
            for (double t = 0; t < 2.0; t += 1.0 / 40)
            {
                playing.RemoveAll(p => p.End <= t);
                if (!nearPosted && t >= nearStart)
                {
                    nearPosted = true;
                    var d0 = InstanceLimiter.Decide([Node(0x30), limit], 99, ++post, playing.Select(p => p.Voice).ToList(), byLevel ? -6f : null);
                    if (d0.DropNew) return 0;
                    playing.RemoveAll(p => d0.Kill.Contains(p.Voice.Handle));
                    nearHandle = ++handle;
                    playing.Add((new InstanceLimiter.Playing(nearHandle, 99, post, [Node(0x30), limit], -6f), t + 0.4));
                    nearEnd = t + 0.4;
                    nearStart = t;
                }
                float far = -30f - (float)rng.NextDouble() * 15f;   // 30 to 70 m with the impacts' curve: -30 to -45 dB
                var d = InstanceLimiter.Decide([Node(0x31), limit], (ulong)(1 + rng.Next(15)), ++post, playing.Select(p => p.Voice).ToList(), byLevel ? far : null);
                if (d.Kill.Contains(nearHandle)) return t - nearStart;
                playing.RemoveAll(p => d.Kill.Contains(p.Voice.Handle));
                if (!d.DropNew) playing.Add((new InstanceLimiter.Playing(++handle, 1, post, [Node(0x31), limit], far), t + 0.4));
            }
            return nearEnd - nearStart;
        }
        Assert.True(Lifetime(byLevel: false) < 0.12, "by age the near hit is cut before it is heard");
        Assert.Equal(0.4, Lifetime(byLevel: true), 3);
    }

    // ---- A0: damage coverage ----

    [Fact]
    public void A_damage_with_a_call_naming_its_victim_in_the_window_is_covered_by_its_kind()
    {
        var c = new DamageCoverage();
        c.NoteCall(HitCallClass.BodyImpact, "P3", 10.0);
        c.NoteDamage(3, 10.2, 8f, own: false);        // shot, 0-10 m
        c.NoteCall(HitCallClass.Melee, "P4", 20.4);
        c.NoteDamage(4, 20.0, 15f, own: false);       // melee confirmed after the mark, 10-25 m
        c.NoteDamage(5, 30.0, 12f, own: false);       // no call: none
        c.NoteCall(HitCallClass.BodyImpact, "P-1", 35.1);
        c.NoteDamage(8, 35.0, 5f, own: false);        // a shot call with no attributed victim, 0.1 s after: shot
        c.NoteCall(HitCallClass.Blast, "P9", 40.1);
        c.NoteDamage(6, 40.0, 30f, own: false);       // a blast call covers any victim, 25-50 m
        c.NoteCall(HitCallClass.WorldImpact, "w1,2,3", 50.0);
        c.NoteDamage(7, 50.0, 3f, own: false);        // a level impact covers nothing
        c.NoteDamage(1, 60.0, 0f, own: true);
        c.NoteCall(HitCallClass.Melee, "P1", 60.1);
        c.Sweep(100);
        Assert.Equal(2, c.Count(0, DamageKind.Shot));
        Assert.Equal(1, c.Count(1, DamageKind.Melee));
        Assert.Equal(1, c.Count(1, DamageKind.None));
        Assert.Equal(1, c.Count(2, DamageKind.Blast));
        Assert.Equal(1, c.Count(0, DamageKind.None));
        Assert.Equal(1, c.Count(0, DamageKind.Melee, own: true));
        Assert.Equal(3.0 / 5.0, c.CoveredShare(1), 6);
        Assert.Contains(c.Lines(100), l => l.Contains("within 25 m: 60.0% covered"));
    }

    [Fact]
    public void A_call_outside_the_window_does_not_cover_and_pending_damages_wait()
    {
        var c = new DamageCoverage();
        c.NoteCall(HitCallClass.BodyImpact, "P3", 9.5);   // 0.5 s before: outside Before (0.4)
        c.NoteDamage(3, 10.0, 5f, own: false);
        c.Sweep(10.2);                                     // not resolved yet (After not past)
        Assert.Equal(0, c.Count(0, DamageKind.None));
        c.Sweep(11.0);
        Assert.Equal(1, c.Count(0, DamageKind.None));
        Assert.Equal(-1, DamageCoverage.VictimOf("w1,2,3"));
        Assert.Equal(12, DamageCoverage.VictimOf("P12"));
        Assert.Equal(3, DamageCoverage.BandOf(51f));
    }

    [Fact]
    public void Refused_hit_voices_are_counted_by_band_and_level()
    {
        var c = new DamageCoverage();
        c.NoteRefused(5f, -20f, byLimit: true);    // near, audible, an instance limit
        c.NoteRefused(25f, -60f);   // near (the band edge), quiet
        c.NoteRefused(40f, -30f);   // far, audible
        c.NoteRefused(float.PositiveInfinity, -70f);   // no listener distance: far
        Assert.Equal((2, 1, 2, 1), c.Refused);
        Assert.Equal(1, c.RefusedNearByLimit);
        Assert.Contains(c.Lines(1), l => l.Contains("hit voices refused (limit or full pool): within 25 m 2 (at or above -45 dB 1; by a limit 1), beyond it 2 (at or above -45 dB 1)"));
    }

    [Fact]
    public void A_silent_call_does_not_cover_and_misses_are_logged()
    {
        var c = new DamageCoverage();
        var lines = new List<string>();
        c.MissLog = lines.Add;
        c.NoteCall(HitCallClass.Melee, "P3", 10.0);
        c.CloseCall(sounded: false);                  // the strike's ability has no hit sound in the data
        c.NoteDamage(3, 10.1, 3f, own: false, "enemies near: P2 1.5 m melee heavy 2");
        c.NoteCall(HitCallClass.Melee, "P4", 20.0);
        c.CloseCall(sounded: true);
        c.NoteDamage(4, 20.1, 3f, own: false);
        c.NoteDamage(5, 30.0, 60f, own: false);      // far: counted, not logged
        c.Sweep(100);
        Assert.Equal(1, c.Count(0, DamageKind.Silent));
        Assert.Equal(1, c.Count(0, DamageKind.Melee));
        Assert.Equal(0.5, c.CoveredShare(1), 6);
        var line = Assert.Single(lines);
        Assert.Contains("P3 at 3.0 m: Silent", line);
        Assert.Contains("Melee(silent) P3 -0.10s", line);
        Assert.Contains("melee heavy 2", line);
    }

    [Fact]
    public void Levels_count_audible_starts_and_probes_and_early_ends()
    {
        var c = new DamageCoverage();
        c.NoteLevel(-10f, -12f, false);
        c.NoteLevel(-50f, -55f, false);
        c.NoteLevel(-20f, null, cut: true);
        c.NoteLevel(-20f, null, cut: false);
        Assert.Equal((4, 3, 1, 1, 1), c.Levels);
    }

    // ---- precise direction ----

    [Fact]
    public void Pan_grows_with_the_angle_and_mirrors_left_and_right()
    {
        float t = SoundDirection.Tightness(SoundDirection.PanningStrength);
        Assert.Equal(0f, SoundDirection.PanDb(0f, t), 3);
        Assert.Equal(0f, SoundDirection.PanDb(180f, t), 3);                       // ahead and behind: the same pan (stereo), told apart by the behind cue
        float p30 = SoundDirection.PanDb(30f, t), p60 = SoundDirection.PanDb(60f, t), p90 = SoundDirection.PanDb(90f, t);
        Assert.True(p30 > 4f && p60 > 10f && p90 > p60, $"{p30} {p60} {p90}");
        Assert.InRange(SoundDirection.PanDb(30f, t), 4.3f, 5.3f);    // the measured mix at full pan: about 4.8 dB at 30°, 11 dB at 60°
        Assert.InRange(SoundDirection.PanDb(60f, t), 10.5f, 12.5f);
        Assert.Equal(SoundDirection.PanDb(60f, t), SoundDirection.PanDb(120f, t), 3);   // front and back mirror
        Assert.Equal(-p90, SoundDirection.PanDb(-90f, t), 3);
        Assert.True(SoundDirection.PanDb(60f, SoundDirection.Tightness(1f)) < p60);   // stronger than Godot's own
        var (l, r) = SoundDirection.StereoGains(37f, t);
        Assert.Equal(1f, l * l + r * r, 4);                                          // power kept
        var table = SoundDirection.PanTable().ToList();
        Assert.Equal(12, table.Count);
        Assert.Equal(SoundDirection.RearLpf, table.Single(x => x.Azimuth == 180).RearLpf, 3);
        Assert.Equal(0f, table.Single(x => x.Azimuth == 0).RearLpf, 3);
    }

    [Fact]
    public void Behind_and_occlusion_cues_and_their_switches()
    {
        Assert.Equal((SoundDirection.RearLpf, SoundDirection.RearDb), SoundDirection.Rear(DirectionMode.Precise, false, -1f));
        Assert.Equal((0f, 0f), SoundDirection.Rear(DirectionMode.Precise, false, 1f));
        Assert.Equal((0f, 0f), SoundDirection.Rear(DirectionMode.Precise, own: true, -1f));
        Assert.Equal((0f, 0f), SoundDirection.Rear(DirectionMode.Old, false, -1f));
        Assert.Equal((SoundDirection.OcclusionLpf, SoundDirection.OcclusionDb), SoundDirection.Occlusion(1f));
        float a = SoundDirection.EaseOcclusion(0f, hidden: true, 0.06f);
        Assert.Equal(0.5f, a, 3);
        Assert.Equal(1f, SoundDirection.EaseOcclusion(a, true, 1f));
        Assert.Equal(0f, SoundDirection.EaseOcclusion(1f, false, 1f));
        Assert.Equal(SoundDirection.PanningStrength, SoundDirection.PanningFor(DirectionMode.Precise, false, 1.8f));
        Assert.Equal(1.8f, SoundDirection.PanningFor(DirectionMode.Old, false, 1.8f));
        Assert.Equal(0f, SoundDirection.PanningFor(DirectionMode.Precise, own: true, 1f));   // Fable recheck F3: own voices centred in Precise
        Assert.Equal(1f, SoundDirection.PanningFor(DirectionMode.Old, own: true, 1f));
        Assert.Equal(SoundDirection.MaxPanningStrength, SoundDirection.PanningFor(DirectionMode.Precise, false, 1f, strength: 3f));   // above 2 Godot pans less (measured)
    }

    [Fact]
    public void Flat_voices_from_somewhere_are_positioned_only_in_precise_mode()
    {
        Assert.True(SoundDirection.Positions(DirectionMode.Precise, own: false, is3D: false, positional: true));
        Assert.False(SoundDirection.Positions(DirectionMode.Precise, own: true, is3D: false, positional: true));    // the own confirm stays flat
        Assert.False(SoundDirection.Positions(DirectionMode.Precise, own: false, is3D: false, positional: false));  // the world's stingers
        Assert.False(SoundDirection.Positions(DirectionMode.Old, own: false, is3D: false, positional: true));
        Assert.False(SoundDirection.Positions(DirectionMode.Precise, own: false, is3D: true, positional: true));
        Assert.Null(SoundDirection.Heading(0f, 0f));
        Assert.Equal((0.6f, -0.8f), SoundDirection.Heading(3f, -4f));
    }

    [Fact]
    public void Hit_cues_are_capped_and_fade_out_in_the_near_field()
    {
        // Fable B1: a bolter impact (40) takes at most 12 units of cue (main's worst case, 52); the Extended clang (75) none.
        Assert.Equal(12f, SoundDirection.CapHitCue(40f, 60f), 3);
        Assert.Equal(0f, SoundDirection.CapHitCue(75f, 30f), 3);
        Assert.Equal(10f, SoundDirection.CapHitCue(0f, 10f), 3);
        // Fable B2: pan and cues are none at the listener and full from 2.5 m.
        Assert.Equal(0f, SoundDirection.NearWeight(0.3f), 3);
        Assert.Equal(1f, SoundDirection.NearWeight(3f), 3);
        Assert.InRange(SoundDirection.NearWeight(1.5f), 0.4f, 0.6f);
        // Near hits are protected from anything but another near hit; far ones not at all.
        Assert.True(HitVoiceRules.ProtectsNear(true, 10f, false, 5f));
        Assert.True(HitVoiceRules.ProtectsNear(true, 10f, true, 60f));
        Assert.False(HitVoiceRules.ProtectsNear(true, 10f, true, 8f));
        Assert.False(HitVoiceRules.ProtectsNear(true, 40f, false, 5f));
        Assert.False(HitVoiceRules.ProtectsNear(false, 3f, false, 5f));
    }

    [Fact]
    public void A_reset_that_cannot_write_is_reported_as_a_failure_and_the_file_is_kept()
    {
        string dir = Path.Combine(Path.GetTempPath(), "smr-mix-reset-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string tuning = Path.Combine(dir, SoundTuningFile.OverridesFileName);
        try
        {
            const string old = "{ \"version\": 1, \"groups\": { \"other\": { \"volumeDb\": -7 } } }";
            File.WriteAllText(tuning, old);
            File.SetAttributes(tuning, FileAttributes.ReadOnly);
            var (done, failed) = SoundMixFile.ResetOldSavedMix(dir, new DateTime(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc));
            Assert.Empty(done);
            Assert.Contains(failed, f => f.StartsWith(SoundTuningFile.OverridesFileName));
            Assert.Equal(old, File.ReadAllText(tuning));
            Assert.Single(Directory.GetFiles(dir));                                         // and no backup piles up
            Assert.True(SoundTuningFile.IsBefore(old, SoundTuningFile.Version));            // and the loaders ignore it
            Assert.True(SoundTuningFile.IsBefore("{ \"groups\": {} }", SoundTuningFile.Version));   // no version: from before the reset
        }
        finally
        {
            foreach (var f in Directory.GetFiles(dir)) File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(dir, recursive: true);
        }
    }

    // ---- the one-time reset of the saved mixer ----

    [Fact]
    public void The_reset_backs_up_and_empties_version_1_files_once()
    {
        string dir = Path.Combine(Path.GetTempPath(), "smr-mix-reset-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string tuning = Path.Combine(dir, SoundTuningFile.OverridesFileName), mix = Path.Combine(dir, SoundMixFile.OverridesFileName);
            const string oldTuning = "{ \"version\": 1, \"reverbScale\": 0, \"groups\": { \"steps_others\": { \"volumeDb\": 3, \"customFalloff\": true, \"minDistance\": 15.5, \"maxDistance\": 80, \"rolloffDb\": 0 }, \"other\": { \"volumeDb\": -7 } } }";
            File.WriteAllText(tuning, oldTuning);
            File.WriteAllText(mix, "{ \"version\": 1, \"sounds\": { \"other/play_x\": { \"volumeDb\": 4 } } }");
            var now = new DateTime(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);
            var (done, failed) = SoundMixFile.ResetOldSavedMix(dir, now);
            Assert.Equal(2, done.Count);
            Assert.Empty(failed);
            Assert.Equal(oldTuning, File.ReadAllText(tuning + ".bak-20261213T120000Z"));   // the backup holds the old file as it was
            Assert.True(File.Exists(mix + ".bak-20261213T120000Z"));
            Assert.Equal(SoundTuningFile.Version, SoundTuningFile.VersionOf(File.ReadAllText(tuning)));
            var loaded = new SoundTuning();
            Assert.True(SoundTuningFile.TryApply(File.ReadAllText(tuning), loaded));
            Assert.True(loaded.IsDefault);                                                  // nothing custom is left
            var (_, current, note) = SoundMixFile.Load([], mix);
            Assert.True(current.IsEmpty, note);
            Assert.Empty(SoundMixFile.ResetOldSavedMix(dir, now.AddHours(1)).Backups);     // once: the files are current now
            Assert.Equal(2, Directory.GetFiles(dir, "*.bak-*").Length);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void A_version_1_mix_file_the_reset_could_not_replace_is_ignored()
    {
        string dir = Path.Combine(Path.GetTempPath(), "smr-mix-reset-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string mix = Path.Combine(dir, SoundMixFile.OverridesFileName);
            File.WriteAllText(mix, "{ \"version\": 1, \"sounds\": { \"other/play_x\": { \"volumeDb\": 4 } } }");
            var (_, current, note) = SoundMixFile.Load([], mix);
            Assert.True(current.IsEmpty);
            Assert.Contains("before the 2026-12-13 reset", note);
            Assert.Equal(0, SoundTuningFile.VersionOf("not json"));
            Assert.Equal("x.bak-20261213T120000Z", Path.GetFileName(SoundTuningFile.BackupPath(Path.Combine(dir, "x"), new DateTime(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc))));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void A_side_source_is_held_to_twenty_dB_between_the_ears()
    {
        // Round 3: Godot silences the far ear exactly at the side; the panner's place keeps the side component at SideMax (0.98), 20 dB at full pan, distance unchanged.
        var (x, y, z) = SoundDirection.LimitSide(10f, 0f, 0f);
        Assert.Equal(9.8f, x, 3);
        Assert.Equal(0f, y, 3);
        Assert.True(z < 0f);   // exactly to the side counts as ahead (-z)
        Assert.Equal(10f, MathF.Sqrt(x * x + y * y + z * z), 3);
        float az = MathF.Asin(x / 10f) * 180f / MathF.PI;
        Assert.InRange(SoundDirection.PanDb(az, SoundDirection.Tightness(SoundDirection.PanningStrength)), 19.5f, 20.5f);
        var (lx, _, lz) = SoundDirection.LimitSide(-6f, 0f, 0.5f);   // left and a little behind (85 degrees): held, stays behind
        Assert.Equal(-0.98f * MathF.Sqrt(36.25f), lx, 3);
        Assert.True(lz > 0f);
        Assert.Equal((3f, 1f, -5f), SoundDirection.LimitSide(3f, 1f, -5f));   // 31 degrees: unchanged
        Assert.Equal((0f, 0f, 0f), SoundDirection.LimitSide(0f, 0f, 0f));
    }

    [Fact]
    public void Classic_pool_cuts_the_voice_closest_to_its_end()
    {
        // Owner 2026-12-14 ("all sounds to play always in classic pvp"): 128 + 32 voices; at a full pool the voice with the least time left goes; loops last, the older loop first.
        Assert.Equal(128, SoundPool.Classic3D);
        Assert.Equal(32, SoundPool.Classic2D);
        Assert.True(SoundPool.Earlier(0.05f, 10.0, 1.5f, 1.0, 20.0));                                        // nearly done beats an older voice with time to go
        Assert.False(SoundPool.Earlier(1.5f, 1.0, 0.05f, 10.0, 20.0));
        Assert.True(SoundPool.Earlier(0.3f, 2.0, float.PositiveInfinity, 1.0, 20.0));                       // a one-shot before a loop
        Assert.True(SoundPool.Earlier(float.PositiveInfinity, 1.0, float.PositiveInfinity, 2.0, 20.0));    // two loops: the older
        Assert.True(SoundPool.Earlier(-0.2f, 5.0, 0.0f, 1.0, 20.0));                                         // past its end (a late frame): first
        Assert.True(SoundPool.Earlier(0.5f, 1.0, 0.5f, 2.0, 20.0));
        Assert.False(SoundPool.Earlier(0.05f, 19.9, 1.5f, 1.0, 20.0));                                // a 0.1 s old short sound is spared while an older voice can go
        Assert.True(SoundPool.Earlier(1.5f, 1.0, 0.05f, 19.9, 20.0));
        Assert.True(SoundPool.Earlier(0.05f, 19.95, 0.3f, 19.9, 20.0));
        // Fable recheck 4: time left at the pitch the voice plays at (a pitched-down impact keeps its tail longer).
        Assert.Equal(1.5f, SoundPool.TimeLeft(1f, 0.5f, 0.5), 3);
        Assert.Equal(0.5f, SoundPool.TimeLeft(1f, 1f, 0.5), 3);
        Assert.Equal(0.0f, SoundPool.TimeLeft(1f, 2f, 0.5), 3);
        Assert.Equal(19.5f, SoundPool.TimeLeft(1f, 0f, 0.5), 3);   // pitch held at 0.05 at least                               // both fresh: closest to its end                                          // equal: the older
    }
}
