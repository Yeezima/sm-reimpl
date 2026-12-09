using System;
using System.Linq;
using Godot;
using SmClient.Customizer;
using SmClient.Customizer.Model;
using SmSim;

namespace SmClient.FrontEnd;

/// <summary>
/// The nickname's text field (batch 11, owner cards 38 and 39, 2026-12-09, plates 1, 2 and 2b; ours), shared by OPTIONS, INTERFACE's NICKNAME row and the first-start prompt: the Options' recessed
/// well (<see cref="OptionsView.RecessField"/>) holding the name. At rest it only shows it (a gold focus ring round it when the keyboard or pad is on it). Clicking it, Enter or pad A starts editing:
/// the gold rim, a caret and the count ("15/24") inside on the right. Enter (or pad A) keeps, Esc (or pad B) cancels and puts back what it held; leaving the field keeps. Only printable ASCII can
/// be typed, 24 at most (<see cref="PlayerNameText"/>); a kept name is trimmed. Typing needs a keyboard: there is no on-screen keyboard (owner card 39, "Keyboard + SKIP").
/// </summary>
public sealed partial class NicknameField : LineEdit
{
    /// <summary>A kept name (cleaned), after Enter, pad A or leaving the field while editing.</summary>
    public event Action<string>? Kept;
    /// <summary>Enter or pad A while editing: the name was kept (after <see cref="Kept"/>); the first-start prompt confirms on it.</summary>
    public event Action? Submitted;
    /// <summary>An edit cancelled with Esc or pad B (the text is back to what it held).</summary>
    public event Action? Cancelled;
    /// <summary>The editing state changed (the row shows or hides its hint).</summary>
    public event Action<bool>? EditingChanged;

    readonly Label _count = new() { Name = "NicknameCount", MouseFilter = MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Visible = false };
    string _before = "";
    bool _cancelling;
    float _s = 1f;

    public NicknameField()
    {
        Name = "NicknameField";
        MaxLength = PlayerNameText.MaxLength;
        ContextMenuEnabled = false; VirtualKeyboardEnabled = false; EmojiMenuEnabled = false; MiddleMousePasteEnabled = false;
        SelectAllOnFocus = false; CaretBlink = true; FocusMode = FocusModeEnum.All;
        AddChild(_count);
        TextChanged += OnTextChanged;
        EditingToggled += OnEditingToggled;
    }

    /// <summary>The count's text: the characters typed and the most a name may hold ("15/24").</summary>
    public string CountText => $"{Text.Length}/{PlayerNameText.MaxLength}";
    /// <summary>The count label (the self-test reads it).</summary>
    public Label Count => _count;

    /// <summary>The well, the lettering and the count at scale <paramref name="s"/> (concept px to UI px): the Options' recessed field; the focus rim only while editing (at rest a ring, <see cref="_Draw"/>).</summary>
    public void Style(float s)
    {
        _s = s;
        OptionsView.RecessField(this, s);
        float countW = UiKit.ConceptFont().GetStringSize("24/24", HorizontalAlignment.Left, -1, UiType.Px(UiType.Caption)).X;
        foreach (var name in new[] { "normal", "read_only", "focus" })
            if (GetThemeStylebox(name) is Steel.SteelStyle st) { var copy = (Steel.SteelStyle)st.Duplicate(); copy.SetContentMargin(Side.Right, 8f * s + countW + 8f * s); AddThemeStyleboxOverride(name, copy); }
        _count.AddThemeFontOverride("font", UiKit.ConceptFont());
        _count.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Caption));
        _count.AddThemeColorOverride("font_color", Steel.TextDim);
        _count.SetAnchorsPreset(LayoutPreset.RightWide);
        _count.OffsetLeft = -(countW + 8f * s); _count.OffsetRight = -8f * s; _count.OffsetTop = 0f; _count.OffsetBottom = 0f;
        ApplyEditingLook();
    }

    void ApplyEditingLook()
    {
        bool editing = IsEditing();
        _count.Visible = editing;
        _count.Text = CountText;
        if (!editing) AddThemeStyleboxOverride("focus", new StyleBoxEmpty());   // at rest the focus is the ring (plate 1), not the rim
        else
        {
            var rim = new Steel.SteelStyle(Steel.Kind.CardGold, 5f, 8f * _s, 0f);   // editing: the gold rim (plate 2)
            rim.SetContentMargin(Side.Right, GetThemeStylebox("normal").GetMargin(Side.Right));
            AddThemeStyleboxOverride("focus", rim);
        }
        QueueRedraw();
    }

    void OnTextChanged(string text)
    {
        string allowed = PlayerNameText.Typing(text);
        if (allowed != text)
        {
            int caret = Math.Min(allowed.Length, Math.Max(0, CaretColumn - (text.Length - allowed.Length)));
            Text = allowed;   // setting Text sends no TextChanged
            CaretColumn = caret;
        }
        _count.Text = CountText;
    }

    void OnEditingToggled(bool on)
    {
        if (on) _before = Text;
        else if (!_cancelling) { Text = PlayerNameText.Clean(Text); Kept?.Invoke(Text); }
        ApplyEditingLook();
        EditingChanged?.Invoke(on);
    }

    /// <summary>Esc or pad B while editing: back to what the field held, editing ends.</summary>
    public void CancelEdit()
    {
        if (!IsEditing()) return;
        _cancelling = true;
        Text = _before;
        Unedit();
        _cancelling = false;
        _count.Text = CountText;
        Cancelled?.Invoke();
    }

    /// <summary>Enter or pad A while editing: the name is kept (cleaned) and editing ends.</summary>
    public void KeepEdit() { if (IsEditing()) Unedit(); }

    public override void _GuiInput(InputEvent e)
    {
        if (!IsEditing())
        {
            if (e is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.A } || (e is InputEventKey && e.IsActionPressed("ui_accept")))
            {
                AcceptEvent(); Edit(); CaretColumn = Text.Length;
            }
            return;   // a click starts editing in the LineEdit itself
        }
        if (e is InputEventKey { Pressed: true, Echo: false } k && (k.Keycode is Key.Enter or Key.KpEnter) || e is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.A })
        {
            AcceptEvent(); KeepEdit(); Submitted?.Invoke(); return;
        }
        if (PadHost.IsBack(e)) { AcceptEvent(); CancelEdit(); }
    }

    public override void _Notification(int what)
    {
        base._Notification(what);
        if (what is (int)NotificationFocusEnter or (int)NotificationFocusExit) QueueRedraw();
    }

    public override void _Draw()
    {
        if (HasFocus() && !IsEditing()) UiKit.DrawFocusRing(this, new Rect2(Vector2.Zero, Size), _s);   // plate 3's ring: the field has the focus, typing has not started
    }
}

public sealed partial class OptionsView
{
    /// <summary>The full-width rows above the two columns (batch 11: NICKNAME, the INTERFACE tab's first row).</summary>
    readonly VBoxContainer _top = new() { Name = "OptionsTop", MouseFilter = MouseFilterEnum.Ignore };
    VBoxContainer? _pageBox;
    NicknameRow? _nicknameRow;

    /// <summary>The NICKNAME row on the open INTERFACE tab, or null (the self-test reads it).</summary>
    public NicknameRow? Nickname => _nicknameRow is { } r && IsInstanceValid(r) && r.IsInsideTree() ? r : null;
    /// <summary>The full-width rows above the columns (the self-test checks NICKNAME is first).</summary>
    public Control TopRows => _top;

    /// <summary>The NICKNAME field's width and the gap to its hint (concept px; plate 1: a dark field about 500 x 56 at 1080p).</summary>
    const float NicknameFieldW = 206f, NicknameHintGap = 10f;

    /// <summary>
    /// NICKNAME (batch 11, owner cards 38 and 39, 2026-12-09, plates 1, 2 and 2b; ours): a full-width first row of OPTIONS, INTERFACE (every other row keeps its place). The field shows the name
    /// other players see in Warfront and Classic PvP; a kept edit is saved with the options at once (<see cref="GameOptions.Nickname"/>) and APPLY / REVERT treat it like the other rows. It is
    /// sent in the next join's Hello (protocol 99). Beside the field while editing: "ENTER KEEP · ESC CANCEL", or the pad's A KEEP and B CANCEL.
    /// </summary>
    void AddNicknameRow()
    {
        var row = new NicknameRow(O.Nickname, name => Set(x => x with { Nickname = name }));
        _nicknameRow = row;
        row.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _top.AddChild(row);
    }

    /// <summary>Screenshot aid (<c>--menu-screen interface-edit</c> / <c>interface-edit-pad</c>): the NICKNAME field being edited (plate 2), the caret at the end; <paramref name="pad"/> shows the pad's hint (plate 2b).</summary>
    public void EditNicknameForShot(bool pad)
    {
        Callable.From(() =>
        {
            if (Nickname is not { } row) return;
            row.ForcePadHint = pad;
            row.Field.GrabFocus(); row.Field.Edit(); row.Field.CaretColumn = row.Field.Text.Length;
        }).CallDeferred();
    }

    /// <summary>The NICKNAME row's layout: the first column's label width, the field from the controls' start x, the hint beside it.</summary>
    void StyleTop(float s, float labelW)
    {
        _top.AddThemeConstantOverride("separation", 0);
        foreach (var r in _top.GetChildren())
            if (r is NicknameRow nr) nr.UseConcept(s, labelW, RowPitch, _pageBox?.GetThemeConstant("separation") ?? 0);
    }

    /// <summary>The NICKNAME row: the label, the field (<see cref="NicknameField"/>) and the hint shown while editing.</summary>
    public sealed partial class NicknameRow : Control
    {
        readonly Label _label = UiKit.MenuText("NICKNAME");
        readonly HBoxContainer _hint = new() { Name = "NicknameHint", MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        readonly Action<string> _kept;
        float _s = 1f;
        bool _pad;

        public NicknameField Field { get; } = new();
        /// <summary>The hint beside the field (visible while editing; the self-test reads its words).</summary>
        public Control Hint => _hint;
        public string HintText => string.Join(" ", _hint.GetChildren().OfType<Label>().Select(l => l.Text));
        /// <summary>Screenshot aid: the pad's hint whatever the scheme in use.</summary>
        public bool ForcePadHint { get; set; }

        public NicknameRow(string nickname, Action<string> kept)
        {
            Name = "NicknameRow";
            _kept = kept;
            MouseFilter = MouseFilterEnum.Pass;
            _label.Name = "NicknameLabel";
            _label.ThemeTypeVariation = Steel.LabelType;
            _label.VerticalAlignment = VerticalAlignment.Center;
            AddChild(_label);
            Field.Text = nickname;
            Field.Kept += name => _kept(name);
            Field.EditingChanged += on => { _pad = PadHost.Active || ForcePadHint; BuildHint(); _hint.Visible = on; };
            AddChild(Field);
            AddChild(_hint);
            CustomMinimumSize = new Vector2(0f, 46f);
            Field.Position = new Vector2(LabelWidth, 3f); Field.Size = new Vector2(500f, 40f);
        }

        /// <summary>The row at scale <paramref name="s"/>: the label column <paramref name="labelW"/>, the field from the controls' start (label + 8), the hint after it; <paramref name="pitch"/> tall.</summary>
        /// <param name="gap">The page's separation under the row (px): the row is that much shorter, so NICKNAME stands one row pitch above the columns like every other row (plate 1).</param>
        public void UseConcept(float s, float labelW, float pitch, int gap = 0)
        {
            _s = s;
            float h = pitch * s;
            _label.AddThemeFontOverride("font", UiKit.ConceptFont()); _label.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Label));
            _label.AddThemeColorOverride("font_color", new Color(0.93f, 0.92f, 0.89f));
            _label.Position = Vector2.Zero; _label.Size = new Vector2(labelW, h);
            float fh = ActionH * s, fx = labelW + 8f * s;
            Field.Style(s);
            Field.CustomMinimumSize = Vector2.Zero;
            Field.Position = new Vector2(fx, Mathf.Round((h - fh) / 2f)); Field.Size = new Vector2(NicknameFieldW * s, fh);
            _hint.Position = new Vector2(fx + NicknameFieldW * s + NicknameHintGap * s, 0f); _hint.Size = new Vector2(Mathf.Max(0f, Size.X - fx - NicknameFieldW * s - NicknameHintGap * s), h);
            BuildHint();
            CustomMinimumSize = new Vector2(0f, Mathf.Max(0f, h - gap));
        }

        /// <summary>The hint's words for the scheme in use: ENTER KEEP · ESC CANCEL, or the pad's A and B with KEEP and CANCEL (plate 2b), in the caption lettering.</summary>
        void BuildHint()
        {
            foreach (var c in _hint.GetChildren()) { _hint.RemoveChild(c); c.QueueFree(); }
            _hint.Alignment = BoxContainer.AlignmentMode.Begin;
            _hint.AddThemeConstantOverride("separation", Mathf.RoundToInt(6f * _s));
            foreach (var part in NicknameHint.Parts(_pad))
            {
                if (part.Button is { } button && PadGlyphs.Get(button) is { } tex)
                {
                    float g = Mathf.Round(UiType.Px(UiType.Value) * 1.15f);
                    _hint.AddChild(new TextureRect { Name = "Glyph" + button, Texture = tex, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                        CustomMinimumSize = new Vector2(g, g), SizeFlagsVertical = SizeFlags.ShrinkCenter, TextureFilter = TextureFilterEnum.Linear, MouseFilter = MouseFilterEnum.Ignore });
                    continue;
                }
                _hint.AddChild(NicknameHint.Text(part.Text));
            }
        }
    }
}

/// <summary>The words beside the field while editing (plates 2 and 2b), shared by the NICKNAME row: the keyboard's "ENTER KEEP · ESC CANCEL" or the pad's A KEEP and B CANCEL.</summary>
public static class NicknameHint
{
    /// <summary>A part of the hint: words, or a pad button (its glyph from the install, else its letter).</summary>
    public readonly record struct Part(string Text, JoyButton? Button = null);

    public static Part[] Parts(bool pad) => pad
        ? [new("A", JoyButton.A), new("KEEP"), new("  "), new("B", JoyButton.B), new("CANCEL")]
        : [new("ENTER KEEP"), new("·"), new("ESC CANCEL")];

    /// <summary>The hint's lettering: the caption level, the dim ink (one style for every part).</summary>
    public static Label Text(string text)
    {
        var l = new Label { Text = text, VerticalAlignment = VerticalAlignment.Center, SizeFlagsVertical = Control.SizeFlags.Fill, MouseFilter = Control.MouseFilterEnum.Ignore };
        l.AddThemeFontOverride("font", UiKit.ConceptFont());
        l.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Caption));
        l.AddThemeColorOverride("font_color", Steel.TextDim);
        l.AddThemeConstantOverride("outline_size", 0);
        return l;
    }
}
