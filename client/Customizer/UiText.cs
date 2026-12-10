using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Godot;

namespace SmClient.Customizer;

/// <summary>
/// classic-ui-1210 M1 (owner, 2026-12-10: the M0 ramp "approve as shown except - center things"; "make all of the text consistent throughout the options - titles, headers, selection text"): the one
/// text ramp of every menu. Oswald capitals carry structure (the title on its plate, headers, column tags, big score numbers); the bundled DejaVu Sans Bold at its natural width carries everything
/// that is read or picked (rows, tabs, buttons, list items and names in Title Case; values as written with lower-case units; hints, descriptions and table cells in sentence case).
/// Sizes are levels of the one table (<see cref="UiType"/>; window pixels at 1600 x 900 in brackets): title 54 (45), header 30 (25), row 30 (25), value 30 (25), small 24 (20), tag 18 (15), score 72 (60).
/// Colours: bone on steel, ink on gold, header gold, muted plus a word for anything unavailable.
/// <para>Even padding (owner rule, M1): the space between text and its plate is the same on both sides and above and below. <see cref="Inset"/> is the one inset of text inside every plate, row, value
/// box and description panel; <see cref="InkCentreY"/> puts a line's capitals in the vertical middle of a box. Pages take both from here, never a number of their own.</para>
/// <para>Restore switch: <c>--old-menu-text</c> brings back the lettering of before M1 (the squeezed Oswald capitals at the old sizes); layouts that were rebuilt keep their new geometry.</para>
/// Ours (docs/changes-from-original.md "Menu text ramp").
/// </summary>
public static class UiText
{
    /// <summary>The restore switch's name (<c>--old-menu-text</c>).</summary>
    public const string OldSwitch = "old-menu-text";

    static bool? _old;
    /// <summary>The lettering of before M1 (<c>--old-menu-text</c>, read once); the UI self-test may set it.</summary>
    public static bool Old { get => _old ??= OS.GetCmdlineUserArgs().Contains("--" + OldSwitch); set => _old = value; }

    /// <summary>
    /// Runs <paramref name="build"/> as if <c>--old-menu-text</c> were on (M1 review repairs, B2): the in-match screens (Warfront's battle, duel, XP, squad and spectate readouts, its in-match panels,
    /// the archived Musou panels) keep the lettering of before M1, so their theme is built once with the restore switch held on. Nothing cached inside depends on the switch.
    /// </summary>
    public static T WithOld<T>(Func<T> build)
    {
        bool? was = _old;
        _old = true;
        try { return build(); }
        finally { _old = was; }
    }

    /// <summary>The levels of the ramp.</summary>
    public enum Role { Title, Header, Row, Value, Small, Tag, Score }

    // ---- colours (M0 ramp) ----
    public static readonly Color Bone = new(0.929f, 0.910f, 0.859f);         // #EDE8DB: all light text
    public static readonly Color InkOnGold = new(0.071f, 0.043f, 0.016f);    // #120B04: text on a gold plate
    public static readonly Color GoldPlate = new(0.969f, 0.761f, 0.239f);    // #F7C23D: focus, selected, primary
    public static readonly Color HeaderGold = new(0.949f, 0.800f, 0.506f);   // #F2CC81: headers and tags
    public static readonly Color Muted = new(0.741f, 0.741f, 0.706f);        // #BDBDB4: hints, unavailable rows (always with a word)
    public static readonly Color Off = new(0.420f, 0.420f, 0.400f);          // #6B6B66: disabled controls

    /// <summary>The header colour now (gold of the ramp, or the old pale gold under the restore switch).</summary>
    public static Color Header => Old ? Steel.GoldHi : HeaderGold;
    /// <summary>The hint colour now.</summary>
    public static Color Hint => Old ? UiKit.Grey : Muted;

    // ---- faces ----
    static FontVariation? _row;
    /// <summary>DejaVu Sans Bold at its natural width: the face of everything read or picked.</summary>
    public static FontVariation RowFont => _row ??= new FontVariation { BaseFont = UiKit.Font.BaseFont };
    /// <summary>Oswald (the kit's capitals): titles, headers, tags, score numbers.</summary>
    public static FontVariation HeadFont => Steel.CondensedFont();

    /// <summary>The face of a role now.</summary>
    public static Font FontOf(Role role) => Old ? (role == Role.Small ? UiKit.NoteFontOld() : UiKit.ConceptFontOld()) : role is Role.Title or Role.Header or Role.Tag or Role.Score ? HeadFont : RowFont;

    /// <summary>The table level of a role (virtual pixels at UI scale 1).</summary>
    public static int UnitOf(Role role) => role switch
    {
        Role.Title => UiType.Title,
        Role.Header => UiType.Value,
        Role.Row => Old ? UiType.Label : UiType.Value,
        Role.Value => UiType.Value,
        Role.Small => UiType.Caption,
        Role.Tag => UiType.Small,
        _ => UiType.Score,
    };

    /// <summary>The font size of a role at the current scale.</summary>
    public static int Px(Role role) => UiType.Px(UnitOf(role));

    /// <summary>The colour a role is drawn in at rest.</summary>
    public static Color ColourOf(Role role) => role switch
    {
        Role.Header or Role.Tag => Header,
        Role.Small => Hint,
        _ => Bone,
    };

    /// <summary>Gives a label a role: face, size, colour and case (the text is re-cased once here; a page that sets the text later calls <see cref="Case"/>).</summary>
    public static T Apply<T>(T control, Role role, bool colour = true) where T : Control
    {
        control.AddThemeFontOverride("font", FontOf(role));
        control.AddThemeFontSizeOverride("font_size", Px(role));
        if (colour) control.AddThemeColorOverride("font_color", ColourOf(role));
        switch (control)
        {
            case Label l: l.Text = Case(role, l.Text); break;
            case Button b: b.Text = Case(role, b.Text); break;
        }
        return control;
    }

    // ---- case ----

    /// <summary>A text in the case of its role: capitals for title, header and tag; Title Case for rows; values and hints as written (an all-capitals text from older code is put back into words).</summary>
    public static string Case(Role role, string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        if (Old) return text.ToUpperInvariant();
        return role switch
        {
            Role.Title or Role.Header or Role.Tag => text.ToUpperInvariant(),
            Role.Row => TitleCase(text),
            Role.Value => ValueCase(text),
            Role.Small => SentenceCase(text),
            _ => text,
        };
    }

    /// <summary>Capitals now (titles, headers, tags); the same under the restore switch.</summary>
    public static string Caps(string text) => text.ToUpperInvariant();
    /// <summary>A row, tab, button, list item or name in its case (Title Case; capitals under the restore switch).</summary>
    public static string Row(string text) => Case(Role.Row, text);
    /// <summary>A value in its case (as written; capitals under the restore switch).</summary>
    public static string Value(string text) => Case(Role.Value, text);
    /// <summary>A hint, description or status line in its case (sentence case; capitals under the restore switch).</summary>
    public static string Small(string text) => Case(Role.Small, text);

    /// <summary>Whether two menu texts are the same words in any case (the self-tests name rows in capitals; since M1 rows are Title Case).</summary>
    public static bool SameText(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>A text as its caller wrote it (a sentence, a status line, a name); in capitals under the restore switch, as the menus wrote it before M1.</summary>
    public static string AsWritten(string text) => Old ? text.ToUpperInvariant() : text;
    /// <summary>The same as an extension (a long literal or interpolated string).</summary>
    public static string AsWrittenText(this string text) => AsWritten(text);

    /// <summary>Title Case (<see cref="SmContent.MenuCase.Title"/>).</summary>
    public static string TitleCase(string text) => SmContent.MenuCase.Title(text);
    /// <summary>Title Case only for an all-capitals source.</summary>
    public static string TitleCaseIfCaps(string text) => SmContent.MenuCase.TitleIfCaps(text);
    /// <summary>A value as written; an all-capitals source in words.</summary>
    public static string ValueCase(string text) => SmContent.MenuCase.Value(text);
    /// <summary>Sentence case for an all-capitals source.</summary>
    public static string SentenceCase(string text) => SmContent.MenuCase.Sentence(text);

    // ---- even padding ----

    /// <summary>The one inset of text inside a plate, row, value box or description panel (virtual pixels: 20 window pixels at 1600 x 900), the same on both sides.</summary>
    public static float Inset => UiType.Snap(24);

    /// <summary>The capital height in pixels of a face at a size (the faces' design values: DejaVu Sans Bold 0.729 em, Oswald at weight 600 0.81 em; the squeezed old face is Oswald too).</summary>
    public static float CapHeight(Font font, int size) => (IsOswald(font) ? 0.81f : 0.729f) * size;

    static bool IsOswald(Font font)
    {
        var head = HeadFont;
        if (ReferenceEquals(font, head)) return true;
        return font is FontVariation v && (ReferenceEquals(v.BaseFont, head) || ReferenceEquals(v.BaseFont, head.BaseFont));
    }

    /// <summary>
    /// The baseline that puts a line's capitals in the vertical middle of a box <paramref name="top"/>..<paramref name="top"/>+<paramref name="height"/> (equal space above the capitals and below the baseline). Used by every
    /// control that draws its own text, and by <see cref="CentreOffset"/> for the ones that let Godot place it.
    /// </summary>
    public static float InkCentreY(Font font, int size, float top, float height) => top + (height - font.GetAscent(size) - font.GetDescent(size)) / 2f + font.GetAscent(size) + CentreOffset(font, size);   // where a centred label's baseline falls, moved by the measured offset

    /// <summary>
    /// How far Godot's own vertical centring (the line box: ascent above, descent below) leaves the capitals off the middle; a label or button moves its text by this to be ink-centred (positive: down).
    /// </summary>
    public static float CentreOffset(Font font, int size)
    {
        // Measured on the M1 captures with tools/ui-measure/padding_check.py (the capitals' gap above against the baseline's gap below, inside plates of every size): Godot's centred line box leaves DejaVu Sans Bold's
        // capitals about 0.04 of the size above the middle and Oswald's about 0.045 below it (its tall ascent). The face's metrics alone do not predict it (hinting and the rasterised cap height), so the measured
        // factors are the rule; nothing moves under the restore switch.
        if (Old) return 0f;
        return (IsOswald(font) ? -0.045f : 0.04f) * size;
    }

    /// <summary>
    /// Ink-centres a label's text on its own height (a title on its plate): its "normal" style gets an empty box whose top or bottom margin moves the centred line by <see cref="CentreOffset"/>.
    /// A label that already draws a plate in its style keeps it and only its margins change.
    /// </summary>
    public static void InkCentre(Label l, Font font, int size)
    {
        float d = CentreOffset(font, size);
        var box = l.GetThemeStylebox("normal") is StyleBox own && l.HasThemeStyleboxOverride("normal") ? own : new StyleBoxEmpty();
        float top = box.GetMargin(Side.Top), bottom = box.GetMargin(Side.Bottom);
        if (!l.HasMeta("ink_base")) l.SetMeta("ink_base", new Vector2(top, bottom));
        var b0 = l.GetMeta("ink_base").AsVector2();
        box.SetContentMargin(Side.Top, b0.X + Mathf.Max(0f, 2f * d)); box.SetContentMargin(Side.Bottom, b0.Y + Mathf.Max(0f, -2f * d));
        l.AddThemeStyleboxOverride("normal", box);
    }

    /// <summary>The width a text needs in a role at the current scale.</summary>
    public static float Width(Role role, string text) => FontOf(role).GetStringSize(Case(role, text), HorizontalAlignment.Left, -1, Px(role)).X;

    /// <summary>Puts the text of a centred plate (a button or a label on a plate) in the middle on both axes: symmetric side margins of <see cref="Inset"/> (or less when the plate is narrow) and the capitals centred.</summary>
    public static void CentrePlate(Button b)
    {
        b.Alignment = HorizontalAlignment.Center;
        b.ClipText = false;
    }

    /// <summary>A short string for a log line or audit (role, face, size).</summary>
    public static string Describe(Role role) => $"{role} {(FontOf(role) == HeadFont ? "Oswald" : "DejaVu")} {Px(role)}";

    /// <summary>The digits of a number grouped ("1,000") in the invariant culture.</summary>
    public static string Grouped(int value) => value.ToString("#,0", CultureInfo.InvariantCulture);
}
