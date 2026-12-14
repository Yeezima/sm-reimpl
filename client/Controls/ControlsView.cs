using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmClient.Customizer;
using SmSim;

namespace SmClient;

/// <summary>
/// The CONTROLS screen (ui/keybinds; the owner's request 2026-10-31: "add an interface in the menu for players to customize their keybinds. allow them to do it for controller as well."; ours,
/// an added option). Two tabs, Keyboard and Mouse (two bindings per action) and Controller (one). Click an entry (or press A / Enter on it) and then press the new key, mouse button or
/// controller button; Esc cancels (Start on the controller tab); Delete or a right click (X on the controller) clears the entry. An input another action uses asks Swap, Replace or Cancel.
/// A change is saved and applied at once (<see cref="ControlsInput.Use"/>). Fully drivable with the pad (menu focus; LB / RB switch the tab) and with the mouse and keyboard.
/// The bound actions drive the same input bits as before (<see cref="BindingSet.Sample"/>), so the charge and the directional strikes follow them.
/// </summary>
public sealed partial class ControlsView : Control
{
    readonly Action _onBack;
    readonly Control _content;
    readonly VBoxContainer _rows = UiKit.VBox(6);
    readonly ScrollContainer _scroll;
    readonly Label _hint, _status;
    readonly Button _tabKeyboard, _tabController, _reset, _back;
    readonly Dictionary<(BindDevice, GameAction, int), Button> _binds = new();
    /// <summary>camera-flip-1213: the Toggle / Hold pills of the moded actions on the tab shown.</summary>
    readonly Dictionary<GameAction, UiKit.MenuChoice> _modePills = new();
    BindingSet _set = BindingSet.Defaults();
    BindDevice _device = BindDevice.Keyboard;
    (BindDevice Device, GameAction Action, int Slot)? _capture;
    double _captureAt;
    bool _dialogOpen;

    /// <summary>The tab shown.</summary>
    public BindDevice Device => _device;
    /// <summary>The line under the tabs (what the last change did, or why it was refused).</summary>
    public string Status => _status.Text;
    /// <summary>Whether a new binding is being waited for.</summary>
    public bool Capturing => _capture is not null;
    /// <summary>The time after a capture starts in which inputs are ignored (the press that opened the entry), seconds.</summary>
    public const double CaptureGuardSeconds = 0.15;
    /// <summary>Test aid (ui-selftest): a capture is waiting and past <see cref="CaptureGuardSeconds"/>, so the next input binds.</summary>
    public bool CaptureReady => _capture is not null && Time.GetTicksMsec() / 1000.0 - _captureAt >= CaptureGuardSeconds;
    /// <summary>Test aid (ui-selftest): a Swap / Replace / Cancel or reset prompt is open (a capture cannot start).</summary>
    public bool DialogOpen => _dialogOpen;
    /// <summary>The bindings being edited (a copy; every change is already saved and in use).</summary>
    public BindingSet Working => _set;
    public Button TabKeyboard => _tabKeyboard;
    public Button TabController => _tabController;
    public Button ResetButton => _reset;
    public Button BackButton => _back;
    /// <summary>The scrolling list of rows (the layout checks read it).</summary>
    public ScrollContainer List => _scroll;
    /// <summary>The entry button of an action's slot on the tab shown, or null.</summary>
    public Button? BindButton(GameAction action, int slot) => _binds.GetValueOrDefault((_device, action, slot));
    /// <summary>camera-flip-1213: the Toggle / Hold pill of a moded action on the tab shown (SHOULDER FLIP MODE), or null.</summary>
    public UiKit.MenuChoice? ModePill(GameAction action) => _modePills.GetValueOrDefault(action);

    /// <param name="background">What the screen stands on (the in-match dim); null: nothing of its own, the screen behind shows (the front end's background).</param>
    public ControlsView(Action onBack, Control? background = null)
    {
        _onBack = onBack;
        Name = "Controls";
        SetAnchorsPreset(LayoutPreset.FullRect);
        Visible = false;
        if (background is not null) AddChild(background.With(n => n.SetAnchorsPreset(LayoutPreset.FullRect)));
        // ui/overhaul: the panel frame with its title plate; the content sits in the frame's strip and rows area, BACK on the concept's BACK plate.
        _chrome = new PanelChrome("Keybinds");
        AddChild(_chrome);
        var margin = new MarginContainer { Name = "ControlsContent" };
        margin.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(margin);
        _content = margin;
        var root = UiKit.VBox(4);
        margin.AddChild(root);

        _back = UiKit.Button("BACK", () => _onBack(), 190);
        _back.Name = "ControlsBack";
        AddChild(_back);

        var tabs = UiKit.HBox(8);
        var group = new ButtonGroup();
        _tabKeyboard = new Button { Text = UiText.Row("Keyboard & mouse"), ToggleMode = true, ButtonGroup = group, FocusMode = FocusModeEnum.All, CustomMinimumSize = new Vector2(360, UiKit.MinHit), Name = "TabKeyboard", ThemeTypeVariation = Steel.TabType };
        _tabController = new Button { Text = UiText.Row("Controller"), ToggleMode = true, ButtonGroup = group, FocusMode = FocusModeEnum.All, CustomMinimumSize = new Vector2(280, UiKit.MinHit), Name = "TabController", ThemeTypeVariation = Steel.TabType };
        _tabKeyboard.Pressed += () => SetDevice(BindDevice.Keyboard);
        _tabController.Pressed += () => SetDevice(BindDevice.Controller);
        tabs.AddChild(_tabKeyboard);
        tabs.AddChild(_tabController);
        tabs.AddChild(UiKit.Spacer());
        _reset = UiKit.Button("RESET TO DEFAULTS", AskReset, 340, "Puts every binding of this tab back to the game's own");
        _reset.Name = "ControlsReset";
        AddChild(_reset);   // the main action stands in the frame's bottom tray, as on the other pages (placed by PlaceContent)
        UiKit.ChainHorizontal([_tabKeyboard, _tabController, _reset]);
        root.AddChild(tabs);

        _hint = UiKit.Text("", UiKit.CaptionSize, UiKit.Grey, HorizontalAlignment.Left, true);
        _status = UiKit.Text("", UiKit.CaptionSize, UiKit.White, HorizontalAlignment.Left, true);
        _status.Name = "ControlsStatus";
        foreach (var note in new[] { _hint, _status }) { note.AddThemeFontOverride("font", UiKit.NoteFont()); note.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Caption)); }

        _scroll = UiKit.Scroll(_rows);
        _scroll.Name = "ControlsList";
        _scroll.CustomMinimumSize = new Vector2(0, 240);
        root.AddChild(_scroll);
        _scroll.SizeFlagsVertical = SizeFlags.ExpandFill;
        root.AddChild(_hint);
        root.AddChild(_status);
        _chrome.Changed += PlaceContent;
        Resized += PlaceContent;
        PlaceContent();
    }

    readonly PanelChrome _chrome;
    TextureRect? _fade;

    /// <summary>The table fades out over its last 36 px instead of cutting a row in half (Opus review 1); follows the list's rectangle.</summary>
    public override void _Process(double delta)
    {
        if (!Visible) return;
        if (_fade is null)
        {
            var g = new Gradient();
            g.SetColor(0, new Color(0.04f, 0.038f, 0.036f, 0f));
            g.SetColor(1, new Color(0.04f, 0.038f, 0.036f, 1f));
            _fade = new TextureRect
            {
                Name = "TableFade",
                Texture = new GradientTexture2D { Gradient = g, FillFrom = new Vector2(0f, 0f), FillTo = new Vector2(0f, 1f), Width = 4, Height = 64 },
                StretchMode = TextureRect.StretchModeEnum.Scale,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            AddChild(_fade);
        }
        var r = _scroll.GetGlobalRect();
        r.Position -= GlobalPosition;
        _fade.Position = new Vector2(r.Position.X, r.End.Y - 36f);
        _fade.Size = new Vector2(Mathf.Max(0f, r.Size.X - 14f), 36f);
    }

    /// <summary>The content in the frame: the tabs in the strip under the plate, the table and the two note lines in the rows area; BACK at the bottom right.</summary>
    void PlaceContent()
    {
        if (_content is not MarginContainer m || _chrome is null) return;
        var strip = _chrome.Strip; var rows = _chrome.RowsArea;
        if (OS.GetCmdlineUserArgs().Contains("--panel-debug")) GD.Print($"controls place: view {Size} chrome {_chrome.Size} strip {strip} rows {rows} visible {Visible}");
        m.SetAnchorsPreset(LayoutPreset.FullRect);
        m.AddThemeConstantOverride("margin_left", Mathf.RoundToInt(rows.Position.X));
        m.AddThemeConstantOverride("margin_right", Mathf.RoundToInt(Mathf.Max(0f, Size.X - rows.End.X)));
        m.AddThemeConstantOverride("margin_top", Mathf.RoundToInt(strip.Position.Y));
        m.AddThemeConstantOverride("margin_bottom", Mathf.RoundToInt(Mathf.Max(0f, Size.Y - rows.End.Y)));
        SmClient.FrontEnd.ConceptPanelPage.DockBack(_back, Size);
        StylePlates();
    }

    float _platesScale;

    /// <summary>The Options tab art for the two tabs, the kit's tray plate for RESET TO DEFAULTS, one lettering (Opus review 2: no lemon plates with round rivets).</summary>
    void StylePlates()
    {
        float s = _chrome.Scale;
        if (s <= 0f || Mathf.IsEqualApprox(_platesScale, s) || ConceptArt.Get("opt-tab-controls-dark") is null) return;
        _platesScale = s;
        Color light = UiText.Old ? new Color(0.84f, 0.83f, 0.80f) : UiText.Bone, dark = UiText.Old ? new Color(0.10f, 0.06f, 0.02f) : UiText.InkOnGold;   // classic-ui-1210 M1: bone on steel, ink on gold
        void Text(Button b, float size, bool goldRest)
        {
            b.Alignment = HorizontalAlignment.Center; b.ClipText = false;
            b.AddThemeFontOverride("font", UiKit.ConceptFont());
            b.AddThemeFontSizeOverride("font_size", UiType.Px((int)size));
            b.AddThemeConstantOverride("outline_size", 0);
            foreach (var c in new[] { "font_color", "font_hover_color", "font_focus_color" }) b.AddThemeColorOverride(c, goldRest ? dark : light);
            foreach (var c in new[] { "font_pressed_color", "font_hover_pressed_color" }) b.AddThemeColorOverride(c, dark);
            b.AddThemeColorOverride("font_disabled_color", Steel.TextOff);
        }
        foreach (var t in new[] { _tabKeyboard, _tabController })
        {
            t.CustomMinimumSize = new Vector2(t == _tabKeyboard ? 190f * s : 150f * s, _chrome.Strip.Size.Y);
            PaintedButtons.Apply(t, "opt-tab-controls-dark", "opt-tab-controls-gold", new PaintedButtons.Pad(3, 3, 3, 3), new PaintedButtons.Pad(3, 4, 3, 5), s, goldFocus: false, paintedText: false);
            Text(t, UiType.Plate, false);
            if (t.GetThemeStylebox("pressed") is { } goldTab) t.AddThemeStyleboxOverride("focus", goldTab);   // focus is the gold plate: no rectangle outline (Opus review 3)
        }
        var tray = _chrome.Tray;
        _reset.TopLevel = true; _reset.CustomMinimumSize = Vector2.Zero; _reset.Position = tray.Position + GlobalPosition; _reset.Size = tray.Size;
        PaintedButtons.Apply(_reset, "opt-apply-dark", "opt-apply-gold", new PaintedButtons.Pad(3, 4, 3, 4), new PaintedButtons.Pad(3, 4, 3, 5), s, true, paintedText: false, goldRest: false, noGlow: true);
        Text(_reset, UiType.Plate, false);
        _reset.Text = UiText.Row("Reset to defaults");
    }

    // ---- showing ----

    /// <summary>Shows the screen on the tab of the device in use (the controller tab while a pad is the scheme).</summary>
    public void Open(BindDevice? device = null)
    {
        _set = ControlsInput.Bindings.Clone();
        _capture = null;
        Visible = true;
        _status.Text = "";
        if (ControlsInput.LoadNotes.Count > 0) { Say(string.Join(" ", ControlsInput.LoadNotes), true); ControlsInput.LoadNotes.Clear(); }
        SetDevice(device ?? (PadHost.Active ? BindDevice.Controller : BindDevice.Keyboard));
        (_device == BindDevice.Keyboard ? _tabKeyboard : _tabController).FocusLater();
        FocusNodeLater(this);   // camera-flip-1213 screenshot aid: --focus-node Mode_FlipShoulder
    }

    /// <summary>
    /// camera-flip-1213 screenshot aid <c>--focus-node &lt;name&gt;</c> (private-desktop captures have no mouse or pad): 1.5 s after a screen opens, the control of that node name under
    /// <paramref name="root"/> takes the focus as the pad would give it (its list scrolls to it). Once per run.
    /// </summary>
    public static void FocusNodeLater(Node root)
    {
        var args = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(args, "--focus-node");
        if (i < 0 || i + 1 >= args.Length || _focusNodeDone || !root.IsInsideTree()) return;
        string name = args[i + 1];
        root.GetTree().CreateTimer(1.5).Timeout += () =>
        {
            if (_focusNodeDone || !GodotObject.IsInstanceValid(root) || root.FindChild(name, true, false) is not Control c || !c.IsVisibleInTree()) return;
            _focusNodeDone = true;
            c.GrabFocus();
            GD.Print($"focus-node: {name}");
        };
    }
    static bool _focusNodeDone;

    public void Close()
    {
        _capture = null;
        Visible = false;
    }

    void SetDevice(BindDevice device)
    {
        _device = device;
        _capture = null;
        (device == BindDevice.Keyboard ? _tabKeyboard : _tabController).SetPressedNoSignal(true);
        (device == BindDevice.Keyboard ? _tabController : _tabKeyboard).SetPressedNoSignal(false);
        _hint.Text = ""; _hint.Visible = false;   // no explainer text on the page (owner, 2026-11-20): the hint is the tabs' hover hint
        UiTooltip.Attach(_tabKeyboard, "Click an entry, then press the new key or mouse button. Esc cancels. Delete or a right click clears an entry. An input used twice asks what to do. Changes apply at once.");
        UiTooltip.Attach(_tabController, "Press A on an entry, then press the new button or trigger. Esc or Start cancels. X clears the entry. LB / RB switch tabs. The move and look sticks are fixed.");
        BuildRows();
    }

    // ---- rows ----

    void BuildRows()
    {
        foreach (var child in _rows.GetChildren()) { _rows.RemoveChild(child); child.QueueFree(); }
        foreach (var key in _binds.Keys.Where(k => k.Item1 == _device).ToList()) _binds.Remove(key);
        _modePills.Clear();
        var built = new List<(ActionInfo Info, List<Button> Buttons, UiKit.MenuChoice? Pill)>();
        int slots = BindingSet.Slots(_device);
        var head = UiKit.HBox(10);
        // classic-ui-1210 M1: the column heads are the ramp's tags (Oswald capitals, header gold); the group heads its header (Oswald capitals, gold)
        static Label Tag(Label l) { if (!UiText.Old) { l.Text = UiText.Caps(l.Text); l.AddThemeFontOverride("font", UiText.HeadFont); l.AddThemeFontSizeOverride("font_size", UiText.Px(UiText.Role.Tag)); l.AddThemeColorOverride("font_color", UiText.HeaderGold); } return l; }
        head.AddChild(Tag(UiKit.Text("ACTION", UiType.Caption, UiKit.Grey)).With(l => l.SizeFlagsHorizontal = SizeFlags.ExpandFill));
        for (int s = 0; s < slots; s++) head.AddChild(Tag(UiKit.Text(slots == 1 ? "BUTTON" : s == 0 ? "PRIMARY" : "SECONDARY", UiType.Caption, UiKit.Grey, HorizontalAlignment.Center)).With(l => l.CustomMinimumSize = new Vector2(BindWidth, 0)));
        _rows.AddChild(head);
        string group = "";
        Button? first = null;
        foreach (var info in ControlActions.For(_device, ContentExtras.Compiled))
        {
            if (info.Group != group)
            {
                group = info.Group;
                _rows.AddChild(UiKit.Text(UiText.Caps(group), UiType.Value, UiText.Header).With(l => { l.Text = UiText.Caps(group); l.AddThemeFontOverride("font", UiKit.TitleFace()); }).With(l => l.CustomMinimumSize = new Vector2(0, 36)));
            }
            var row = UiKit.HBox(10);
            row.AddChild(UiKit.Text(UiText.Row(info.Label), UiType.Value, UiText.Bone).With(l => { UiKit.TextKind(l, "description"); /* an action's own name */ l.SizeFlagsHorizontal = SizeFlags.ExpandFill; l.VerticalAlignment = VerticalAlignment.Center; l.ClipText = true; l.CustomMinimumSize = new Vector2(200, 0); l.TooltipText = info.Label; l.MouseFilter = MouseFilterEnum.Pass; }));
            var buttons = new List<Control>();
            for (int s = 0; s < slots; s++)
            {
                int slot = s;
                var action = info.Action;
                var b = new Button { Text = "", FocusMode = FocusModeEnum.All, CustomMinimumSize = new Vector2(BindWidth, UiKit.MinHit), ClipText = true, ThemeTypeVariation = Steel.TabType, Name = $"Bind_{info.Action}_{slot}",
                    TooltipText = "Click, then press the new input. Delete or a right click clears it." };
                b.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Value));   // ui/text-scale: a table cell is the value level
                b.Pressed += () => BeginCapture(action, slot);
                b.GuiInput += ev => { if (ev is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right } && _capture is null) { Accept(); ClearBinding(action, slot); } };
                row.AddChild(b);
                buttons.Add(b);
                _binds[(_device, action, slot)] = b;
                first ??= b;
            }
            UiKit.ChainHorizontal(buttons);
            _rows.AddChild(row);
            UiKit.MenuChoice? pill = null;
            if (info.HasMode)
            {
                // camera-flip-1213 (owner-approved mockup): the action's Toggle / Hold choice on its own row under it, the Options' arrow pill in the PRIMARY / BUTTON column at the plates' x and width;
                // one setting for both tabs (it belongs to the action). Left / right step it, A / Enter / a click step on, the pill's left arrow steps back.
                var modeRow = UiKit.HBox(10);
                modeRow.AddChild(UiKit.Text(UiText.Row(info.ModeLabel!), UiType.Value, UiText.Bone).With(l => { UiKit.TextKind(l, "description"); l.SizeFlagsHorizontal = SizeFlags.ExpandFill; l.VerticalAlignment = VerticalAlignment.Center; l.ClipText = true; l.CustomMinimumSize = new Vector2(200, 0); l.TooltipText = info.ModeLabel!; l.MouseFilter = MouseFilterEnum.Pass; }));
                pill = NewModePill(info.Action);
                modeRow.AddChild(pill);
                for (int s = 1; s < slots; s++) modeRow.AddChild(new Control { CustomMinimumSize = new Vector2(BindWidth, 0), MouseFilter = MouseFilterEnum.Ignore });   // the SECONDARY column stays empty
                _rows.AddChild(modeRow);
                _modePills[info.Action] = pill;
            }
            built.Add((info, buttons.OfType<Button>().ToList(), pill));
        }
        // camera-flip-1213: the explicit neighbours round a mode row (down from either plate of the action to its pill, from the pill to the next action's first plate; up from the pill to the
        // action's first plate, from the next action's second plate to the action's second, past the empty cell).
        for (int i = 0; i < built.Count; i++)
        {
            if (built[i].Pill is not { } p) continue;
            var above = built[i].Buttons;
            foreach (var b in above) b.FocusNeighborBottom = b.GetPathTo(p);
            if (above.Count > 0) p.FocusNeighborTop = p.GetPathTo(above[0]);
            if (i + 1 < built.Count && built[i + 1].Buttons is { Count: > 0 } below)
            {
                p.FocusNeighborBottom = p.GetPathTo(below[0]);
                for (int s = 1; s < below.Count && s < above.Count; s++) below[s].FocusNeighborTop = below[s].GetPathTo(above[s]);
                below[0].FocusNeighborTop = below[0].GetPathTo(p);
            }
            p.FocusNeighborLeft = p.GetPathTo(p); p.FocusNeighborRight = p.GetPathTo(p);   // left / right change the value, never move the focus
        }
        // What cannot be rebound, so nobody looks for it.
        _rows.AddChild(UiKit.Text(UiText.Caps("Fixed"), UiType.Value, UiText.Old ? UiKit.Gold : UiText.Header).With(l => { l.Text = UiText.Caps("Fixed"); if (!UiText.Old) l.AddThemeFontOverride("font", UiKit.TitleFace()); }).With(l => l.CustomMinimumSize = new Vector2(0, 36)));   // M1 review repairs: the group heads' header style
        var fixedRows = _device == BindDevice.Keyboard
            ? new[] { ("Look", "Mouse"), ("Turn (keyboard)", "Left / Right arrows"), ("Game menu", "Esc"), ("Info overlay", "F1"), ("Fullscreen", "F11") }
            : new[] { ("Move", "Left stick"), ("Look", "Right stick"), ("Game menu", "Start") };
        foreach (var (label, value) in fixedRows)
        {
            var row = UiKit.HBox(10);
            row.AddChild(UiKit.Text(UiText.Row(label), UiType.Value, UiKit.Grey).With(l => l.SizeFlagsHorizontal = SizeFlags.ExpandFill));   // Title Case beside the bindable rows (M1 review repairs)
            row.AddChild(UiKit.Text(value, UiType.Value, UiKit.Grey, HorizontalAlignment.Center).With(l => l.CustomMinimumSize = new Vector2(BindWidth, 0)));
            _rows.AddChild(row);
        }
        RefreshTexts();
    }

    const int BindWidth = 330;

    /// <summary>camera-flip-1213: the Toggle / Hold pill of a moded action (the Options' painted arrow pill at the bind plates' width; white value at rest, gold and a centred gold ring under the focus).</summary>
    UiKit.MenuChoice NewModePill(GameAction action)
    {
        var info = ControlActions.Info(action);
        var pill = new UiKit.MenuChoice("", ["TOGGLE", "HOLD"], (int)_set.Mode(action), i => SetMode(action, (ActionMode)i),
            "Toggle: each press flips the camera to the other shoulder. Hold: the camera is on the left shoulder only while the input is held. One setting for the keyboard and the controller.")
        { Name = $"Mode_{action}" };
        float s = _chrome.Scale > 0f ? _chrome.Scale : 1f;
        pill.ConceptPitch = UiKit.MinHit / s;
        pill.FixedPill = true;
        pill.FocusRing = true;
        pill.UseConcept(s, 0f, BindWidth);
        pill.IdleValueColour = UiKit.White;
        pill.CustomMinimumSize = new Vector2(BindWidth, UiKit.MinHit);
        pill.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        return pill;
    }

    /// <summary>Sets a moded action's Toggle / Hold choice (the pill, or a test), saves and applies it.</summary>
    public void SetMode(GameAction action, ActionMode mode)
    {
        if (!_set.SetMode(action, mode)) return;
        Commit($"{ControlActions.Info(action).ModeLabel}: {mode}.");
    }

    void RefreshTexts()
    {
        foreach (var ((device, action, slot), button) in _binds)
        {
            if (device != _device) continue;
            bool waiting = _capture is { } c && c.Device == device && c.Action == action && c.Slot == slot;
            button.Text = waiting ? UiText.Small(device == BindDevice.Keyboard ? "Press a key..." : "Press a button...") : UiText.AsWritten(BindingSet.Display(_set.Get(device, action, slot)));
            button.AddThemeColorOverride("font_color", waiting ? UiKit.Gold : (_set.Get(device, action, slot) is null ? UiKit.Grey : UiKit.White));
            button.AddThemeColorOverride("font_hover_color", UiKit.Gold);
        }
        foreach (var (action, pill) in _modePills) if (pill.Index != (int)_set.Mode(action)) pill.SetIndex((int)_set.Mode(action));   // camera-flip-1213: RESET TO DEFAULTS puts it back to Toggle
    }

    void Say(string text, bool problem = false)
    {
        _status.Text = UiText.AsWritten(text);
        _status.AddThemeColorOverride("font_color", problem ? UiKit.LightRed : UiKit.White);
    }

    // ---- capturing ----

    /// <summary>Waits for the new input of an entry (the entry button, or a test).</summary>
    public void BeginCapture(GameAction action, int slot)
    {
        if (_dialogOpen) return;
        _capture = (_device, action, slot);
        _captureAt = Time.GetTicksMsec() / 1000.0;
        Say($"{ControlActions.Info(action).Label}: press the new {(_device == BindDevice.Keyboard ? "key or mouse button" : "button or trigger")}. {(_device == BindDevice.Keyboard ? "Esc" : "Esc or Start")} cancels.");
        RefreshTexts();
    }

    public override void _Input(InputEvent e)
    {
        if (!IsVisibleInTree() || _dialogOpen) return;
        if (_capture is { } capture) { CaptureEvent(e, capture); return; }
        if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Delete or Key.Backspace } && FocusedBind() is { } at) { Accept(); ClearBinding(at.Action, at.Slot); return; }
        if (PadHost.IsBack(e)) { Accept(); _onBack(); return; }
        if (e is InputEventJoypadButton { Pressed: true } pad)
        {
            switch (pad.ButtonIndex)
            {
                case JoyButton.LeftShoulder: SetDevice(BindDevice.Keyboard); (_tabKeyboard).FocusLater(); break;
                case JoyButton.RightShoulder: SetDevice(BindDevice.Controller); (_tabController).FocusLater(); break;
                case JoyButton.X: if (FocusedBind() is { } x) ClearBinding(x.Action, x.Slot); break;
                case JoyButton.Start: break;   // the creator's Save is not for this screen
                default: return;
            }
            Accept();
        }
    }

    void Accept() => GetViewport().SetInputAsHandled();

    (GameAction Action, int Slot)? FocusedBind()
    {
        var owner = GetViewport().GuiGetFocusOwner();
        foreach (var (key, b) in _binds) if (key.Item1 == _device && b == owner) return (key.Item2, key.Item3);
        return null;
    }

    void CaptureEvent(InputEvent e, (BindDevice Device, GameAction Action, int Slot) capture)
    {
        bool bindable = e is InputEventKey or InputEventMouseButton or InputEventJoypadButton;
        if (bindable) Accept();   // nothing under the screen sees what is being bound (releases included)
        if (Time.GetTicksMsec() / 1000.0 - _captureAt < CaptureGuardSeconds) return;   // the press that opened the entry
        if (e is InputEventKey { Pressed: true, PhysicalKeycode: Key.Escape } || e is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.Start } && capture.Device == BindDevice.Controller
            || e is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.B } && capture.Device == BindDevice.Keyboard)   // B is bindable on the controller tab only; on the keyboard tab it cancels like Esc
        {
            _capture = null;
            Say("Cancelled.");
            RefreshTexts();
            BindButton(capture.Action, capture.Slot)?.FocusLater();
            return;
        }
        string? input = capture.Device == BindDevice.Keyboard ? ControlsInput.KeyboardInputOf(e) : ControlsInput.PadInputOf(e);
        if (input is null) return;
        Accept();
        _capture = null;
        Resolve(capture.Device, capture.Action, capture.Slot, input);
    }

    /// <summary>Screenshot aid (<c>--controls-conflict</c>): presses the input of the grenade (the first bound one) for Reload, so the conflict prompt shows. Nothing is changed until a choice.</summary>
    public void DemoConflict()
    {
        string? used = _set.Get(_device, GameAction.Grenade, 0);
        if (used is not null) Resolve(_device, GameAction.Reload, 0, used);
    }

    void Resolve(BindDevice device, GameAction action, int slot, string input)
    {
        var info = ControlActions.Info(action);
        if (BindingSet.Reserved(device, input) is { } why) { Say(why, true); RefreshTexts(); BindButton(action, slot)?.FocusLater(); return; }
        if (_set.Get(device, action, slot) == input) { Say($"{info.Label} is already {BindingSet.Display(input)}."); RefreshTexts(); BindButton(action, slot)?.FocusLater(); return; }
        if (_set.FindConflict(device, action, slot, input) is { } other)
        {
            string otherLabel = ControlActions.Info(other.Action).Label;
            string old = BindingSet.Display(_set.Get(device, action, slot));
            string name = BindingSet.Display(input);
            Say($"{name} is already used for {otherLabel}.", true);
            RefreshTexts();
            _dialogOpen = true;
            UiKit.Dialog.Open(_content, this, device == BindDevice.Keyboard ? "Input already in use" : "Button already in use",
                $"{name} is already {otherLabel}.\n\nSwap: {otherLabel} takes {(old == "-" ? "nothing" : old)}, {info.Label} takes {name}.{AlsoMoves(device, action, slot, input, ConflictChoice.Swap, other.Action)}\nReplace: {otherLabel} is left unbound.{AlsoMoves(device, action, slot, input, ConflictChoice.Replace, other.Action)}",
                ["Swap", "Replace", "Cancel"], i =>
                {
                    _dialogOpen = false;
                    if (i == 0) Apply(device, action, slot, input, ConflictChoice.Swap);
                    else if (i == 1) Apply(device, action, slot, input, ConflictChoice.Replace);
                    else { Say("Cancelled."); BindButton(action, slot)?.FocusLater(); }
                }, 2);
            return;
        }
        Apply(device, action, slot, input, ConflictChoice.Replace);
    }

    void Apply(BindDevice device, GameAction action, int slot, string input, ConflictChoice choice)
    {
        var info = ControlActions.Info(action);
        var before = _set.Clone();
        if (!_set.Assign(device, action, slot, input, choice)) { Say("That input cannot be used here.", true); return; }
        string note = $"{info.Label}: {BindingSet.Display(input)}.";
        // camera-flip-1213 (review N2, recheck R3): every other action the change moved or cleared is named, only rows this screen shows (a profile without added content has no Orbital strike row).
        foreach (var (label, now) in Changed(before, _set, device, action, slot, null))
            note += now is not null ? $" {label} now {BindingSet.Display(now)}." : $" {label} is unbound.";
        Commit(note);
        BindButton(action, slot)?.FocusLater();
    }

    /// <summary>The shown rows (other than this slot and <paramref name="skip"/>) whose binding differs between two sets: (label, new input or null).</summary>
    static IEnumerable<(string Label, string? Now)> Changed(BindingSet before, BindingSet after, BindDevice device, GameAction action, int slot, GameAction? skip)
    {
        foreach (var other in ControlActions.For(device, ContentExtras.Compiled))
            for (int s = 0; s < BindingSet.Slots(device); s++)
                if (!(other.Action == action && s == slot) && other.Action != skip && before.Get(device, other.Action, s) != after.Get(device, other.Action, s))
                    yield return (other.Label, after.Get(device, other.Action, s));
    }

    /// <summary>Recheck R3: the dialog's clause for the other shown actions a choice would also move or clear (the shoulder flip and the orbital strike share D-pad left and move together).</summary>
    string AlsoMoves(BindDevice device, GameAction action, int slot, string input, ConflictChoice choice, GameAction named)
    {
        var preview = _set.Clone();
        if (!preview.Assign(device, action, slot, input, choice)) return "";
        string text = "";
        foreach (var (label, now) in Changed(_set, preview, device, action, slot, named))
            text += now is not null ? $" {label} moves to {BindingSet.Display(now)} too." : $" {label} is left unbound too.";
        return text;
    }

    void ClearBinding(GameAction action, int slot)
    {
        if (_set.Get(_device, action, slot) is null) { Say("Already empty."); return; }
        _set.Clear(_device, action, slot);
        Commit($"{ControlActions.Info(action).Label}: cleared.");
        BindButton(action, slot)?.FocusLater();
    }

    /// <summary>Applies and saves the edited set, then shows <paramref name="note"/> (or the save error).</summary>
    void Commit(string note)
    {
        string? error = ControlsInput.Use(_set.Clone());
        if (error is not null) Say(note + " " + error, true); else Say(note);
        RefreshTexts();
    }

    // ---- reset ----

    void AskReset()
    {
        if (_dialogOpen) return;
        string tab = _device == BindDevice.Keyboard ? "keyboard and mouse" : "controller";
        _dialogOpen = true;
        UiKit.Dialog.Open(_content, this, "Reset to defaults?", $"Every {tab} binding goes back to the game's own, and Shoulder Flip Mode to Toggle.", ["Reset", "Cancel"], i =>
        {
            _dialogOpen = false;
            if (i == 0) ResetDevice();
            else _reset.FocusLater();
        }, 1);
    }

    /// <summary>Puts the tab shown back to the defaults and saves (the RESET TO DEFAULTS button after its confirmation).</summary>
    public void ResetDevice()
    {
        _set.ResetDevice(_device);
        Commit(_device == BindDevice.Keyboard ? "Keyboard and mouse: defaults restored." : "Controller: defaults restored.");
        _reset.FocusLater();
    }
}
