using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmClient.Customizer.Model;
using SmContent;
using SmContent.Customization;

namespace SmClient.Customizer;

/// <summary>
/// classic-ui-m2 (CHOOSE LOADOUT, the owner-approved board 06-loadout): what the in-match quick pick shows of a loadout without opening it. The page reads the Armoury's own model (the same cards, the same empty-slot glyphs,
/// the same install pictures and fallbacks) for any DEFAULTS role or custom slot; nothing here changes the open loadout, the profile or the match. Ours.
/// </summary>
public partial class CreatorView
{
    /// <summary>One line of a preview: its slot word ("SIDEARM", "PERK 1"), the item ("Bolt Pistol", "No Perk"), its picture and the ink to draw it in, and whether the slot is a genuinely empty, available one.</summary>
    public sealed record PreviewLine(string Caption, string Value, Texture2D? Icon, Color Ink, bool Empty, string? Note = null);

    internal static Label EquipmentAvailabilityLabel(string text)
    {
        var label = new Label { Name = "EquipmentAvailability", Text = text, MouseFilter = Control.MouseFilterEnum.Ignore, ClipText = true };
        label.AddThemeFontOverride("font", UiText.FontOf(UiText.Role.Small));
        label.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Small));
        label.AddThemeColorOverride("font_color", UiText.Muted);
        return label;
    }

    internal static void PlaceEquipmentNote(Label note, float x, float baseline, float right)
    {
        var font = note.GetThemeFont("font");
        int size = note.GetThemeFontSize("font_size");
        note.Position = new Vector2(x, baseline - font.GetAscent(size));
        note.Size = new Vector2(Mathf.Max(0f, right - x), font.GetHeight(size));
    }

    /// <summary>
    /// A loadout as CHOOSE LOADOUT shows it: the class (name and emblem), the slot's own name (as typed; empty for DEFAULTS or an unnamed slot), the wargear and the perk lines; <c>Empty</c> for a slot with no class;
    /// <c>Unavailable</c> the reason a saved loadout is not played in this content profile (added content E2: a saved Ork loadout in Faithful; empty when it is playable). Only a <see cref="Usable"/> one is used or deployed.
    /// </summary>
    public sealed record LoadoutPreview(Selection Selection, string Role, string ClassName, string? Emblem, string Name, IReadOnlyList<PreviewLine> Wargear, IReadOnlyList<PreviewLine> Perks, bool Empty, string Unavailable = "")
    {
        public bool Usable => !Empty && Unavailable.Length == 0;
    }

    /// <summary>A choice of the quick pick: a DEFAULTS role or a custom slot (its class name, emblem, the slot's name as typed, empty or not, unavailable in this content profile or not).</summary>
    public sealed record LoadoutChoice(Selection Selection, string ClassName, string? Emblem, string Name, bool Empty, bool Unavailable = false);

    /// <summary>added content E2 (classic-ui-m2 review B2): a loadout this content profile does not play (a saved Ork slot, or the Ork DEFAULTS, in Faithful): kept in the profile, never offered as usable.</summary>
    bool NotPlayedHere(Selection selection) => LoadoutAvailability.Unavailable(_session.Working, selection, _services.Content) || Unavailable(selection);

    /// <summary>The class emblem of a role on the side the preview shows (the Armoury's own: the owner's emblems, the Ork Boy's solid glyph).</summary>
    public string? ClassEmblem(string role)
    {
        string lower = (role + " " + LoadoutRows.ClassName(_catalog, role, _previewRace)).ToLowerInvariant();
        bool chaos = _previewRace == CustomizationCatalog.Chaos;
        if (lower.Contains("ork")) { EngravedGlyphs.Register(); return UiText.Old ? "glyph-ork" : "glyph-ork-fill"; }
        return lower.Contains("tact") ? (chaos ? "emblem-chaos-tactical" : "emblem-tactical") : lower.Contains("assault") || lower.Contains("raptor") ? (chaos ? "emblem-chaos-assault" : "emblem-assault")
            : lower.Contains("dev") || lower.Contains("hav") ? (chaos ? "emblem-chaos-havoc" : "emblem-devastator") : null;
    }

    /// <summary>The DEFAULTS loadouts the profile offers (the Ork Boy's only where the Orks are in), in the Armoury's order.</summary>
    public IReadOnlyList<LoadoutChoice> DefaultChoices() =>
        _services.Roles().Select(r => new LoadoutChoice(Selection.DefaultFor(r), OrkLoadout.IsOrk(r) ? OrkLoadout.ClassName : LoadoutRows.ClassName(_catalog, r, _previewRace), ClassEmblem(r), "", false)).ToList();

    /// <summary>CUSTOM 1 to 10 of the working profile: the class, and the slot's own name when the player gave it one.</summary>
    public IReadOnlyList<LoadoutChoice> CustomChoices()
    {
        var list = new List<LoadoutChoice>();
        for (int slot = 1; slot <= 10; slot++)
        {
            var c = _session.Working.ClassAt(slot);
            if (c is null) { list.Add(new LoadoutChoice(Selection.CustomSlot(slot), "", null, "", true)); continue; }
            string cls = OrkLoadout.IsOrk(c.Role) ? OrkLoadout.ClassName : LoadoutRows.ClassName(_catalog, c.Role, _previewRace);
            list.Add(new LoadoutChoice(Selection.CustomSlot(slot), cls, ClassEmblem(c.Role), OwnName(c), false, NotPlayedHere(Selection.CustomSlot(slot))));
        }
        return list;
    }

    /// <summary>A slot's name when it is the player's own (not the default "Custom n" nor the class name), else "".</summary>
    static string OwnName(CustomClass c)
    {
        string n = c.Name.Trim();
        return n.Length == 0 || n.Equals($"Custom {c.Slot}", StringComparison.OrdinalIgnoreCase) || n.Equals("Custom", StringComparison.OrdinalIgnoreCase) ? "" : n;
    }

    /// <summary>The SLOTS tab's chips (the self-test reads their lines).</summary>
    public IReadOnlyList<Button> SlotChips => _strip.Chips;

    /// <summary>The saved active loadout (what the next spawn uses as far as the profile knows); one this content profile does not play falls back to the first class's DEFAULTS, as the editor's open loadout does (added content E2).</summary>
    public Selection ActiveSelection
    {
        get
        {
            var active = LoadoutEdits.Active(_session.Saved, _catalog, out _);
            return LoadoutAvailability.Unavailable(_session.Saved, active, _services.Content) || Unavailable(active) ? Selection.DefaultFor(ProfileStore.FirstRole(_catalog)) : active;
        }
    }

    /// <summary>Whether the install's pictures are loaded (until then a preview shows the engraved fallbacks; the page asks again).</summary>
    public bool PreviewArtReady => _armArt is { Ready: true } || _armArt is { Error.Length: > 0 };

    /// <summary>
    /// The preview of <paramref name="selection"/>: the Armoury's slot cards of that loadout (weapons, equipment, the two perks) with their pictures, the empty-slot glyphs where a slot the player may fill is empty. A fixed
    /// "None" slot (the jump pack classes' primary, the Devastator's melee) is left out, as on the Armoury's cards. The open loadout and the page state are put back afterwards.
    /// </summary>
    public LoadoutPreview PreviewOf(Selection selection)
    {
        var keep = _open; var keepIds = new Dictionary<string, string>(_armIds);
        try
        {
            _open = selection;
            string role = Role;
            string cls = role.Length == 0 ? "" : OrkLoadout.IsOrk(role) ? OrkLoadout.ClassName : LoadoutRows.ClassName(_catalog, role, _previewRace);
            string name = selection.Kind == SelectionKind.Custom && OpenClass is { } oc ? OwnName(oc) : "";
            if (IsEmpty) return new LoadoutPreview(selection, "", "", null, "", [], [], true);
            if (NotPlayedHere(selection)) return new LoadoutPreview(selection, role, cls, ClassEmblem(role), name, [], [], false, LoadoutAvailability.Reason(_services.Content));   // added content E2: the reason, no gear
            var detail = ArmouryDetail();
            var wargear = new List<PreviewLine>(); var perks = new List<PreviewLine>();
            foreach (var slot in detail.Slots ?? [])
            {
                bool perk = slot.Slot.StartsWith("PERK", StringComparison.OrdinalIgnoreCase);
                if (!perk && (slot.Icon is null || slot.Icon == FixedNoneGlyph) && !slot.Empty && slot.Value.StartsWith("None", StringComparison.OrdinalIgnoreCase)) continue;   // a fixed None (the jump pack classes' primary): no line, as on board 06
                var tex = ArmIcon(slot.Icon, perk ? "glyph-perk" : EngravedGlyphs.For(slot.Slot));
                var ink = tex is null ? Colors.White : EmptySlotGlyphs.Is(slot.Icon) ? Colors.White : ArmInk(tex);
                string caption = slot.Slot; int cut = caption.IndexOf(" (", StringComparison.Ordinal); if (cut > 0) caption = caption[..cut];   // "SECOND PRIMARY (KEY 3)": the key is the Armoury's note
                (perk ? perks : wargear).Add(new PreviewLine(caption, slot.Value, tex, ink, slot.Empty, slot.Note));
            }
            return new LoadoutPreview(selection, role, cls, ClassEmblem(role), name, wargear, perks, false);
        }
        finally
        {
            _open = keep;
            _armIds.Clear(); foreach (var kv in keepIds) _armIds[kv.Key] = kv.Value;
        }
    }
}
