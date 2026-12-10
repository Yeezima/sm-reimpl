using System;
using System.Linq;
using Godot;
using SmClient.Customizer;
using SmClient.Customizer.Model;
using SmSim;

namespace SmClient.FrontEnd;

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
            row.Field.StartEdit();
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
        readonly Label _label = UiKit.MenuText(UiText.Row("Nickname"));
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
