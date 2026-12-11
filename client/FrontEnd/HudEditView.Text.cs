using Godot;
using SmClient.Customizer;

namespace SmClient.FrontEnd;

/// <summary>
/// classic-ui-1210 M5 (owner 2026-12-10: the designs "all approved build them but - make all of the text consistent throughout the options - titles, headers, selection text"; approved HUD editor detail
/// board <c>point-editor.svg</c>): the lettering of HUD edit mode's own controls (the bar, the selected part's panel, the CAPTURE POINTS panel) on the menus' one ramp (<see cref="UiText"/>):
/// the bar's name and the panels' group headers are headers (Oswald capitals, header gold), the CAPTURE POINTS panel's name a title with its tag line over it, plates and rows the row level (DejaVu Sans
/// Bold, Title Case), the part's size a value, the hints the small level in sentence case. The HUD itself (and the size tags drawn on the sample frame) keeps its lettering (owner default 3, 2026-12-10).
/// Under <c>--old-menu-text</c> every piece takes the sizes, faces and colours of before M5 (restore switch); the layout is the same.
/// </summary>
static class EditText
{
    static readonly Color OldInk = new(0.93f, 0.92f, 0.89f), OldGold = new(0.98f, 0.80f, 0.30f), OldHint = new(0.72f, 0.71f, 0.68f);

    static int Old(float units, float k) => Mathf.Max(8, Mathf.RoundToInt(units * k));

    /// <summary>The plates' face (the row face; the squeezed capitals under the restore switch).</summary>
    public static Font PlateFont => UiText.FontOf(UiText.Role.Row);

    /// <summary>The plates' size (the row level; 26 units before M5).</summary>
    public static int PlateSize(float k) => UiText.Old ? Old(26f, k) : UiText.Px(UiText.Role.Row);

    /// <summary>EDIT HUD LAYOUT on the bar: a header.</summary>
    public static void Title(Label l, float k)
    {
        if (UiText.Old) { Set(l, UiKit.ConceptFont(), Old(34f, k), OldInk); return; }
        Set(l, UiText.FontOf(UiText.Role.Header), UiText.Px(UiText.Role.Header), UiText.ColourOf(UiText.Role.Header));
        UiText.InkCentre(l, UiText.FontOf(UiText.Role.Header), UiText.Px(UiText.Role.Header));
    }

    /// <summary>The bar's hint: small, muted.</summary>
    public static void Hint(Label l, float k)
    {
        if (UiText.Old) { Set(l, UiKit.NoteFont(), Old(19f, k), OldHint); return; }
        Set(l, UiText.FontOf(UiText.Role.Small), UiText.Px(UiText.Role.Small), UiText.ColourOf(UiText.Role.Small));
        UiText.InkCentre(l, UiText.FontOf(UiText.Role.Small), UiText.Px(UiText.Role.Small));
    }

    /// <summary>The selected part's name on its panel: a header (gold capitals).</summary>
    public static void PartName(Label l, int plateSize)
    {
        if (UiText.Old) { Set(l, UiKit.ConceptFont(), plateSize, OldGold); return; }
        Set(l, UiText.FontOf(UiText.Role.Header), UiText.Px(UiText.Role.Header), UiText.ColourOf(UiText.Role.Header));
        UiText.InkCentre(l, UiText.FontOf(UiText.Role.Header), UiText.Px(UiText.Role.Header));
    }

    /// <summary>The selected part's size ("100%"): a value.</summary>
    public static void PartValue(Label l, int plateSize)
    {
        if (UiText.Old) { Set(l, UiKit.ConceptFont(), plateSize, OldInk); return; }
        Set(l, UiText.FontOf(UiText.Role.Value), UiText.Px(UiText.Role.Value), UiText.ColourOf(UiText.Role.Value));
        UiText.InkCentre(l, UiText.FontOf(UiText.Role.Value), UiText.Px(UiText.Role.Value));
    }

    /// <summary>The ramp's text inset at a plate size (20 window pixels at the 25-pixel row of 1600 x 900): the room on both sides of a word and between the pieces of a panel.</summary>
    public static float Inset(int plateSize) => 0.8f * plateSize;

    /// <summary>A label's own text width in its face and size.</summary>
    public static float Measure(Label l) => MeasureText(l, l.Text);

    /// <summary>A text's width in a label's face and size.</summary>
    public static float MeasureText(Label l, string text) => l.GetThemeFont("font").GetStringSize(text, HorizontalAlignment.Left, -1, l.GetThemeFontSize("font_size")).X;

    /// <summary>The painted steel plate's bevel on each side (about 8 window pixels at the 25-pixel row): the ramp's inset is measured inside it.</summary>
    public static float Bevel(int plateSize) => 0.32f * plateSize;

    /// <summary>A plate as wide as its word plus the inset inside the bevel on both sides (the M0 ramp: "text 20 px inside the bevel").</summary>
    public static float PlateWidth(Button b, int plateSize, float inset) => Mathf.Ceil(PlateFont.GetStringSize(b.Text, HorizontalAlignment.Left, -1, plateSize).X + 2f * (inset + Bevel(plateSize)));

    /// <summary>A text of the CAPTURE POINTS panel in a role (the old face and size before M5 under the restore switch: <paramref name="oldUnits"/> units, the concept face).</summary>
    public static void Role(Label l, UiText.Role role, float k, float oldUnits, Color oldColour)
    {
        if (UiText.Old) { Set(l, UiKit.ConceptFont(), Old(oldUnits, k), oldColour); return; }
        Set(l, UiText.FontOf(role), UiText.Px(role), UiText.ColourOf(role));
    }

    static void Set(Label l, Font font, int size, Color colour)
    {
        l.AddThemeFontOverride("font", font);
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", colour);
    }
}
