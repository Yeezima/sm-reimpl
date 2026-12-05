using SmContent;
using SmContent.Extras.BolterPerks;
using SmSim;
using Xunit;

namespace SmFormats.Tests;

/// <summary>
/// The Extended bolter's customizer side (b4, owner 2026-12-05): a profile hides perks with <see cref="PerkCatalog.WithoutPerks"/> (<see cref="ExtendedBolter.Catalog"/>), a stored pick of one
/// is then another profile's (kept as written, shown as the class default) and the data's catalogue still offers it. On the synthetic install of <see cref="CustomizationProfileTests"/>, whose
/// Tactical lists <c>mp_perk_weap_x</c> (hidden here in the bolter perks' place: the fixture has no bolter perk).
/// </summary>
public partial class CustomizationProfileTests
{
    [Fact]
    public void A_hidden_perk_leaves_every_class_list_and_a_stored_pick_of_it_turns_foreign_but_is_kept()
    {
        var hidden = Catalog.WithPerks(Catalog.Perks.WithoutPerks(n => n == "mp_perk_weap_x"));
        Assert.Contains(Catalog.Perks.Class("sm - tactical")!.Perks, p => p.Name == "mp_perk_weap_x");
        Assert.All(hidden.Perks.Classes, c => Assert.DoesNotContain(c.Perks, p => p.Name == "mp_perk_weap_x"));
        Assert.DoesNotContain(hidden.Perks.All, p => p.Name == "mp_perk_weap_x");
        Assert.Equal(Catalog.Perks.Class("sm - tactical")!.DefaultPerk?.Name, hidden.Perks.Class("sm - tactical")!.DefaultPerk?.Name);
        Assert.False(Catalog.IsForeignPick("mp_perk_weap_x", "perk"));
        Assert.True(hidden.IsForeignPick("mp_perk_weap_x", "perk"));   // the creator shows the class default (slot 1) or none (slot 2)
        Assert.Same(Catalog.Perks, Catalog.Perks.WithoutPerks(_ => false));

        // The customizer reads and repairs with the data's catalogue plus the autocannon (CustomizerServices.Load), so a saved pick survives for Faithful.
        const string json = """
            { "schema": 1, "selected": { "kind": "custom", "slot": 1 },
              "classes": [ { "slot": 1, "role": "tactical", "name": "Bolt", "primary": "mp_ranged_bolter", "perks": ["mp_perk_a", "mp_perk_weap_x"] } ] }
            """;
        var kept = LoadWith(json, Catalog.For(ContentExtras.Autocannon));
        Assert.Equal(new string?[] { "mp_perk_a", "mp_perk_weap_x" }, Assert.Single(kept.Profile.Classes).Perks);
        var keptHidden = LoadWith(json, hidden);
        Assert.Equal(new string?[] { "mp_perk_a", "mp_perk_weap_x" }, Assert.Single(keptHidden.Profile.Classes).Perks);
        Assert.DoesNotContain(keptHidden.Repairs, r => !r.Informational);
    }

    [Fact]
    public void Only_the_extended_catalogue_goes_through_the_bolter_perks_and_this_install_has_none_to_hide()
    {
        Assert.Same(Catalog.Perks, ExtendedBolter.Catalog(Catalog.Perks));   // no bolter perk in the fixture: the same object
        Assert.Same(Catalog, Catalog.For(ContentExtras.None));
        Assert.Equal(Catalog.For(ContentExtras.Autocannon).Perks.Classes.Select(c => c.Perks.Count), Catalog.For(ContentExtras.All).Perks.Classes.Select(c => c.Perks.Count));   // Extended differs from the autocannon alone only by the hidden perks: none here
    }
}
