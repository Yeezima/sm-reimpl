using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using SmClient.Customizer;
using SmClient.Customizer.Model;
using SmContent;
using SmContent.Customization;
using SmSim;

namespace SmClient.FrontEnd;

// release-aids-61 (E1 test aid): the Armoury's EQUIPMENT step driven by the pad alone. On both sides the step shows one card per equipment item of the run's content profile (the one the
// run started on: --content, else the saved choice; earlier checks leave the session on the lobby's saved choice, so this check puts the run's own back for its duration). Faithful shows three
// cards, Extended six (its smoke grenade, stealth field and overshield). The pad's D-pad walks from wherever the focus lands to a card that is not the stored one and A picks it, the save writes
// it, and the pick is still the chosen card after the profile is read back from disk and the Armoury is opened again. Everything it changes is put back at the end: the content profile, the
// saved profile (file included), the creator's open loadout and side, and the input scheme in use.
public sealed partial class UiSelfTest
{
    /// <summary>The content profile the run started on (set at the start of <see cref="Run"/>, before any check changes it).</summary>
    ContentExtras _runContent;

    async Task EquipmentPadChecks()
    {
        if (_services.Session is not { } session || _front.Creator is not { } creator) return;
        const int slot = 6;
        var contentBefore = _services.Content;
        var savedBefore = session.Saved;
        var workingBefore = session.Working;
        var openBefore = creator.Open;
        string raceBefore = creator.PreviewRace;
        bool padBefore = PadHost.Active;   // review S3: the pad presses below make the pad the device in use; put the scheme back at the end
        _services.Content = _runContent;
        try
        {
            if (_services.Catalog is not { } catalog) return;
            var content = _services.Content;
            string profile = ContentProfiles.Name(content);
            // E1: Faithful three cards (the original's), Extended six (plus the three added items); another profile (a flag list): one card per item of its own lists only.
            int? expected = content == ContentExtras.None || !ContentExtras.Compiled ? 3 : content == ContentExtras.All ? 6 : null;
            _front.ShowCreator();
            await Frames(4);
            if (!creator.ArmouryOn) { Check("equipment pad: the concept layout is on", false); return; }
            string role = ProfileStore.FirstRole(catalog);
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
                Check($"{tag}: one card per equipment item of the {profile} profile ({cards.Count} cards{(expected is { } n ? $", {n} expected" : "")})",
                    cards.Count == items.Count && cards.Count > 1 && (expected is null || cards.Count == expected)
                    && cards.Select(c => c.Text).SequenceEqual(items.Select(LoadoutRows.EquipmentTitle), StringComparer.OrdinalIgnoreCase),
                    $"{profile}: cards [{string.Join(", ", cards.Select(c => c.Text))}] items [{string.Join(", ", items.Select(LoadoutRows.EquipmentTitle))}]");
                var target = cards.LastOrDefault(c => !c.IsSelected && !c.Disabled);
                if (target is null) { Check($"{tag}: a card other than the stored one can be picked", false); continue; }
                string targetTitle = target.Text;
                var targetItem = items.FirstOrDefault(i => string.Equals(LoadoutRows.EquipmentTitle(i), targetTitle, StringComparison.OrdinalIgnoreCase));

                // The pad alone: the D-pad from wherever the focus is (with none, the first press focuses the page's first control: PadHost.MenuFocus), one press at a time along the
                // shortest way Godot's own focus navigation offers (Control.FindValidFocusNeighbor, the neighbour the D-pad's ui_* actions move to), planned again after every press; then A.
                if (GetViewport().GuiGetFocusOwner() is null) { await SendPad(JoyButton.DpadDown); await Frames(2); }
                string start = FocusName(GetViewport().GuiGetFocusOwner());
                var presses = new List<string>();
                for (int i = 0; i < 24; i++)
                {
                    var now = GetViewport().GuiGetFocusOwner();
                    var card = Cards().FirstOrDefault(c => c.Text == targetTitle);
                    if (now is null || card is null || now == card) break;
                    if (PadStepToward(now, card) is not { } press) break;
                    presses.Add(press.ToString().Replace("Dpad", ""));
                    await SendPad(press);
                    await Frames(2);
                }
                var focused = GetViewport().GuiGetFocusOwner();
                Check($"{tag}: the D-pad reaches the card", focused is UiKit.Row r && r.Text == targetTitle && Cards().Contains(r),
                    $"from {start} via [{string.Join(", ", presses)}] to {FocusName(focused)}, wanted {targetTitle}");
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
        }
        finally
        {
            // Put back what the check changed: the saved profile (and its file), any unsaved edits, the content profile, the open loadout and side, the input scheme.
            session.Seed(savedBefore);
            string? saveError = session.Save();
            if (!ReferenceEquals(workingBefore, savedBefore)) session.Edit(_ => workingBefore);
            _services.Content = contentBefore;
            creator.SetPreviewRace(raceBefore);
            creator.OpenSelection(openBefore);
            if (!padBefore && PadHost.Active) PadHost.Current?.Tracker.KeyOrClick();   // as a key press would
            await Frames(3);
            string? slotOnDisk = _services.Catalog is { } shown ? ProfileSession.Open(shown, _services.Store).Saved.ClassAt(slot)?.Equipment : "(no catalogue)";
            Check("equipment pad: the saved profile, the content profile and the open loadout are put back",
                saveError is null && slotOnDisk == savedBefore.ClassAt(slot)?.Equipment && _services.Content == contentBefore && creator.Open == openBefore,
                $"{saveError ?? "saved"}; slot {slot + 1} on disk {slotOnDisk ?? "empty"}; content {ContentProfiles.Name(_services.Content)}; open {creator.Open}");
            Check("equipment pad: the input scheme in use is put back", PadHost.Active == padBefore, PadHost.Active ? "pad" : "keyboard and mouse");
        }

        List<UiKit.Row> Cards() =>
            creator.FindChildren("*", "Button", true, false).OfType<UiKit.Row>().Where(r => r.IsVisibleInTree() && !r.IsQueuedForDeletion()).ToList();
    }

    static string FocusName(Control? c) => c is null ? "none" : c is Button { Text.Length: > 0 } b ? $"{b.Text} ({c.Name})" : c.Name;

    /// <summary>
    /// The first D-pad press on the shortest way from <paramref name="from"/> to <paramref name="target"/> through Godot's focus neighbours (<see cref="Control.FindValidFocusNeighbor"/>: the
    /// neighbour the ui_up/down/left/right actions move to), or null when the target cannot be reached that way.
    /// </summary>
    static JoyButton? PadStepToward(Control from, Control target)
    {
        var sides = new[] { (Side.Top, JoyButton.DpadUp), (Side.Bottom, JoyButton.DpadDown), (Side.Left, JoyButton.DpadLeft), (Side.Right, JoyButton.DpadRight) };
        var first = new Dictionary<Control, JoyButton>();
        var seen = new HashSet<Control> { from };
        var queue = new Queue<Control>();
        queue.Enqueue(from);
        while (queue.Count > 0 && seen.Count < 256)
        {
            var at = queue.Dequeue();
            foreach (var (side, pad) in sides)
            {
                if (at.FindValidFocusNeighbor(side) is not { } next || !seen.Add(next)) continue;
                var step = at == from ? pad : first[at];
                if (next == target) return step;
                first[next] = step;
                queue.Enqueue(next);
            }
        }
        return null;
    }
}
