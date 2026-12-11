using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmClient.Customizer;
using SmClient.Customizer.Model;

namespace SmClient.FrontEnd;

/// <summary>A row of its own kind on an Options page (the HUD tab's key, layout, colour, profile and share rows): styled on the page's grid like the choice and slider rows.</summary>
public interface IConceptRow
{
    /// <summary>The label's width at scale <paramref name="s"/> (0: the row has no label and starts at the column's left edge).</summary>
    float ConceptLabelWidth(float s);
    /// <summary>The width the row's controls need at scale <paramref name="s"/>.</summary>
    float ConceptControlWidth(float s);
    /// <summary>Lays the row out: the label column <paramref name="labelW"/>, the column <paramref name="colW"/> wide, <paramref name="pitch"/> concept pixels tall.</summary>
    void UseConcept(float s, float labelW, float colW, float pitch);
}

/// <summary>
/// The HUD tab (owner 2026-12-01, mockup r2 05a / 05b, approved; ours): one scrolling page of two screens. The general screen: HUD SCALE (75-125 %), HUD OPACITY (40-100 %), SHOW HUD (session-only)
/// and the HIDE HUD KEY (opens KEYBINDS), EDIT LAYOUT (<see cref="HudEditView"/>), DAMAGE VIGNETTE (0-100 %), KILL FEED LINES (3-8) and TIME (3-10 s), TEAM COLOURS with the pair's preview (CUSTOM
/// opens the colour picker), PROFILE (pick, name, SAVE / LOAD / DELETE; LOAD applies) and the SHARE CODE (COPY / PASTE). The elements screen: each of the seven elements' switch and own SCALE (50-150 %).
/// Every row changes the live game at once and is saved (<see cref="HudOptions"/>); REVERT goes back with the other tabs.
/// </summary>
public sealed partial class OptionsView
{
    HudStore _hudSnapshot = HudStore.Default;
    UiKit.MenuChoice? _showHudRow;
    LineEdit? _shareField, _profileName;
    HudColourRow? _colourRow;

    static string Pct(double v) => $"{Math.Round(v * 100.0):0}%";

    HudSettings H => HudOptions.Current;
    static void SetHud(Func<HudSettings, HudSettings> change) => HudOptions.Set(change);

    void RevertHud()
    {
        var back = _hudSnapshot.Current;   // review L5: REVERT restores the settings in use only; profiles saved or deleted meanwhile stay
        HudOptions.Update(s => s with { Current = back });
    }

    void BuildHud()
    {
        HudOptions.Ensure(_services.GameDir);
        var h = H;
        // General screen, two columns: left | right.
        Add(new UiKit.MenuSlider("HUD scale", HudSettings.MinScale, HudSettings.MaxScale, HudSettings.ScaleStep, h.Scale, Pct, v => SetHud(x => x with { Scale = (float)v }), "HudScaleSlider",
            "The size of the whole gameplay HUD (the score box, weapon box, kill feed, markers, name tags, prompts and the death screen). The crosshair keeps its size; menus and the scoreboard keep theirs."));
        Add(new UiKit.MenuSlider("HUD opacity", HudSettings.MinOpacity, HudSettings.MaxOpacity, HudSettings.OpacityStep, h.Opacity, Pct, v => SetHud(x => x with { Opacity = (float)v }), "HudOpacitySlider",
            "How solid the HUD is drawn. The crosshair keeps its own."));
        _showHudRow = new UiKit.MenuChoice("Show HUD", OffOn, HudSession.Shown ? 1 : 0, i => HudSession.Set(i == 1),
            "Hides everything 2D in a match: the HUD, the crosshair, the damage vignette, the blind flash and the scope overlay. The Esc menu and the scoreboard still work. Not saved: every launch starts shown.");
        Add(_showHudRow);
        Add(new HudRow(this, "Hide HUD key", "HideHudKeyRow", new HudRow.Part(KeyPlate(), 60f)));
        Add(new HudRow(this, "HUD layout", "HudLayoutRow", new HudRow.Part(EditLayoutButton(), 104f, Fill: true)));
        Add(new UiKit.MenuSlider("Damage vignette", 0, 1, HudSettings.VignetteStep, h.Vignette, Pct, v => SetHud(x => x with { Vignette = (float)v }), "DamageVignetteSlider",
            "How strong the screen-edge flash is when you take damage. 100% is the game's own; 0% turns it off."));
        Add(new UiKit.MenuSlider("Kill feed lines", HudSettings.MinFeedLines, HudSettings.MaxFeedLines, 1, h.FeedLines, v => $"{v:0}", v => SetHud(x => x with { FeedLines = (int)Math.Round(v) }), "KillFeedLinesSlider",
            "How many kills the feed shows at once. The original shows 3."));
        Add(new UiKit.MenuSlider("Kill feed time", HudSettings.MinFeedSeconds, HudSettings.MaxFeedSeconds, HudSettings.FeedSecondsStep, h.FeedSeconds, v => $"{v:0} S", v => SetHud(x => x with { FeedSeconds = (float)v }), "KillFeedTimeSlider",
            "How long a kill stays in the feed. The original keeps it about 4 seconds."));
        var sets = Enum.GetValues<TeamColourSet>();
        Add(new UiKit.MenuChoice("Team colours", sets.Select(TeamColours.Label).ToArray(), Array.IndexOf(sets, h.Colours), i => { SetHud(x => x with { Colours = sets[i] }); _colourRow?.Refresh(); },
            "The ally and enemy colours of the name tags and point markers. COLOUR-BLIND SAFE, PROTANOPIA and TRITANOPIA stay apart for those kinds of colour vision; HIGH CONTRAST for all of them; CUSTOM: click a swatch.") { Name = "TeamColoursRow" });
        Add(_colourRow = new HudColourRow(this));
        // PROFILE: the saved profiles, the name to save under, SAVE / LOAD / DELETE.
        var names = HudOptions.Store.Profiles.Select(p => p.Name).ToList();
        int selected = Math.Max(0, names.IndexOf(HudOptions.Store.Selected));
        var profile = new UiKit.MenuChoice("Profile", names.Count == 0 ? ["NONE SAVED"] : names.ToArray(), selected, i => { if (i < names.Count && _profileName is not null) _profileName.Text = names[i]; },
            "Your saved HUD profiles: the HUD layout and settings (not the crosshair). Pick one, then LOAD.") { Name = "HudProfileRow" };
        profile.SetDisabled(names.Count == 0);
        Add(profile);
        _profileName = Field("HudProfileName", names.Count > 0 ? names[selected] : HudOptions.Store.Selected, HudStore.MaxNameLength, "A name for SAVE (letters, digits and spaces)");
        // ui-slice1-build-1208 (plate 3): the profile and share actions are equal plates on one grid (COPY under SAVE, PASTE under LOAD), the name field as tall as the plates.
        bool grid = !UiSlice1.Old;
        Add(new HudRow(this, null, "HudProfileActions", new HudRow.Part(_profileName, grid ? ActionFieldW : 80f), new HudRow.Part(Plate("Save", () => SaveProfile(), "HudProfileSave"), grid ? ActionPlateW : 46f),
            new HudRow.Part(Plate("Load", () => LoadProfile(profile), "HudProfileLoad"), grid ? ActionPlateW : 46f), new HudRow.Part(Plate("Delete", () => DeleteProfile(profile), "HudProfileDelete"), grid ? ActionPlateW : 52f)));
        // SHARE CODE: the whole HUD profile as text.
        _shareField = Field("HudShareCode", HudShareCode.Encode(h), 400, "The whole HUD profile as a code: COPY it to share, PASTE (or type it and press Enter) to use one");
        _shareField.TextSubmitted += t => ApplyShareCode(t);
        Add(new HudRow(this, "Share code", "HudShareRow", new HudRow.Part(_shareField, 126f, Fill: grid)));
        if (grid)
            Add(new HudRow(this, null, "HudShareActions", new HudRow.Part(new Control { Name = "HudShareIndent", MouseFilter = MouseFilterEnum.Ignore }, ActionFieldW),
                new HudRow.Part(Plate("Copy", CopyShareCode, "HudShareCopy"), ActionPlateW), new HudRow.Part(Plate("Paste", PasteShareCode, "HudSharePaste"), ActionPlateW)));
        else
            Add(new HudRow(this, null, "HudShareActions", new HudRow.Part(Plate("Copy", CopyShareCode, "HudShareCopy"), 46f), new HudRow.Part(Plate("Paste", PasteShareCode, "HudSharePaste"), 46f)));
        // Elements screen: switch | own scale.
        string[] labels = ["Kill feed", "Score box", "Weapon box", "Hit markers", "Damage direction", "Name tags", "Point markers"];
        foreach (var e in Enum.GetValues<HudElement>())
        {
            var el = e;
            Add(new UiKit.MenuChoice(labels[(int)e], OffOn, h.IsShown(e) ? 1 : 0, i => SetHud(x => x.WithShown(el, i == 1))) { Name = "HudShow" + e });
            Add(new UiKit.MenuSlider("Scale", HudSettings.MinPartScale, HudSettings.MaxPartScale, HudSettings.PartScaleStep, h.Part(HudSettings.PartOf(e)).Scale, Pct,
                v => SetHud(x => x.WithElementScale(el, (float)v)), "HudScale" + e, $"The {labels[(int)e].ToLowerInvariant()}'s own size, times the HUD scale."));
        }
    }

    // ---- the rows' parts ----

    /// <summary>The action grid of the profile and share rows (concept px, ui-slice1-build-1208): the name field, then equal plates; the share row's plates stand under the first two.</summary>
    const float ActionFieldW = 77f, ActionPlateW = 49f;
    /// <summary>One height for the HUD tab's plates and fields (concept px, plate 3: the field as tall as the plates).</summary>
    const float ActionH = 24f;

    /// <summary>A plate button in the Options lettering (KEYBINDS' plate); <paramref name="gold"/>: the gold plate at rest (EDIT LAYOUT).</summary>
    Button Plate(string text, Action press, string name, bool gold = false)
    {
        var b = UiKit.SteelButton(text, press, null, name, minHeight: 40);
        b.SetMeta("hud_gold", gold);
        b.CustomMinimumSize = new Vector2(100f, 40f);
        return b;
    }

    Button KeyPlate()
    {
        string key = ControlsInput.Bindings.Inputs(BindDevice.Keyboard, GameAction.HideHud).Select(BindingSet.Display).FirstOrDefault() ?? "NONE";
        var b = Plate(key.ToUpperInvariant(), () => _onKeybinds(), "HideHudKeyButton");
        b.SetMeta("hud_key", true);   // ui-slice1-build-1208: drawn as a recessed field (HudRow)
        b.TooltipText = "The key that hides and shows the HUD in a match (Interface in KEYBINDS). In observer mode F10 stays the way back to the menu.";
        return b;
    }

    Button EditLayoutButton()
    {
        var b = Plate("Edit layout", OpenEditLayout, "EditLayoutButton", gold: UiSlice1.Old);   // ui-slice1-build-1208 (owner): dark at rest, gold only on focus or press
        b.TooltipText = InMatch ? "Move and size the HUD over the live match." : "Move and size the HUD over a sample frame with every element.";
        return b;
    }

    static LineEdit Field(string name, string text, int max, string tip) => new() { Name = name, Text = text, MaxLength = max, TooltipText = tip, CaretBlink = true, SelectAllOnFocus = true, ContextMenuEnabled = true };

    // ---- profile and share actions ----

    void SaveProfile()
    {
        string name = HudStore.CleanName(_profileName?.Text);
        if (name.Length == 0) { ShowToast("TYPE A PROFILE NAME FIRST"); return; }
        var next = HudOptions.Store.SaveProfile(name);
        if (next is null) { ShowToast($"AT MOST {HudStore.MaxProfiles} PROFILES"); return; }
        HudOptions.Update(_ => next);
        RebuildHudKeepingScroll();
        ShowToast("PROFILE SAVED: " + name);
    }

    void LoadProfile(UiKit.MenuChoice pill)
    {
        var names = HudOptions.Store.Profiles.Select(p => p.Name).ToList();
        if (names.Count == 0) { ShowToast("NO PROFILE SAVED YET"); return; }
        string name = names[Math.Clamp(pill.Index, 0, names.Count - 1)];
        if (HudOptions.Store.LoadProfile(name) is not { } next) return;
        HudOptions.Update(_ => next);
        RebuildHudKeepingScroll();
        ShowToast("PROFILE LOADED: " + name);
    }

    void DeleteProfile(UiKit.MenuChoice pill)
    {
        var names = HudOptions.Store.Profiles.Select(p => p.Name).ToList();
        if (names.Count == 0) return;
        string name = names[Math.Clamp(pill.Index, 0, names.Count - 1)];
        if (HudOptions.Store.DeleteProfile(name) is not { } next) return;
        HudOptions.Update(_ => next);
        RebuildHudKeepingScroll();
        ShowToast("PROFILE DELETED: " + name);
    }

    void CopyShareCode()
    {
        string code = HudShareCode.Encode(H);
        DisplayServer.ClipboardSet(code);
        if (_shareField is not null) _shareField.Text = code;
        ShowToast("SHARE CODE COPIED");
    }

    void PasteShareCode() => ApplyShareCode(DisplayServer.ClipboardGet());

    void ApplyShareCode(string text)
    {
        if (HudShareCode.Decode(text, out var error) is not { } s) { ShowToast(UiText.AsWritten(error).TrimEnd('.')); return; }
        HudOptions.Set(_ => s);
        RebuildHudKeepingScroll();
        ShowToast("HUD CODE APPLIED");
    }

    void RebuildHudKeepingScroll()
    {
        int scroll = _list.ScrollVertical;
        ShowTab(Hud);
        Callable.From(() => { if (IsInstanceValid(_list)) _list.ScrollVertical = scroll; }).CallDeferred();
    }

    /// <summary>Follows Show HUD while the page is open (the Hide HUD key flips it too).</summary>
    void OnHudSessionChanged(bool shown)
    {
        if (_showHudRow is not null && IsInstanceValid(_showHudRow)) _showHudRow.SetIndex(shown ? 1 : 0);
    }

    /// <summary>The share code follows every change (a slider, edit mode).</summary>
    void OnHudOptionsChanged()
    {
        if (_shareField is not null && IsInstanceValid(_shareField) && !_shareField.HasFocus()) _shareField.Text = HudShareCode.Encode(H);
        _colourRow?.Refresh();
    }

    // ---- the colour picker (the crosshair build's shared ColourPicker, over the rows column) ----

    /// <summary>Opens the shared colour picker over the rows on <paramref name="colour"/>: every change applies at once (the HUD follows), CANCEL puts the colour back, OK keeps it among the last 8.
    /// The picker is the crosshair page's one instance (<see cref="Picker"/>, OptionsView.Crosshair.cs; crosshair + HUD integration).</summary>
    void OpenColourPicker(string title, uint colour, Action<uint> use)
    {
        var picker = Picker;
        var r = new Rect2(_list.Position, _list.Size);
        picker.Position = r.Position; picker.Size = r.Size;
        MoveChild(picker, GetChildCount() - 1);
        picker.Open(title, colour, use, use, null, alpha: false);
    }

    // ---- edit mode ----

    HudEditView? _editView;

    /// <summary>Screenshot aid (<c>--menu-screen hud-elements</c>): the page scrolled to its end (the elements screen).</summary>
    public void ScrollToEnd() => Callable.From(() => { if (IsInstanceValid(_list)) _list.ScrollVertical = (int)_list.GetVScrollBar().MaxValue; }).CallDeferred();

    /// <summary>Screenshot aid (<c>--menu-screen hud-edit[-drag|-points]</c>): edit mode over the sample frame, with <paramref name="drag"/> a weapon box drag held at a snap, with <paramref name="points"/> the CAPTURE POINTS panel open.</summary>
    public void OpenEditLayoutForTest(bool drag, bool points = false, bool pointsEnd = false)
    {
        OpenEditLayout();
        if (drag && _editView is { } v) GetTree().CreateTimer(1.0).Timeout += () => { if (IsInstanceValid(v)) v.DemoDrag(); };
        if (points && _editView is { } pv) pv.DemoPoints(pointsEnd);
    }

    void OpenEditLayout()
    {
        if (_editView is not null && IsInstanceValid(_editView)) return;
        _editView = HudEditView.Open(this, InMatch, _services.GameDir, () =>
        {
            if (!IsInstanceValid(this)) return;   // review M1: the page went with the match
            _editView = null;
            Visible = true;
            RebuildHudKeepingScroll();
            (FindChild("EditLayoutButton", true, false) as Button)?.FocusLater();
        }, _services.Content);
        Visible = false;
    }

    public override void _Ready()
    {
        base._Ready();
        HudSession.Changed += OnHudSessionChanged;
        HudOptions.Changed += OnHudOptionsChanged;
        TreeExiting += () => { HudSession.Changed -= OnHudSessionChanged; HudOptions.Changed -= OnHudOptionsChanged; };
    }

    /// <summary>A tab's plate rectangle (v2 pixels): the four painted places with four tabs, else the strip shared out evenly (six tabs: GRAPHICS .. CROSSHAIR).</summary>
    static Rect2 TabRectV2(int i)
    {
        var t = UiTextureBuilder.V2Tabs;
        if (Tabs.Length == t.Length) return t[i];
        float left = t[0].Position.X, right = t[^1].End.X, gap = 3f;
        float w = (right - left - gap * (Tabs.Length - 1)) / Tabs.Length;
        return new Rect2(left + i * (w + gap), t[0].Position.Y, w, t[0].Size.Y);
    }

    // ---- the HUD tab's own rows ----

    /// <summary>A row of the HUD tab: an optional label, then plate buttons, fields or a preview laid along the column (sizes in concept pixels).</summary>
    sealed partial class HudRow : Control, IConceptRow
    {
        /// <summary>A part and its width (concept px); <paramref name="Fill"/>: on a labelled row it spans the column's control width up to the value edge (ui-slice1-build-1208: EDIT LAYOUT and the share code).</summary>
        public readonly record struct Part(Control Control, float Width, bool Fill = false);
        /// <summary>The column's control width from the control start to the value edge (px; set by the page before <see cref="UseConcept"/>; 0: the parts' own widths, as before ui-slice1-build-1208).</summary>
        public float ValueColumn { get; set; }
        readonly OptionsView _page;
        readonly Label? _label;
        readonly Part[] _parts;

        public HudRow(OptionsView page, string? label, string name, params Part[] parts)
        {
            _page = page; _parts = parts; Name = name;
            MouseFilter = MouseFilterEnum.Pass;
            CustomMinimumSize = new Vector2(0f, 46f);
            if (label is not null)
            {
                _label = UiKit.MenuText(UiText.Row(label));
                _label.ThemeTypeVariation = Steel.LabelType;
                _label.VerticalAlignment = VerticalAlignment.Center;
                AddChild(_label);
            }
            float x = label is null ? 0f : LabelWidth;
            foreach (var p in parts) { AddChild(p.Control); p.Control.Position = new Vector2(x, 3f); p.Control.Size = new Vector2(p.Width * 2.4f, 40f); x += p.Width * 2.4f + 10f; }
        }

        public float ConceptLabelWidth(float s) => _label is null ? 0f : UiKit.ConceptFont().GetStringSize(_label.Text, HorizontalAlignment.Left, -1, UiType.Px(UiType.Label)).X;

        public float ConceptControlWidth(float s) => _parts.Sum(p => p.Width * s) + 6f * s * Math.Max(0, _parts.Length - 1) + 8f * s;

        public void UseConcept(float s, float labelW, float colW, float pitch)
        {
            float h = pitch * s, lw = _label is null ? 0f : labelW;
            if (_label is not null)
            {
                _label.AddThemeFontOverride("font", UiKit.ConceptFont()); _label.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Label));
                _label.AddThemeColorOverride("font_color", new Color(0.93f, 0.92f, 0.89f));
                _label.Position = Vector2.Zero; _label.Size = new Vector2(labelW, h);
            }
            float x = lw + (_label is null ? 0f : 8f * s);
            bool slice1 = !UiSlice1.Old;
            float PartW(Part p) => slice1 && p.Fill && ValueColumn > 0f && _label is not null ? ValueColumn : p.Width * s;
            float total = _parts.Sum(PartW) + 6f * s * Math.Max(0, _parts.Length - 1), room = colW - x;
            float k = total > room && total > 0f ? room / total : 1f;   // a narrow column squeezes the parts evenly
            foreach (var p in _parts)
            {
                float w = PartW(p) * k;
                switch (p.Control)
                {
                    case Button b when slice1 && b.HasMeta("hud_key"):
                    {
                        // ui-slice1-build-1208 (plate 3): the Hide HUD key reads as a recessed field (it opens KEYBINDS, where the key is captured), the same well as the share code and the profile name.
                        float fh = ActionH * s;
                        b.CustomMinimumSize = Vector2.Zero; b.Position = new Vector2(x, (h - fh) / 2f); b.Size = new Vector2(w, fh);
                        RecessKey(b, s);
                        break;
                    }
                    case Button b:
                    {
                        float bh = slice1 ? ActionH * s : 26.5f * s;
                        b.CustomMinimumSize = Vector2.Zero; b.Position = new Vector2(x, (h - bh) / 2f); b.Size = new Vector2(w, bh);
                        bool gold = (bool)b.GetMeta("hud_gold", false);
                        b.AddThemeFontOverride("font", UiKit.ConceptFont());
                        b.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Plate));
                        if (ConceptArt.Get("opt-plate-blank") is not null && ConceptArt.Get("opt-plate-gold-blank") is not null)
                        {
                            PaintedButtons.Apply(b, "opt-plate-blank", "opt-plate-gold-blank", new PaintedButtons.Pad(3, 4, 3, 4), new PaintedButtons.Pad(3, 4, 3, 5), s, true, paintedText: false, goldRest: gold, noGlow: false);
                            var light = new Color(0.84f, 0.83f, 0.80f); var dark = new Color(0.10f, 0.06f, 0.02f);
                            foreach (var c in new[] { "font_color", "font_hover_color", "font_focus_color" }) b.AddThemeColorOverride(c, gold ? dark : light);
                            foreach (var c in new[] { "font_pressed_color", "font_hover_pressed_color" }) b.AddThemeColorOverride(c, dark);
                        }
                        break;
                    }
                    case LineEdit f:
                    {
                        float fh = slice1 ? ActionH * s : 22f * s;
                        f.CustomMinimumSize = Vector2.Zero; f.Position = new Vector2(x, (h - fh) / 2f + (slice1 ? 0f : 1f * s)); f.Size = new Vector2(w, fh);
                        if (slice1) RecessField(f, s); else StyleField(f, s);
                        break;
                    }
                    default:
                        p.Control.Position = new Vector2(x, 0f); p.Control.Size = new Vector2(w, h);
                        break;
                }
                x += w + 6f * s * k;
            }
            if (slice1)
            {
                // The plates' lettering and caps make their least height taller than ActionH: every plate and field of the row takes the tallest least height, so the wells and plates line up (plate 3).
                var boxes = _parts.Select(p => p.Control).Where(c => c is Button or LineEdit).ToList();
                float rowH = boxes.Count == 0 ? 0f : Math.Max(ActionH * s, boxes.Max(c => c.GetCombinedMinimumSize().Y));
                foreach (var c in boxes) { c.Size = new Vector2(c.Size.X, rowH); c.Position = new Vector2(c.Position.X, (h - rowH) / 2f); }
            }
            CustomMinimumSize = new Vector2(colW, h);
        }
    }

    /// <summary>
    /// ui-slice1-build-1208 (owner-approved plate 3): the Options' one recessed field (the HUD share code and profile name, the crosshair share code, the Hide HUD key): the panel pages' own sunken steel well
    /// (<see cref="Steel.Kind.Recess"/>, an even lip all round), a gold rim (<see cref="Steel.Kind.CardGold"/>) while it has the focus or is being typed in; the row's value lettering, light ink, a gold caret.
    /// </summary>
    internal static void RecessField(LineEdit f, float s, int unit = UiType.Value)
    {
        f.AddThemeStyleboxOverride("normal", new Steel.SteelStyle(Steel.Kind.Recess, 5f, 8f * s, 0f));
        f.AddThemeStyleboxOverride("read_only", new Steel.SteelStyle(Steel.Kind.Recess, 5f, 8f * s, 0f));
        f.AddThemeStyleboxOverride("focus", new Steel.SteelStyle(Steel.Kind.CardGold, 5f, 8f * s, 0f));
        f.AddThemeFontOverride("font", UiKit.ConceptFont());
        f.AddThemeFontSizeOverride("font_size", UiType.Px(unit));
        f.AddThemeColorOverride("font_color", new Color(0.93f, 0.92f, 0.89f));
        f.AddThemeColorOverride("font_selected_color", new Color(0.93f, 0.92f, 0.89f));
        f.AddThemeColorOverride("caret_color", Steel.GoldHi);
        f.AddThemeColorOverride("selection_color", new Color(0.55f, 0.42f, 0.12f, 0.8f));
        f.SetMeta("ui_slice1_recess", true);
    }

    /// <summary>The Hide HUD key in the recessed field's well (see <see cref="RecessField"/>): centred value lettering, the gold rim on focus, the well warmed under the pointer.</summary>
    static void RecessKey(Button b, float s)
    {
        foreach (var st in new[] { "normal", "pressed", "hover_pressed", "disabled" }) b.AddThemeStyleboxOverride(st, new Steel.SteelStyle(Steel.Kind.Recess, 5f, 6f * s, 0f));
        b.AddThemeStyleboxOverride("hover", new Steel.SteelStyle(Steel.Kind.Recess, 5f, 6f * s, 0f));
        b.AddThemeStyleboxOverride("focus", new Steel.SteelStyle(Steel.Kind.CardGold, 5f, 6f * s, 0f));
        b.SetMeta(FocusGlow.NoGlowMeta, true);
        b.Alignment = HorizontalAlignment.Center; b.ClipText = false;
        b.AddThemeFontOverride("font", UiKit.ConceptFont());
        b.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Value));
        b.AddThemeConstantOverride("outline_size", 0);
        foreach (var c in new[] { "font_color", "font_pressed_color", "font_hover_pressed_color" }) b.AddThemeColorOverride(c, new Color(0.93f, 0.92f, 0.89f));
        foreach (var c in new[] { "font_hover_color", "font_focus_color" }) b.AddThemeColorOverride(c, Steel.GoldHi);
        b.AddThemeColorOverride("font_disabled_color", Steel.TextOff);
        b.SetMeta("ui_slice1_recess", true);
    }

    /// <summary>A text field in the Options style: a dark recess with a crisp, even line, the row's value lettering.</summary>
    static void StyleField(LineEdit f, float s)
    {
        float line = Mathf.Max(1f, Mathf.Round(1.2f * s));
        StyleBoxFlat Box(Color border) => new()
        {
            BgColor = new Color(0.025f, 0.024f, 0.022f, 0.94f), BorderColor = border, BorderWidthLeft = (int)line, BorderWidthRight = (int)line, BorderWidthTop = (int)line, BorderWidthBottom = (int)line,
            ContentMarginLeft = 8f * s, ContentMarginRight = 6f * s, ContentMarginTop = 0f, ContentMarginBottom = 0f,
        };
        f.AddThemeStyleboxOverride("normal", Box(new Color(0.45f, 0.43f, 0.39f)));
        f.AddThemeStyleboxOverride("focus", Box(new Color(0.98f, 0.80f, 0.30f)));
        f.AddThemeStyleboxOverride("read_only", Box(new Color(0.30f, 0.29f, 0.27f)));
        f.AddThemeFontOverride("font", UiKit.ConceptFont());
        f.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Value));
        f.AddThemeColorOverride("font_color", new Color(0.93f, 0.92f, 0.89f));
        f.AddThemeColorOverride("caret_color", new Color(0.98f, 0.80f, 0.30f));
        f.AddThemeColorOverride("selection_color", new Color(0.55f, 0.42f, 0.12f, 0.8f));
    }

    /// <summary>The team colours' preview beside the set (no label): the ally swatch and a sample ally name, the enemy swatch and a sample enemy name; with CUSTOM a swatch opens the colour picker.</summary>
    sealed partial class HudColourRow : Control, IConceptRow
    {
        readonly OptionsView _page;
        readonly Button _ally = new() { Name = "AllySwatch", Flat = true, FocusMode = FocusModeEnum.All }, _enemy = new() { Name = "EnemySwatch", Flat = true, FocusMode = FocusModeEnum.All };
        readonly Label _allyName = UiKit.MenuText("BROTHER CASSIAN", null, clip: false), _enemyName = UiKit.MenuText("HERETIC VARAK", null, clip: false);
        float _s = 1f, _pitch = 29f;

        public HudColourRow(OptionsView page)
        {
            _page = page; Name = "TeamColourPreview";
            MouseFilter = MouseFilterEnum.Pass;
            CustomMinimumSize = new Vector2(0f, 46f);
            foreach (var c in new Control[] { _ally, _allyName, _enemy, _enemyName }) AddChild(c);
            _ally.Draw += () => DrawSwatch(_ally, true); _enemy.Draw += () => DrawSwatch(_enemy, false);
            _ally.Pressed += () => Pick(true); _enemy.Pressed += () => Pick(false);
            _ally.TooltipText = "The ally colour (CUSTOM: click to change)"; _enemy.TooltipText = "The enemy colour (CUSTOM: click to change)";
            Refresh();
        }

        static Color C(uint c) => new(((c >> 24) & 0xFF) / 255f, ((c >> 16) & 0xFF) / 255f, ((c >> 8) & 0xFF) / 255f, 1f);

        void DrawSwatch(Button b, bool ally)
        {
            var (a, e) = HudOptions.Current.TeamPair;
            var r = new Rect2(Vector2.Zero, b.Size);
            float line = Mathf.Max(1f, Mathf.Round(1.2f * _s));
            b.DrawRect(r, C(ally ? a : e));
            b.DrawRect(r.Grow(-line / 2f), b.HasFocus() || b.IsHovered() ? new Color(0.98f, 0.80f, 0.30f) : new Color(0.08f, 0.08f, 0.08f), false, line);
        }

        public void Refresh()
        {
            if (!IsInstanceValid(this)) return;
            var (a, e) = HudOptions.Current.TeamPair;
            _allyName.AddThemeColorOverride("font_color", C(a)); _enemyName.AddThemeColorOverride("font_color", C(e));
            bool custom = HudOptions.Current.Colours == TeamColourSet.Custom;
            _ally.MouseDefaultCursorShape = _enemy.MouseDefaultCursorShape = custom ? CursorShape.PointingHand : CursorShape.Arrow;
            _ally.QueueRedraw(); _enemy.QueueRedraw();
        }

        void Pick(bool ally)
        {
            if (HudOptions.Current.Colours != TeamColourSet.Custom) { _page.ShowToast("PICK CUSTOM TO CHANGE THE COLOURS"); return; }
            uint now = ally ? HudOptions.Current.CustomAlly : HudOptions.Current.CustomEnemy;
            void Use(uint c) { HudOptions.Set(x => ally ? x with { CustomAlly = c } : x with { CustomEnemy = c }); Refresh(); }
            _page.OpenColourPicker(ally ? "ALLY COLOUR" : "ENEMY COLOUR", now, Use);
        }

        public float ConceptLabelWidth(float s) => 0f;
        public float ConceptControlWidth(float s) => 200f * s;

        public void UseConcept(float s, float labelW, float colW, float pitch)
        {
            _s = s; _pitch = pitch;
            float h = pitch * s, sw = 22f * s, sh = 15f * s, x = 0f;
            int size = UiType.Px(UiType.Value);
            foreach (var l in new[] { _allyName, _enemyName }) { l.AddThemeFontOverride("font", UiKit.ConceptFont()); l.AddThemeFontSizeOverride("font_size", size); l.VerticalAlignment = VerticalAlignment.Center; }
            float half = colW / 2f;
            _ally.Position = new Vector2(x, (h - sh) / 2f); _ally.Size = new Vector2(sw, sh);
            _allyName.Position = new Vector2(x + sw + 6f * s, 0f); _allyName.Size = new Vector2(half - sw - 12f * s, h);
            _enemy.Position = new Vector2(half, (h - sh) / 2f); _enemy.Size = new Vector2(sw, sh);
            _enemyName.Position = new Vector2(half + sw + 6f * s, 0f); _enemyName.Size = new Vector2(half - sw - 12f * s, h);
            CustomMinimumSize = new Vector2(colW, h);
            Refresh();
        }
    }
}
