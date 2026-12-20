using System.Numerics;
using SmContent;
using SmContent.Extras.ShotAudio;
using SmSim;

namespace SmNet.Tests.Extras.ShotAudio;

/// <summary>audio-1220 W1 (c), added content: the Classic Extended gate, the bolt fly-by's geometry and level, the armour crack's rule and the cooldowns.</summary>
public class ShotAudioRulesTests
{
    [Fact]
    public void The_gate_is_Classic_Extended_only()
    {
        Assert.True(ShotAudioRules.On(ContentExtras.All));
        Assert.False(ShotAudioRules.On(ContentExtras.None));                 // Faithful: none
        Assert.False(ShotAudioRules.On(ContentExtras.Musou));
        Assert.False(ShotAudioRules.On(ContentExtras.Musou | ContentExtras.Gore));
        Assert.False(ShotAudioRules.On(ContentProfiles.WarfrontProfile));
        Assert.False(ShotAudioRules.On(ContentExtras.Orks));
    }

    static readonly Vector3 Ear = new(0f, 0f, 1.7f);

    [Fact]
    public void A_bolt_passing_near_the_head_flies_by_at_its_closest_point()
    {
        // Fired from 30 m in front, passing 1 m to the side, ending 20 m behind.
        var from = new Vector3(30f, 1f, 1.7f);
        var end = new Vector3(-20f, 1f, 1.7f);
        var f = ShotAudioRules.FlyBy(from, end, Ear, ally: false);
        Assert.NotNull(f);
        Assert.Equal(1f, f!.Value.Distance, 3);
        Assert.True(Vector3.Distance(new Vector3(0f, 1f, 1.7f), f.Value.Closest) < 1e-4f);
        Assert.Equal(ShotAudioRules.FlyByEdgeDb / ShotAudioRules.FlyByRadius, f.Value.GainDb, 3);
        Assert.Equal(f.Value.GainDb + ShotAudioRules.AllyFlyByDb, ShotAudioRules.FlyBy(from, end, Ear, ally: true)!.Value.GainDb, 3);
    }

    [Fact]
    public void Nearer_passes_are_louder_and_none_past_the_radius()
    {
        var from = new Vector3(30f, 0f, 1.7f);
        float Gain(float side) => ShotAudioRules.FlyBy(from + new Vector3(0, side, 0), new Vector3(-20f, side, 1.7f), Ear, false)!.Value.GainDb;
        Assert.True(Gain(0.2f) > Gain(1.5f) && Gain(1.5f) > Gain(2.9f));
        Assert.Equal(ShotAudioRules.FlyByEdgeDb, Gain(ShotAudioRules.FlyByRadius), 3);
        Assert.Null(ShotAudioRules.FlyBy(from + new Vector3(0, 3.2f, 0), new Vector3(-20f, 3.2f, 1.7f), Ear, false));
    }

    [Fact]
    public void A_shot_that_stops_short_starts_beside_the_listener_or_ends_at_him_is_no_fly_by()
    {
        Assert.Null(ShotAudioRules.FlyBy(new Vector3(30f, 1f, 1.7f), new Vector3(5f, 1f, 1.7f), Ear, false));    // stopped in front of him
        Assert.Null(ShotAudioRules.FlyBy(new Vector3(2f, 1f, 1.7f), new Vector3(-30f, 1f, 1.7f), Ear, false));   // fired from beside him
        Assert.Null(ShotAudioRules.FlyBy(new Vector3(30f, 1f, 1.7f), new Vector3(-0.5f, 1f, 1.7f), Ear, false)); // ends at him: the impact plays
        Assert.Null(ShotAudioRules.FlyBy(Ear, Ear, Ear, false));
    }

    [Fact]
    public void Only_bolts_fly_by()
    {
        Assert.True(ShotAudioRules.IsBolt("play_bolter_hits"));
        Assert.True(ShotAudioRules.IsBolt("play_stalker_hits"));
        Assert.False(ShotAudioRules.IsBolt("play_lascannon_hits"));
        Assert.False(ShotAudioRules.IsBolt(null));
    }

    [Theory]
    [InlineData(true, true, true, false, 99f, true)]     // the own player's armour
    [InlineData(true, true, false, true, 10f, true)]     // a nearby ally's armour
    [InlineData(true, true, false, true, 20f, false)]    // an ally too far
    [InlineData(true, true, false, false, 2f, false)]    // an enemy
    [InlineData(true, false, true, false, 0f, false)]    // flesh: no armour to crack
    [InlineData(false, true, true, false, 0f, false)]    // a world hit
    public void Armour_cracks_on_the_own_player_and_nearby_allies(bool body, bool armoured, bool own, bool ally, float distance, bool cracks) =>
        Assert.Equal(cracks, ShotAudioRules.Cracks(body, armoured, own, ally, distance));

    [Fact]
    public void The_sounds_are_built_from_original_events_with_their_own_shapes()
    {
        Assert.Equal("play_sm_melee_whoosh", ShotAudioRules.FlyByEvent);
        Assert.Equal("play_armor_break", ShotAudioRules.CrackEvent);
        Assert.True(ShotAudioRules.FlyByShape.PitchCents > 0f && ShotAudioRules.FlyByShape.HighPass);
        Assert.True(ShotAudioRules.FlyByLayer.PitchCents > ShotAudioRules.FlyByShape.PitchCents && ShotAudioRules.FlyByLayer.GainDb < 0f);
        Assert.True(ShotAudioRules.CrackShape.PitchCents > 0f && ShotAudioRules.CrackLayer.PitchCents < 0f && ShotAudioRules.CrackLayer.GainDb < ShotAudioRules.CrackShape.GainDb);
    }

    [Fact]
    public void An_allys_crack_falls_off_with_his_distance()
    {
        Assert.Equal(0f, ShotAudioRules.CrackGainDb(ownVictim: true, float.PositiveInfinity));
        Assert.Equal(0f, ShotAudioRules.CrackGainDb(false, 0f));
        Assert.Equal(ShotAudioRules.CrackAllyEdgeDb / 2f, ShotAudioRules.CrackGainDb(false, ShotAudioRules.CrackAllyRadius / 2f), 3);
        Assert.Equal(ShotAudioRules.CrackAllyEdgeDb, ShotAudioRules.CrackGainDb(false, ShotAudioRules.CrackAllyRadius), 3);
    }

    [Fact]
    public void A_cooldown_holds_back_per_key_only()
    {
        var c = new ShotAudioRules.Cooldown(0.1);
        Assert.True(c.Admit(3, 10.00));
        Assert.False(c.Admit(3, 10.05));
        Assert.True(c.Admit(4, 10.05));
        Assert.True(c.Admit(3, 10.11));
        Assert.True(c.Admit(3, 1.0));   // a clock that went back
    }
}
