using SmContent;
using Xunit;

namespace SmFormats.Tests;

/// <summary>
/// stims-1213 T2 (owner card on saved picks: keep them): a saved equipment pick of Classic Extended's added equipment (no install wargear) is kept as written by a catalogue that does not offer it
/// (the build without added content, a faithful page, or the Extended build before its customizer rows), and noted, never repaired; in another slot it is repaired as ever.
/// </summary>
public partial class CustomizationProfileTests
{
    [Fact]
    public void A_saved_pick_of_the_added_equipment_is_kept_as_written_where_it_is_not_offered()
    {
        Assert.True(Catalog.IsForeignPick("sr_mp_eq_stealth_field", "equipment"));
        Assert.False(Catalog.IsForeignPick("sr_mp_eq_stealth_field", "melee"));
        Assert.False(Catalog.IsForeignPick("sr_mp_eq_no_such_item", "equipment"));
        WriteProfile("""
            { "schema": 1, "selected": { "kind": "custom", "slot": 1 },
              "classes": [ { "slot": 1, "name": "Smoke", "role": "tactical", "equipment": "sr_mp_eq_smoke_grenade", "melee": "sr_mp_eq_overshield", "perks": [] } ],
              "appearances": [] }
            """);
        var (loaded, repairs) = NewStore().Load(Catalog, readsAddedSets: false);
        Assert.Equal("sr_mp_eq_smoke_grenade", loaded.ClassAt(1)!.Equipment);
        Assert.Contains(repairs, r => r.Path.EndsWith(".equipment") && r.Informational);
        Assert.Null(loaded.ClassAt(1)!.Melee);   // in the wrong slot: repaired
    }
}
