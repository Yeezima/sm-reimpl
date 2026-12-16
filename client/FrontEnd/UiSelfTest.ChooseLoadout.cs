using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using SmClient.Customizer;
using SmClient.Customizer.Model;
using SmClient.Looks;
using SmContent.Customization;
using SmSim;

namespace SmClient.FrontEnd;

// classic-ui-m2: CHOOSE LOADOUT (board 06-loadout), the Armoury's empty-slot glyphs of board 10-armoury-empty (the padlock of a fixed None) and the SLOTS chips (two lines, inside their plates).
public sealed partial class UiSelfTest
{
    async Task ChooseLoadoutChecks()
    {
        if (_services.Session is not { } session || _services.Catalog is not { } catalog || _front.Creator is not { } creator) return;
        const int wv = 8, plain = 9, jump = 10;   // scratch slots, dropped again at the end (Revert)
        const string smoke = "sr_mp_eq_smoke_grenade";
        try
        {
            session.Edit(p => LoadoutEdits.Create(p, wv, "tactical", catalog).Profile);
            session.Edit(p => LoadoutEdits.SetPerk(p, wv, 1, SmSim.Loadouts.SecondWeaponPerk, catalog).Profile);
            var tactical = LoadoutEdits.New(plain, "tactical", catalog) with { Equipment = smoke };
            session.Edit(p => p with { Classes = p.Classes.Where(c => c.Slot != plain).Append(tactical).OrderBy(c => c.Slot).ToList() });
            session.Edit(p => LoadoutEdits.Create(p, jump, "assault", catalog).Profile);
            var savedBefore = session.Saved; var openBefore = creator.Open;
            var page = _front.ShowChooseLoadoutDemo();
            await Frames(6);
            Check("choose loadout: the page opens with the title CHOOSE LOADOUT and its four headers", page.Visible && page.UsesConcept
                && page.FindChild("PanelTitle", true, false) is Label { Text: "CHOOSE LOADOUT" }
                && new[] { "DefaultsHeader", "CustomsHeader", "WargearHeader", "PerksHeader" }.All(n => page.FindChild(n, true, false) is Label l && l.Text == l.Text.ToUpperInvariant() && l.GetThemeFontSize("font_size") == UiText.Px(UiText.Role.Header)));
            Check("choose loadout: one DEFAULTS row per class the profile offers and the ten CUSTOM chips", page.DefaultButtons.Count == _services.Roles().Count && page.CustomButtons.Count == 10,
                $"{page.DefaultButtons.Count} / {page.CustomButtons.Count}");
            Check("choose loadout: it opens on the active loadout, its plate gold", page.Selected == creator.ActiveSelection, $"{page.Selected} vs {creator.ActiveSelection}");
            // Browsing: every DEFAULTS row previews at once, with its class and wargear.
            bool rowsOk = true; string rowsDetail = "";
            foreach (var role in _services.Roles())
            {
                page.Select(Selection.DefaultFor(role)); await Frames(2);
                var pv = page.Preview;
                bool ok = pv is { Empty: false } && pv.ClassName.Length > 0 && pv.Wargear.Count >= 2 && page.FindChild("PreviewClass", true, false) is Label pc && pc.Text == pv.ClassName.ToUpperInvariant();
                rowsOk &= ok; if (!ok) rowsDetail += $"{role}: {pv?.ClassName} {pv?.Wargear.Count}; ";
            }
            Check("choose loadout: each class default previews its class and wargear when it is selected", rowsOk, rowsDetail);
            // The Weapon Versatility Tactical: the typed empty glyph on SECOND PRIMARY; the plain Tactical: no such line, an empty PERK 2 with the "?".
            page.Select(Selection.CustomSlot(wv)); await Frames(2);
            var second = page.Preview?.Wargear.FirstOrDefault(l => l.Caption.StartsWith("SECOND PRIMARY", StringComparison.Ordinal));
            Check("choose loadout: a Tactical with Weapon Versatility shows SECOND PRIMARY empty with the empty-second-ranged glyph", second is { Empty: true } && second.Icon == ConceptArt.Get(EmptySlotGlyphs.SecondRanged),
                string.Join(" | ", page.Preview?.Wargear.Select(l => $"{l.Caption}={l.Value}{(l.Empty ? " (empty)" : "")}") ?? []));
            page.Select(Selection.CustomSlot(plain)); await Frames(2);
            var p2 = page.Preview?.Perks.ElementAtOrDefault(1);
            Check("choose loadout: a Tactical without it has no SECOND PRIMARY line and its unassigned PERK 2 shows the \"?\" and No Perk", page.Preview is { } pp && pp.Wargear.All(l => !l.Caption.StartsWith("SECOND", StringComparison.Ordinal))
                && p2 is { Empty: true } && p2.Icon == ConceptArt.Get(EmptySlotGlyphs.Perk), $"{p2?.Value} {p2?.Empty}");
            var defaultEquipment = creator.PreviewOf(Selection.DefaultFor("tactical")).Wargear.FirstOrDefault(l => l.Caption == "EQUIPMENT");
            bool smokeOffered = catalog.Perks.Offered("tactical", "equipment", smoke) is not null;
            string equipmentValue = smokeOffered ? "Smoke Grenades" : defaultEquipment?.Value ?? "";
            Label? PreviewLabel(string text) => page.FindChild("PreviewLines", true, false)?.GetChildren().OfType<Label>()
                .FirstOrDefault(l => l.Text == text);
            page.Select(Selection.DefaultFor("tactical"));
            await Frames(2);
            int defaultChooserSize = PreviewLabel(UiText.Value(defaultEquipment?.Value ?? ""))?.GetThemeFontSize("font_size") ?? 0;
            page.Select(Selection.CustomSlot(plain));
            await Frames(2);
            var equipment = page.Preview?.Wargear.FirstOrDefault(l => l.Caption == "EQUIPMENT");
            var chooserValue = PreviewLabel(UiText.Value(equipmentValue));
            var chooserNote = page.FindChild("EquipmentAvailability", true, false) as Label;
            Check("choose loadout equipment: a stored smoke pick shows its offered item or the marked class default with its icon",
                defaultEquipment is { Note: null }
                && equipment is { Empty: false, Icon: not null } && UiText.SameText(equipment.Value, equipmentValue)
                && chooserValue is not null && (smokeOffered ? equipment.Note is null && chooserNote is null
                    : equipment.Icon == defaultEquipment.Icon && equipment.Note == "(not in this build)" && chooserNote?.Text == equipment.Note),
                equipment?.Value ?? "no equipment preview");
            if (!smokeOffered)
            {
                Check("choose loadout equipment: the fallback item keeps the ordinary default row size",
                    defaultChooserSize > 0 && chooserValue?.GetThemeFontSize("font_size") == defaultChooserSize);
                const string chooserFit = "choose loadout equipment: the small availability note fits in the wargear area without covering its item or heading";
                if (page.Size.X >= 1200f)
                {
                    var caption = PreviewLabel("EQUIPMENT");
                    var heading = page.FindChild("PerksHeader", true, false) as Label;
                    var region = page.FindChild("PanelOverlay", true, false) as Control;
                    Check(chooserFit, chooserValue is not null && caption is not null && heading is not null && region is not null
                        && EquipmentNoteFits(chooserNote, chooserValue, caption, region.GetGlobalRect().Intersection(
                            new Rect2(caption.GlobalPosition.X, caption.GlobalPosition.Y - caption.Size.Y,
                                chooserValue.GetGlobalRect().End.X - caption.GlobalPosition.X,
                                heading.GlobalPosition.Y - caption.GlobalPosition.Y + caption.Size.Y))),
                        $"note {chooserNote?.GetGlobalRect()} value {chooserValue?.GetGlobalRect()} perks {heading?.GlobalPosition.Y}");
                }
                else SkipRow(chooserFit, "a real window is needed for the geometry check");
            }
            page.Select(Selection.CustomSlot(jump)); await Frames(2);
            Check("choose loadout: the Assault's fixed None primary is left out (board 06: sidearm, melee, equipment)", page.Preview is { } pa && pa.Wargear.All(l => !l.Value.StartsWith("None", StringComparison.OrdinalIgnoreCase)) && pa.Wargear.Count == 3,
                string.Join(" | ", page.Preview?.Wargear.Select(l => l.Caption) ?? []));
            // An empty slot cannot be used or deployed, and says why.
            int empty = Enumerable.Range(1, 7).FirstOrDefault(i => session.Working.ClassAt(i) is null);
            if (empty > 0)
            {
                page.Select(Selection.CustomSlot(empty)); await Frames(2);
                Check("choose loadout: an empty custom slot previews as empty; USE NEXT SPAWN and DEPLOY are off", page.Preview is { Empty: true } && page.UseNextButton.Disabled && page.DeployButton.Disabled
                    && page.FindChild("EmptyNote", true, false) is Label { Visible: true } en && en.Text.Contains("empty", StringComparison.OrdinalIgnoreCase));
                Check("choose loadout (review C7): the disabled USE NEXT SPAWN and DEPLOY take no focus", page.UseNextButton.FocusMode == Control.FocusModeEnum.None && page.DeployButton.FocusMode == Control.FocusModeEnum.None);
                Check("choose loadout (review C2): no DEPLOY consequence while DEPLOY cannot be pressed", page.NoteText.Length == 0, page.NoteText);
                page.Select(Selection.CustomSlot(plain)); await Frames(2);
                Check("choose loadout (review C7): a usable choice gives USE NEXT SPAWN and DEPLOY their focus back", page.UseNextButton.FocusMode == Control.FocusModeEnum.All && page.DeployButton.FocusMode == Control.FocusModeEnum.All && !page.DeployButton.Disabled);
            }
            Check("choose loadout: browsing changed nothing (saved profile, active loadout, the Armoury's open loadout)", ReferenceEquals(session.Saved, savedBefore) && creator.Open == openBefore && creator.ActiveSelection == LoadoutEdits.Active(savedBefore, catalog, out _));
            // The active loadout's star, on that choice only.
            var active = creator.ActiveSelection;
            Check("choose loadout: the active loadout carries the star (and only it)", page.DefaultButtons.Concat(page.CustomButtons).All(b => (b.GetNodeOrNull<Control>("ActiveStar")?.Visible ?? false) == (b == page.ButtonOf(active))));
            page.Select(active); await Frames(2);
            Check("choose loadout: DEPLOY's consequence is written over it", page.NoteText.Length > 0, page.NoteText);
            // Review C2: the consequence fits its box, centred on DEPLOY and inside its width, under the tray's painted edge (between the preview and the plate).
            var note = page.NoteRect; var dep = page.DeployButton.GetRect();
            bool real = page.Size.X >= 1200f;   // the fit and placement checks only in a real window (in the tiny headless self-test window the footer plates grow past their boxes to their least size; the captures cover 1280 and 1600)
            Check("choose loadout (review C2): DEPLOY's consequence fits its box, centred on DEPLOY, just over the plate", !real || page.NoteFits && Mathf.Abs(note.GetCenter().X - dep.GetCenter().X) <= 1.5f && note.Position.X >= dep.Position.X - 0.5f && note.End.X <= dep.End.X + 0.5f
                && note.End.Y <= dep.Position.Y + 0.5f && dep.Position.Y - note.End.Y <= dep.Size.Y, $"{page.NoteText} {note} over {dep}");
            // Review C3: the USE NEXT SPAWN line fits its box for every class name of both sides, also when the profile could not be saved.
            var longLines = _services.Roles().SelectMany(r => new[] { SmContent.CustomizationCatalog.SpaceMarine, SmContent.CustomizationCatalog.Chaos }.Select(race => PickerRules.NextSpawnLine(LoadoutRows.ClassName(catalog, r, race), true))).ToList();
            Check("choose loadout (review C3): the USE NEXT SPAWN result line fits its box for every class (not saved too)", !real || longLines.All(page.StatusFits), string.Join(" | ", longLines.Where(l => !page.StatusFits(l))));
            // Review B1: keyboard and pad. A press on a choice takes the focus to the footer's action (USE NEXT SPAWN, or EDIT IN ARMOURY for an empty slot) and keeps the choice; pressing that keeps it too.
            var three = Selection.CustomSlot(3);
            bool threeUsable = session.Working.ClassAt(3) is not null;
            page.Select(three); await Frames(3);
            await SendKey(Key.Enter); await Frames(2);
            var footer = threeUsable ? page.UseNextButton : page.EditButton;
            Check("choose loadout (review B1): Enter on chip 03 moves the focus to the footer's action, chip 03 still chosen", footer.HasFocus() && page.Selected == three,
                $"focus {page.GetViewport().GuiGetFocusOwner()?.Name}, selected {page.Selected}");
            if (threeUsable)
            {
                await SendKey(Key.Enter); await Frames(2);
                Check("choose loadout (review B1): pressing the focused USE NEXT SPAWN acts on chip 03 (it stays chosen; the line fits its box)", page.Selected == three && page.StatusText.Length > 0 && (!real || page.StatusFits(page.StatusText)),
                    $"selected {page.Selected}, status '{page.StatusText}'");
            }
            page.Select(Selection.CustomSlot(plain)); await Frames(3);
            await SendPad(JoyButton.A); await Frames(2);
            Check("choose loadout (review B1): pad A on a filled chip moves the focus to USE NEXT SPAWN, the chip still chosen", page.UseNextButton.HasFocus() && page.Selected == Selection.CustomSlot(plain),
                $"focus {page.GetViewport().GuiGetFocusOwner()?.Name}, selected {page.Selected}");
            Check("choose loadout (review B1): Up from the footer returns to the chosen chip; Down from the bottom chips reaches the footer",
                page.UseNextButton.GetNodeOrNull(page.UseNextButton.FocusNeighborTop) == page.ButtonOf(Selection.CustomSlot(plain)) && page.CustomButtons.Skip(5).All(b => b.GetNodeOrNull(b.FocusNeighborBottom) == page.FooterAction()));
            Check("choose loadout: the footer is BACK, EDIT IN ARMOURY, USE NEXT SPAWN, DEPLOY in the row face, inside the frame",
                page.FindChild("PanelOverlay", true, false) is Control frame && new[] { page.BackButton, page.EditButton, page.UseNextButton, page.DeployButton }.All(b => b.GetThemeFontSize("font_size") == UiText.Px(UiText.Role.Row) && (page.Size.X < 1200f || b.Position.X >= frame.Position.X && b.GetRect().End.X <= frame.GetRect().End.X) && b.Text == UiText.Row(b.Text)),   // the frame check only in a real window (the headless self-test window is far smaller than the frame's least scale; the captures cover 1280 and 1600)
                string.Join(", ", new[] { page.BackButton, page.EditButton, page.UseNextButton, page.DeployButton }.Select(b => $"{b.Text} {b.GetThemeFontSize("font_size")}/{UiText.Px(UiText.Role.Row)} {b.GetRect()}")) + (page.FindChild("PanelOverlay", true, false) is Control f ? $" in {f.GetRect()}" : ""));
            // ui-polish-1212 (plan item 6): the footer's drawn words, not only its boxes, inside the frame (a real window only, as above).
            const string footerRow = "choose loadout: the footer's drawn words (BACK, EDIT IN ARMOURY, USE NEXT SPAWN, DEPLOY) lie inside the frame";
            if (page.Size.X >= 1200f && page.FindChild("PanelOverlay", true, false) is Control footerFrame)
                TextInFrame(footerRow, footerFrame.GetGlobalRect(), page.BackButton, page.EditButton, page.UseNextButton, page.DeployButton);
            else SkipRow(footerRow, $"page {page.Size.X:F0} px wide: a real window only");
            // Back (Esc) leaves without applying.
            await SendKey(Key.Escape);
            await Frames(3);
            Check("choose loadout: Esc is BACK: the page goes, nothing saved", !page.Visible && ReferenceEquals(session.Saved, savedBefore));

            // ---- the Armoury (board 10): the padlock of the jump pack class's fixed primary; the weapon name inside the rail ----
            _front.ShowCreator();
            creator.OpenSelection(Selection.CustomSlot(jump)); creator.ShowArmTab(false);
            await Frames(8);
            if (creator.ArmouryOn)
            {
                var cards = Enumerable.Range(0, 12).Select(i => FindButton(creator, b => b.Name == "ArmSlot" + i)).Where(b => b is not null).Select(b => b!).ToList();
                var primary = cards.FirstOrDefault(b => b.Text.StartsWith("PRIMARY WEAPON:", StringComparison.Ordinal));
                Check("armoury (board 10): the Assault's PRIMARY WEAPON None card wears the padlock", primary is not null && primary.GetChildren().OfType<TextureRect>().FirstOrDefault()?.Texture == ConceptArt.Get(CreatorView.FixedNoneGlyph),
                    string.Join(" | ", cards.Select(b => b.Text)));
                var weapon = creator.FindChild("ArmouryWeapon", true, false) as Control;
                var name = weapon?.GetChildren().OfType<Label>().FirstOrDefault(l => l.Text.StartsWith("None", StringComparison.OrdinalIgnoreCase));
                Check("armoury: a long weapon name (None (Jump Pack Class)) stays inside the rail's weapon row", name is not null && weapon is not null && name.GetGlobalRect().End.X <= weapon.GetGlobalRect().End.X + 1f,
                    name is null ? "no label" : $"{name.GetGlobalRect()} in {weapon!.GetGlobalRect()}");
                // SLOTS: two lines at most, every chip's words inside its plate.
                creator.ShowArmTab(true);
                await Frames(8);
                var chips = creator.SlotChips;
                string ChipProblem(Button c)
                {
                    var lines = c.Text.Split('\n');
                    var font = c.GetThemeFont("font"); int px = c.GetThemeFontSize("font_size");
                    float room = c.Size.X - c.GetThemeStylebox("normal").GetMinimumSize().X;
                    float widest = lines.Max(l => font.GetStringSize(l, HorizontalAlignment.Left, -1, px).X);
                    return lines.Length <= 2 && c.AutowrapMode == TextServer.AutowrapMode.Off && (widest <= room + 0.5f || c.TextOverrunBehavior == TextServer.OverrunBehavior.TrimEllipsis) ? "" : $"{c.Text.Replace('\n', '/')}: {lines.Length} lines, {widest:0} in {room:0}";
                }
                Check("armoury SLOTS: every chip reads in two lines at most, inside its plate (no third line)", chips.Count >= 10 && chips.All(c => ChipProblem(c) == ""), string.Join("; ", chips.Select(ChipProblem).Where(x => x != "")));
                creator.OpenSelection(Selection.DefaultFor("tactical"));
                await Frames(8);
                int defaultSlotSize = FindEquipmentCard(creator)?.GetNodeOrNull<Label>("SlotValue")?.GetThemeFontSize("font_size") ?? 0;
                creator.OpenSelection(Selection.CustomSlot(plain));
                await Frames(8);
                var card = FindEquipmentCard(creator);
                var cardValue = card?.GetNodeOrNull<Label>("SlotValue");
                var cardNote = card?.GetNodeOrNull<Label>("EquipmentAvailability");
                var previewIcon = creator.PreviewOf(Selection.CustomSlot(plain)).Wargear.FirstOrDefault(l => l.Caption == "EQUIPMENT")?.Icon;
                Check("armoury SLOTS equipment: the stored smoke pick keeps the matching caption and icon",
                    cardValue?.Text == UiText.Value(equipmentValue)
                    && (smokeOffered ? cardNote is null : cardNote?.Text == "(not in this build)")
                    && card?.GetChildren().OfType<TextureRect>().FirstOrDefault()?.Texture is { } cardIcon && cardIcon == previewIcon
                    && session.Working.ClassAt(plain)?.Equipment == smoke && ReferenceEquals(session.Saved, savedBefore),
                    card?.Text ?? "no equipment card");
                if (!smokeOffered)
                {
                    Check("armoury SLOTS equipment: the fallback item keeps the ordinary default card size",
                        defaultSlotSize > 0 && cardValue?.GetThemeFontSize("font_size") == defaultSlotSize);
                    const string slotFit = "armoury SLOTS equipment: the small availability note fits inside the card bevel without covering its item or heading";
                    if (creator.Size.X >= 1200f)
                    {
                        var caption = card?.GetNodeOrNull<Label>("SlotCaption");
                        float scale = Mathf.Min(creator.Size.X / UiTextureBuilder.PanelScreen.Size.X, creator.Size.Y / UiTextureBuilder.PanelScreen.Size.Y);
                        Check(slotFit, card is not null && cardValue is not null && caption is not null &&
                            EquipmentNoteFits(cardNote, cardValue, caption, new Rect2(caption.GlobalPosition.X,
                                card.GlobalPosition.Y + 4f * scale, caption.Size.X, card.Size.Y - 8f * scale)),
                            $"note {cardNote?.GetGlobalRect()} value {cardValue?.GetGlobalRect()} card {card?.GetGlobalRect()}");
                    }
                    else SkipRow(slotFit, "a real window is needed for the geometry check");
                }
            }
            await LiveEquipmentContentChecks(creator, session, plain, smoke);
        }
        finally
        {
            session.Revert();
            creator.OpenSelection(Selection.DefaultFor(ProfileStore.FirstRole(catalog)));
            _front.ShowMainMenu();
            await Frames(4);
        }
    }

    static Button? FindEquipmentCard(CreatorView creator) => FindButton(creator,
        b => b.Name.ToString().StartsWith("ArmSlot", StringComparison.Ordinal) && b.Text.StartsWith("EQUIPMENT:", StringComparison.Ordinal));

    async Task LiveEquipmentContentChecks(CreatorView creator, ProfileSession session, int slot, string smoke)
    {
        if (!ContentExtras.Compiled || !creator.ArmouryOn || _front.OnlineMenu is not { } online || _front.DirectJoinPage is not { } direct) return;
        var open = Selection.CustomSlot(slot);
        var previousProfile = session.Saved;
        var previousContent = _services.Content;
        if (previousContent != ContentExtras.All && previousContent != ContentExtras.None) return;
        string previousPreference = _services.Settings.Content;
        var seed = session.Working with { Selected = open };
        try
        {
            _front.ShowMainMenu();
            session.Seed(seed);
            creator.OpenSelection(open);
            await Frames(4);
            await PressRow("CLASSIC PVP", _front);
            foreach (var (stage, preference) in new[] { ("initial Extended", ContentProfiles.Extended),
                ("switch to Faithful", ContentProfiles.Faithful), ("return to Extended", ContentProfiles.Extended) })
            {
                bool extended = preference == ContentProfiles.Extended;
                string label = preference.ToUpperInvariant();
                string title = extended ? "Smoke Grenades" : "Frag Grenades";
                string? marker = extended ? null : "(not in this build)";

                online.DirectJoin.EmitSignal(BaseButton.SignalName.Pressed);
                await Frames(4);
                var choice = FindButton(direct, b => b.Name == "ChoiceContent") as UiKit.MenuChoice;
                Check($"live equipment {stage} has an enabled Direct Join CONTENT control", choice is { Disabled: false });
                if (choice is not { Disabled: false }) return;
                if (choice.Value == label && _services.Settings.Content != preference) choice.EmitSignal(BaseButton.SignalName.Pressed);
                if (choice.Value != label) choice.EmitSignal(BaseButton.SignalName.Pressed);
                await Frames(4);
                Check($"live equipment {stage} matches the menu and saved preference",
                    choice.Value == label && _services.Content == (extended ? ContentExtras.All : ContentExtras.None)
                    && FrontEndSettings.Load(_services.SettingsDirectory).Content == preference, choice.Value);

                // CHOOSE LOADOUT can ask for a preview before the existing Armoury is opened again.
                var preview = creator.PreviewOf(open).Wargear.FirstOrDefault(l => l.Caption == "EQUIPMENT");
                var defaults = creator.PreviewOf(Selection.DefaultFor("tactical")).Wargear.FirstOrDefault(l => l.Caption == "EQUIPMENT");
                Check($"live equipment {stage} previews the correct item and availability",
                    preview is { Icon: not null } && UiText.SameText(preview.Value, title) && preview.Note == marker
                    && (extended || preview.Icon == defaults?.Icon), preview?.Value ?? "no equipment preview");

                await SendKey(Key.Escape);
                Check($"live equipment {stage} returns to Online Menu without joining", online.Visible && !direct.Visible);
                if (!online.Visible) return;
                online.Customizer.EmitSignal(BaseButton.SignalName.Pressed);
                await Frames(6);
                if (creator.FindChild("ArmouryPills", true, false) is { } pills) Press(pills, "SLOTS");
                await Frames(6);
                var card = FindEquipmentCard(creator);
                var currentPreviewIcon = creator.PreviewOf(open).Wargear.FirstOrDefault(l => l.Caption == "EQUIPMENT")?.Icon;
                Check($"live equipment {stage} displays the saved slot with the correct item, icon and marker",
                    creator.Open == open && card is not null && card.GetNodeOrNull<Label>("SlotValue")?.Text == UiText.Value(title)
                    && card.GetNodeOrNull<Label>("EquipmentAvailability")?.Text == marker
                    && card.GetChildren().OfType<TextureRect>().FirstOrDefault()?.Texture is { } icon && icon == currentPreviewIcon,
                    card?.Text ?? "no equipment card");
                card?.EmitSignal(BaseButton.SignalName.Pressed);
                await Frames(6);
                var first = FindButton(creator, b => b is UiKit.Row && UiText.SameText(b.Text, "Frag Grenades"));
                var rows = first?.GetParent()?.GetChildren().OfType<UiKit.Row>().Where(r => r.IsVisibleInTree()).ToArray() ?? [];
                var selected = rows.Where(r => r.IsSelected).ToArray();
                Check($"live equipment {stage} offers the correct rows and selects the effective item",
                    rows.Length == (extended ? 6 : 3) && selected.Length == 1 && UiText.SameText(selected[0].Text, title)
                    && rows.Any(r => UiText.SameText(r.Text, "Smoke Grenades")) == extended, string.Join(", ", rows.Select(r => r.Text)));
                Check($"live equipment {stage} retains the saved and working Smoke pick",
                    !session.Dirty && session.Saved.ClassAt(slot)?.Equipment == smoke && session.Working.ClassAt(slot)?.Equipment == smoke);
                if (stage == "return to Extended")
                {
                    rows.FirstOrDefault(r => UiText.SameText(r.Text, "Stealth Field") && !r.Disabled)?.EmitSignal(BaseButton.SignalName.Pressed);
                    Check("live equipment return to Extended accepts an added item in the picker",
                        session.Working.ClassAt(slot)?.Equipment == "sr_mp_eq_stealth_field" && session.Saved.ClassAt(slot)?.Equipment == smoke);
                    session.Revert();
                }
                await SendKey(Key.Escape);
                Check($"live equipment {stage} leaves the Armoury on Back", online.Visible && !creator.Visible);
                if (!online.Visible) return;
            }
        }
        finally
        {
            _services.Content = previousContent;
            _services.UpdateSettings(x => x with { Content = previousPreference });
            session.Seed(previousProfile);
        }
    }

    static bool EquipmentNoteFits(Label? note, Label value, Label caption, Rect2 bounds)
    {
        if (note is null || !note.IsVisibleInTree() || note.Text != "(not in this build)"
            || note.GetThemeFontSize("font_size") != UiType.Px(UiType.Small)) return false;
        Rect2 Ink(Label label, bool descenders)
        {
            var font = label.GetThemeFont("font");
            int size = label.GetThemeFontSize("font_size");
            float baseline = label.GlobalPosition.Y + font.GetAscent(size);
            if (label.VerticalAlignment == VerticalAlignment.Center)
                baseline += Mathf.Floor((label.Size.Y - font.GetHeight(size)) / 2f);
            float cap = CreatorView.ArmCapHeight(font, size);
            return new Rect2(label.GlobalPosition.X, baseline - cap,
                font.GetStringSize(label.Text, HorizontalAlignment.Left, -1, size).X, cap + (descenders ? font.GetDescent(size) : 0f));
        }
        var marker = Ink(note, true);
        var item = Ink(value, true);
        return marker.Size.X <= note.Size.X + 0.5f && item.Size.X <= value.Size.X + 0.5f
            && bounds.Grow(1f).Encloses(marker) && !marker.Intersects(item) && !marker.Intersects(Ink(caption, false));
    }
}
