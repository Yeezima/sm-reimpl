using SmContent;
using SmFormats.Audio;

namespace SmFormats.Tests;

/// <summary>
/// perf-batch1-1209 S3: a node or bus that no live Set/Reset change names skips the change lookups (<see cref="SoundModifiers.Touches"/>), and the mix is the same bit for bit
/// as the old path (<see cref="VoiceMixer.OldModifierLookups"/>), over random chains, buses, RTPCs, changes on some targets (global and emitter scoped, fading), resets and prunes.
/// </summary>
public class ModifierLookupSkipTests
{
    static bool Same(VoiceMix a, VoiceMix b) =>
        BitConverter.SingleToInt32Bits(a.VolumeDb) == BitConverter.SingleToInt32Bits(b.VolumeDb) &&
        BitConverter.SingleToInt32Bits(a.PitchCents) == BitConverter.SingleToInt32Bits(b.PitchCents) &&
        BitConverter.SingleToInt32Bits(a.Lpf) == BitConverter.SingleToInt32Bits(b.Lpf);

    [Fact]
    public void The_skip_gives_the_old_mix_bit_for_bit()
    {
        var rng = new Random(1209);
        float F(float lo, float hi) => lo + (float)rng.NextDouble() * (hi - lo);
        // -0f and 0f values on purpose: the skipped path must do the same "+ 0f" arithmetic as the lookups.
        float Val() => rng.Next(6) switch { 0 => -0f, 1 => 0f, _ => F(-24f, 6f) };
        var curve = new[] { new CurvePoint(0f, 0f, 4), new CurvePoint(20f, -6f, 4), new CurvePoint(60f, -30f, 4) };
        int checks = 0, skipped = 0;
        bool before = VoiceMixer.OldModifierLookups;
        try
        {
            for (int round = 0; round < 300; round++)
            {
                var mods = new SoundModifiers();
                double now = rng.NextDouble() * 10;
                var nodes = Enumerable.Range(0, rng.Next(1, 6)).Select(i => new VoiceNode((uint)(100 + rng.Next(12)), Val(), Val(), Math.Abs(F(0f, 40f)),
                    rng.Next(3) == 0 ? [new HircRtpc(VoiceMixer.Distance, 0, 1, 0, curve), new HircRtpc(VoiceMixer.Speed, 3, 2, 0, curve)] : [])).ToList();
                var buses = Enumerable.Range(0, rng.Next(0, 4)).Select(i => new VoiceBus((uint)(200 + rng.Next(6)), Val())).ToList();
                var voice = new SoundVoice(1, 2, 0f, Val(), Val(), 1, true, null, 50, []) { Chain = nodes, Buses = buses, LpfBase = 10f };
                for (int k = rng.Next(0, 6); k > 0; k--)
                {
                    uint target = (uint)(rng.Next(2) == 0 ? 100 + rng.Next(12) : 200 + rng.Next(6));
                    var prop = (SoundProperty)rng.Next(4);
                    ulong scope = rng.Next(3) == 0 ? 77UL : 0UL;
                    if (rng.Next(4) == 0) mods.Reset(prop, target, scope, now - rng.NextDouble(), rng.Next(2) == 0 ? 0 : rng.NextDouble());
                    else mods.Set(prop, target, scope, F(-20f, 20f), rng.Next(2) == 0, now - rng.NextDouble() * 2, rng.NextDouble() * 3);
                }
                if (rng.Next(5) == 0) mods.Prune(now);
                if (rng.Next(7) == 0) mods.ForgetEmitter(77UL);
                foreach (ulong emitter in new[] { 0UL, 77UL, 5UL })
                foreach (float? distance in new float?[] { null, 0f, F(0f, 80f) })
                {
                    var parameters = rng.Next(2) == 0 ? new Dictionary<uint, float> { [VoiceMixer.Speed] = F(0f, 30f) } : null;
                    foreach (var cap in new[] { RtpcVolumeCap.Peak, RtpcVolumeCap.Node, RtpcVolumeCap.Voice, RtpcVolumeCap.Off })
                    {
                        VoiceMixer.OldModifierLookups = true;
                        var old = VoiceMixer.Evaluate(voice, mods, emitter, now, distance, parameters, cap);
                        VoiceMixer.OldModifierLookups = false;
                        var skip = VoiceMixer.Evaluate(voice, mods, emitter, now, distance, parameters, cap);
                        Assert.True(Same(old, skip), $"round {round}: old {old} skip {skip}");
                        checks++;
                    }
                }
                skipped += nodes.Count(n => !mods.Touches(n.Id)) + buses.Count(b => !mods.Touches(b.Id));
            }
        }
        finally { VoiceMixer.OldModifierLookups = before; }
        Assert.True(checks > 10000);
        Assert.True(skipped > 100);   // the skip path really ran
    }

    [Fact]
    public void Touches_follows_sets_resets_prunes_and_forgotten_emitters()
    {
        var m = new SoundModifiers();
        Assert.False(m.Touches(5));
        m.Set(SoundProperty.Volume, 5, 0, -6f, false, 0, 1);
        Assert.True(m.Touches(5));
        Assert.False(m.Touches(6));
        m.Set(SoundProperty.Lpf, 6, 9, 20f, false, 0, 0);
        Assert.True(m.Touches(6));
        m.ForgetEmitter(9);
        Assert.False(m.Touches(6));
        m.Reset(SoundProperty.Volume, 5, 0, 1, 0.5);
        Assert.True(m.Touches(5));   // still fading back
        m.Prune(2);
        Assert.False(m.Touches(5));
        m.Set(SoundProperty.Pitch, 5, 0, 100f, false, 3, 0);
        m.Reset(SoundProperty.Pitch, 5, 0, 3, 0);
        Assert.False(m.Touches(5));
    }
}
