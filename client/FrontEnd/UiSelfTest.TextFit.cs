using System.Linq;
using System.Threading.Tasks;
using Godot;
using SmClient.Looks;

namespace SmClient.FrontEnd;

// ui-polish-1212 (plan item 6): a check on the drawn text, not the control's box. A label or button that neither wraps nor clips is never narrower than its text, so its box grows past the
// frame with it and the box check already fails (the nickname prompt's old two lines did: that windowed row failed and sat in the accepted baseline). What this check adds is text that runs
// past a box that stays small: a wrapping label or button with a word longer than its line. DrawnTextRect places the measured text in the box as Godot draws it, and TextInFrame compares its
// width with the frame (TextFit's arithmetic, 1 px tolerance). Labels and buttons only; custom-drawn text (the scoreboard's) is not covered. It proves the fit at the window size the self-test runs at.
public sealed partial class UiSelfTest
{
    /// <summary>
    /// The rectangle (global, in the frame's coordinates) the text of a <see cref="Label"/> or <see cref="Button"/> covers: each line measured with the control's own font and size (wrapped as the
    /// control wraps it, unclipped unless the control clips or trims), placed in the box less its style's content margins by the control's alignment, widened by half the outline at each side.
    /// An empty rectangle at the box's centre for any other control or no text.
    /// </summary>
    static Rect2 DrawnTextRect(Control c)
    {
        string text; HorizontalAlignment hAlign; VerticalAlignment vAlign; TextServer.AutowrapMode wrap; bool clips; string style;
        switch (c)
        {
            case Label l:
                text = l.Uppercase ? l.Text.ToUpperInvariant() : l.Text; hAlign = l.HorizontalAlignment; vAlign = l.VerticalAlignment; wrap = l.AutowrapMode;
                clips = l.ClipText || l.TextOverrunBehavior != TextServer.OverrunBehavior.NoTrimming; style = "normal";
                break;
            case Button b:
                text = b.Text; hAlign = b.Alignment; vAlign = VerticalAlignment.Center; wrap = b.AutowrapMode;
                clips = b.ClipText || b.TextOverrunBehavior != TextServer.OverrunBehavior.NoTrimming; style = "normal";
                break;
            default:
                var r = c.GetGlobalRect();
                return new Rect2(r.GetCenter(), Vector2.Zero);
        }
        var font = c.GetThemeFont("font");
        int size = c.GetThemeFontSize("font_size");
        float outline = c.GetThemeConstant("outline_size");
        var box = new Rect2(Vector2.Zero, c.Size);
        if (c.GetThemeStylebox(style) is { } sb)
            box = new Rect2(box.Position + new Vector2(sb.GetMargin(Side.Left), sb.GetMargin(Side.Top)),
                box.Size - new Vector2(sb.GetMargin(Side.Left) + sb.GetMargin(Side.Right), sb.GetMargin(Side.Top) + sb.GetMargin(Side.Bottom)));
        if (font is null || text.Length == 0) return new Rect2(c.GetGlobalTransform() * box.GetCenter(), Vector2.Zero);
        var flags = wrap switch
        {
            TextServer.AutowrapMode.Arbitrary => TextServer.LineBreakFlag.Mandatory | TextServer.LineBreakFlag.GraphemeBound,
            TextServer.AutowrapMode.Word => TextServer.LineBreakFlag.Mandatory | TextServer.LineBreakFlag.WordBound,
            TextServer.AutowrapMode.WordSmart => TextServer.LineBreakFlag.Mandatory | TextServer.LineBreakFlag.WordBound | TextServer.LineBreakFlag.Adaptive,
            _ => TextServer.LineBreakFlag.Mandatory,
        };
        var need = font.GetMultilineStringSize(text, HorizontalAlignment.Left, wrap == TextServer.AutowrapMode.Off ? -1f : box.Size.X, size, -1, flags);
        if (clips) need.X = Mathf.Min(need.X, box.Size.X);
        var (x0, x1) = TextFit.InkSpan(box.Position.X, box.Size.X, need.X, hAlign switch
        {
            HorizontalAlignment.Center => TextFit.Align.Center, HorizontalAlignment.Right => TextFit.Align.End, _ => TextFit.Align.Start,
        });
        var (y0, y1) = TextFit.InkSpan(box.Position.Y, box.Size.Y, need.Y, vAlign switch
        {
            VerticalAlignment.Center => TextFit.Align.Center, VerticalAlignment.Bottom => TextFit.Align.End, _ => TextFit.Align.Start,
        });
        x0 -= outline / 2f; x1 += outline / 2f; y0 -= outline / 2f; y1 += outline / 2f;
        var xf = c.GetGlobalTransform();
        Vector2 a = xf * new Vector2(x0, y0), z = xf * new Vector2(x1, y1);
        return new Rect2(a, z - a).Abs();
    }

    /// <summary>Fable review note 4: a row that runs only in a real window says so when it does not run (a by-name comparison of failures cannot see an absent row).</summary>
    static void SkipRow(string name, string why) => GD.Print($"SELFTEST SKIP {name} - {why}");

    /// <summary>The drawn text of every control lies across inside the frame (within <see cref="TextFit.Tolerance"/>); the detail names each text's span and its overflow.</summary>
    bool TextInFrame(string name, Rect2 frame, params Control[] controls)
    {
        var spans = controls.Select(c => (c, r: DrawnTextRect(c))).ToList();
        bool ok = spans.All(s => TextFit.Inside(s.r.Position.X, s.r.End.X, frame.Position.X, frame.End.X));
        Check(name, ok, $"frame x {frame.Position.X:F1}..{frame.End.X:F1}; " + string.Join(", ", spans.Select(s =>
            $"{s.c.Name} '{(s.c as Label)?.Text ?? (s.c as Button)?.Text}' x {s.r.Position.X:F1}..{s.r.End.X:F1} over {TextFit.Overflow(s.r.Position.X, s.r.End.X, frame.Position.X, frame.End.X):F1}")));
        return ok;
    }

    /// <summary>
    /// The check's own negative case: a label whose box fits a frame exactly but whose one long word, wrapped by words, runs past it must be reported outside (a helper that always passes
    /// would otherwise go unnoticed); the same label with a short word must be inside. The log line gives the measured overflow.
    /// </summary>
    async Task TextFitSelfChecks()
    {
        var probe = new Label
        {
            Name = "TextFitProbe", Text = "UNBREAKABLENICKNAMEOVERFLOWINGTHEFRAME", HorizontalAlignment = HorizontalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.Word,
            Position = new Vector2(40f, 40f), Size = new Vector2(120f, 40f), MouseFilter = Control.MouseFilterEnum.Ignore, Modulate = new Color(1f, 1f, 1f, 0f),
        };
        probe.AddThemeFontSizeOverride("font_size", 20);
        _front.AddChild(probe);
        await Frames(2);
        var box = probe.GetGlobalRect();   // the frame is the box itself: a box check passes by construction
        var drawn = DrawnTextRect(probe);
        bool textOutside = !TextFit.Inside(drawn.Position.X, drawn.End.X, box.Position.X, box.End.X);
        Check("text fit (negative): a long unbreakable word in a narrow box is reported past its frame although the box itself fits", box.Size.X <= 121f && textOutside,
            $"box {box}, drawn {drawn}, overflow {TextFit.Overflow(drawn.Position.X, drawn.End.X, box.Position.X, box.End.X):F1} px");
        GD.Print($"TEXTFIT negative case: box x {box.Position.X:F1}..{box.End.X:F1}, drawn x {drawn.Position.X:F1}..{drawn.End.X:F1}, overflow {TextFit.Overflow(drawn.Position.X, drawn.End.X, box.Position.X, box.End.X):F1} px");
        probe.Text = "SHORT";
        await Frames(2);
        box = probe.GetGlobalRect();
        drawn = DrawnTextRect(probe);
        Check("text fit: a short word in the same box is inside", drawn.Size.X > 0f && TextFit.Inside(drawn.Position.X, drawn.End.X, box.Position.X, box.End.X), $"box {box}, drawn {drawn}");
        probe.QueueFree();
    }
}
