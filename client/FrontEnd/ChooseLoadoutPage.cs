using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmClient.Customizer;
using SmContent.Customization;

namespace SmClient.FrontEnd;

/// <summary>What CHOOSE LOADOUT reads and does: the choices and previews (the Armoury's model), the active loadout, the two state lines, and the four actions (the in-match picker's own paths).</summary>
public sealed class ChooseLoadoutSource
{
    public required Func<IReadOnlyList<CreatorView.LoadoutChoice>> Defaults { get; init; }
    public required Func<IReadOnlyList<CreatorView.LoadoutChoice>> Customs { get; init; }
    public required Func<Selection, CreatorView.LoadoutPreview> Preview { get; init; }
    /// <summary>The loadout the next spawn uses (the saved active one, or the last one sent).</summary>
    public required Func<Selection> Active { get; init; }
    public required Func<bool> ArtReady { get; init; }
    /// <summary>The line under the title: the player's side and the mode ("Space Marines / Seize Ground").</summary>
    public required Func<string> Heading { get; init; }
    /// <summary>THIS LIFE and NEXT SPAWN: class names.</summary>
    public required Func<string> ThisLife { get; init; }
    public required Func<string> NextSpawn { get; init; }
    /// <summary>Whether DEPLOY respawns the player at once (alive in Classic PvP): its consequence is said over the plate.</summary>
    public required Func<bool> DeployRespawnsNow { get; init; }
    public required Action Back { get; init; }
    public required Action<Selection> Edit { get; init; }
    /// <summary>USE NEXT SPAWN: stages the loadout for the next respawn; the page stays. The page's short line (what happens, or why not) and the whole text (its tooltip; the banner says it too).</summary>
    public required Func<Selection, (bool Ok, string Line, string Full)> UseNextSpawn { get; init; }
    /// <summary>DEPLOY: sends it (a living Classic player dies and respawns with it); the picker closes on success, else the refusal is shown.</summary>
    public required Func<Selection, (bool Ok, string Line)> Deploy { get; init; }
}

/// <summary>
/// classic-ui-m2: CHOOSE LOADOUT (the owner-approved board 06-loadout, 2026-12-10): the in-match quick pick over the pause menu's LOADOUT and the death screen's ARMORY. Left, the class DEFAULTS rows and the ten CUSTOM
/// chips; under them THIS LIFE and NEXT SPAWN. Right, the preview of the row or chip under the focus (browsing changes nothing): the class, its WARGEAR and PERKS lines with the Armoury's pictures and empty-slot glyphs.
/// The frame's tray: BACK (nothing applied), EDIT IN ARMOURY (ours: the route to change gear; not on the board), USE NEXT SPAWN (stages it, the page stays) and DEPLOY (its consequence written over it). The selected
/// choice is the gold plate, the active loadout carries the star (and is named by NEXT SPAWN), an empty custom slot cannot be used or deployed. Ours.
/// </summary>
public sealed partial class ChooseLoadoutPage : ConceptPanelPage
{
    readonly ChooseLoadoutSource _src;
    readonly List<(Button B, CreatorView.LoadoutChoice C)> _defaults = new(), _customs = new();
    readonly Label _defaultsHead = new() { Name = "DefaultsHeader", MouseFilter = MouseFilterEnum.Ignore }, _customsHead = new() { Name = "CustomsHeader", MouseFilter = MouseFilterEnum.Ignore };
    readonly Label _wargearHead = new() { Name = "WargearHeader", MouseFilter = MouseFilterEnum.Ignore }, _perksHead = new() { Name = "PerksHeader", MouseFilter = MouseFilterEnum.Ignore };
    readonly Label _thisLifeTag = new() { Name = "ThisLifeTag", MouseFilter = MouseFilterEnum.Ignore }, _nextTag = new() { Name = "NextSpawnTag", MouseFilter = MouseFilterEnum.Ignore };
    readonly Label _thisLife = new() { Name = "ThisLife", MouseFilter = MouseFilterEnum.Ignore, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis }, _next = new() { Name = "NextSpawn", MouseFilter = MouseFilterEnum.Ignore, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
    readonly Label _previewTag = new() { Name = "PreviewTag", MouseFilter = MouseFilterEnum.Ignore, ClipText = true }, _previewName = new() { Name = "PreviewName", MouseFilter = MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Right, ClipText = true };
    readonly Label _previewClass = new() { Name = "PreviewClass", MouseFilter = MouseFilterEnum.Ignore, ClipText = true };
    readonly TextureRect _previewEmblem = new() { Name = "PreviewEmblem", MouseFilter = MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, TextureFilter = TextureFilterEnum.LinearWithMipmaps };
    readonly Label _note = new() { Name = "DeployNote", MouseFilter = MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Center, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };   // review C2: kept to DEPLOY's width
    readonly Label _status = new() { Name = "Status", MouseFilter = MouseFilterEnum.Pass, HorizontalAlignment = HorizontalAlignment.Center, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };   // review C3: one line; the whole text in its tooltip
    readonly Label _emptyNote = new() { Name = "EmptyNote", MouseFilter = MouseFilterEnum.Ignore, AutowrapMode = TextServer.AutowrapMode.WordSmart };
    readonly ColorRect _divider = new() { Name = "Divider", MouseFilter = MouseFilterEnum.Ignore, Color = new Color(0.55f, 0.55f, 0.52f, 0.35f) };
    readonly ColorRect[] _rules = Enumerable.Range(0, 4).Select(i => new ColorRect { Name = "Rule" + i, MouseFilter = MouseFilterEnum.Ignore, Color = new Color(0.55f, 0.55f, 0.52f, 0.35f) }).ToArray();
    readonly Control _lines = new() { Name = "PreviewLines", MouseFilter = MouseFilterEnum.Ignore };
    public Button BackButton { get; }
    public Button EditButton { get; }
    public Button UseNextButton { get; }
    public Button DeployButton { get; }
    Selection _selected;
    CreatorView.LoadoutPreview? _preview;
    double _statusUntil, _artRetry;
    bool? _shownDeployNow; string? _shownThisLife;   // review C1: what the consequence line and THIS LIFE were written for
    Button? _hover;   // review C4: the class row under the pointer (its own labels turn dark on the gold hover plate)
    bool _pressByMouse;   // review B1: the choice's last press came from the mouse (a key or pad press moves the focus to the footer)
    float _s = 1f;
    Func<Rect2, Rect2>? _r;

    /// <summary>The choice the preview shows (test aid).</summary>
    public Selection Selected => _selected;
    public CreatorView.LoadoutPreview? Preview => _preview;
    public IReadOnlyList<Button> DefaultButtons => _defaults.Select(d => d.B).ToList();
    public IReadOnlyList<Button> CustomButtons => _customs.Select(c => c.B).ToList();
    public string StatusText => _status.Visible ? _status.Text : "";
    /// <summary>Whether a line fits the status box on one line at its size (review C3; the self-test).</summary>
    public bool StatusFits(string line) => _status.Size.X > 0f && _status.GetThemeFont("font").GetStringSize(UiText.AsWritten(line), HorizontalAlignment.Left, -1, _status.GetThemeFontSize("font_size")).X <= _status.Size.X + 0.5f;
    /// <summary>Whether DEPLOY's consequence line fits its box (review C2; the self-test).</summary>
    public bool NoteFits => _note.Size.X > 0f && _note.GetThemeFont("font").GetStringSize(_note.Text, HorizontalAlignment.Left, -1, _note.GetThemeFontSize("font_size")).X <= _note.Size.X + 0.5f;
    public Rect2 NoteRect => _note.GetRect();
    public string NoteText => _note.Visible ? _note.Text : "";
    public string ThisLifeText => _thisLife.Text;
    public string NextSpawnText => _next.Text;

    public ChooseLoadoutPage(ChooseLoadoutSource source) : base("ChooseLoadoutMenu", "", "Choose loadout", 2, 0f)
    {
        _src = source;
        FrameFillY = 0.996f; FrameFillX = 0.975f; CentredHeading = true;
        var dim = new ColorRect { Name = "LoadoutDim", Color = new Color(0f, 0f, 0f, MatchMenu.DimAlpha), MouseFilter = MouseFilterEnum.Stop };
        dim.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(dim); MoveChild(dim, 0);
        _defaultsHead.Text = UiText.Caps("Class defaults"); _customsHead.Text = UiText.Caps("Custom loadouts");
        _wargearHead.Text = UiText.Caps("Wargear"); _perksHead.Text = UiText.Caps("Perks");
        _thisLifeTag.Text = UiText.Caps("This life"); _nextTag.Text = UiText.Caps("Next spawn");
        foreach (var c in new Control[] { _divider, _rules[0], _rules[1], _rules[2], _rules[3], _defaultsHead, _customsHead, _wargearHead, _perksHead, _thisLifeTag, _nextTag, _thisLife, _next, _previewTag, _previewName, _previewClass, _previewEmblem, _lines, _emptyNote, _note, _status }) AddChild(c);
        BackButton = Footer("LoadoutBack", "Back", () => _src.Back());
        EditButton = Footer("EditInArmoury", "Edit in Armoury", () => _src.Edit(_selected));
        UseNextButton = Footer("UseNextSpawn", "Use next spawn", PressUseNext);
        DeployButton = Footer("Deploy", "Deploy", PressDeploy);
        UiTooltip.Attach(EditButton, "Open this loadout in the Armoury to change its gear");
        UiTooltip.Attach(UseNextButton, "Respawn with this loadout next time; the menu stays open");
        _selected = _src.Active();
        Rebuild();
    }

    Button Footer(string name, string text, Action press)
    {
        var b = new Button { Name = name, Text = UiText.Row(text), FocusMode = FocusModeEnum.All };
        b.Pressed += press; AddChild(b); return b;
    }

    /// <summary>Builds the DEFAULTS rows and the CUSTOM chips again (the profile or the side changed), keeping the selection.</summary>
    public void Rebuild()
    {
        foreach (var (b, _) in _defaults.Concat(_customs)) { RemoveChild(b); b.QueueFree(); }
        _defaults.Clear(); _customs.Clear();
        foreach (var c in _src.Defaults()) _defaults.Add((Choice(c, "Default" + (c.Selection.Role ?? "")), c));
        foreach (var c in _src.Customs()) _customs.Add((Choice(c, "Custom" + c.Selection.Slot), c));
        Show(_selected);
        PlaceAgain();
    }

    Button Choice(CreatorView.LoadoutChoice c, string name)
    {
        var b = new Button { Name = name, FocusMode = FocusModeEnum.All, ClipText = false, Text = c.Selection.Kind == SelectionKind.Custom ? c.Selection.Slot.ToString("00") : "" };
        var sel = c.Selection;
        b.FocusEntered += () => Show(sel);
        // Review B1: the focus is the selection, so a key or pad press on a choice takes the focus to the footer's action (USE NEXT SPAWN; EDIT IN ARMOURY when the choice cannot be used) and keeps the choice.
        b.GuiInput += e => { if (e is InputEventMouseButton) _pressByMouse = true; else if (e.IsActionPressed("ui_accept")) _pressByMouse = false; };
        b.Pressed += () => { Show(sel); if (!_pressByMouse) FooterAction().GrabFocus(); _pressByMouse = false; };
        // Review C4: the class rows' own labels follow the gold hover plate (dark on gold).
        b.MouseEntered += () => { _hover = b; PaintChoice(b, c, c.Selection == _selected, c.Selection == _src.Active()); };
        b.MouseExited += () => { if (_hover == b) _hover = null; PaintChoice(b, c, c.Selection == _selected, c.Selection == _src.Active()); };
        if (c.Selection.Kind == SelectionKind.Custom)
            UiTooltip.Attach(b, c.Empty ? $"Custom {sel.Slot}: empty. Fill it in the Armoury." : c.Unavailable ? $"Custom {sel.Slot}: {c.ClassName}, unavailable here" : $"Custom {sel.Slot}: {(c.Name.Length > 0 ? "\"" + c.Name + "\" - " : "")}{c.ClassName}");
        AddChild(b);
        return b;
    }

    /// <summary>The footer action a press on a choice leads to: USE NEXT SPAWN, or EDIT IN ARMOURY when the shown choice cannot be used (empty, or unavailable in this content profile).</summary>
    public Button FooterAction() => _preview is { Usable: true } ? UseNextButton : EditButton;

    /// <summary>
    /// Opens the page on the active loadout, its row or chip focused; with <paramref name="keep"/> (back from EDIT IN ARMOURY, review C6) on the choice shown before, unless that slot is now empty or cannot be used
    /// here (then the active one).
    /// </summary>
    public void Open(bool keep = false)
    {
        Visible = true;
        if (!keep) _selected = _src.Active();
        Rebuild();
        if (keep && _preview is not { Usable: true }) { _selected = _src.Active(); Show(_selected); }
        ButtonOf(_selected)?.FocusLater();
    }

    /// <summary>Shows a choice and moves the focus to its row or chip (the aid and the self-test).</summary>
    public void Select(Selection selection) { Show(selection); ButtonOf(selection)?.FocusLater(); }

    public Button? ButtonOf(Selection s) => _defaults.Concat(_customs).FirstOrDefault(x => x.C.Selection == s).B;

    /// <summary>Shows a choice in the preview (focus or press): nothing is applied.</summary>
    public void Show(Selection selection)
    {
        _selected = selection;
        _preview = _src.Preview(selection);
        _artRetry = _src.ArtReady() ? double.MaxValue : 0.5;
        RefreshState();
        LayoutPreview();
    }

    void RefreshState()
    {
        string heading = UiText.Caps(_src.Heading());
        if (Heading != heading) { Heading = heading; CallDeferred(nameof(PlaceAgain)); }
        _shownThisLife = _src.ThisLife(); _shownDeployNow = _src.DeployRespawnsNow();
        _thisLife.Text = UiText.Row(_shownThisLife); _next.Text = UiText.Row(_src.NextSpawn());
        bool empty = _preview?.Empty ?? true;
        string unavailable = _preview?.Unavailable ?? "";
        bool usable = _preview is { Usable: true };
        // Review C7: a disabled plate takes no focus (Godot draws the focus box over a focused disabled button); a focus on it moves to the footer's other action.
        foreach (var b in new[] { UseNextButton, DeployButton })
        {
            if (!usable && b.HasFocus()) EditButton.GrabFocus();
            b.Disabled = !usable; b.FocusMode = usable ? FocusModeEnum.All : FocusModeEnum.None;
        }
        // Review C2: a short consequence over DEPLOY, only when DEPLOY can be pressed.
        _note.Text = UiText.Small(_shownDeployNow == true ? "Respawn now" : "At your next respawn");
        _note.Visible = usable && !_status.Visible;
        var active = _src.Active();
        foreach (var (b, c) in _defaults.Concat(_customs)) PaintChoice(b, c, c.Selection == _selected, c.Selection == active);
        string tag = _selected.Kind == SelectionKind.Custom ? $"Custom {_selected.Slot:00}" : "Class defaults";
        _previewTag.Text = UiText.Caps(tag + " / " + "Preview");
        _previewName.Text = unavailable.Length > 0 ? UiText.Small("Unavailable here") : _preview?.Name ?? "";   // as typed (owner: names as typed everywhere)
        _previewClass.Text = empty ? UiText.Caps("Empty slot") : UiText.Caps(_preview!.ClassName);
        _previewClass.AddThemeColorOverride("font_color", unavailable.Length > 0 ? UiText.Off : UiText.HeaderGold);
        _previewEmblem.Texture = !empty && _preview!.Emblem is { } em ? ConceptArt.Get(em) : null;
        _previewEmblem.Modulate = unavailable.Length > 0 ? UiText.Off : UiText.Bone;
        // added content E2 (review B2): a saved loadout this content profile does not play says why, with no gear.
        _emptyNote.Text = empty ? UiText.Small($"Custom {_selected.Slot} is empty. Choose a class for it in the Armoury (Edit in Armoury).")
            : unavailable.Length > 0 ? UiText.Small($"Unavailable here. {unavailable} The loadout is kept; switch Content to Extended to use it.") : "";
        _emptyNote.Visible = !usable;
        foreach (var l in new Control[] { _wargearHead, _perksHead, _rules[2], _rules[3] }) l.Visible = usable;
        // Review B1: the footer's way back up is the shown choice; the bottom chips lead down to the footer's action.
        if (ButtonOf(_selected) is { } shown) foreach (var f in new[] { BackButton, EditButton, UseNextButton, DeployButton }) f.FocusNeighborTop = f.GetPathTo(shown);
        var action = FooterAction();
        foreach (var (b, _) in _customs.Skip(5)) b.FocusNeighborBottom = b.GetPathTo(action);
        PlacePreviewClass();
    }

    /// <summary>The plate of a choice: gold when it is the one shown, steel otherwise; the active loadout's star; an empty slot's number in the off grey.</summary>
    void PaintChoice(Button b, CreatorView.LoadoutChoice c, bool selected, bool active)
    {
        if (b.HasMeta("dark") && b.HasMeta("gold") && b.GetMeta("dark").As<StyleBox>() is { } dark && b.GetMeta("gold").As<StyleBox>() is { } gold)
            foreach (var st in new[] { "normal", "hover", "focus", "disabled" }) b.AddThemeStyleboxOverride(st, selected ? gold : st == "hover" ? gold : dark);
        bool lit = selected || b == _hover;   // review C4: on the gold hover plate the row's own labels are dark too (owner: dark on gold)
        var ink = selected ? UiText.InkOnGold : c.Empty || c.Unavailable ? UiText.Off : UiText.Bone;   // added content E2: a loadout not played here in the off grey
        foreach (var col in new[] { "font_color", "font_focus_color", "font_disabled_color" }) b.AddThemeColorOverride(col, ink);
        foreach (var col in new[] { "font_hover_color", "font_pressed_color", "font_hover_pressed_color" }) b.AddThemeColorOverride(col, UiText.InkOnGold);
        if (b.GetNodeOrNull<Label>("Name") is { } name) name.AddThemeColorOverride("font_color", lit ? UiText.InkOnGold : ink);
        if (b.GetNodeOrNull<TextureRect>("Emblem") is { } em) em.Modulate = lit ? UiText.InkOnGold : UiText.Bone;
        if (b.GetNodeOrNull<Control>("ActiveStar") is { } star) { star.Visible = active; star.Modulate = lit ? UiText.InkOnGold : Colors.White; }
        if (b.GetNodeOrNull<TextureRect>(LockName) is { } lk) lk.Modulate = selected || b == _hover ? UiText.InkOnGold : CreatorView.ArmEngrave;   // dark on gold, the Armoury's engraving otherwise
        if (b.GetNodeOrNull<Label>("ActiveWord") is { } word) { word.Visible = active; word.AddThemeColorOverride("font_color", lit ? UiText.InkOnGold : UiText.Muted); }
    }

    void PressUseNext()
    {
        var (ok, line, full) = _src.UseNextSpawn(_selected);
        Say(line, ok ? 6.0 : 8.0, full);
        RefreshState();
    }

    void PressDeploy()
    {
        var (ok, line) = _src.Deploy(_selected);
        if (!ok) Say(line, 8.0);
    }

    /// <summary>A line over the actions for a few seconds (what USE NEXT SPAWN did, a refusal, a save failure): one line in its box, the whole text (<paramref name="full"/>, else the line) in its tooltip (review C3).</summary>
    public void Say(string line, double seconds, string? full = null)
    {
        _status.Text = UiText.AsWritten(line);
        _status.TooltipText = UiText.AsWritten(full is { Length: > 0 } ? full : line);
        _statusUntil = Time.GetTicksMsec() / 1000.0 + seconds;
        _status.Visible = line.Length > 0; _note.Visible = !_status.Visible && _preview is { Usable: true };
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        if (!Visible) return;
        if (_status.Visible && Time.GetTicksMsec() / 1000.0 > _statusUntil) { _status.Visible = false; _note.Visible = _preview is { Usable: true }; }
        // Review C1: the player died or respawned with the page open: DEPLOY's consequence and THIS LIFE are written again.
        if (_shownDeployNow is { } shown && (shown != _src.DeployRespawnsNow() || _shownThisLife != _src.ThisLife())) RefreshState();
        if (_artRetry < double.MaxValue && (_artRetry -= delta) <= 0) Show(_selected);   // the install's pictures were still loading: the engraved fallbacks until they are in
    }

    public override void _Input(InputEvent e)
    {
        if (!IsVisibleInTree() || FocusBehaviorRecursive == FocusBehaviorRecursiveEnum.Disabled || !PadHost.IsBack(e)) return;
        GetViewport().SetInputAsHandled();
        _src.Back();
    }

    void PlaceAgain() { if (IsInsideTree()) Place(); }

    /// <summary>The board y of DEPLOY's consequence and the status line: just above the tray's painted upper edge (it steps down under DEPLOY, so no line inside the tray clears it) and under the last perk line (review C2).</summary>
    const float NoteY = 714f;   // the last perk line ends at 713, the tray edge sits at about 738

    /// <summary>The preview's class name: right of the emblem, or at the column's left edge when there is no emblem (an empty slot: review nit 2).</summary>
    void PlacePreviewClass()
    {
        if (_r is not { } R) return;
        float x = _previewEmblem.Texture is null ? 788f : 858f;
        HostScreens.Place(_previewClass, R(HostScreens.V(x, 286f, 1388f - x, 46f)), UiText.Role.Header);
    }

    protected override bool PlaceOwn(Func<Rect2, Rect2> R, float s)
    {
        _r = R; _s = s;
        Rect2 B(float x, float y, float w, float h) => R(HostScreens.V(x, y, w, h));
        // Group headers and their fine rules (the board's 194 / 788 columns).
        HostScreens.Place(_defaultsHead, B(194f, 248f, 526f, 32f), UiText.Role.Header);
        HostScreens.Place(_customsHead, B(194f, 488f, 526f, 32f), UiText.Role.Header);
        HostScreens.Place(_wargearHead, B(788f, 354f, 600f, 32f), UiText.Role.Header);
        HostScreens.Place(_perksHead, B(788f, 581f, 600f, 32f), UiText.Role.Header);
        foreach (var l in new[] { _defaultsHead, _customsHead, _wargearHead, _perksHead }) l.AddThemeColorOverride("font_color", UiText.HeaderGold);
        float line = Mathf.Max(1f, Mathf.Round(UiType.Snap(2) * 0.5f));
        void Rule(ColorRect c, Rect2 r) { c.Position = r.Position; c.Size = new Vector2(r.Size.X, line); }
        Rule(_rules[0], B(194f, 283f, 526f, 1f)); Rule(_rules[1], B(194f, 523f, 526f, 1f)); Rule(_rules[2], B(788f, 388f, 600f, 1f)); Rule(_rules[3], B(788f, 615f, 600f, 1f));
        var dv = B(750f, 258f, 1f, 480f); _divider.Position = dv.Position; _divider.Size = new Vector2(line, dv.Size.Y);
        // DEFAULTS rows: 526 x 50 at a pitch of 57 from y 297 (three classes); four (the Ork Boy in Extended) share the same height of the column.
        int n = Math.Max(1, _defaults.Count);
        float pitch = n <= 3 ? 57f : 180f / n, h = n <= 3 ? 50f : pitch - 6f;
        for (int i = 0; i < _defaults.Count; i++) PlaceDefault(_defaults[i].B, _defaults[i].C, B(194f, 297f + pitch * i, 526f, h), s);
        // CUSTOM chips: 100 x 50 in two rows of five.
        for (int i = 0; i < _customs.Count; i++) PlaceChip(_customs[i].B, B(194f + 106f * (i % 5), 540f + 56f * (i / 5), 100f, 50f), s);
        // THIS LIFE / NEXT SPAWN: a tag over a class name.
        HostScreens.Place(_thisLifeTag, B(194f, 676f, 214f, 24f), UiText.Role.Tag); HostScreens.Place(_nextTag, B(437f, 676f, 259f, 24f), UiText.Role.Tag);
        HostScreens.Place(_thisLife, B(194f, 703f, 236f, 36f), UiText.Role.Row); HostScreens.Place(_next, B(437f, 703f, 290f, 36f), UiText.Role.Row);
        foreach (var l in new[] { _thisLifeTag, _nextTag }) l.AddThemeColorOverride("font_color", UiText.HeaderGold);
        foreach (var l in new[] { _thisLife, _next }) l.AddThemeColorOverride("font_color", UiText.Bone);
        // The preview: the tag line (the slot's own name at its right, as typed), the emblem and the class name in the header style.
        HostScreens.Place(_previewTag, B(788f, 246f, 400f, 28f), UiText.Role.Tag); _previewTag.AddThemeColorOverride("font_color", UiText.HeaderGold);
        HostScreens.Place(_previewName, B(1100f, 246f, 288f, 28f), UiText.Role.Small); _previewName.AddThemeColorOverride("font_color", UiText.Muted);
        var em = B(792f, 286f, 52f, 46f); _previewEmblem.Position = em.Position; _previewEmblem.Size = em.Size;
        PlacePreviewClass();
        HostScreens.Place(_emptyNote, B(788f, 354f, 600f, 120f), UiText.Role.Small); _emptyNote.VerticalAlignment = VerticalAlignment.Top; _emptyNote.AddThemeColorOverride("font_color", UiText.Muted);
        // The footer: BACK at the tray's left, EDIT IN ARMOURY (ours) beside it, USE NEXT SPAWN and DEPLOY at the right; DEPLOY's consequence over it.
        void Foot(Button b, Rect2 r) { b.Position = r.Position; b.Size = r.Size; HostScreens.StyleFooterPlate(b, s); }
        Foot(BackButton, B(188f, 769f, 167f, 53f)); Foot(EditButton, B(371f, 769f, 355f, 53f)); Foot(UseNextButton, B(742f, 769f, 288f, 53f)); Foot(DeployButton, B(1046f, 769f, 246f, 53f));
        // Review C2: clear above the tray's painted edge: the consequence centred on DEPLOY at its width, the status line over USE NEXT SPAWN and DEPLOY.
        HostScreens.Place(_note, B(1046f, NoteY, 246f, 24f), UiText.Role.Small); _note.AddThemeColorOverride("font_color", UiText.Muted);
        HostScreens.Place(_status, B(742f, NoteY, 550f, 24f), UiText.Role.Small); _status.AddThemeColorOverride("font_color", UiText.Bone);
        if (!_status.Visible) _note.Visible = _preview is { Usable: true };
        LayoutPreview();
        return true;
    }

    void PlaceDefault(Button b, CreatorView.LoadoutChoice c, Rect2 r, float s)
    {
        b.Position = r.Position; b.Size = r.Size; b.CustomMinimumSize = Vector2.Zero;
        StylePlate(b, s);
        float inset = Mathf.Round(r.Size.Y * 0.52f);   // the board's emblem starts 26 px into a 50 px row: clear of the plate's chamfer and rivets
        if (b.GetNodeOrNull<TextureRect>("Emblem") is not { } em)
        {
            em = new TextureRect { Name = "Emblem", MouseFilter = MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, TextureFilter = TextureFilterEnum.LinearWithMipmaps, Texture = c.Emblem is { } e ? ConceptArt.Get(e) : null };
            b.AddChild(em);
        }
        float eh = Mathf.Round(r.Size.Y * 0.56f);
        em.Position = new Vector2(inset, (r.Size.Y - eh) / 2f); em.Size = new Vector2(eh * 1.2f, eh);
        if (b.GetNodeOrNull<Label>("Name") is not { } name) { name = new Label { Name = "Name", MouseFilter = MouseFilterEnum.Ignore, ClipText = true, Text = UiText.Row(c.ClassName) }; b.AddChild(name); }
        float tx = em.Position.X + em.Size.X + UiType.Snap(18);
        HostScreens.Place(name, new Rect2(tx, 0f, r.Size.X - tx - inset, r.Size.Y), UiText.Role.Row);
        // The active loadout: the star and the words at the row's right end (the star is never the only signal).
        if (b.GetNodeOrNull<Label>("ActiveWord") is not { } word) { word = new Label { Name = "ActiveWord", MouseFilter = MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Right, Text = UiText.Small("Next spawn") }; b.AddChild(word); }
        float ww = UiText.Width(UiText.Role.Small, word.Text);
        HostScreens.Place(word, new Rect2(r.Size.X - inset - ww, 0f, ww, r.Size.Y), UiText.Role.Small);
        if (b.GetNodeOrNull<UiKit.Glyph>("ActiveStar") is not { } star) { star = new UiKit.Glyph(UiKit.Glyph.Kind.Star, UiText.GoldPlate) { Name = "ActiveStar" }; b.AddChild(star); }
        float st = Mathf.Round(r.Size.Y * 0.34f);
        star.CustomMinimumSize = Vector2.Zero; star.Size = new Vector2(st, st); star.Position = new Vector2(r.Size.X - inset - ww - UiType.Snap(10) - st, (r.Size.Y - st) / 2f);
        PaintChoice(b, c, c.Selection == _selected, c.Selection == _src.Active());
    }

    void PlaceChip(Button b, Rect2 r, float s)
    {
        b.Position = r.Position; b.Size = r.Size; b.CustomMinimumSize = Vector2.Zero;
        b.Alignment = HorizontalAlignment.Center;
        b.AddThemeFontOverride("font", UiText.FontOf(UiText.Role.Row)); b.AddThemeFontSizeOverride("font_size", UiText.Px(UiText.Role.Row)); b.AddThemeConstantOverride("outline_size", 0);
        StylePlate(b, s);
        HostScreens.ZeroSidesOf(b);
        if (b.GetNodeOrNull<UiKit.Glyph>("ActiveStar") is not { } star) { star = new UiKit.Glyph(UiKit.Glyph.Kind.Star, UiText.GoldPlate) { Name = "ActiveStar" }; b.AddChild(star); }
        float st = Mathf.Round(r.Size.Y * 0.3f);
        star.CustomMinimumSize = Vector2.Zero; star.Size = new Vector2(st, st); star.Position = new Vector2(Mathf.Round(r.Size.Y * 0.3f), (r.Size.Y - st) / 2f);
        var c = _customs.First(x => x.B == b).C;
        // classic-ui-m2f (owner pick A, 2026-12-11): a saved loadout not played in this content profile (an Ork loadout in Faithful) wears the Armoury's padlock in the chip's top-right corner, its
        // right inset the star's left one, so it does not read as an empty slot at a glance; the number stays. The reason stays in the tooltip and the preview.
        if (c.Unavailable)
        {
            if (b.GetNodeOrNull<TextureRect>(LockName) is not { } lk)
            {
                EngravedGlyphs.Register();
                lk = new TextureRect { Name = LockName, MouseFilter = MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                                       TextureFilter = TextureFilterEnum.LinearWithMipmaps, Texture = ConceptArt.Get(CreatorView.FixedNoneGlyph) };
                b.AddChild(lk);
                b.Resized += () => PlaceLock(b, lk);   // from the plate's own size (a small window grows a plate past its box)
            }
            PlaceLock(b, lk);
        }
        PaintChoice(b, c, c.Selection == _selected, c.Selection == _src.Active());
    }

    /// <summary>
    /// The padlock in the chip's top-right corner: the drawn lock (x 24-72, y 23-82 of the glyph's 96 px square, <c>EngravedGlyphs</c>) about 0.34 of the chip's height, its right edge the star's left
    /// inset (0.3 of the height) from the plate's right, its top 0.145 of the height down (review N1: a pixel clear of the plate's top rim, as in mockup A); whole pixels.
    /// </summary>
    static void PlaceLock(Button b, TextureRect lk)
    {
        float h = b.Size.Y, l = Mathf.Round(h * 0.56f);
        lk.Size = new Vector2(l, l);
        lk.Position = new Vector2(Mathf.Round(b.Size.X - h * 0.3f - l * 72f / 96f), Mathf.Round(h * 0.145f - l * 23f / 96f));
    }

    /// <summary>The node name of an unavailable chip's padlock (classic-ui-m2f; the self-test finds it by this name).</summary>
    public const string LockName = "UnavailableLock";

    /// <summary>The painted steel plate and its gold state, kept as metas (a choice's plate is gold while it is the one shown).</summary>
    static void StylePlate(Button b, float s)
    {
        if (!PaintedButtons.Apply(b, "opt-plate-blank", "opt-plate-gold-blank", new PaintedButtons.Pad(0f), new PaintedButtons.Pad(0f), s, true, paintedText: false, noGlow: true)) return;
        if (b.GetThemeStylebox("normal") is { } dark) b.SetMeta("dark", dark);
        if (b.GetThemeStylebox("pressed") is { } gold) b.SetMeta("gold", gold);
    }

    /// <summary>The WARGEAR and PERKS lines of the preview: the board's 48 px lines at a pitch of 55 (fewer pixels when a Tactical carries five weapons and equipment), the perks' 42 px lines at 49 from y 622.</summary>
    void LayoutPreview()
    {
        if (_r is not { } R || _preview is null) return;
        foreach (var c in _lines.GetChildren()) { _lines.RemoveChild(c); c.QueueFree(); }
        _lines.Position = Vector2.Zero; _lines.Size = Size;
        if (_preview.Empty) return;
        int n = Math.Max(1, _preview.Wargear.Count);
        float pitch = Mathf.Min(55f, (575f - 397f) / n), h = Mathf.Min(48f, pitch - 5f);
        for (int i = 0; i < _preview.Wargear.Count; i++) Line(_preview.Wargear[i], R(HostScreens.V(788f, 397f + pitch * i, 599f, h)), null);
        for (int i = 0; i < _preview.Perks.Count && i < 3; i++) Line(_preview.Perks[i], R(HostScreens.V(788f, 622f + 49f * i, 599f, 42f)), (i + 1).ToString("00"));
    }

    void Line(CreatorView.PreviewLine p, Rect2 r, string? index)
    {
        var well = new Panel { Name = "Well", MouseFilter = MouseFilterEnum.Ignore, Position = r.Position, Size = new Vector2(r.Size.Y, r.Size.Y) };
        // A lit steel well (the install's dark weapon pictures vanish in a black recess): a warm grey floor, a steel rim.
        int bw = Math.Max(1, Mathf.RoundToInt(r.Size.Y / 24f));
        well.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(0.20f, 0.195f, 0.18f), BorderColor = new Color(0.52f, 0.50f, 0.46f), BorderWidthLeft = bw, BorderWidthTop = bw, BorderWidthRight = bw, BorderWidthBottom = bw, CornerRadiusTopLeft = 3, CornerRadiusTopRight = 3, CornerRadiusBottomLeft = 3, CornerRadiusBottomRight = 3 });
        _lines.AddChild(well);
        if (p.Icon is { } tex)
        {
            float pad = Mathf.Round(r.Size.Y * 0.16f);
            var ic = new TextureRect { Name = "Icon", Texture = tex, MouseFilter = MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, TextureFilter = TextureFilterEnum.LinearWithMipmaps, Modulate = p.Ink, Position = new Vector2(pad, pad), Size = new Vector2(r.Size.Y - 2f * pad, r.Size.Y - 2f * pad) };
            well.AddChild(ic);
        }
        float x0 = r.Position.X + r.Size.Y + UiType.Snap(18);
        var cap = new Label { Name = "Caption", MouseFilter = MouseFilterEnum.Ignore, Text = index ?? UiText.Caps(p.Caption), ClipText = true };
        float capW = index is null ? R0(138f) : R0(42f);
        HostScreens.Place(cap, new Rect2(x0, r.Position.Y, capW, r.Size.Y), UiText.Role.Tag); cap.AddThemeColorOverride("font_color", UiText.HeaderGold);
        _lines.AddChild(cap);
        var val = new Label { Name = "Value", MouseFilter = MouseFilterEnum.Ignore, Text = UiText.Value(p.Value), ClipText = true };
        float vx = x0 + capW;
        HostScreens.Place(val, new Rect2(vx, r.Position.Y, r.End.X - vx, r.Size.Y), UiText.Role.Row);
        val.AddThemeColorOverride("font_color", p.Empty ? UiText.Muted : UiText.Bone);
        _lines.AddChild(val);
        if (p.Note is { } text) LayoutEquipmentNote(cap, val, r, text);
    }

    void LayoutEquipmentNote(Label caption, Label value, Rect2 row, string text)
    {
        var note = CreatorView.EquipmentAvailabilityLabel(text);
        _lines.AddChild(note);
        var valueFont = value.GetThemeFont("font");
        var noteFont = note.GetThemeFont("font");
        int valueSize = value.GetThemeFontSize("font_size"), noteSize = note.GetThemeFontSize("font_size");
        float valueWidth = valueFont.GetStringSize(value.Text, HorizontalAlignment.Left, -1, valueSize).X;
        float noteWidth = noteFont.GetStringSize(note.Text, HorizontalAlignment.Left, -1, noteSize).X;
        float gap = UiType.Snap(6);
        float x = value.Position.X;
        float baseline = value.Position.Y + Mathf.Floor((value.Size.Y - valueFont.GetHeight(valueSize)) / 2f) + valueFont.GetAscent(valueSize);
        if (x + valueWidth + gap + noteWidth > row.End.X)
        {
            // In a narrow frame the equipment caption can give back its unused column space.
            var captionFont = caption.GetThemeFont("font");
            int captionSize = caption.GetThemeFontSize("font_size");
            float captionEnd = caption.Position.X + captionFont.GetStringSize(caption.Text, HorizontalAlignment.Left, -1, captionSize).X;
            x = Mathf.Max(captionEnd + gap, row.End.X - valueWidth - gap - noteWidth);
            value.Position = new Vector2(x, value.Position.Y);
            value.Size = new Vector2(Mathf.Max(0f, row.End.X - x), value.Size.Y);
        }
        if (x + valueWidth + gap + noteWidth <= row.End.X + 0.5f)
        {
            CreatorView.PlaceEquipmentNote(note, x + valueWidth + gap, baseline, row.End.X);
            return;
        }

        // Equipment is the last wargear line. On a narrower preview use the space above the Perks heading for its note.
        float noteBaseline = Mathf.Min(row.End.Y + R0(9f), _perksHead.Position.Y) - noteFont.GetDescent(noteSize);
        float valueBaseline = Mathf.Min(baseline, noteBaseline - CreatorView.ArmCapHeight(noteFont, noteSize) - 2f - valueFont.GetDescent(valueSize));
        value.VerticalAlignment = VerticalAlignment.Top;
        value.Position = new Vector2(x, valueBaseline - valueFont.GetAscent(valueSize));
        value.Size = new Vector2(value.Size.X, valueFont.GetHeight(valueSize));
        CreatorView.PlaceEquipmentNote(note, x, noteBaseline, row.End.X);
    }

    /// <summary>A board width in page pixels.</summary>
    float R0(float boardPx) => _r is { } R ? R(HostScreens.V(0f, 0f, boardPx, 0f)).Size.X : boardPx;
}
