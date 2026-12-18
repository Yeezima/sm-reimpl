using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using SmClient.Customizer;
using SmClient.Customizer.Model;
using SmContent.Customization;

namespace SmClient.FrontEnd;

// ui/concept-redesign phase 4d: the Armoury (panel 03). The concept layout is on, the class rows are the plate buttons (focus by key and pad), the weapon row and tiles open their steps,
// the step's choices are the right column's cards, CONFIRM LOADOUT saves and sets the open loadout active, BACK / Esc / B leave.
public sealed partial class UiSelfTest
{
    async Task ArmouryChecks()
    {
        if (_services.Session is not { } session || _services.Catalog is not { } catalog) return;
        var creator = _front.Creator!;
        _front.ShowCreator();
        await Frames(6);
        Check("armoury: the concept layout is on", creator.ArmouryOn);
        if (!creator.ArmouryOn) return;
        creator.OpenSelection(Selection.DefaultFor(ProfileStore.FirstRole(catalog)));
        await Frames(6);
        FindButton(creator, b => b.Text.Equals("CLASS", StringComparison.OrdinalIgnoreCase) && b.GetParent()?.Name == "ArmouryPills")?.EmitSignal(BaseButton.SignalName.Pressed);
        await Frames(3);
        var rows = Enumerable.Range(0, 4).Select(i => FindButton(creator, b => b.Name == "ArmClass" + i)).Where(b => b is not null).ToList();
        Check("armoury: the class list has plate rows (one per class)", rows.Count >= 3, rows.Count.ToString());
        Check("armoury: the open class is the pressed (gold) row", rows.Count(b => b!.ButtonPressed) == 1, rows.Count(b => b!.ButtonPressed).ToString());
        Check("armoury: the CONFIRM LOADOUT, BACK and tab strip exist", FindButton(creator, b => b.Name == "ConfirmLoadout") is not null && creator.FindChild("ArmouryPills", true, false) is { } pills && pills.GetChildCount() >= 3);
        // Keyboard: the focus walks the class rows.
        FindButton(creator, b => b.Name == "ArmClass0")?.GrabFocus(); await Frames(2);
        ulong rowsBefore = RowIds(creator);
        await SendKey(Key.Down);
        Check("armoury: Down moves the focus to the next class row", FindButton(creator, b => b.Name == "ArmClass1") is { } next && GetViewport().GuiGetFocusOwner() == next, GetViewport().GuiGetFocusOwner()?.Name ?? "none");
        await SendPad(JoyButton.DpadDown);
        // shared-menu-1217 (the pad-Down slip, lead 60 Faithful run: ArmClass0 instead of ArmClass2): the detail now says whether the class rows were rebuilt while the keys were sent (the Armoury restyles when
        // install art arrives) and which control the pointer rests on (FocusGlow gives the focus to a newly hovered row), the two suspected causes.
        Check("armoury: the pad's Down moves it on", FindButton(creator, b => b.Name == "ArmClass2") is { } after && GetViewport().GuiGetFocusOwner() == after,
            $"{GetViewport().GuiGetFocusOwner()?.Name ?? "none"}; class rows {(RowIds(creator) == rowsBefore ? "kept" : "rebuilt")} during the presses; pointer {GetViewport().GetMousePosition():0} over {GetViewport().GuiGetHoveredControl()?.Name ?? "nothing"}");
        await ArmouryRebuildFocusChecks(creator);
        // The weapon row opens the WEAPONS step, a tile its step.
        var tile = FindButton(creator, b => b.Name == "ArmTile0");
        tile?.EmitSignal(BaseButton.SignalName.Pressed);
        await Frames(4);
        Check("armoury: a tile press opens its step", creator.CurrentStep is "EQUIPMENT" or "POWERS" or "PERKS", creator.CurrentStep);
        FindButton(creator, b => b.Name == "ArmouryWeaponRow")?.EmitSignal(BaseButton.SignalName.Pressed);
        await Frames(4);
        Check("armoury: the weapon row opens the WEAPONS step", creator.CurrentStep == "WEAPONS", creator.CurrentStep);
        creator.OpenStep("weapons");
        await Frames(4);
        FindButton(creator, b => b.Name == "ArmouryPickBack")?.EmitSignal(BaseButton.SignalName.Pressed);
        await Frames(4);
        var slotCard = FindButton(creator, b => b.Name == "ArmSlot0");
        Check("armoury: the right column shows one card per loadout slot", slotCard is not null);
        slotCard?.EmitSignal(BaseButton.SignalName.Pressed);
        await Frames(4);
        Check("armoury: a slot card opens that slot's choices", FindButton(creator, b => b is UiKit.Row) is not null && FindButton(creator, b => b.Name == "ArmouryPickBack") is not null);
        Check("armoury: the step's choices are cards (rows with the card plate) in the right column", FindButton(creator, b => b is UiKit.Row) is { } card && card.GetThemeStylebox("normal") is PaintedButtons.CapStyle { Texture: not null });
        // CONFIRM LOADOUT: saves and sets the open loadout active.
        creator.OpenSelection(Selection.DefaultFor(ProfileStore.FirstRole(catalog)));
        await Frames(4);
        FindButton(creator, b => b.Name == "ConfirmLoadout")?.EmitSignal(BaseButton.SignalName.Pressed);
        await Frames(6);
        var active = LoadoutEdits.Active(session.Working, catalog, out _);
        Check("armoury: CONFIRM LOADOUT sets the open loadout active and saves it", active == Selection.DefaultFor(ProfileStore.FirstRole(catalog)) && !session.Dirty, $"{active} dirty={session.Dirty}");
        Check("armoury: CONFIRM LOADOUT returns to the CLASS tab with the LOADOUT slot cards", FindButton(creator, b => b.Name == "ArmSlot0") is not null && FindButton(creator, b => b.Name == "ArmouryPickBack") is null);
        Check("armoury: no DEPLOY outside a match, no dock buttons on the page", FindButton(creator, b => b.Name == "ArmDeploy") is null && FindButton(creator, b => b.Text.StartsWith("LEAVE", StringComparison.OrdinalIgnoreCase) || b.Text.StartsWith("SET ACTIVE", StringComparison.OrdinalIgnoreCase) || b.Text.StartsWith("REVERT", StringComparison.OrdinalIgnoreCase)) is null);
        var tabs = new[] { "CLASS", "SLOTS", "ARMOUR & PAINT" }.Select(t => FindButton(creator, b => SmClient.Customizer.UiText.SameText(b.Text, t) && b.GetParent()?.Name == "ArmouryPills")).ToList();
        // shared-menu-1217 (owner-approved criterion, decisions/2026-12-17-lead61-shared-menu.md): the three tabs take the largest permitted shared size that fits, measured here, not a fixed Caption 24
        // ("the three tabs read at the caption size, all the same" until then). See ArmouryTabFaults.
        await ArmouryTabChecks(creator, tabs);
        Check("armoury: the class rows carry the owner's emblems", FindButton(creator, b => b.Name == "ArmClass0")?.GetChildren().OfType<TextureRect>().FirstOrDefault()?.Texture is not null);
        creator.ShowArmTab(true);
        await Frames(4);
        var tools = new[] { "ArmToolRename", "ArmToolCopy", "ArmToolReset", "ArmToolClear" }.Select(n => FindButton(creator, b => b.Name == n)).ToList();
        Check("armoury: the SLOTS tab has the RENAME, COPY, RESET, CLEAR plates", tools.All(t => t is not null), string.Join(",", tools.Select(t => t?.Text)));
        Check("armoury: the four slot tools share one size", tools.Where(t => t is not null).Select(t => t!.GetThemeFontSize("font_size")).Distinct().Count() == 1);
        creator.ShowArmTab(false);
        // In a match: DEPLOY is a plate under the item card; CONFIRM LOADOUT does not deploy.
        int deployed = 0;
        creator.Deploy = _ => deployed++;
        creator.Activate = _ => "ok";
        await Frames(4);
        var deployBtn = FindButton(creator, b => b.Name == "ArmDeploy");
        Check("armoury: DEPLOY shows in a match", deployBtn is not null && SmClient.Customizer.UiText.SameText(deployBtn.Text, "DEPLOY"));
        FindButton(creator, b => b.Name == "ConfirmLoadout")?.EmitSignal(BaseButton.SignalName.Pressed);
        await Frames(3);
        Check("armoury: CONFIRM LOADOUT in a match does not deploy", deployed == 0);
        deployBtn?.EmitSignal(BaseButton.SignalName.Pressed);
        await Frames(2);
        Check("armoury: DEPLOY deploys", deployed == 1);
        creator.Deploy = null; creator.Activate = null;
        await Frames(3);
        // Back: B leaves like the BACK button (nothing unsaved after the confirm).
        await SendPad(JoyButton.B);
        await Frames(4);
        Check("armoury: B leaves the Armoury", !creator.Visible);
        _front.ShowCreator();
        await Frames(4);
    }

    /// <summary>The class rows' instance ids, combined (a rebuild of the rows changes it).</summary>
    /// <summary>
    /// release-aids-61 (the pad-Down slip): the same walk with a forced rebuild of the class rows between the key and the pad press, and the pointer resting on the first row (one motion event there, then the
    /// same event again after the rebuild, as Windows re-sends it). The focused row must survive the rebuild and the resting pointer must not take the focus; then the pad's Down moves on.
    /// </summary>
    async Task ArmouryRebuildFocusChecks(CreatorView creator)
    {
        if (FindButton(creator, b => b.Name == "ArmClass0") is not { } first) return;
        var at = WindowPoint(first);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });
        await Frames(3);
        FindButton(creator, b => b.Name == "ArmClass0")?.GrabFocus(); await Frames(2);
        await SendKey(Key.Down);
        ulong rowsBefore = RowIds(creator);
        creator.ForceArmouryRestyle();
        await Frames(2);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });   // the pointer has not moved
        await Frames(3);
        Check("armoury: a rebuild of the class rows keeps the focused row, and a resting pointer does not take it", RowIds(creator) != rowsBefore && GetViewport().GuiGetFocusOwner()?.Name == "ArmClass1" && GetViewport().GuiGetHoveredControl()?.Name == "ArmClass0",
            $"{GetViewport().GuiGetFocusOwner()?.Name ?? "none"}; rows {(RowIds(creator) == rowsBefore ? "kept (no rebuild)" : "rebuilt")}; pointer over {GetViewport().GuiGetHoveredControl()?.Name ?? "nothing"}");
        await SendPad(JoyButton.DpadDown);
        Check("armoury: after the rebuild the pad's Down moves on", GetViewport().GuiGetFocusOwner()?.Name == "ArmClass2", GetViewport().GuiGetFocusOwner()?.Name ?? "none");
        var away = new Vector2(-50, -50);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = away, GlobalPosition = away });   // the pointer leaves the window: later checks own the focus
        await Frames(2);
    }

    static ulong RowIds(Node creator) => Enumerable.Range(0, 4).Select(i => creator.FindChild("ArmClass" + i, true, false)).Aggregate(17UL, (h, n) => h * 31UL + (n?.GetInstanceId() ?? 0UL));

    /// <summary>The Armoury header strip is 236 concept px wide (CreatorView.ArmHeaderW): the page's scale is the strip's width over it.</summary>
    const float ArmStripConceptW = 236f;

    /// <summary>One tab plate as the self-test measures it: its words, settled rectangle, text margins, font size, the theme font and whether it wraps.</summary>
    internal readonly record struct TabPlate(string Text, Rect2 Rect, float MarginL, float MarginR, int Size, bool Wraps);

    /// <summary>
    /// shared-menu-1217 (owner-approved criterion): the faults of the Armoury's three header tabs, "" when none. Measured independently of the page's fitter: the expected size is Caption when every label fits its
    /// settled plate less the page's minimum inset on both sides, else the single step to Small when every label fits that way, else none (hold for owner review). Every tab must use the expected size, the
    /// same on all three, fit its words inside its own text margins (no clipping), be as wide and as tall as the others (within 1), stay inside the strip (within 1) and be tall enough for the lettering.
    /// <paramref name="width"/> and <paramref name="height"/> measure words and line height at a pixel size; <paramref name="expected"/> is the size the tabs should have (-1: neither fits).
    /// </summary>
    internal static string ArmouryTabFaults(IReadOnlyList<TabPlate> tabs, Rect2 strip, float minInset, int caption, int small, Func<string, int, float> width, Func<int, float> height, out int expected)
    {
        var f = new List<string>(); expected = -1;
        if (tabs.Count != 3) { f.Add($"{tabs.Count} tabs, not 3"); return string.Join("; ", f); }
        float wSpread = tabs.Max(t => t.Rect.Size.X) - tabs.Min(t => t.Rect.Size.X), hSpread = tabs.Max(t => t.Rect.Size.Y) - tabs.Min(t => t.Rect.Size.Y);
        if (wSpread > 1f || hSpread > 1f) f.Add($"unequal plates: widths {string.Join("/", tabs.Select(t => t.Rect.Size.X.ToString("0.0")))}, heights {string.Join("/", tabs.Select(t => t.Rect.Size.Y.ToString("0.0")))}");
        var bounds = strip.Grow(1f);
        foreach (var t in tabs) if (!bounds.Encloses(t.Rect)) f.Add($"{t.Text}: {t.Rect.Position.X:0.0}-{t.Rect.End.X:0.0} x {t.Rect.Position.Y:0.0}-{t.Rect.End.Y:0.0} outside the strip {strip.Position.X:0.0}-{strip.End.X:0.0} x {strip.Position.Y:0.0}-{strip.End.Y:0.0}");
        bool AllFit(int size) => tabs.All(t => width(t.Text, size) <= t.Rect.Size.X - 2f * minInset);
        expected = AllFit(caption) ? caption : AllFit(small) ? small : -1;
        if (expected < 0) f.Add($"hold for owner review: no permitted size fits ({string.Join(", ", tabs.Select(t => $"{t.Text} {width(t.Text, small):0.0} at {small} in {t.Rect.Size.X - 2f * minInset:0.0}"))})");
        if (tabs.Select(t => t.Size).Distinct().Count() > 1) f.Add($"sizes differ: {string.Join(",", tabs.Select(t => t.Size))}");
        foreach (var t in tabs)
        {
            if (expected >= 0 && t.Size != expected) f.Add($"{t.Text}: size {t.Size}, the largest that fits is {expected}");
            float room = t.Rect.Size.X - t.MarginL - t.MarginR, need = width(t.Text, t.Size);
            int lines = t.Wraps && room > 0f ? Math.Max(1, (int)Math.Ceiling(need / room)) : 1;
            if (!t.Wraps && need > room + 0.5f) f.Add($"{t.Text}: words {need:0.0} wider than the room {room:0.0} (clipped)");
            if (lines * height(t.Size) > t.Rect.Size.Y + 0.5f) f.Add($"{t.Text}: {lines} line(s) of {height(t.Size):0.0} taller than the plate {t.Rect.Size.Y:0.0}");
            if (Mathf.Min(t.MarginL, t.MarginR) < minInset - 0.5f) f.Add($"{t.Text}: inset {Mathf.Min(t.MarginL, t.MarginR):0.0} under the page minimum {minInset:0.0}");
        }
        return string.Join("; ", f);
    }

    async Task ArmouryTabChecks(CreatorView creator, List<Button?> tabs)
    {
        await Frames(2);   // settled plates
        var strip = creator.FindChild("ArmouryPills", true, false) as Control;
        if (strip is null || tabs.Any(t => t is null)) { Check("armoury: the three tabs share the largest size that fits, on equal plates inside the strip", false, "no tab strip or a tab missing"); return; }
        float s = strip.Size.X / ArmStripConceptW, minInset = PaintedButtons.Inset.X * s;
        var font = tabs[0]!.GetThemeFont("font");
        float W(string text, int size) => font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X;
        float H(int size) => font.GetHeight(size);
        TabPlate Plate(Button b) { var box = b.GetThemeStylebox("normal"); return new TabPlate(b.Text, b.GetGlobalRect(), box?.ContentMarginLeft ?? 0f, box?.ContentMarginRight ?? 0f, b.GetThemeFontSize("font_size"), b.AutowrapMode != TextServer.AutowrapMode.Off); }
        var plates = tabs.Select(t => Plate(t!)).ToList();
        int caption = UiType.Px(UiType.Caption), small = UiType.Px(UiType.Small);
        string faults = ArmouryTabFaults(plates, strip.GetGlobalRect(), minInset, caption, small, W, H, out int expected);
        string measured = string.Join(", ", plates.Select(p => $"{p.Text} {W(p.Text, caption):0.0}@{caption}/{W(p.Text, small):0.0}@{small} in {p.Rect.Size.X:0.0}-{2f * minInset:0.0}, size {p.Size}"));
        GD.Print($"armoury tabs: scale {s:0.000}, expected size {expected}; {measured}");
        Check("armoury: the three tabs share the largest size that fits (Caption if every label fits, else Small), on equal plates inside the strip, the words whole", faults == "", faults + " | " + measured);
        ArmouryTabNegativeControls(caption, small);
    }

    /// <summary>shared-menu-1217: the tab check's negative controls on synthetic plates (a 0.5 px-per-letter-and-size font): each fault, at its exact boundary, must be caught; the good strip must pass.</summary>
    void ArmouryTabNegativeControls(int caption, int small)
    {
        float W(string text, int size) => text.Length * size * 0.5f;
        float H(int size) => size * 1.2f;
        var strip = new Rect2(0f, 0f, 300f, 40f);
        // Three 98-wide, 36-tall plates 2 px apart in a 300 x 40 strip, the page's minimum inset 4.
        TabPlate P(string text, float x, float w = 98f, int size = 0, float m = 4f, float h = 36f) => new(text, new Rect2(x, 2f, w, h), m, m, size, false);
        // A strip where every label fits at Caption: "AAA" needs 36 of the 90 room.
        List<TabPlate> Good(int size) => [P("AAA", 0f, size: size), P("BBB", 100f, size: size), P("CCC", 200f, size: size)];
        int exp;
        void Expect(string name, List<TabPlate> plates, bool ok, int? wantExpected = null)
        {
            string f = ArmouryTabFaults(plates, strip, 4f, caption, small, W, H, out exp);
            Check($"armoury tabs negative control: {name}", (f == "") == ok && (wantExpected is null || exp == wantExpected), f == "" ? $"passed (expected size {exp})" : f);
        }
        Expect("labels that fit at Caption pass at Caption", Good(caption), true, caption);
        Expect("needless shrinking to Small is caught", Good(small), false, caption);
        // The exact Caption boundary: a label as wide as the room fits; a hair wider steps the group to Small.
        string exact = new('A', (int)(90f / (caption * 0.5f)));   // fits exactly when 90 is a multiple of caption*0.5 (24 -> 12: 7 letters need 84)
        float roomExact = W(exact, caption) + 8f;
        Expect("a label exactly as wide as the room keeps Caption", [P(exact, 0f, roomExact, caption), P(exact, 100f, roomExact, caption), P(exact, 200f, roomExact, caption)], true, caption);
        Expect("a label a hair wider than the room needs Small", [P(exact, 0f, roomExact - 0.01f, small), P(exact, 100f, roomExact - 0.01f, small), P(exact, 200f, roomExact - 0.01f, small)], true, small);
        Expect("... and Caption there is caught as clipping", [P(exact, 0f, roomExact - 0.01f, caption), P(exact, 100f, roomExact - 0.01f, caption), P(exact, 200f, roomExact - 0.01f, caption)], false, small);
        string wide = new('W', 40);
        Expect("no permitted size fits: hold for owner review", [P(wide, 0f, size: small), P(wide, 100f, size: small), P(wide, 200f, size: small)], false, -1);
        Expect("unequal widths are caught (1.01 apart)", [P("AAA", 0f, 98f, caption), P("BBB", 100f, 99.01f, caption), P("CCC", 200f, 98f, caption)], false);
        Expect("widths 1 apart pass", [P("AAA", 0f, 98f, caption), P("BBB", 100f, 99f, caption), P("CCC", 200f, 98f, caption)], true);
        Expect("unequal heights are caught", [P("AAA", 0f, size: caption), P("BBB", 100f, size: caption, h: 37.01f), P("CCC", 200f, size: caption)], false);
        Expect("a tab out of the strip is caught (1.01 past)", [P("AAA", 0f, size: caption), P("BBB", 100f, size: caption), P("CCC", 203.01f, size: caption)], false);
        Expect("a tab 1 past the strip passes", [P("AAA", 0f, size: caption), P("BBB", 100f, size: caption), P("CCC", 203f, size: caption)], true);
        Expect("mixed sizes are caught", [P("AAA", 0f, size: caption), P("BBB", 100f, size: small), P("CCC", 200f, size: caption)], false);
        Expect("a missing tab is caught", [P("AAA", 0f, size: caption), P("BBB", 100f, size: caption)], false);
        // Real clipping: the words half a pixel (the check's allowance) wider than the room inside the plate's own margins pass; 0.01 more is caught.
        string cWords = new('C', Math.Max(1, (int)(80f / (caption * 0.5f))));
        float needC = W(cWords, caption), mEdge = (98f - needC + 0.5f) / 2f;
        Expect("words within half a pixel of the room inside the margins pass", [P("AAA", 0f, size: caption), P("BBB", 100f, size: caption), P(cWords, 200f, size: caption, m: mEdge)], true);
        Expect("real clipping inside wide margins is caught", [P("AAA", 0f, size: caption), P("BBB", 100f, size: caption), P(cWords, 200f, size: caption, m: mEdge + 0.01f)], false);
        Expect("lettering taller than the plate is caught", [P("AAA", 0f, size: caption, h: caption * 1.2f - 0.51f), P("BBB", 100f, size: caption, h: caption * 1.2f - 0.51f), P("CCC", 200f, size: caption, h: caption * 1.2f - 0.51f)], false);
        Expect("an inset under the page minimum is caught", [P("AAA", 0f, size: caption, m: 3.49f), P("BBB", 100f, size: caption), P("CCC", 200f, size: caption)], false);
    }
}
