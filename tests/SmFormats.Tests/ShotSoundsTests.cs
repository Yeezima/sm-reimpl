using System.Numerics;
using SmContent;
using SmFormats.Audio;
using static SmFormats.Audio.SyntheticWwiseWriter;

namespace SmFormats.Tests;

/// <summary>
/// audio-1220 W1 (owner card 2026-12-20): the victim hears the shooter's smack, the shooter hears each hit once (the confirm drops its duplicate armour layer; the late impact never doubles a
/// predicted one), and the killing shot on the own player is still recognised. Rules in <see cref="ImpactSounds"/>; a synthetic confirm event shaped as the data's (no original bytes).
/// </summary>
public class ShotSoundsTests
{
    const uint Bank1 = 0xB1;
    const uint WemSmack = 201, WemArmour = 202, WemFlesh = 203;

    /// <summary>A confirm event as <c>play_bolter_smack</c>: action 1 the smack layer, action 2 a <c>material_type</c> switch (ceramite_armour, flesh, energy_shield: nothing, default: nothing).</summary>
    static AudioCatalog Confirm()
    {
        uint material = AudioCatalog.MaterialType;
        var objects = new List<Obj>
        {
            Event(0xE1, 0xA1, 0xA2), Play(0xA1, 0x10, 0, Bank1), Play(0xA2, 0x20, 0, Bank1),
            Layer(0x10, new Node(0), [0x11]), Sound(0x11, WemSmack, new Node(0x10)),
            Switch(0x20, new Node(0), material, Fnv.Hash32("default"),
                [(Fnv.Hash32("ceramite_armour"), [0x21]), (Fnv.Hash32("flesh"), [0x22]), (Fnv.Hash32("energy_shield"), []), (Fnv.Hash32("default"), [])]),
            Sound(0x21, WemArmour, new Node(0x20)), Sound(0x22, WemFlesh, new Node(0x20)),
        };
        var media = new[] { WemSmack, WemArmour, WemFlesh }.Select(w => new Item(w, [1, 2, 3, 4])).ToList();
        var lib = new WwiseLibrary();
        lib.AddPackage(AkpkPackage.Read(new MemoryStream(Package([new Item(Bank1, Bank(Bank1, "Synthetic", media, objects))], []))), "synthetic");
        return new AudioCatalog(lib, null, null, 7);
    }

    static uint[] Wems(AudioCatalog c, string material) =>
        c.Post(0xE1, new SoundSwitches().Set(AudioCatalog.MaterialType, Fnv.Hash32(material))).Voices.Select(v => v.WemId).OrderBy(w => w).ToArray();

    [Fact]
    public void The_shooters_confirm_on_armour_plays_the_smack_once_without_the_armour_layer()
    {
        using var c = Confirm();
        Assert.Equal([WemSmack], Wems(c, ImpactSounds.ShooterConfirmMaterial(armoured: true, old: false)));          // the clang plays at the victim (the impact), not again here
        Assert.Equal([WemSmack, WemFlesh], Wems(c, ImpactSounds.ShooterConfirmMaterial(armoured: false, old: false))); // a flesh hit keeps the data's flesh layer
        Assert.Equal([WemSmack, WemArmour], Wems(c, ImpactSounds.ShooterConfirmMaterial(armoured: true, old: true)));  // --old-confirm-layer: as before
        Assert.Equal(ImpactSounds.ConfirmMaterial(true), ImpactSounds.ShooterConfirmMaterial(true, old: true));
    }

    [Fact]
    public void The_victims_smack_is_the_smack_layer_alone()
    {
        using var c = Confirm();
        Assert.Equal([WemSmack], Wems(c, ImpactSounds.VictimSmackMaterial));
    }

    [Fact]
    public void The_victim_hears_the_stalkers_own_smack_and_otherwise_the_weapons_data_event()
    {
        Assert.Equal("play_stalker_smack", ImpactSounds.VictimSmackEvent("sm_mp_ranged_sniper_rifle", "play_bolter_smack"));
        Assert.Equal("play_stalker_smack", ImpactSounds.VictimSmackEvent("csm_mp_ranged_sniper_rifle", null));
        Assert.Equal("play_bolter_smack", ImpactSounds.VictimSmackEvent("sm_mp_ranged_bolter", "play_bolter_smack"));
        Assert.Null(ImpactSounds.VictimSmackEvent("sm_mp_ranged_bolter", null));
    }

    [Theory]
    [InlineData(true, 5, false, true)]
    [InlineData(true, -1, false, true)]    // a body impact whose victim the client could not name is booked too: the report's late impact does not double it
    [InlineData(true, 0, false, true)]
    [InlineData(true, -1, true, false)]    // --old-late-impact: only a named victim, as before
    [InlineData(true, 5, true, true)]
    [InlineData(false, 5, false, false)]   // a world impact is never booked
    public void Every_own_body_impact_that_sounded_is_booked_for_the_late_impact(bool body, int victim, bool old, bool booked) =>
        Assert.Equal(booked, ImpactSounds.BooksOwnImpact(body, victim, old));

    [Fact]
    public void The_killing_shot_finds_the_own_player_on_his_living_trail()
    {
        var feet = new Vector3(10f, 20f, 0f);
        (double, Vector3, float)[] trail = [(9.70, feet, 40f), (9.85, feet + new Vector3(0.3f, 0f, 0f), 12f), (9.95, feet + new Vector3(0.4f, 0f, 0f), 0f)];
        Assert.True(ImpactSounds.OnOwnTrail(feet + new Vector3(0.5f, 0.2f, 1.3f), trail, now: 10.0));    // chest height, within reach of a living sample
        Assert.False(ImpactSounds.OnOwnTrail(feet + new Vector3(3f, 0f, 1.3f), trail, now: 10.0));       // a teammate a body away
        Assert.False(ImpactSounds.OnOwnTrail(feet + new Vector3(0.3f, 0f, 3.5f), trail, now: 10.0));     // over his head
        Assert.False(ImpactSounds.OnOwnTrail(feet + new Vector3(0.3f, 0f, 1.3f), trail, now: 10.6));     // every living sample older than the window
        (double, Vector3, float)[] dead = [(9.95, feet, 0f)];
        Assert.False(ImpactSounds.OnOwnTrail(feet + new Vector3(0.3f, 0f, 1.3f), dead, now: 10.0));      // only living samples count
    }
}
