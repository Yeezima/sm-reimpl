using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Godot;

namespace SmClient.Customizer;

/// <summary>
/// ui/text-scale (owner, 2026-11-18): lists every piece of visible live text of a screen with its theme font size and the size it has on the window's pixels (font size times the window's stretch scale),
/// so one level of text can be compared across screens and resolutions. A screenshot aid (<c>--text-audit &lt;file&gt;</c>, written when the screenshot is taken) and the data of the self-test that checks
/// one size per level. Menus only; never reads or draws anything of the in-game HUD.
/// classic-ui-1210 M1: each line also carries the control's rectangle and the box its text sits in, in window pixels, its alignment and its ink, for the even-padding check on captures
/// (tools/ui-measure/padding_check.py).
/// </summary>
public static class UiTextAudit
{
    public readonly record struct Item(string Kind, string Path, string Text, int FontSize, float WindowPx, string Face, bool Fractional)
    {
        /// <summary>The control's rectangle in window pixels.</summary>
        public Rect2 Rect { get; init; }
        /// <summary>The box its text is centred or inset in, in window pixels: the value pill of an option row, else the control.</summary>
        public Rect2 Box { get; init; }
        public string Align { get; init; }
        public string Ink { get; init; }
        /// <summary>The width the text needs on one line in window pixels (0: not measured, a control that draws its own text). The padding check looks for the text's ink only in that width round the box's centre (M1 review repairs).</summary>
        public float Need { get; init; }
    }

    /// <summary>The window's stretch scale (window pixels per virtual pixel) of the viewport holding <paramref name="node"/>.</summary>
    public static float WindowScale(Node node) => node.GetViewport()?.GetFinalTransform().Scale.X ?? 1f;

    public static List<Item> Collect(Node root)
    {
        var list = new List<Item>();
        Walk(root, root, WindowScale(root), list);
        return list;
    }

    static void Walk(Node root, Node n, float scale, List<Item> into)
    {
        if (n is CanvasItem { Visible: false }) return;
        if (n is Control c)
        {
            string? text = null; Color ink = Colors.White;
            switch (c)
            {
                case Button b when b.Text.Length == 0 && b.HasMeta(PadBoxMeta) && b.HasMeta(PadInkMeta): text = "[" + b.Name + "]"; ink = b.GetMeta(PadInkMeta).AsColor(); break;   // a row that draws its own text (the host screens)
                case Button b: text = b.Text; ink = b.HasFocus() ? b.GetThemeColor("font_focus_color") : b.GetThemeColor("font_color"); break;
                case Label l: text = l.Text; ink = l.GetThemeColor("font_color"); break;
                case LineEdit le: text = le.Text.Length > 0 ? le.Text : le.PlaceholderText; ink = le.GetThemeColor("font_color"); break;
                case RichTextLabel rt: text = rt.GetParsedText(); ink = rt.GetThemeColor("default_color"); break;
            }
            if (!string.IsNullOrWhiteSpace(text) && ink.A > 0.05f && c.IsVisibleInTree())
            {
                bool rich = c is RichTextLabel;
                int size = c.GetThemeFontSize(rich ? "normal_font_size" : "font_size");
                var font = c.GetThemeFont(rich ? "normal_font" : "font");
                float px = size * scale;
                var rect = WindowRect(c, new Rect2(Vector2.Zero, c.Size));
                var box = c is UiKit.MenuChoice { IsSteel: true } ch ? WindowRect(c, ch.PillRect) : c.HasMeta(PadBoxMeta) ? WindowRect(c, c.GetMeta(PadBoxMeta).AsRect2()) : rect;
                string align = c.HasMeta(PadBoxMeta) ? "Center" : c switch { Button bb => bb.Alignment.ToString(), Label ll => ll.HorizontalAlignment.ToString(), _ => "-" };
                into.Add(new Item(n.GetClass(), root.GetPathTo(n).ToString(), text!.Replace("\n", " / "), size, px, font?.GetFontName() ?? "?", Math.Abs(px - MathF.Round(px)) > 0.02f)
                    { Rect = rect, Box = box, Align = align, Ink = ink.ToHtml(false), Need = text!.StartsWith('[') || font is null ? 0f : font.GetStringSize(text!, HorizontalAlignment.Left, -1, size).X * scale });
            }
        }
        foreach (var child in n.GetChildren()) Walk(root, child, scale, into);
    }

    /// <summary>A control that draws its text in a box of its own (a custom-drawn plate) sets this meta to that box (a Rect2 in its own space) for the padding check.</summary>
    public const string PadBoxMeta = "pad_box";
    /// <summary>The ink such a control draws its text in now (with <see cref="PadBoxMeta"/>).</summary>
    public const string PadInkMeta = "pad_ink";

    /// <summary>A rectangle of a control's own space in window pixels (the viewport's stretch included).</summary>
    public static Rect2 WindowRect(Control c, Rect2 local)
    {
        var t = c.GetViewport().GetFinalTransform() * c.GetGlobalTransformWithCanvas();
        var a = t * local.Position; var b = t * local.End;
        return new Rect2(a, b - a);
    }

    public static string Dump(Node root)
    {
        var sb = new StringBuilder();
        var rect = root.GetViewport().GetVisibleRect().Size;
        sb.Append(CultureInfo.InvariantCulture, $"scale|{WindowScale(root):0.####}|{rect.X:0}x{rect.Y:0}\n");
        foreach (var i in Collect(root))
            sb.Append(CultureInfo.InvariantCulture, $"{i.Kind}|{i.FontSize}|{i.WindowPx:0.##}|{(i.Fractional ? "FRAC" : "int")}|{i.Face}|{i.Text}|{i.Path}|{R(i.Rect)}|{R(i.Box)}|{i.Align}|{i.Ink}|{i.Need:0.#}\n");   // the last field (the text's one-line width) since the M1 review repairs
        return sb.ToString();
    }

    static string R(Rect2 r) => string.Create(CultureInfo.InvariantCulture, $"{r.Position.X:0.#},{r.Position.Y:0.#},{r.Size.X:0.#},{r.Size.Y:0.#}");
}
