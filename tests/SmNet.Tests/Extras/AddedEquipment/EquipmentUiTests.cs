using SmContent;
using SmContent.Customization;
using SmContent.Extras.AddedEquipment;
using SmSim;
using SmSim.Extras.AddedEquipment;
using Xunit.Abstractions;

namespace SmNet.Tests.Extras.AddedEquipment;

/// <summary>
/// stims-1213 T6: the added equipment in the customizer (docs/added-content.md section 21; the owner-approved mockups equip-ui-1213 01-03): the three rows' names and card numbers (the hashed
/// tunables'), the rows after Combat Stimulants of every Space Marine and Chaos class in Classic Extended only, and a Join that carries a picked item to its list index. The catalogue and the Join
/// need the install (read-only; skipped without it, never in CI); the card texts do not.
/// </summary>
public class EquipmentUiTests(ITestOutputHelper output)
{
    [Fact]
    public void The_cards_name_the_items_in_the_lists_order_with_the_hashed_numbers()
    {
        Assert.Equal(AddedEquipmentRules.Names, AddedEquipmentCatalog.Items.Select(i => i.Name));
        Assert.Equal(["Smoke Grenades", "Stealth Field", "Overshield"], AddedEquipmentCatalog.Items.Select(i => i.DisplayName));
        Assert.All(AddedEquipmentCatalog.Items, i => Assert.Equal(("equipment", true, 1), (i.Slot, i.Simulated, i.Level)));
        Assert.Contains("12 metres across", AddedEquipmentCatalog.Items[0].Description);   // fog-glow-1218 T6: 11.7 m rounds to 12
        Assert.Contains("after 14 seconds", AddedEquipmentCatalog.Items[0].Description);
        Assert.Contains("for 8 seconds", AddedEquipmentCatalog.Items[1].Description);
        Assert.Contains("Recharges in 30 seconds", AddedEquipmentCatalog.Items[1].Description);
        Assert.Contains("for 10 seconds", AddedEquipmentCatalog.Items[2].Description);
        Assert.Contains("Once per life", AddedEquipmentCatalog.Items[2].Description);
    }

    [Fact]
    public void On_the_install_Extended_lists_six_rows_faithful_three_and_a_join_carries_the_pick()
    {
        string? dir = GameInstall.TryLocate()?.Dir;
        if (dir is null) { output.WriteLine("no install; skipped"); return; }
        var data = PerkCatalog.Load(dir);
        var extended = data.For(ContentExtras.All);
        foreach (var c in extended.Classes)
        {
            var names = c.Equipment.Items.Select(i => i.Name).ToList();
            output.WriteLine($"{c.Key} ({c.Race}): {string.Join(", ", names)}");
            if (c.Race == CustomizationCatalog.SpaceMarine || c.Race == CustomizationCatalog.Chaos) Assert.Equal(AddedEquipmentRules.Names, names.TakeLast(3));
            else Assert.DoesNotContain(names, AddedEquipmentRules.IsAdded);
        }
        foreach (var profile in new[] { ContentExtras.None, ContentExtras.Musou, ContentProfiles.WarfrontProfile })
            Assert.All(data.For(profile).Classes, c => Assert.DoesNotContain(c.Equipment.Items, i => AddedEquipmentRules.IsAdded(i.Name)));
        // The customizer's Join config (the data's, Orks profile) plus the items: a slot with the stealth field joins with its list index.
        var orks = GameplayTuning.LoadForMatch(dir, ContentExtras.Orks).Config;
        var custom = new CustomClass(1, "t", "tactical", null, null, null, AddedEquipmentRules.StealthName, [], AppearanceRefs.None);
        Assert.Equal(-1, ProfileWire.ToLoadout(custom, orks, Team.SpaceMarines).Equipment);
        var with = AddedEquipmentItems.Append(orks, null);
        int tactical = ProfileWire.ToLoadout(custom, with, Team.SpaceMarines).Class;
        int equipment = ProfileWire.ToLoadout(custom, with, Team.SpaceMarines).Equipment;
        Assert.True(equipment >= 0);
        Assert.True(AddedEquipmentRules.IsStealth(with.Thrown[with.Classes[tactical].EquipmentChoices[equipment]]));
        Assert.Equal(GameplayTuning.LoadForMatch(dir, ContentExtras.All).Config.Classes[tactical].EquipmentChoices.Count, with.Classes[tactical].EquipmentChoices.Count);   // the server's list length
    }
}
