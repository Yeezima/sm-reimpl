using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using SmClient.Customizer;
using SmClient.Customizer.Model;
using SmContent.Customization;

namespace SmClient.FrontEnd;

// ui-slice1-build-1208 (owner-approved plates 2 to 4, decisions item 13): the Classic Armoury's empty-slot glyphs, compact cards and labels; the Options value column, recessed fields, dark EDIT LAYOUT, focus ring and
// scroll bar on all six tabs (saved values untouched); the pause menu's plate rows and focus; the Armoury's controller flow in a match and in the front end (UI-PAD). Skipped under --old-ui-slice1.
public sealed partial class UiSelfTest
{
    async Task Slice1Checks()
    {
        if (UiSlice1.Old) { GD.Print("ui slice 1 checks skipped (--old-ui-slice1)"); return; }
        await Slice1PauseChecks();
        await Slice1OptionsChecks();
        await Slice1ArmouryChecks();
        await Slice1PadChecks();
    }

    static IEnumerable<T> Under<T>(Node root) where T : Node
    {
        foreach (var c in root.GetChildren())
        {
            if (c is T t) yield return t;
            foreach (var d in Under<T>(c)) yield return d;
        }
    }

    // ---- plate 4: the pause menu ----

    async Task Slice1PauseChecks()
    {
        var esc = new MatchMenu(() => { }, () => { }, () => { }, () => { }) { Visible = false };
        _front.AddChild(esc);
        try
        {
            esc.Open(alive: true);
            await Frames(8);
            if (!esc.UsesConcept) { Check("slice1 pause: the concept frame is on", false); return; }
            float f = esc.PanelScale * ConceptPanelPage.FrameW / 1776f;   // window px per 1080p px of the approved frame
            var rows = new[] { "MenuLoadout", "MenuOptions", "MenuLeavematch" }.Select(n => esc.FindChild(n, true, false) as Button).ToList();
            string sizes = string.Join(" ", rows.Select(b => b is null ? "-" : $"{b.Size.X / f:0}x{b.Size.Y / f:0}@{b.GlobalPosition.Y / f:0}"));
            Check("slice1 pause: LOADOUT, OPTIONS, LEAVE MATCH are 724 x 81 plates (1080p px)", rows.All(b => b is not null && Mathf.Abs(b.Size.X / f - 724f) <= 4f && Mathf.Abs(b.Size.Y / f - 81f) <= 3f), sizes);
            Check("slice1 pause: the rows stand 110 px apart", rows.All(b => b is not null) && Mathf.Abs((rows[1]!.GlobalPosition.Y - rows[0]!.GlobalPosition.Y) / f - 110f) <= 3f && Mathf.Abs((rows[2]!.GlobalPosition.Y - rows[1]!.GlobalPosition.Y) / f - 110f) <= 3f, sizes);
            Check("slice1 pause: the rows are centred in the window", rows.All(b => b is not null && Mathf.Abs(b.GlobalPosition.X + b.Size.X / 2f - esc.Size.X / 2f) <= 3f));
            Check("slice1 pause: the rows wear the dark Options plate and the plate lettering", rows.All(b => b!.GetThemeStylebox("normal") is PaintedButtons.CapStyle { Texture: not null } && b.GetThemeFontSize("font_size") == UiType.Px(UiType.Plate)));
            var heading = Under<Label>(esc).FirstOrDefault(l => l.Text == "MATCH MENU" && l.Visible);
            Check("slice1 pause: MATCH MENU is centred under PAUSED", heading is { HorizontalAlignment: HorizontalAlignment.Center } && Mathf.Abs(heading.GlobalPosition.X + heading.Size.X / 2f - esc.Size.X / 2f) <= 4f, heading?.HorizontalAlignment.ToString() ?? "no heading");
            Check("slice1 pause: the dim is 50 %", esc.GetChild(0) is ColorRect { Color.A: var a } && Mathf.IsEqualApprox(a, MatchMenu.DimAlpha) && Mathf.IsEqualApprox(MatchMenu.DimAlpha, 0.5f));
            Check("slice1 pause: alive, the focus is RESUME", GetViewport().GuiGetFocusOwner()?.Name == "MenuResume", GetViewport().GuiGetFocusOwner()?.Name ?? "none");
            esc.Visible = false; await Frames(2);
            esc.Open(alive: false); await Frames(4);
            Check("slice1 pause: dead, the focus is LOADOUT", GetViewport().GuiGetFocusOwner()?.Name == "MenuLoadout", GetViewport().GuiGetFocusOwner()?.Name ?? "none");
            // The other panel pages keep their own layout (the shared page changes only where a page asks).
            Check("slice1 pause: only the pause menu asks for the fixed plate rows", esc.FixedPlateRows != Vector4.Zero && Under<ConceptPanelPage>(_front).Where(p => p != esc).All(p => p.FixedPlateRows == Vector4.Zero && !p.CentredHeading),
                string.Join(",", Under<ConceptPanelPage>(_front).Where(p => p != esc && p.FixedPlateRows != Vector4.Zero).Select(p => p.Name)));
        }
        finally { _front.RemoveChild(esc); esc.QueueFree(); }
    }

    // ---- plate 3: Options, all six tabs ----

    async Task Slice1OptionsChecks()
    {
        string dir = _services.SettingsDirectory;
        byte[]? Read(string name) { string p = Path.Combine(dir, name); return File.Exists(p) ? File.ReadAllBytes(p) : null; }
        _services.FlushSave(); HudOptions.FlushSave();
        var savedBefore = (Read("frontend.json"), Read("hud.json"));
        _front.ShowOptions(OptionsView.Graphics);
        await Frames(6);
        var options = _front.Options!;
        try
        {
            foreach (var tab in new[] { OptionsView.Graphics, OptionsView.Sound, OptionsView.Controls, OptionsView.Interface, OptionsView.Hud, OptionsView.Crosshair })
            {
                options.ShowTab(tab);
                await Frames(6);
                var choices = options.Grid.GetChildren().OfType<UiKit.MenuChoice>().ToList();
                var sliders = options.Grid.GetChildren().OfType<UiKit.MenuSlider>().ToList();
                Check($"slice1 options {tab}: every choice and slider shows its focus as a ring", choices.All(c => c.FocusRing) && sliders.All(x => x.FocusRing), $"{choices.Count(c => !c.FocusRing)} choices, {sliders.Count(x => !x.FocusRing)} sliders without");
                // One control x and one value edge per column (columns told apart by the row's x).
                var starts = new List<(float Col, float X)>(); var edges = new List<(float Col, float X)>();
                foreach (var c in choices) starts.Add((Mathf.Round(c.GlobalPosition.X), c.GlobalPosition.X + c.ConceptControlRect.Position.X));
                foreach (var x in sliders)
                {
                    starts.Add((Mathf.Round(x.GlobalPosition.X), x.GlobalPosition.X + x.ConceptTrackRect.Position.X));
                    if (x.GetChildren().OfType<Label>().FirstOrDefault(l => l.HorizontalAlignment == HorizontalAlignment.Right) is { } v) edges.Add((Mathf.Round(x.GlobalPosition.X), v.GlobalPosition.X + v.Size.X));
                }
                bool OneX(List<(float Col, float X)> list) => list.GroupBy(p => p.Col).All(g => g.Max(p => p.X) - g.Min(p => p.X) <= 1.5f);
                string Spread(List<(float Col, float X)> list) => string.Join(" ", list.GroupBy(p => p.Col).Select(g => $"{g.Key:0}:{g.Min(p => p.X):0}-{g.Max(p => p.X):0}"));
                Check($"slice1 options {tab}: every control of a column starts at one x", OneX(starts), Spread(starts));
                Check($"slice1 options {tab}: every slider value of a column is right-aligned at one edge", sliders.Count == 0 || (edges.Count == sliders.Count && OneX(edges)), $"{edges.Count}/{sliders.Count} {Spread(edges)}");
                var open = FindButton(options, b => b.Text.Equals(tab, StringComparison.OrdinalIgnoreCase) && b.ThemeTypeVariation == Steel.TabType);
                Check($"slice1 options {tab}: the open tab's focus is a ring, not its gold plate", open is not null && open.ButtonPressed && open.GetThemeStylebox("focus") is StyleBoxFlat);
                Check($"slice1 options {tab}: the scroll bar is the painted one", options.List is ScrollContainer sc && sc.GetVScrollBar().HasMeta("ui_slice1_bar"));
                if (tab == OptionsView.Hud)
                {
                    var edit = FindButton(options, b => b.Name == "EditLayoutButton");
                    Check("slice1 options HUD: EDIT LAYOUT rests dark, gold on press", edit is not null && edit.GetThemeStylebox("normal") is PaintedButtons.CapStyle n && edit.GetThemeStylebox("pressed") is PaintedButtons.CapStyle p && n.Texture != p.Texture);
                    var fields = new Control?[] { options.FindChild("HudShareCode", true, false) as Control, options.FindChild("HudProfileName", true, false) as Control, FindButton(options, b => b.Name == "HideHudKeyButton") };
                    Check("slice1 options HUD: the share code, profile name and Hide HUD key share the recessed field", fields.All(c => c is not null && c.HasMeta("ui_slice1_recess")), string.Join(",", fields.Select(c => c?.Name + ":" + c?.HasMeta("ui_slice1_recess"))));
                    var plates = new[] { "HudProfileSave", "HudProfileLoad", "HudProfileDelete", "HudShareCopy", "HudSharePaste" }.Select(nm => FindButton(options, b => b.Name == nm)).ToList();
                    Check("slice1 options HUD: the profile and share actions are equal plates, COPY under SAVE and PASTE under LOAD", plates.All(b => b is not null) && plates.Max(b => b!.Size.X) - plates.Min(b => b!.Size.X) <= 1f
                        && Mathf.Abs(plates[3]!.GlobalPosition.X - plates[0]!.GlobalPosition.X) <= 1f && Mathf.Abs(plates[4]!.GlobalPosition.X - plates[1]!.GlobalPosition.X) <= 1f,
                        string.Join(" ", plates.Select(b => b is null ? "-" : $"{b.GlobalPosition.X:0}/{b.Size.X:0}")));
                    var name = options.FindChild("HudProfileName", true, false) as Control;
                    Check("slice1 options HUD: the name field is as tall as the plates", name is not null && plates[0] is not null && Mathf.Abs(name.Size.Y - plates[0]!.Size.Y) <= 1f, $"{name?.Size.Y:0} vs {plates[0]?.Size.Y:0}");
                }
                if (tab == OptionsView.Crosshair)
                    Check("slice1 options CROSSHAIR: the share code is the recessed field and the live preview is there", options.FindChild("ShareCode", true, false) is Control code && code.HasMeta("ui_slice1_recess") && options.FindChild("CrosshairPreview", true, false) is Control { Visible: true });
            }
            // Keyboard focus on a row: the ring, never the gold plate of the open tab.
            options.ShowTab(OptionsView.Hud); await Frames(4);
            var scale = options.FindChild("HudScaleSlider", true, false) as Control;
            scale?.GrabFocus(); await Frames(2);
            Check("slice1 options: the keyboard focus can sit on HUD SCALE while HUD stays the open tab", scale is not null && scale.HasFocus() && FindButton(options, b => b.Text == "HUD")!.ButtonPressed);
        }
        finally
        {
            options.ShowTab(OptionsView.Graphics);
            _front.ShowMainMenu();
            await Frames(3);
        }
        _services.FlushSave(); HudOptions.FlushSave();
        var savedAfter = (Read("frontend.json"), Read("hud.json"));
        bool Same(byte[]? x, byte[]? y) => x is null ? y is null : y is not null && x.AsSpan().SequenceEqual(y);
        Check("slice1 options: walking the six tabs leaves the saved values as they were (frontend.json, hud.json)", Same(savedBefore.Item1, savedAfter.Item1) && Same(savedBefore.Item2, savedAfter.Item2));
    }

    // ---- plate 2: the Classic Armoury ----

    async Task Slice1ArmouryChecks()
    {
        if (_services.Session is not { } session || _services.Catalog is not { } catalog) return;
        var creator = _front.Creator!;
        _front.ShowCreator();
        await Frames(6);
        if (!creator.ArmouryOn) { Check("slice1 armoury: the concept layout is on", false); return; }
        const int wv = 9, plain = 10;   // two scratch slots, dropped again at the end (Revert)
        try
        {
            session.Edit(p => LoadoutEdits.Create(p, wv, "tactical", catalog).Profile);
            session.Edit(p => LoadoutEdits.SetPerk(p, wv, 1, SmSim.Loadouts.SecondWeaponPerk, catalog).Profile);
            session.Edit(p => LoadoutEdits.Create(p, plain, "tactical", catalog).Profile);
            Check("slice1 armoury: the fixture is a Tactical with Weapon Versatility (perk 2) and one with no perk 2", session.Working.ClassAt(wv)?.Perk(1) is { } pk && pk.Contains("secondary", StringComparison.OrdinalIgnoreCase) && session.Working.ClassAt(plain)?.Perk(1) is null,
                $"{session.Working.ClassAt(wv)?.Perk(1)} / {session.Working.ClassAt(plain)?.Perk(1)}");
            creator.OpenSelection(Selection.CustomSlot(wv));
            creator.ShowArmTab(false);
            await Frames(8);
            var cards = Enumerable.Range(0, 12).Select(i => FindButton(creator, b => b.Name == "ArmSlot" + i)).Where(b => b is not null).Select(b => b!).ToList();
            Texture2D? Pic(Button b) => b.GetChildren().OfType<TextureRect>().FirstOrDefault()?.Texture;
            Button? Card(string slot) => cards.FirstOrDefault(b => b.Text.StartsWith(slot + ":", StringComparison.Ordinal));
            var second = Card("SECOND PRIMARY (KEY 3)");
            Check("slice1 armoury: seven cards with the label SECOND PRIMARY (KEY 3)", cards.Count == 7 && second is not null, string.Join(" | ", cards.Select(b => b.Text)));
            Check("slice1 armoury: the empty second primary wears the pack's empty-second-ranged glyph, NONE dimmed", second is not null && Pic(second) == ConceptArt.Get(EmptySlotGlyphs.SecondRanged)
                && second.GetChildren().OfType<Label>().Any(l => l.Text == "NONE" && l.GetThemeColor("font_color").V < 0.7f));
            var glyphs = EmptySlotGlyphs.All.Select(ConceptArt.Get).ToHashSet();
            Check("slice1 armoury: no other card of that loadout shows an empty glyph (primary, sidearm, melee, equipment, both perks chosen or default)", cards.Where(b => b != second).All(b => !glyphs.Contains(Pic(b))), string.Join(",", cards.Where(b => b != second && glyphs.Contains(Pic(b))).Select(b => b.Text)));
            // Text inside the inner bevel: the caption and the value of every shrunk card stay off its rims.
            bool Inside(Button b) => b.GetChildren().OfType<Label>().All(l => l.Position.Y >= b.Size.Y * 0.1f && l.Position.Y + l.Size.Y <= b.Size.Y * 0.9f)
                && b.GetChildren().OfType<Label>().ToList() is [var c1, var v1] && c1.Position.Y + c1.Size.Y <= v1.Position.Y + 1f;   // and the caption never runs into the value
            Check("slice1 armoury: the seven cards keep the label and item name inside the inner bevel, one above the other", cards.Count > 0 && cards.All(Inside), string.Join(" ", cards.Select(b => string.Join("/", b.GetChildren().OfType<Label>().Select(l => $"{l.Position.Y:0}+{l.Size.Y:0}")) + $"<{b.Size.Y:0}")));
            // A perk slot with nothing chosen: the open four-point badge (card and rail tile).
            creator.OpenSelection(Selection.CustomSlot(plain));
            creator.ShowArmTab(false);   // the rail tiles live on the CLASS tab
            await Frames(8);
            cards = Enumerable.Range(0, 12).Select(i => FindButton(creator, b => b.Name == "ArmSlot" + i)).Where(b => b is not null).Select(b => b!).ToList();
            var perk2 = Card("PERK 2"); var tile2 = FindButton(creator, b => b.Name == "ArmTile2");
            Check("slice1 armoury: an unassigned perk 2 shows the empty-perk badge, not the No Perk icon", perk2 is not null && Pic(perk2) == ConceptArt.Get(EmptySlotGlyphs.Perk) && Pic(perk2) != ConceptArt.Get("no-perk"));
            Check("slice1 armoury: ... on the rail tile too", tile2 is not null && tile2.GetChildren().OfType<TextureRect>().Any(t => t.Texture == ConceptArt.Get(EmptySlotGlyphs.Perk)),
                tile2 is null ? "no tile" : $"{tile2.Text} vis {tile2.IsVisibleInTree()} pics {string.Join(",", tile2.GetChildren().OfType<TextureRect>().Select(t => t.Texture is null ? "null" : $"{t.Texture.GetWidth()}x{t.Texture.GetHeight()}"))} want {ConceptArt.Get(EmptySlotGlyphs.Perk)?.GetWidth()}");
            Check("slice1 armoury: perk 1 (the class default) keeps its own picture", Card("PERK 1") is { } p1 && !glyphs.Contains(Pic(p1)));
            Check("slice1 armoury: a Tactical without Weapon Versatility has no second primary card", Card("SECOND PRIMARY (KEY 3)") is null && cards.Count == 6, cards.Count.ToString());
        }
        finally
        {
            session.Revert();
            creator.OpenSelection(Selection.DefaultFor(ProfileStore.FirstRole(catalog)));
            await Frames(4);
        }
    }

    // ---- decisions item 13: the Armoury's controller flow (UI-PAD) ----

    async Task Slice1PadChecks()
    {
        if (_services.Session is not { } session || _services.Catalog is not { } catalog) return;
        var creator = _front.Creator!;
        _front.ShowCreator();
        await Frames(6);
        var defaults = Selection.DefaultFor(ProfileStore.FirstRole(catalog));
        int empty = Enumerable.Range(1, CustomizationProfile.MaxCustomClasses).FirstOrDefault(i => session.Working.ClassAt(i) is null);
        var activated = new List<Selection>(); var deployed = new List<Selection>();
        try
        {
            // Front end: Start saves, X copies (a prompt), never SET ACTIVE or DEPLOY.
            creator.OpenSelection(defaults); await Frames(3);
            Check("slice1 pad: the front end is not a match", !creator.InMatch);
            session.Edit(p => LoadoutEdits.Create(p, empty, "tactical", catalog).Profile);
            await SendPad(JoyButton.Start); await Frames(3);
            Check("slice1 pad: in the front end Start saves", !session.Dirty);
            session.Edit(p => LoadoutEdits.Clear(p, empty).Profile); session.Save();
            await SendPad(JoyButton.X); await Frames(4);
            var prompt = Under<Label>(creator.GetTree().Root).FirstOrDefault(l => l.Text.Contains("Copy to a slot", StringComparison.OrdinalIgnoreCase) && l.IsVisibleInTree());
            Check("slice1 pad: in the front end X opens Copy", prompt is not null);
            if (prompt is not null)
            {
                await SendKey(Key.Escape); await Frames(3);
                if (IsInstanceValid(prompt) && prompt.IsVisibleInTree() && FindButton(creator.GetTree().Root, b => b.Text.Equals("CANCEL", StringComparison.OrdinalIgnoreCase) && b.IsVisibleInTree()) is { } cancel) { cancel.EmitSignal(BaseButton.SignalName.Pressed); await Frames(3); }
                Check("slice1 pad: the Copy prompt closes again", !IsInstanceValid(prompt) || !prompt.IsVisibleInTree());
            }
            // Plate 5: the pad hint strip, shown while the pad is the device in use (the pad presses above made it so).
            string Hints() => string.Join(",", creator.PadHintStrip?.GetChildren().OfType<HBoxContainer>().Select(i => i.GetNodeOrNull<Label>("Text")?.Text + (i.Modulate.A < 0.9f ? "(dim)" : "")) ?? []);
            creator.OpenSelection(defaults); await Frames(2);
            await SendPad(JoyButton.LeftStick); await Frames(4);   // the Esc above made the keyboard the device in use; a press with no job hands it back to the pad
            Check("slice1 pad hints: in the front end the strip reads X COPY, START SAVE, Y RENAME, B BACK (RENAME dimmed on DEFAULTS, SAVE with nothing to save)", creator.PadHintStrip is { Visible: true } && Hints() == "COPY,SAVE(dim),RENAME(dim),BACK", Hints());
            Check("slice1 pad hints: the glyphs are the install's prompts", creator.PadHintStrip?.GetChildren().OfType<HBoxContainer>().All(i => i.GetNodeOrNull<TextureRect>("Glyph")?.Texture is AtlasTexture) == true);
            Check("slice1 pad hints: while the pad is in use BACK drops (Esc)", !creator.BackShown.Contains("(Esc)", StringComparison.OrdinalIgnoreCase) && creator.BackShown.Length > 0, creator.BackShown);
            if (creator.PadHintStrip is { } strip) Check("slice1 pad hints: the strip sits under BACK, right-aligned, inside the window", strip.GetGlobalRect().End.Y <= creator.GetViewportRect().Size.Y + 1f && strip.GetGlobalRect().Position.Y > creator.GetViewportRect().Size.Y * 0.8f, strip.GetGlobalRect().ToString());
            await SendKey(Key.Shift); await Frames(4);
            Check("slice1 pad hints: a key press hides the strip and BACK reads (Esc) again", creator.PadHintStrip is not { Visible: true } && creator.BackShown.Contains("(Esc)", StringComparison.OrdinalIgnoreCase), creator.BackShown);
            // In a match.
            creator.Activate = s => { activated.Add(s); return "ACTIVE"; };
            creator.Deploy = s => deployed.Add(s);
            creator.OpenInMatch();
            await Frames(10);
            var active = LoadoutEdits.Active(session.Working, catalog, out _);
            Check("slice1 pad: in a match LOADOUT opens the SLOTS tab on the active loadout", creator.Open == active && FindButton(creator, b => b.Name == "ArmToolRename") is { Visible: true }, $"{creator.Open} vs {active}");
            Check("slice1 pad: ... with the focus on the active slot's chip", GetViewport().GuiGetFocusOwner() is Button chip && Ancestors(chip).Any(n => n is SlotStrip), GetViewport().GuiGetFocusOwner()?.Name ?? "none");
            creator.OpenSelection(defaults); await Frames(3);
            await SendPad(JoyButton.X); await Frames(3);
            Check("slice1 pad hints: in a match the strip reads X SET ACTIVE, START DEPLOY, Y RENAME, B BACK", creator.PadHintStrip is { Visible: true } && Hints() == "SET ACTIVE,DEPLOY,RENAME(dim),BACK", Hints());
            Check("slice1 pad: in a match X is SET ACTIVE (on DEFAULTS it only sets active)", activated.Count == 1 && activated[0] == defaults && deployed.Count == 0 && !session.Dirty, $"{activated.Count} {deployed.Count} dirty {session.Dirty}");
            await SendPad(JoyButton.Start); await Frames(3);
            Check("slice1 pad: in a match Start is DEPLOY (the plate's path)", deployed.Count == 1 && deployed[0] == defaults);
            creator.OpenSelection(Selection.CustomSlot(empty)); await Frames(3);
            await SendPad(JoyButton.Start); await Frames(2);
            await SendPad(JoyButton.X); await Frames(2);
            Check("slice1 pad: on an empty slot Start and X do nothing but the message", deployed.Count == 1 && activated.Count == 1);
            creator.OpenSelection(defaults); await Frames(3);
            await SendPad(JoyButton.RightShoulder); await Frames(2);
            Check("slice1 pad: the shoulders keep their job in a match (no SET ACTIVE or DEPLOY)", deployed.Count == 1 && activated.Count == 1);
        }
        finally
        {
            creator.Activate = null; creator.Deploy = null;
            creator.Say("", 0);   // the empty-slot hint must not linger into the later text audit
            if (session.Dirty) session.Revert();
            creator.OpenSelection(defaults);
            _front.ShowMainMenu();
            await Frames(3);
        }
    }

    static IEnumerable<Node> Ancestors(Node n) { for (var p = n.GetParent(); p is not null; p = p.GetParent()) yield return p; }
}
