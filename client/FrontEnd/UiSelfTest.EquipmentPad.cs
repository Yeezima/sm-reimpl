using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using SmClient.Customizer;
using SmClient.Customizer.Model;
using SmContent;
using SmContent.Customization;

namespace SmClient.FrontEnd;

// release-aids-61 (E1 test aid): the Armoury's EQUIPMENT step driven by the pad alone. On both sides the step shows one card per equipment item of the content profile (the log line names the count and the
// profile: QA reads six in Extended, three in Faithful), the pad's D-pad walks to a card that is not the stored one and A picks it, the save writes it, and the pick is still the chosen card after the
// profile is read back from disk and the Armoury is opened again. A scratch slot, cleared and saved again at the end.
public sealed partial class UiSelfTest
{
    async Task EquipmentPadChecks()
    {
        if (_services.Session is not { } session || _services.Catalog is not { } catalog || _front.Creator is not { } creator) return;
        const int slot = 6;
        string profile = _services.Content == SmSim.ContentExtras.None ? "Faithful" : _services.Content.ToString();
        _front.ShowCreator();
        await Frames(4);
        if (!creator.ArmouryOn) { Check("equipment pad: the concept layout is on", false); return; }
        string role = ProfileStore.FirstRole(catalog);
        bool padBefore = PadHost.Active;   // review S3: the pad presses below make the pad the device in use; put the scheme back at the end
        foreach (string race in new[] { CustomizationCatalog.SpaceMarine, CustomizationCatalog.Chaos })
        {
            string tag = $"equipment pad {race}/{role}";
            creator.SetPreviewRace(race);
            await Frames(3);
            if (catalog.Perks.ForRole(role, race) is not { } options) { Check($"{tag}: the class has equipment", false); continue; }
            var items = options.For("equipment").Items.Where(i => i.Simulated).ToList();
            session.Edit(p => LoadoutEdits.Clear(p, slot).Profile);
            session.Edit(p => LoadoutEdits.Create(p, slot, role, catalog).Profile);
            creator.OpenSelection(Selection.CustomSlot(slot));
            await Frames(3);
            creator.OpenStep("equipment");
            await Frames(6);
            var cards = Cards();
            Check($"{tag}: one card per equipment item of the {profile} profile ({cards.Count} cards)", cards.Count == items.Count && cards.Count > 1
                && cards.Select(c => c.Text).SequenceEqual(items.Select(LoadoutRows.EquipmentTitle), StringComparer.OrdinalIgnoreCase),
                $"{profile}: cards [{string.Join(", ", cards.Select(c => c.Text))}] items [{string.Join(", ", items.Select(LoadoutRows.EquipmentTitle))}]");
            var target = cards.LastOrDefault(c => !c.IsSelected && !c.Disabled);
            if (target is null) { Check($"{tag}: a card other than the stored one can be picked", false); continue; }
            string targetTitle = target.Text;
            var targetItem = items.FirstOrDefault(i => string.Equals(LoadoutRows.EquipmentTitle(i), targetTitle, StringComparison.OrdinalIgnoreCase));

            // The pad alone: the D-pad from wherever the step put the focus, then A.
            if (GetViewport().GuiGetFocusOwner() is not UiKit.Row) await SendPad(JoyButton.DpadRight);
            string start = GetViewport().GuiGetFocusOwner()?.Name ?? "none";
            for (int i = 0; i < cards.Count + 2 && GetViewport().GuiGetFocusOwner() is UiKit.Row now && now.Text != targetTitle; i++)
            {
                int at = Cards().FindIndex(c => c == now), want = Cards().FindIndex(c => c.Text == targetTitle);
                await SendPad(want > at ? JoyButton.DpadDown : JoyButton.DpadUp);
                await Frames(1);
            }
            var focused = GetViewport().GuiGetFocusOwner();
            Check($"{tag}: the D-pad reaches the card", focused is UiKit.Row r && r.Text == targetTitle, $"from {start} to {(focused as Button)?.Text ?? focused?.Name ?? "none"}, wanted {targetTitle}");
            await SendPad(JoyButton.A);
            await Frames(4);
            string? stored = session.Working.ClassAt(slot)?.Equipment;
            string want0 = targetItem is null ? "" : ProfileWire.Neutral(targetItem.Name);
            Check($"{tag}: A on the card stores it", targetItem is not null && stored is not null && ProfileWire.Neutral(stored) == want0, $"{stored ?? "null"} vs {want0}");

            // Saved, read back from disk, and the chosen card when the Armoury opens again.
            creator.PressSave();
            await Frames(3);
            var reloaded = ProfileSession.Open(catalog, _services.Store);
            string? back = reloaded.Working.ClassAt(slot)?.Equipment;
            Check($"{tag}: the pick is saved and reads back from the profile file", !session.Dirty && back is not null && ProfileWire.Neutral(back) == want0, back ?? "null");
            _front.ShowMainMenu();
            await Frames(4);
            _front.ShowCreator();
            await Frames(4);
            creator.SetPreviewRace(race);
            creator.OpenSelection(Selection.CustomSlot(slot));
            await Frames(3);
            creator.OpenStep("equipment");
            await Frames(6);
            var chosen = Cards().Where(c => c.IsSelected).Select(c => c.Text).ToList();
            Check($"{tag}: after reopening the Armoury the saved pick is the chosen card", chosen.Count == 1 && string.Equals(chosen[0], targetTitle, StringComparison.OrdinalIgnoreCase), string.Join(", ", chosen));
        }
        session.Edit(p => LoadoutEdits.Clear(p, slot).Profile);
        session.Save();
        creator.SetPreviewRace(CustomizationCatalog.SpaceMarine);
        if (!padBefore && PadHost.Active) PadHost.Current?.Tracker.KeyOrClick();   // as a key press would
        await Frames(3);
        Check("equipment pad: the input scheme in use is put back", PadHost.Active == padBefore, PadHost.Active ? "pad" : "keyboard and mouse");

        System.Collections.Generic.List<UiKit.Row> Cards() =>
            creator.FindChildren("*", "Button", true, false).OfType<UiKit.Row>().Where(r => r.IsVisibleInTree() && !r.IsQueuedForDeletion()).ToList();
    }
}
