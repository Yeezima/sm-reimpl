using SmClient.Extras.HitSignature;
using SmContent;
using SmSim;

namespace SmNet.Tests.Extras.HitSignature;

/// <summary>hit-signatures, added content: the Classic Extended gate, the crunch sets, the contact flash and the defaults until the owner's pick.</summary>
public class HitSignatureRulesTests
{
    [Fact]
    public void The_gate_is_Classic_Extended_only()
    {
        Assert.False(HitSignatureRules.On(ContentExtras.None));
        Assert.True(HitSignatureRules.On(ContentExtras.All));
        Assert.False(HitSignatureRules.On(ContentExtras.Musou));
        Assert.False(HitSignatureRules.On(ContentExtras.Musou | ContentExtras.Gore));
        Assert.False(HitSignatureRules.On(ContentProfiles.WarfrontProfile));
        Assert.False(HitSignatureRules.On(ContentExtras.Orks));
        Assert.True(HitSignatureRules.On(ContentExtras.Gore));
    }

    [Fact]
    public void Crunch_sets_hold_their_values_and_stay_in_a_safe_range()
    {
        var off = HitSignatureRules.Crunch("off", false)!.Value;
        Assert.True(off.IsOff);
        Assert.True(off.Shape.IsNone);
        Assert.Null(off.Layer);
        Assert.Null(HitSignatureRules.Crunch("a9", false));
        Assert.Equal(new VoiceOffset(1f, -150f, 25f, TailDb: -24f, TailHold: 0.06f, TailFade: 0.10f), HitSignatureRules.Crunch("a1", false)!.Value.Shape);
        Assert.Equal(-200f, HitSignatureRules.Crunch("a1", true)!.Value.Shape.PitchCents);
        Assert.Equal(new VoiceOffset(2f, -350f, 35f, TailDb: -30f, TailHold: 0.04f, TailFade: 0.07f), HitSignatureRules.Crunch("a2", false)!.Value.Shape);
        Assert.Equal(new VoiceOffset(3f, -500f, 30f, TailDb: -24f, TailHold: 0.08f, TailFade: 0.12f), HitSignatureRules.Crunch("a3", true)!.Value.Shape);
        foreach (var name in HitSignatureRules.CrunchNames)
            foreach (bool melee in new[] { false, true })
            {
                var set = HitSignatureRules.Crunch(name, melee)!.Value;
                Assert.Equal(name, set.Name);
                Assert.InRange(set.Shape.GainDb, -3f, 6f);   // a guard against a typo that would blast the mix
                Assert.InRange(set.Shape.PitchCents, -600f, 0f);
                Assert.InRange(set.LayerOffset.GainDb, -12f, 6f);
                if (name.StartsWith('b'))
                {
                    Assert.NotNull(set.Layer);
                    Assert.False(set.OriginalSwitched);   // the weapon's own clang is replaced, its common layers kept
                }
                else Assert.True(set.OriginalSwitched);
            }
    }

    [Fact]
    public void The_flash_keeps_its_screen_size_and_lasts_a_tenth_of_a_second()
    {
        const float fov = 70f;
        float at10 = HitSignatureRules.FlashWorldRadius(10f, fov), at30 = HitSignatureRules.FlashWorldRadius(30f, fov);
        Assert.Equal(0.015f * 2f * 10f * MathF.Tan(35f * MathF.PI / 180f), at10, 4);
        Assert.Equal(HitSignatureRules.FlashMaxRadius, at30);   // clamped
        Assert.Equal(HitSignatureRules.FlashMinRadius, HitSignatureRules.FlashWorldRadius(2f, fov));
        // On screen at 30 m within 20 % of 10 m (the acceptance line): the clamp costs a little at 30 m.
        Assert.InRange(at30 / 30f / (at10 / 10f), 0.8f, 1.0001f);
        Assert.Equal(0.10f, HitSignatureRules.FlashSeconds, 5);
        Assert.Equal(1f, HitSignatureRules.FlashAlpha(0));
        Assert.Equal(1f, HitSignatureRules.FlashAlpha(0.05));
        Assert.Equal(0.5f, HitSignatureRules.FlashAlpha(0.075), 3);
        Assert.Equal(0f, HitSignatureRules.FlashAlpha(0.10));
        Assert.Equal(0f, HitSignatureRules.FlashAlpha(-0.01));
        Assert.Equal(((byte)255, (byte)235, (byte)180), HitSignatureRules.FlashColour(HitStruck.Armour, 0));
        Assert.Equal(((byte)255, (byte)40, (byte)24), HitSignatureRules.FlashColour(HitStruck.Flesh, 0));
        Assert.Equal(((byte)255, (byte)235, (byte)180), HitSignatureRules.FlashColour(HitStruck.Breaking, 0.02));
        Assert.Equal(((byte)255, (byte)40, (byte)24), HitSignatureRules.FlashColour(HitStruck.Breaking, 0.08));
    }

    [Fact]
    public void Defaults_until_the_owner_picks()
    {
        // Lead ruling 2026-11-30: part S on, the treatments and the crunch off (selected by flags for the clips). The flip after the pick changes these lines.
        Assert.True(HitStruckRules.DefaultOn);
        Assert.Equal("off", HitStruckRules.DefaultTreatment);
        Assert.Equal("off", HitSignatureRules.DefaultTreatment);
        Assert.Equal("off", HitSignatureRules.DefaultCrunch);
        Assert.Equal(-12f, HitSignatureRules.BreakTickDb);
        Assert.Equal("play_armor_break", HitSignatureRules.BreakEvent);
    }
}
