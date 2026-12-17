using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmClient.Customizer;
using SmClient.Customizer.Model;

namespace SmClient.FrontEnd;

/// <summary>
/// crosshair-1201 (owner decisions 2026-12-01; mockup r2 approved, images 01a to 01f, 02, 03a/03b): the Options menu's CROSSHAIR tab. On the left a fixed live preview of the crosshair at its true size over a
/// game frame (with an "enemy under crosshair" toggle), the share code and COPY / PASTE; on the right the 27 rows in one scrolling column, the weapon type at the top. A row that does nothing for the chosen
/// style stays in place, greyed and not focusable (<see cref="CrosshairRows"/>, sheet 01f). Every colour row has a CUSTOM... chip that opens the shared <see cref="ColourPicker"/> over the rows (Enter / A on
/// the row opens it too). Changes apply at once, are saved with the other options and are covered by REVERT, like every other tab. The tab strip is the HUD work's six tabs (Dev B; CROSSHAIR is the last);
/// <c>--options-tab crosshair</c> opens the Options on this page (screenshot aid).
/// </summary>
public sealed partial class OptionsView
{
    static readonly string[] XhTypeNames = ["ALL WEAPONS", "PISTOLS", "RIFLES", "HEAVIES"];
    static readonly string[] XhStyleNames = ["ORIGINAL", "DOT", "CROSS", "T-STYLE", "RED DOT"];
    static readonly string[] XhScopedNames = ["HIDDEN", "SCOPE CENTRE", "OVER SCOPE"];
    static readonly string[] XhTintNames = ["OFF", "RED", "ORANGE", "YELLOW", "MAGENTA", "CYAN", "CUSTOM"];
    static readonly string[] XhHitNames = ["ORIGINAL", "COLOUR", "OFF"];
    /// <summary>The crosshair colour row's presets (the mockup's swatches), then CUSTOM.</summary>
    static readonly (string Name, uint Colour)[] XhColours = [("GREEN", 0x00FF00FF), ("WHITE", 0xFFFFFFFF), ("RED", 0xFF2418FF), ("YELLOW", 0xFFE600FF), ("CYAN", 0x00E5FFFF), ("MAGENTA", 0xFF00E6FF), ("ORANGE", 0xFF8A00FF)];
    static readonly (string Name, uint Colour)[] XhOutlineColours = [("BLACK", 0x000000FF), ("WHITE", 0xFFFFFFFF), ("RED", 0xFF2418FF), ("GREEN", 0x00FF00FF), ("YELLOW", 0xFFE600FF), ("CYAN", 0x00E5FFFF), ("MAGENTA", 0xFF00E6FF)];

    CrosshairWeaponType _xhType = CrosshairWeaponType.All;
    bool _xhEnemy;
    Control? _xhPanel;
    CrosshairPreview? _xhPreview;
    Label? _xhPreviewCaption, _xhShareCaption;
    LineEdit? _xhCode;
    Button? _xhCopy, _xhPaste, _xhEnemyToggle;
    ColourPicker? _picker;
    readonly List<XhRow> _xhRows = new();

    /// <summary>One row of the tab: its place in the table, its control, how it shows the current value, and its colour chip (colour rows).</summary>
    sealed record XhRow(CrosshairRow Row, Control Control, Action Show, Button? Chip = null, ColorRect? Swatch = null, Func<uint?>? ChipColour = null);

    CrosshairOptions XO => O.Crosshair;
    /// <summary>The look the page shows: the chosen weapon type's (the main one while the type is "same as main").</summary>
    CrosshairLook XL => XO.For(_xhType);
    bool XhSame => XO.SameAsMain(_xhType);

    /// <summary>The picker, made the first time a colour row opens it (the HUD tab's team colours open the same one: OptionsView.Hud.cs).</summary>
    public ColourPicker Picker
    {
        get
        {
            if (_picker is not null) return _picker;
            _picker = new ColourPicker(() => _services.Settings.Recent, c => _services.UpdateSettings(x => x with { RecentColours = ColourValue.WriteRecent(ColourValue.PushRecent(x.Recent, c)) }));
            AddChild(_picker);
            _picker.VisibilityChanged += () => { if (_picker is { Visible: false }) { _list.Visible = true; Place(); } };
            return _picker;
        }
    }

    /// <summary>Screenshot aid: <c>--options-tab crosshair</c> opens the Options on this tab (null: the last tab).</summary>
    static bool _startTabUsed;

    static string? StartTabFromArgs()
    {
        if (_startTabUsed) return null;
        _startTabUsed = true;
        var args = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(args, "--options-tab");
        return i >= 0 && i + 1 < args.Length && args[i + 1].Equals("crosshair", StringComparison.OrdinalIgnoreCase) ? Crosshair : null;
    }

    void SetXh(Func<CrosshairOptions, CrosshairOptions> change) { Set(x => x.WithCrosshair(change(x.Crosshair))); RefreshXh(); }

    /// <summary>Changes the shown type's look (nothing while it is "same as main": its rows rest).</summary>
    void SetLook(Func<CrosshairLook, CrosshairLook> change)
    {
        if (_xhType != CrosshairWeaponType.All && XhSame) return;
        var t = _xhType;
        SetXh(o => o.With(t, change(o.For(t)).Clamped()));
    }

    // ---- building ----

    void BuildCrosshair()
    {
        _xhRows.Clear();
        EnsureCrosshairPanel();
        XhChoice(CrosshairRow.WeaponType, "Weapon type", XhTypeNames, () => (int)_xhType, i => { _xhType = (CrosshairWeaponType)i; RefreshXh(); },
            "Pick a weapon type to give it its own crosshair; ALL WEAPONS is the main one. Pistols: bolt pistol, plasma pistol, True Grit bolter. Rifles: bolter, storm bolter, Stalker, plasma gun, melta, launcher. Heavies: heavy bolter, lascannon, plasma cannon, autocannon.");
        XhChoice(CrosshairRow.SameAsMain, "Same as main", OffOn, () => XhSame ? 1 : 0, i => { var t = _xhType; SetXh(o => o.WithSameAsMain(t, i == 1)); }, "ON: this weapon type shows the main crosshair. OFF: it has its own, starting as a copy of the main one.");
        XhChoice(CrosshairRow.Style, "Style", XhStyleNames, () => (int)XL.Style, i => SetLook(l => l.WithStyle((CrosshairStyle)i)),
            "ORIGINAL is the game's own reticle (only its opacity changes). DOT, CROSS, T-STYLE (a cross with no top arm) and RED DOT (a dot with a glow) are drawn sharp at any resolution.");
        XhColour(CrosshairRow.Colour, "Colour", "Crosshair colour", XhColours, false, () => XL.Colour, c => SetLook(l => l with { Colour = c!.Value }));
        XhSlider(CrosshairRow.Opacity, "Opacity", CrosshairLook.MinOpacity, 1, CrosshairLook.OpacityStep, () => XL.Opacity, v => SetLook(l => l with { Opacity = (float)v }), Percent, "OpacitySlider");
        XhSlider(CrosshairRow.Size, "Size", CrosshairLook.MinSize, CrosshairLook.MaxSize, 1, () => XL.Size, v => SetLook(l => l with { Size = (int)v }), Px, "SizeSlider",
            "Pixels at 1080p, scaled with the window's height. DOT and RED DOT: the diameter. CROSS: the arms' length (rests while PER-ARM LENGTH is on).");
        XhSlider(CrosshairRow.Thickness, "Thickness", CrosshairLook.MinThickness, CrosshairLook.MaxThickness, 1, () => XL.Thickness, v => SetLook(l => l with { Thickness = (int)v }), Px, "ThicknessSlider");
        XhSlider(CrosshairRow.Gap, "Gap", CrosshairLook.MinGap, CrosshairLook.MaxGap, 1, () => XL.Gap, v => SetLook(l => l with { Gap = (int)v }), Px, "GapSlider");
        XhSlider(CrosshairRow.Rotation, "Rotation", 0, CrosshairLook.MaxRotation, 1, () => XL.Rotation, v => SetLook(l => l with { Rotation = (int)v }), v => $"{v:F0}°", "RotationSlider", "0 to 90 degrees: 45 makes an X.");
        XhChoice(CrosshairRow.PerArm, "Per-arm length", OffOn, () => XL.PerArm ? 1 : 0, i => SetLook(l => l with { PerArm = i == 1 }), "Each arm gets its own length (0 hides it): chevrons, drop marks, wings.");
        XhSlider(CrosshairRow.TopArm, "Top arm", CrosshairLook.MinArm, CrosshairLook.MaxArm, 1, () => XL.Top, v => SetLook(l => l with { Top = (int)v }), Px, "TopArmSlider");
        XhSlider(CrosshairRow.BottomArm, "Bottom arm", CrosshairLook.MinArm, CrosshairLook.MaxArm, 1, () => XL.Bottom, v => SetLook(l => l with { Bottom = (int)v }), Px, "BottomArmSlider");
        XhSlider(CrosshairRow.LeftArm, "Left arm", CrosshairLook.MinArm, CrosshairLook.MaxArm, 1, () => XL.Left, v => SetLook(l => l with { Left = (int)v }), Px, "LeftArmSlider");
        XhSlider(CrosshairRow.RightArm, "Right arm", CrosshairLook.MinArm, CrosshairLook.MaxArm, 1, () => XL.Right, v => SetLook(l => l with { Right = (int)v }), Px, "RightArmSlider");
        XhChoice(CrosshairRow.Outline, "Outline", OffOn, () => XL.Outline ? 1 : 0, i => SetLook(l => l with { Outline = i == 1 }));
        XhSlider(CrosshairRow.OutlineThickness, "Outline thickness", CrosshairLook.MinOutline, CrosshairLook.MaxOutline, 1, () => XL.OutlineThickness, v => SetLook(l => l with { OutlineThickness = (int)v }), Px, "OutlineThicknessSlider");
        XhColour(CrosshairRow.OutlineColour, "Outline colour", "Outline colour", XhOutlineColours, false, () => XL.OutlineColour, c => SetLook(l => l with { OutlineColour = c!.Value }));
        XhSlider(CrosshairRow.OutlineOpacity, "Outline opacity", CrosshairLook.MinOpacity, 1, CrosshairLook.OpacityStep, () => XL.OutlineOpacity, v => SetLook(l => l with { OutlineOpacity = (float)v }), Percent, "OutlineOpacitySlider");
        XhChoice(CrosshairRow.CentreDot, "Centre dot", OffOn, () => XL.CentreDot ? 1 : 0, i => SetLook(l => l with { CentreDot = i == 1 }));
        XhColour(CrosshairRow.DotColour, "Dot colour", "Dot colour", XhColours, true, () => XL.DotColour, c => SetLook(l => l with { DotColour = c }));
        XhSlider(CrosshairRow.DotSize, "Dot size", CrosshairLook.MinDot, CrosshairLook.MaxDot, 1, () => XL.DotSize, v => SetLook(l => l with { DotSize = (int)v }), Px, "DotSizeSlider");
        XhSlider(CrosshairRow.DotOpacity, "Dot opacity", CrosshairLook.MinOpacity, 1, CrosshairLook.OpacityStep, () => XL.DotOpacity, v => SetLook(l => l with { DotOpacity = (float)v }), Percent, "DotOpacitySlider");
        XhChoice(CrosshairRow.FollowSpread, "Follow spread", OffOn, () => XL.FollowSpread ? 1 : 0, i => SetLook(l => l with { FollowSpread = i == 1 }), "The cross's gap widens with the weapon's spread, like the game's own reticle. The dots never move.");
        XhTint();
        XhHit();
        XhSlider(CrosshairRow.HitMarkerSize, "Hit marker size", CrosshairLook.MinHitSize, CrosshairLook.MaxHitSize, CrosshairLook.HitSizeStep, () => XL.HitSize, v => SetLook(l => l with { HitSize = (int)v }), v => $"{v:F0}%", "HitMarkerSizeSlider");
        XhChoice(CrosshairRow.WhileScoped, "While scoped", XhScopedNames, () => (int)XL.Scoped, i => SetLook(l => l with { Scoped = (CrosshairScoped)i }),
            "The Stalker and Lascannon scopes. HIDDEN: the scope's own reticle. SCOPE CENTRE: your crosshair in place of the scope's centre (the Stalker keeps its inner circle, the Lascannon its four ticks). OVER SCOPE: your crosshair over the whole scope.");
        RefreshXh();
        if (!_shotsStarted) RunCrosshairShots();
    }

    static string Px(double v) => $"{v:F0}";

    void Register(XhRow row) { _xhRows.Add(row); Add(row.Control); }

    void XhChoice(CrosshairRow row, string label, string[] values, Func<int> get, Action<int> set, string? tip = null)
    {
        var c = new UiKit.MenuChoice(label, values, get(), set, tip);
        c.Name = "Xh" + row;
        Register(new XhRow(row, c, () => c.SetIndex(get())));
    }

    void XhSlider(CrosshairRow row, string label, double min, double max, double step, Func<double> get, Action<double> set, Func<double, string> format, string name, string? tip = null)
    {
        var s = new UiKit.MenuSlider(label, min, max, step, get(), format, set, "Xh" + name, tip);
        Register(new XhRow(row, s, () => s.SetValueQuiet(get(), format(get()))));
    }

    /// <summary>A colour row: the presets (and AS LINES for the dot), then CUSTOM; its chip opens the picker, as do Enter / A on the row and stepping onto CUSTOM.</summary>
    void XhColour(CrosshairRow row, string label, string title, (string Name, uint Colour)[] presets, bool asLines, Func<uint?> get, Action<uint?> set)
    {
        var names = (asLines ? new[] { "AS LINES" } : []).Concat(presets.Select(p => p.Name)).Append("CUSTOM").ToArray();
        int IndexOf(uint? c) => c is null ? 0 : Array.FindIndex(presets, p => p.Colour == c) is int i and >= 0 ? i + (asLines ? 1 : 0) : names.Length - 1;
        UiKit.MenuChoice? choice = null;
        void Open() => OpenPicker(title, get() ?? XL.Colour, c => set(c), () => choice?.SetIndex(IndexOf(get())));
        choice = new UiKit.MenuChoice(label, names, IndexOf(get()), i =>
        {
            if (i == names.Length - 1) { Open(); return; }
            set(asLines && i == 0 ? null : presets[i - (asLines ? 1 : 0)].Colour);
        });
        choice.Name = "Xh" + row;
        choice.OnAccept = () => { if (!choice.Disabled) Open(); return true; };
        var (chip, swatch) = ColourChip(choice, Open);
        Register(new XhRow(row, choice, () => choice.SetIndex(IndexOf(get())), chip, swatch, get));
    }

    /// <summary>ENEMY TINT: OFF, the five presets, CUSTOM (the chip's colour).</summary>
    void XhTint()
    {
        UiKit.MenuChoice? choice = null;
        void Open() => OpenPicker("Enemy tint", XL.TintValue ?? XL.TintColour, c => SetLook(l => l with { Tint = CrosshairTint.Custom, TintColour = c }), () => choice?.SetIndex((int)XL.Tint));
        choice = new UiKit.MenuChoice("Enemy tint", XhTintNames, (int)XL.Tint, i => { if ((CrosshairTint)i == CrosshairTint.Custom) Open(); else SetLook(l => l with { Tint = (CrosshairTint)i }); },
            "The colour your crosshair turns with an enemy under it. OFF keeps its own colour.");
        choice.Name = "Xh" + CrosshairRow.EnemyTint;
        choice.OnAccept = () => { if (!choice.Disabled) Open(); return true; };
        var (chip, swatch) = ColourChip(choice, Open);
        Register(new XhRow(CrosshairRow.EnemyTint, choice, () => choice.SetIndex((int)XL.Tint), chip, swatch, () => XL.TintValue ?? XL.TintColour));
    }

    /// <summary>HIT MARKER: ORIGINAL (the game's), COLOUR (four ticks in the chip's colour; a kill stays red, a headshot warm), OFF.</summary>
    void XhHit()
    {
        UiKit.MenuChoice? choice = null;
        void Open() => OpenPicker("Hit marker colour", XL.HitColour, c => SetLook(l => l with { HitMarker = CrosshairHitMarker.Colour, HitColour = c }), () => choice?.SetIndex((int)XL.HitMarker));
        choice = new UiKit.MenuChoice("Hit marker", XhHitNames, (int)XL.HitMarker, i => SetLook(l => l with { HitMarker = (CrosshairHitMarker)i }),
            "ORIGINAL: the game's own marker. COLOUR: four ticks in your colour (a kill stays red, a headshot warm). OFF: none.");
        choice.Name = "Xh" + CrosshairRow.HitMarker;
        choice.OnAccept = () => { if (!choice.Disabled) Open(); return true; };
        var (chip, swatch) = ColourChip(choice, Open);
        Register(new XhRow(CrosshairRow.HitMarker, choice, () => choice.SetIndex((int)XL.HitMarker), chip, swatch, () => XL.HitColour));
    }

    /// <summary>The colour swatch in a row's pill and its CUSTOM... chip (placed by <see cref="StyleCrosshairRows"/>).</summary>
    (Button Chip, ColorRect Swatch) ColourChip(UiKit.MenuChoice row, Action open)
    {
        var swatch = new ColorRect { Name = "Swatch", MouseFilter = MouseFilterEnum.Ignore };
        row.AddChild(swatch);
        var chip = UiKit.SteelButton("CUSTOM...", () => { if (!row.Disabled) open(); }, "Any colour: the colour picker", "CustomChip");
        chip.FocusMode = FocusModeEnum.None;   // the row's Enter / A opens the picker from the keyboard and the pad
        row.AddChild(chip);
        return (chip, swatch);
    }

    void OpenPicker(string title, uint current, Action<uint> set, Action cancelled)
    {
        var picker = Picker;
        var focus = GetViewport().GuiGetFocusOwner();
        uint before = current;
        _list.Visible = false;   // the picker opens over the rows column
        picker.Position = _list.Position; picker.Size = new Vector2(_list.Size.X, Mathf.Max(_list.Size.Y, _xhPanel?.Size.Y ?? 0f));
        picker.Open(title, current, c => set(c), c => { set(c); focus?.FocusLater(); }, () => { set(before); cancelled(); focus?.FocusLater(); });
    }

    /// <summary>Shows every row's value and whether it is live (sheet 01f), the preview, the caption and the share code.</summary>
    void RefreshXh()
    {
        if (Tab != Crosshair) return;
        var look = XL; bool same = XhSame;
        foreach (var r in _xhRows)
        {
            r.Show();
            bool live = CrosshairRows.Live(r.Row, look, _xhType, same);
            switch (r.Control)
            {
                case UiKit.MenuChoice c: c.SetDisabled(!live); c.FocusMode = live ? FocusModeEnum.All : FocusModeEnum.None; break;
                case UiKit.MenuSlider s: s.SetDisabled(!live); break;
            }
            if (r.Chip is { } chip) { chip.Disabled = !live; chip.Modulate = live ? Colors.White : new Color(1f, 1f, 1f, 0.45f); }
            if (r.Swatch is { } sw && r.ChipColour is { } cc)
            {
                uint? c = cc();
                sw.Visible = c is not null || r.Row == CrosshairRow.DotColour;
                var shown = c ?? look.Colour;
                sw.Color = SmClient.Hud.ToColor(ColourValue.WithAlpha(shown, 255)) * (live ? Colors.White : new Color(0.55f, 0.55f, 0.55f));
                if (r.Row == CrosshairRow.HitMarker) sw.Visible = look.HitMarker == CrosshairHitMarker.Colour;
                if (r.Row == CrosshairRow.EnemyTint) sw.Visible = look.Tint != CrosshairTint.Off;
            }
        }
        if (_xhPreviewCaption is not null) _xhPreviewCaption.Text = "LIVE PREVIEW: " + XhTypeNames[(int)_xhType];
        if (_xhCode is not null && !_xhCode.HasFocus()) _xhCode.Text = CrosshairShareCode.Encode(XO.Main);
        if (_xhEnemyToggle is not null) _xhEnemyToggle.Text = UiText.Row(_xhEnemy ? "Enemy under crosshair: on" : "Enemy under crosshair: off");   // M1 review repairs: a toggle's words are a row (capitals under --old-menu-text)
        _xhPreview?.QueueRedraw();
    }

    // ---- --crosshair-shots <prefix>: the screenshot series of this tab (test aid) ----

    static bool _shotsStarted;

    /// <summary>
    /// <c>--crosshair-shots &lt;prefix&gt;</c> (screenshot aid, with <c>--menu-screen crosshair</c> in a windowed run): saves the tab at the top and scrolled to rows 8, 15 and 22, the Original style at 60 %,
    /// the Red dot, the colour picker open and the enemy toggle on (<c>prefix_01-*.png</c> ...), then quits. It edits the settings of the profile in use: run it with a scratch <c>--profile</c>.
    /// </summary>
    async void RunCrosshairShots()
    {
        var args = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(args, "--crosshair-shots");
        if (i < 0 || i + 1 >= args.Length || _shotsStarted) return;
        _shotsStarted = true;
        string prefix = args[i + 1];
        async System.Threading.Tasks.Task Wait(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
        async System.Threading.Tasks.Task Shot(string name)
        {
            await Wait(0.6);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var img = GetViewport().GetTexture().GetImage();
            string path = $"{prefix}_{name}.png";
            GD.Print(img.SavePng(path) == Error.Ok ? $"crosshair shots: {path}" : $"crosshair shots: could not save {path}");
        }
        void Scroll(int row) { if (_xhRows.Count > row) { _list.ScrollVertical = Mathf.RoundToInt(_xhRows[row].Control.Position.Y); } }
        await Wait(2.0);
        SetLook(_ => CrosshairLook.DefaultsFor(CrosshairStyle.Cross) with { CentreDot = true, DotColour = 0xFF2418FF });
        ShowTab(Crosshair); await Wait(0.4);
        await Shot("01-rows-01-07");
        Scroll(7); await Shot("02-rows-08-14");
        Scroll(14); await Shot("03-rows-15-21");
        Scroll(21); await Shot("04-rows-22-27");
        SetLook(_ => new CrosshairLook(Opacity: 0.6f)); ShowTab(Crosshair); await Wait(0.4);
        await Shot("05-original-opacity-60");
        SetLook(_ => CrosshairLook.DefaultsFor(CrosshairStyle.RedDot)); ShowTab(Crosshair); await Wait(0.4);
        await Shot("06-red-dot-rows-01-07");
        Scroll(7); await Shot("07-red-dot-rows-08-14");
        SetLook(_ => CrosshairLook.DefaultsFor(CrosshairStyle.Cross)); ShowTab(Crosshair); await Wait(0.4);
        if (_xhEnemyToggle is not null) _xhEnemyToggle.ButtonPressed = true;
        await Shot("08-enemy-under-crosshair");
        if (_xhEnemyToggle is not null) _xhEnemyToggle.ButtonPressed = false;
        OpenPicker("Crosshair colour", XL.Colour, c => SetLook(l => l with { Colour = c }), () => { });
        await Wait(0.3);
        Picker.HexField.Text = "#78FF3CE6"; Picker.HexField.EmitSignal(LineEdit.SignalName.TextChanged, "#78FF3CE6");
        await Shot("09-colour-picker");
        Picker.Cancel();
        await Wait(0.3);
        GetTree().Quit();
    }

    // ---- the left panel: preview and share code ----

    void EnsureCrosshairPanel()
    {
        if (_xhPanel is not null) return;
        _xhPanel = new Control { Name = "CrosshairPanel", MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        AddChild(_xhPanel);
        Label Caption(string text, string name)
        {
            var l = new Label { Text = text, Name = name, MouseFilter = MouseFilterEnum.Ignore, VerticalAlignment = VerticalAlignment.Center, ClipText = true };
            l.AddThemeFontOverride("font", UiText.Old ? UiKit.ConceptFont() : UiText.HeadFont); l.AddThemeFontSizeOverride("font_size", UiType.Px(UiText.Old ? UiType.Caption : UiType.Small)); l.AddThemeColorOverride("font_color", UiText.Old ? Steel.TextDim : UiText.HeaderGold);   // classic-ui-1210 M1: a caption is the ramp's tag
            _xhPanel!.AddChild(l);
            return l;
        }
        _xhPreviewCaption = Caption("LIVE PREVIEW: ALL WEAPONS", "PreviewCaption");
        _xhPreview = new CrosshairPreview(this) { Name = "CrosshairPreview" };
        _xhPanel.AddChild(_xhPreview);
        _xhEnemyToggle = new Button { Name = "EnemyToggle", ToggleMode = true, FocusMode = FocusModeEnum.All, TooltipText = "Shows the crosshair as it looks with an enemy under it (the enemy tint)" };
        _xhEnemyToggle.AddThemeFontOverride("font", UiKit.ConceptFont()); _xhEnemyToggle.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Caption));
        StyleBoxFlat Flat(Color edge) => new() { BgColor = new Color(0f, 0f, 0f, 0.62f), BorderColor = edge, BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1, ContentMarginLeft = 10, ContentMarginRight = 10 };
        foreach (var st in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled" }) _xhEnemyToggle.AddThemeStyleboxOverride(st, Flat(new Color(0.36f, 0.35f, 0.33f)));
        _xhEnemyToggle.AddThemeStyleboxOverride("focus", Flat(Steel.Gold));
        foreach (var c in new[] { "font_color", "font_hover_color", "font_focus_color" }) _xhEnemyToggle.AddThemeColorOverride(c, Steel.Text);
        foreach (var c in new[] { "font_pressed_color", "font_hover_pressed_color" }) _xhEnemyToggle.AddThemeColorOverride(c, Steel.GoldHi);
        _xhEnemyToggle.Toggled += on => { _xhEnemy = on; RefreshXh(); };
        _xhPanel.AddChild(_xhEnemyToggle);
        _xhShareCaption = Caption("SHARE CODE", "ShareCaption");
        _xhCode = new LineEdit { Name = "ShareCode", MaxLength = 120, SelectAllOnFocus = true, ContextMenuEnabled = true, TooltipText = "The main crosshair as text: COPY it to share, PASTE (or type and press Enter) to use one" };
        _xhCode.AddThemeFontOverride("font", UiKit.ConceptFont()); _xhCode.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Caption));
        StyleBoxFlat Field(Color edge) => new() { BgColor = new Color(0.02f, 0.02f, 0.02f, 0.96f), BorderColor = edge, BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2, ContentMarginLeft = 12, ContentMarginRight = 8 };
        _xhCode.AddThemeStyleboxOverride("normal", Field(new Color(0.42f, 0.42f, 0.40f))); _xhCode.AddThemeStyleboxOverride("focus", Field(Steel.Gold));
        _xhCode.AddThemeColorOverride("font_color", new Color(0.93f, 0.92f, 0.89f)); _xhCode.AddThemeColorOverride("caret_color", Steel.GoldHi);
        _xhCode.TextSubmitted += t => UseCode(t);
        _xhCode.FocusExited += () => RefreshXh();
        _xhPanel.AddChild(_xhCode);
        _xhCopy = UiKit.SteelButton("Copy", CopyCode, "Copies the main crosshair's code", "ShareCopy", minHeight: 44);
        _xhPaste = UiKit.SteelButton("Paste", () => UseCode(DisplayServer.ClipboardGet()), "Uses a crosshair code from the clipboard as the main crosshair", "SharePaste", minHeight: 44);
        _xhPanel.AddChild(_xhCopy); _xhPanel.AddChild(_xhPaste);
    }

    void CopyCode()
    {
        DisplayServer.ClipboardSet(CrosshairShareCode.Encode(XO.Main));
        ShowToast("CROSSHAIR CODE COPIED");
    }

    /// <summary>A pasted or typed code: the main crosshair when it reads, else a message and no change.</summary>
    void UseCode(string? text)
    {
        if (!CrosshairShareCode.TryDecode(text, out var look, out var why)) { ShowToast(why ?? CrosshairShareCode.NotACode); RefreshXh(); return; }
        _xhType = CrosshairWeaponType.All;
        Set(x => x.WithCrosshair(x.Crosshair with { Main = look! }));
        ShowToast("CROSSHAIR CODE USED");
        ShowTab(Crosshair);
    }

    /// <summary>Called at the end of <see cref="ShowTab"/>: the panel shows only on this tab; any change of tab cancels an open picker (the crosshair's or the HUD tab's; review L3).</summary>
    void CrosshairTabShown()
    {
        bool on = Tab == Crosshair;
        bool changed = _pickerTab != Tab;
        _pickerTab = Tab;
        if (changed && _picker is { IsOpen: true }) _picker.Cancel();
        if (_xhPanel is not null) _xhPanel.Visible = on && _concept;
        if (!on) { _xhRows.Clear(); _list.Visible = true; }
    }

    /// <summary>The tab <see cref="CrosshairTabShown"/> last saw.</summary>
    string? _pickerTab;

    /// <summary>
    /// The concept layout of this tab (from <see cref="PlaceConcept"/>): the rows area split into the preview panel on the left (about a third, as the mockup's 444 of 1300) and the rows column on the right;
    /// the picker, when open, takes the rows column's place.
    /// </summary>
    void PlaceCrosshair(Rect2 rows, float s)
    {
        if (Tab != Crosshair || _xhPanel is null) return;
        float panelW = Mathf.Round(rows.Size.X * 0.355f), gap = Mathf.Round(16f * s);
        _xhPanel.Position = rows.Position; _xhPanel.Size = new Vector2(panelW, rows.Size.Y);
        _list.Position = new Vector2(rows.Position.X + panelW + gap, _list.Position.Y);
        _list.Size = new Vector2(rows.Size.X - panelW - gap, _list.Size.Y);
        // The panel's parts in the mockup's units (its 444-wide panel at 1080p), scaled to the room.
        float k = Mathf.Min(panelW / 444f, rows.Size.Y / 500f);
        Rect2 D(float x, float y, float w, float h) => new(new Vector2(x, y) * k, new Vector2(w, h) * k);
        void P(Control c, Rect2 r) { c.Position = r.Position; c.Size = r.Size; }
        P(_xhPreviewCaption!, D(0, 0, 444, 32));
        P(_xhPreview!, D(0, 36, 444, 304));
        P(_xhEnemyToggle!, D(8, 300, 300, 34));
        P(_xhShareCaption!, D(0, 350, 444, 32));
        P(_xhCode!, D(0, 384, 444, 48));
        if (!UiSlice1.Old) RecessField(_xhCode!, s, UiType.Caption);   // ui-slice1-build-1208: the Options' one recessed field style
        P(_xhCopy!, D(0, 446, 206, 46));
        P(_xhPaste!, D(238, 446, 206, 46));
        foreach (var b in new[] { _xhCopy!, _xhPaste! })
        {
            b.CustomMinimumSize = Vector2.Zero;
            if (Mathf.IsEqualApprox((float)b.GetMeta("painted_s", 0f), s) && b.GetMeta("painted_k", 0).AsInt32() == UiType.Key) continue;
            b.SetMeta("painted_s", s); b.SetMeta("painted_k", UiType.Key);
            if (PaintedButtons.Apply(b, "opt-plate-blank", "opt-plate-gold-blank", new PaintedButtons.Pad(3, 4, 3, 4), new PaintedButtons.Pad(3, 4, 3, 5), s, true, paintedText: false, noGlow: false))
                PlateText(b, s, UiType.Plate, goldPressed: true);
        }
        if (_picker is { IsOpen: true }) { _picker.Position = _list.Position; _picker.Size = new Vector2(_list.Size.X, Mathf.Max(_list.Size.Y, rows.Size.Y)); }
    }

    /// <summary>The rows of this tab in one column (from <see cref="StyleRows"/>): one label column, one pill width, one slider track, and room for the CUSTOM... chips.</summary>
    void StyleCrosshairRows(float s)
    {
        var rows = _grid.GetChildren().OfType<Control>().ToList();
        _grid.Columns = 1;
        _grid.AddThemeConstantOverride("h_separation", 0); _grid.AddThemeConstantOverride("v_separation", 0);
        _rowsMargin.AddThemeConstantOverride("margin_left", Mathf.RoundToInt(RowsLeft * s)); _rowsMargin.AddThemeConstantOverride("margin_top", Mathf.RoundToInt(RowsTop * s));
        _rowsMargin.AddThemeConstantOverride("margin_right", 0); _rowsMargin.AddThemeConstantOverride("margin_bottom", Mathf.RoundToInt(6f * s));
        float listW = _list.Size.X - (RowsLeft + 12f) * s;
        float labelW = rows.Select(r => r switch { UiKit.MenuChoice c => c.ConceptLabelWidth(s), UiKit.MenuSlider sl => sl.ConceptLabelWidth(s), _ => 0f }).DefaultIfEmpty(0f).Max() + 14f * s;
        float pillW = rows.OfType<UiKit.MenuChoice>().Select(c => c.ConceptControlWidth(s)).DefaultIfEmpty(117f * s).Max();
        float chipW = 62f * s, chipGap = 6f * s;
        labelW = Mathf.Min(labelW, Mathf.Max(100f * s, listW - pillW - chipW - chipGap - 16f * s));
        pillW = Mathf.Min(pillW, Mathf.Max(90f * s, listW - labelW - chipW - chipGap - 10f * s));
        // shared-menu-1217: the value column as wide as the widest value (ValueColumnWidth: "100%" at least), so the values end where the pills do and stay clear of the track (the track's floor stays 60).
        float valueW = ValueColumnWidth(rows.OfType<UiKit.MenuSlider>().ToList(), s, SliderValueWidth), trackW = Mathf.Max(60f * s, pillW - valueW - 6f * s);
        bool slice1 = !UiSlice1.Old;
        foreach (var r in rows)
        {
            r.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
            switch (r)
            {
                case UiKit.MenuChoice c: c.ConceptPitch = RowPitch; c.FixedPill = true; c.FocusRing = slice1; c.StartInset = slice1 ? 8f * s : -1f; c.UseConcept(s, labelW, pillW + 8f * s); break;
                case UiKit.MenuSlider sl: sl.ConceptPitch = RowPitch; sl.FocusRing = slice1; sl.UseConcept(s, labelW, trackW, valueW, slice1 ? labelW + 8f * s + pillW : 0f); break;   // ui-slice1-build-1208: one control x, the numbers end where the pills do
            }
            r.CustomMinimumSize = new Vector2(listW, RowPitch * s);
        }
        // The colour rows' swatch inside the pill (left of the name) and the CUSTOM... chip after it.
        foreach (var x in _xhRows)
        {
            if (x.Control is not UiKit.MenuChoice c || x.Chip is not { } chip || x.Swatch is not { } sw) continue;
            var pill = c.ConceptControlRect;
            float h = pill.Size.Y;
            chip.Position = new Vector2(pill.End.X + chipGap, pill.Position.Y); chip.Size = new Vector2(chipW, h);
            chip.CustomMinimumSize = Vector2.Zero;
            chip.AddThemeFontOverride("font", UiKit.ConceptFont()); chip.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Caption));
            if (ConceptArt.Get("opt-plate-blank") is not null && ConceptArt.Get("opt-plate-gold-blank") is not null)
            {
                PaintedButtons.Apply(chip, "opt-plate-blank", "opt-plate-gold-blank", new PaintedButtons.Pad(3, 4, 3, 4), new PaintedButtons.Pad(3, 4, 3, 5), s * 0.62f, false, paintedText: false, noGlow: true);
                foreach (var col in new[] { "font_color", "font_hover_color", "font_focus_color", "font_disabled_color" }) chip.AddThemeColorOverride(col, new Color(0.84f, 0.83f, 0.80f));
                foreach (var col in new[] { "font_pressed_color", "font_hover_pressed_color" }) chip.AddThemeColorOverride(col, new Color(0.10f, 0.06f, 0.02f));
            }
            float side = Mathf.Round(h * 0.52f);
            sw.Position = new Vector2(pill.Position.X + Mathf.Round(26f * s), pill.Position.Y + Mathf.Round((h - side) / 2f)); sw.Size = new Vector2(side, side);
        }
        RowLayout = (1, labelW, listW);
        _grid.UpdateMinimumSize(); _wide.UpdateMinimumSize();
        DumpRows();
    }

    /// <summary>The live preview: a game frame (the menu's own picture, else a plain two-tone stand-in) with the crosshair at its true size (window pixels, as in the match), the tint when the toggle is on.</summary>
    sealed partial class CrosshairPreview : Control
    {
        readonly OptionsView _page;
        public CrosshairPreview(OptionsView page) { _page = page; MouseFilter = MouseFilterEnum.Ignore; ClipContents = true; }

        public override void _Draw()
        {
            var r = new Rect2(Vector2.Zero, Size);
            if (UiKit.MenuBackgroundImage() is { } frame)
            {
                // The middle of the picture, cropped to the preview's shape, about 1:1 against a 1080p frame.
                var ts = frame.GetSize();
                float h = Mathf.Min(ts.Y, ts.Y * 0.42f), w = Mathf.Min(ts.X, h * Size.X / Mathf.Max(1f, Size.Y));
                DrawTextureRectRegion(frame, r, new Rect2((ts.X - w) / 2f, (ts.Y - h) * 0.45f, w, h));
            }
            else
            {
                DrawRect(r, new Color(0.30f, 0.31f, 0.33f));
                DrawRect(new Rect2(0f, 0f, Size.X * 0.5f, Size.Y), new Color(0.12f, 0.12f, 0.13f));
            }
            DrawRect(r, new Color(0.36f, 0.35f, 0.33f), false, 2f);
            var look = _page.XL;
            // Window pixels: the crosshair is drawn exactly as the HUD draws it (whole pixels at the window's true size).
            var toWindow = GetViewport().GetFinalTransform() * GetGlobalTransformWithCanvas();
            var centre = toWindow * (Size / 2f);
            float windowH = GetWindow()?.Size.Y ?? 1080;
            DrawSetTransformMatrix(toWindow.AffineInverse());
            if (look.Custom)
                foreach (var p in CrosshairGeometry.Build(look, centre.X, centre.Y, windowH / 1080f, 0f, _page._xhEnemy)) Prim(p);
            else
            {
                // The Original style: the game's reticle is read in the match; here a circle and ticks of its size stand for it (provisional), at the chosen opacity.
                float k = windowH / 1080f, rad = 18f * k;
                var col = _page._xhEnemy ? new Color(0.95f, 0.1f, 0.08f, look.Opacity) : new Color(1f, 1f, 1f, 0.9f * look.Opacity);
                var shadow = new Color(0f, 0f, 0f, 0.55f * look.Opacity);
                DrawArc(centre, rad, 0f, Mathf.Tau, 40, shadow, 4f * k, true);
                DrawArc(centre, rad, 0f, Mathf.Tau, 40, col, 1.8f * k, true);
                foreach (var dir in new[] { Vector2.Right, Vector2.Left, Vector2.Down, Vector2.Up }) DrawLine(centre + dir * (rad - 4f * k), centre + dir * (rad + 5f * k), col, 2f * k);
            }
            DrawSetTransformMatrix(Transform2D.Identity);
        }

        void Prim(CrosshairPrim p)
        {
            var colour = SmClient.Hud.ToColor(p.Colour);
            switch (p.Kind)
            {
                case CrosshairPrimKind.Rect: DrawRect(new Rect2(p.A, p.B, p.C, p.D), colour); break;
                case CrosshairPrimKind.Circle: DrawCircle(new Vector2(p.A, p.B), p.C, colour, true, -1f, true); break;
                case CrosshairPrimKind.Poly when p.Points is { Length: >= 6 } pts:
                    var v = new Vector2[pts.Length / 2];
                    for (int i = 0; i < v.Length; i++) v[i] = new Vector2(pts[2 * i], pts[2 * i + 1]);
                    DrawColoredPolygon(v, colour);
                    break;
            }
        }
    }
}
