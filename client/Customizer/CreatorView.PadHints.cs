using System;
using System.Collections.Generic;
using Godot;

namespace SmClient.Customizer;

/// <summary>
/// ui-slice1-build-1208 (owner, decisions item 19, plate 5): the Armoury's pad hint strip. One row, right-aligned under BACK, shown only while the controller is the device in use
/// (<see cref="PadHost.Active"/>: the first pad input shows it, the first mouse or keyboard input hides it; nothing else moves). In a match: X SET ACTIVE, START DEPLOY, Y RENAME, B BACK;
/// in the front end: X COPY, START SAVE, Y RENAME, B BACK. A hint whose action is not available now is dimmed, not removed, so the row never jumps. The glyphs are the install's own
/// Xbox 360 prompts (<see cref="PadGlyphs"/>, read at runtime), the letters when the install's art is missing. While the pad is in use the BACK plate drops "(Esc)", so keyboard and
/// pad prompts never show together. <c>--pad-hints</c> (test aid) shows the strip without a pad. <c>--old-ui-slice1</c>: no strip.
/// </summary>
public partial class CreatorView
{
    HBoxContainer? _padHints;
    (bool On, bool InMatch, bool X, bool Start, bool Y, bool Ready, float Scale)? _padHintSig;   // review low 8: a value compare each frame, no string built
    string? _backFull;
    float _padHintScale = 1f;
    static bool? _padHintsForced;

    /// <summary>Test aid <c>--pad-hints</c>: the strip shows as if a controller were in use.</summary>
    public static bool PadHintsForced
    {
        get => _padHintsForced ??= Array.IndexOf(OS.GetCmdlineUserArgs(), "--pad-hints") >= 0;
        set => _padHintsForced = value;
    }

    bool PadHintsOn => !UiSlice1.Old && _arm && !AddedPage && !BackPromptOpen && (PadHost.Active || PadHintsForced);   // review low 8: the unsaved prompt owns the pad, so the strip steps aside

    /// <summary>The strip (self-test).</summary>
    public HBoxContainer? PadHintStrip => _padHints;

    /// <summary>The BACK plate's text as shown (self-test).</summary>
    public string BackShown => _backButton?.Text ?? "";

    /// <summary>Places the strip under BACK (concept px, the Armoury's map); called from the Armoury's layout.</summary>
    void PlacePadHints(Vector2 o, float s)
    {
        if (UiSlice1.Old || _armCanvas is null) return;
        if (_padHints is null)
        {
            _padHints = new HBoxContainer { Name = "ArmPadHints", Alignment = BoxContainer.AlignmentMode.End, MouseFilter = MouseFilterEnum.Ignore };
            _armCanvas.AddChild(_padHints);
            PadGlyphs.Load(_services.GameDir);
        }
        var back = UiTextureBuilder.ArmBack;
        float h = 15f;
        var pos = o + new Vector2(back.End.X - 300f, back.End.Y + 1.5f) * s;
        float maxY = Size.Y - 2f - h * s;
        if (pos.Y > maxY) pos.Y = maxY;   // a short window: the row stays on screen
        _padHints.Position = pos; _padHints.Size = new Vector2(300f, h) * s; _padHints.CustomMinimumSize = Vector2.Zero;
        if (!Mathf.IsEqualApprox(_padHintScale, s)) { _padHintScale = s; _padHintSig = null; }
        UpdatePadHints();
    }

    /// <summary>Rebuilds the strip when what it shows changed (cheap otherwise); also puts "(Esc)" on BACK or takes it off.</summary>
    void UpdatePadHints()
    {
        bool on = PadHintsOn;
        ApplyPadBack(on);
        if (_padHints is null) return;
        bool inMatch = InMatch;
        bool xOk = !IsEmpty, startOk = inMatch ? !IsEmpty && Deploy is not null : _session.Dirty, yOk = OpenClass is not null;
        var sig = (on, inMatch, xOk, startOk, yOk, PadGlyphs.Ready, _padHintScale);
        if (sig == _padHintSig) return;
        _padHintSig = sig;
        _padHints.Visible = on;
        foreach (var c in _padHints.GetChildren()) { _padHints.RemoveChild(c); c.QueueFree(); }
        if (!on) return;
        float s = _padHintScale;
        int px = ArmPx(ArmTileSize);
        _padHints.AddThemeConstantOverride("separation", Mathf.RoundToInt(16f * s));   // 40 px apart at 1080p (plate 5)
        var items = new List<(JoyButton B, string Letter, string Text, bool Ok)>
        {
            (JoyButton.X, "X", inMatch ? "SET ACTIVE" : "COPY", xOk),
            (JoyButton.Start, "START", inMatch ? "DEPLOY" : "SAVE", startOk),
            (JoyButton.Y, "Y", "RENAME", yOk),
            (JoyButton.B, "B", "BACK", true),
        };
        foreach (var (button, letter, text, ok) in items)
        {
            var item = new HBoxContainer { Name = "PadHint" + button, MouseFilter = MouseFilterEnum.Ignore, Modulate = ok ? Colors.White : new Color(1f, 1f, 1f, 0.4f) };
            item.AddThemeConstantOverride("separation", Mathf.RoundToInt(3.2f * s));
            item.SetMeta("pad_hint_ok", ok);
            float glyph = Mathf.Round(px * 1.2f);
            if (PadGlyphs.Get(button) is { } tex)
                item.AddChild(new TextureRect { Name = "Glyph", Texture = tex, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                    CustomMinimumSize = new Vector2(glyph, glyph), SizeFlagsVertical = SizeFlags.ShrinkCenter, TextureFilter = TextureFilterEnum.Linear, MouseFilter = MouseFilterEnum.Ignore });
            else
                item.AddChild(HintLabel("Glyph", letter, px, new Color(0.97f, 0.76f, 0.24f)));   // no install art: the button's letter in gold
            item.AddChild(HintLabel("Text", text, px, new Color(0.93f, 0.90f, 0.82f)));
            _padHints.AddChild(item);
        }
    }

    static Label HintLabel(string name, string text, int px, Color ink)
    {
        var l = new Label { Name = name, Text = text, VerticalAlignment = VerticalAlignment.Center, SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore };
        l.AddThemeFontOverride("font", UiKit.ConceptFont());
        l.AddThemeFontSizeOverride("font_size", px);
        l.AddThemeColorOverride("font_color", ink);
        l.AddThemeConstantOverride("outline_size", 0);
        return l;
    }

    /// <summary>BACK reads "BACK" while the pad is in use and "BACK (Esc)" otherwise (whatever the owner of the page set, e.g. RESUME (Esc)).</summary>
    void ApplyPadBack(bool padOn)
    {
        if (_backButton is null || UiSlice1.Old) return;
        _backFull ??= _backButton.Text;
        string want = padOn ? StripEsc(_backFull) : _backFull;
        if (_backButton.Text != want) { _backButton.Text = want; _armSig = ""; }
    }

    static string StripEsc(string text) =>
        text.EndsWith(" (Esc)", StringComparison.OrdinalIgnoreCase) ? text[..^6] : text;
}
