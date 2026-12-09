using System;
using Godot;
using SmClient.Customizer;
using SmSim;

namespace SmClient.FrontEnd;

/// <summary>
/// The nickname's text field (batch 11, owner cards 38 and 39, 2026-12-09, plates 1, 2 and 2b; ours), shared by OPTIONS, INTERFACE's NICKNAME row and the first-start prompt: the Options' recessed
/// well (<see cref="OptionsView.RecessField"/>) holding the name. At rest it only shows it (a gold focus ring round it when the keyboard or pad is on it). Clicking it, Enter or pad A starts editing:
/// the gold rim, a caret and the count ("15/24") inside on the right. Enter (or pad A) keeps, Esc (or pad B) cancels and puts back what it held; leaving the field keeps. Only printable ASCII can
/// be typed, 24 at most (<see cref="PlayerNameText"/>); a kept name is trimmed. Typing needs a keyboard: there is no on-screen keyboard (owner card 39, "Keyboard + SKIP").
/// Focus given from code (not by keyboard or pad navigation) starts the LineEdit's own editing, as a click does (Godot 4.4 and later). The field works through its signals (gui input, editing, focus, draw) and watches the LineEdit's own editing state each frame while it has the focus, so a click that starts editing in the
/// LineEdit itself and an edit that ends there are both seen.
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
    bool _editing, _cancelling;
    SceneTree? _pollTree;
    float _s = 1f;

    public NicknameField()
    {
        Name = "NicknameField";
        MaxLength = PlayerNameText.MaxLength;
        ContextMenuEnabled = false; VirtualKeyboardEnabled = false; EmojiMenuEnabled = false; MiddleMousePasteEnabled = false;
        SelectAllOnFocus = false; CaretBlink = true; FocusMode = FocusModeEnum.All;
        AddChild(_count);
        TextChanged += OnTextChanged;
        EditingToggled += on => { if (on) Begin(); else if (!_cancelling) Commit(); };
        GuiInput += OnGuiInput;
        FocusEntered += () => { StartPolling(); QueueRedraw(); };
        FocusExited += () => { if (_editing && !_cancelling) Commit(); QueueRedraw(); };
        Draw += () => { if (HasFocus() && !_editing) UiKit.DrawFocusRing(this, new Rect2(Vector2.Zero, Size), _s); };   // plate 3's ring: the field has the focus, typing has not started
        TreeExiting += StopPolling;
    }

    /// <summary>Whether a name is being typed (the field's own editing state as this field saw it).</summary>
    public bool Editing => _editing;
    /// <summary>The count's text: the characters typed and the most a name may hold ("15/24").</summary>
    public string CountText => $"{Text.Length}/{PlayerNameText.MaxLength}";
    /// <summary>The count label (the self-test reads it).</summary>
    public Label Count => _count;

    /// <summary>The well, the lettering and the count at scale <paramref name="s"/> (concept px to UI px): the Options' recessed field; the focus rim only while editing (at rest a ring).</summary>
    public void Style(float s)
    {
        _s = s;
        OptionsView.RecessField(this, s);
        float countW = UiKit.ConceptFont().GetStringSize("24/24", HorizontalAlignment.Left, -1, UiType.Px(UiType.Caption)).X;
        foreach (var name in new[] { "normal", "read_only" })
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
        _count.Visible = _editing;
        _count.Text = CountText;
        if (!_editing) AddThemeStyleboxOverride("focus", new StyleBoxEmpty());   // at rest the focus is the ring (plate 1), not the rim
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
        if (!_editing && IsEditing()) Begin();
        _count.Text = CountText;
    }

    void Begin()
    {
        if (_editing) return;
        _editing = true;
        _before = Text;
        ApplyEditingLook();
        EditingChanged?.Invoke(true);
    }

    void Commit()
    {
        if (!_editing) return;
        _editing = false;
        Text = PlayerNameText.Clean(Text);
        if (IsEditing()) Unedit();
        ApplyEditingLook();
        Kept?.Invoke(Text);
        EditingChanged?.Invoke(false);
    }

    /// <summary>Starts editing (Enter, pad A, the prompt opening, a screenshot aid): the LineEdit's own edit, the caret at the end.</summary>
    public void StartEdit()
    {
        if (!HasFocus()) GrabFocus();
        Edit();
        Begin();
        CaretColumn = Text.Length;
    }

    /// <summary>Esc or pad B while editing: back to what the field held, editing ends.</summary>
    public void CancelEdit()
    {
        if (!_editing) return;
        _cancelling = true;
        Text = _before;
        if (IsEditing()) Unedit();
        _editing = false;
        _cancelling = false;
        ApplyEditingLook();
        Cancelled?.Invoke();
        EditingChanged?.Invoke(false);
    }

    /// <summary>Enter or pad A while editing: the name is kept (cleaned) and editing ends.</summary>
    public void KeepEdit() => Commit();

    void OnGuiInput(InputEvent e)
    {
        if (!_editing)
        {
            if (e is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.A } || (e is InputEventKey && e.IsActionPressed("ui_accept")))
            {
                AcceptEvent(); StartEdit();
            }
            return;   // a click starts editing in the LineEdit itself (seen by the editing signal and the frame watch)
        }
        if (e is InputEventKey { Pressed: true, Echo: false } k && (k.Keycode is Key.Enter or Key.KpEnter) || e is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.A })
        {
            AcceptEvent(); KeepEdit(); Submitted?.Invoke(); return;
        }
        if (PadHost.IsBack(e)) { AcceptEvent(); CancelEdit(); }
    }

    void StartPolling()
    {
        if (_pollTree is not null || !IsInsideTree()) return;
        _pollTree = GetTree();
        _pollTree.ProcessFrame += Poll;
    }

    void StopPolling()
    {
        if (_pollTree is not { } tree) return;
        _pollTree = null;
        tree.ProcessFrame -= Poll;
    }

    /// <summary>Each frame while focused: the LineEdit's own editing state (a click starts it, its own Enter or a lost focus ends it) brought into this field's.</summary>
    void Poll()
    {
        if (!IsInstanceValid(this) || !IsInsideTree()) { StopPolling(); return; }
        bool native = IsEditing();
        if (native && !_editing) Begin();
        else if (!native && _editing && !_cancelling) Commit();
        if (!HasFocus() && !_editing) StopPolling();
    }
}
