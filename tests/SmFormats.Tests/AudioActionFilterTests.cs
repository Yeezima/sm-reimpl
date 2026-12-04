using SmContent;
using SmFormats.Audio;
using static SmFormats.Audio.SyntheticWwiseWriter;

namespace SmFormats.Tests;

/// <summary>
/// hit-signatures: the post's action filter (<see cref="AudioCatalog.ActionFilterGroup"/>) on a synthetic bank: an event with a material switch, a state switch and a plain common
/// layer, as the bolter's and the chainsword's hit events are built. No value set = every action (today's behaviour bit for bit).
/// </summary>
public class AudioActionFilterTests
{
    const uint Bank1 = 0xB1, WemArmour = 101, WemFlesh = 102, WemCommon = 103, WemStateFlesh = 104, WemOther = 105;
    static readonly uint Armour = Fnv.Hash32("ceramite_armour"), Flesh = Fnv.Hash32("flesh"), StateGroup = 0x6f0f7f7c, Broken = Fnv.Hash32("impact_broken_armor");

    static AudioCatalog Catalog()
    {
        var objects = new List<Obj>
        {
            Event(0xE1, 0xA1, 0xA2, 0xA3, 0xA4),
            Play(0xA1, 0x10, 0, Bank1),   // the material switch
            Play(0xA2, 0x20, 0, Bank1),   // a plain common layer
            Play(0xA3, 0x30, 0, Bank1),   // the impact-state switch
            Play(0xA4, 0x40, 0, Bank1),   // the local-player group switch (the fist, kick, hammer and bull-rush hits): a common layer
            Switch(0x10, new Node(0), AudioCatalog.MaterialType, Armour, [(Armour, [0x11u]), (Flesh, [0x12u])]),
            Sound(0x11, WemArmour, new Node(0x10)), Sound(0x12, WemFlesh, new Node(0x10)),
            Sound(0x20, WemCommon, new Node(0)),
            Switch(0x30, new Node(0), StateGroup, Broken, [(Broken, [0x31u])], groupType: 1),
            Sound(0x31, WemStateFlesh, new Node(0x30)),
            Switch(0x40, new Node(0), AudioCatalog.PlayerGroup, Fnv.Hash32("default"), [(Fnv.Hash32("default"), [0x41u])]),
            Sound(0x41, WemOther, new Node(0x40)),
        };
        var media = new[] { WemArmour, WemFlesh, WemCommon, WemStateFlesh, WemOther }.Select(w => new Item(w, [1, 2, 3, 4])).ToList();
        var lib = new WwiseLibrary();
        lib.AddPackage(AkpkPackage.Read(new MemoryStream(Package([new Item(Bank1, Bank(Bank1, "Synthetic", media, objects))], []))), "synthetic");
        var c = new AudioCatalog(lib, null, null, 7);
        c.SetState(StateGroup, Broken);
        return c;
    }

    static uint[] Wems(AudioCatalog c, SoundSwitches s) => c.Post(0xE1, s).Voices.Select(v => v.WemId).OrderBy(w => w).ToArray();

    [Fact]
    public void No_filter_plays_every_action()
    {
        using var c = Catalog();
        Assert.Equal(new[] { WemArmour, WemCommon, WemStateFlesh, WemOther }, Wems(c, new SoundSwitches().Set(AudioCatalog.MaterialType, Armour)));
        Assert.Equal(new[] { WemFlesh, WemCommon, WemStateFlesh, WemOther }, Wems(c, new SoundSwitches().Set(AudioCatalog.MaterialType, Flesh)));
        // An unrelated switch value in the same switches changes nothing.
        Assert.Equal(new[] { WemFlesh, WemCommon, WemStateFlesh, WemOther }, Wems(c, new SoundSwitches().Set(AudioCatalog.MaterialType, Flesh).Set(0x1234u, 0x5678u)));
        // An unknown value of the filter group is no filter.
        Assert.Equal(new[] { WemFlesh, WemCommon, WemStateFlesh, WemOther }, Wems(c, new SoundSwitches().Set(AudioCatalog.MaterialType, Flesh).Set(AudioCatalog.ActionFilterGroup, 0x99u)));
    }

    [Fact]
    public void Switched_only_plays_the_material_and_state_cases_alone()
    {
        using var c = Catalog();
        var s = new SoundSwitches().Set(AudioCatalog.MaterialType, Flesh).Set(AudioCatalog.ActionFilterGroup, AudioCatalog.SwitchedOnly);
        Assert.Equal(new[] { WemFlesh, WemStateFlesh }, Wems(c, s));   // a state-switch target counts as switched
    }

    [Fact]
    public void Unswitched_only_plays_the_common_layers_alone()
    {
        using var c = Catalog();
        var s = new SoundSwitches().Set(AudioCatalog.MaterialType, Armour).Set(AudioCatalog.ActionFilterGroup, AudioCatalog.UnswitchedOnly);
        Assert.Equal(new[] { WemCommon, WemOther }, Wems(c, s));   // the local-player switch is common
    }
}
