using System;
using System.Linq;
using Godot;
using SmClient.Customizer;

namespace SmClient.FrontEnd;

/// <summary>
/// Phase 4b: the rows of the concept's Options page (panel 04). Every row is laid out on the concept's own grid (row pitch 31.2, label column from x 128, columns 284 apart, the concept's label lettering size and its
/// own slider, switch and pill art), in two columns when the labels fit and one when they do not; the page scrolls inside the frame as before. All numbers are the concept's screen pixels times the window's scale.
/// </summary>
public sealed partial class OptionsView
{
    /// <summary>The concept's row geometry (screen pixels): content left, column width and stride, the content's width, the first row's top below the rows area.</summary>
    /// <summary>The Options rows are a little tighter than the concept's 31.2 so the RENDERER line fits under the twelve controls without a scroll bar (Opus review 1).</summary>
    const float RowPitch = 29f;
    const float RowsLeft = 8f, ColWidth = 272f, ColStride = 284f, ContentWidth = 542f, RowsTop = 4.4f, SliderValueWidth = 32f;

    /// <summary>The last layout the rows were given (the comparison tool and the self-test read it): columns, label column and control width in UI pixels.</summary>
    public (int Columns, float LabelWidth, float ColumnWidth) RowLayout { get; private set; }

    void StyleRows(float s)
    {
        if (!_concept || (Mathf.IsEqualApprox(_rowsScale, s) && _rowsKey == UiType.Key)) return;
        _rowsScale = s; _rowsKey = UiType.Key;
        if (Tab == Crosshair) { StyleCrosshairRows(s); StyleScrollBar(s); return; }   // crosshair-1201: one column beside the preview (OptionsView.Crosshair.cs)
        PlaceUnder(2);   // AddUnder rows: first where they stand in two columns, again below if the page turns out to need one
        var rows = _grid.GetChildren().OfType<Control>().ToList();
        float LabelOf(Control r) => r switch { UiKit.MenuChoice c => c.ConceptLabelWidth(s), UiKit.MenuSlider sl => sl.ConceptLabelWidth(s), IConceptRow cr => cr.ConceptLabelWidth(s), _ => 0f };
        // One value width and one track width for every slider of the tab (Opus review 2): the widest value any slider shows, the shortest track the columns leave.
        var sliders = rows.OfType<UiKit.MenuSlider>().ToList();
        float valueAll = ValueColumnWidth(sliders, s, sliders.Any(x => x.Slider.Name == "FovSlider") ? 88f : SliderValueWidth);
        float CtlNeed(Control r) => r switch { UiKit.MenuChoice c => c.ConceptControlWidth(s), UiKit.MenuSlider => 60f * s + valueAll + 4f * s, IConceptRow cr => cr.ConceptControlWidth(s), _ => 0f };
        // Two columns when both fit the rows area. Each column has its own label width (the concept's first is 104 wide) and the control width its widest row needs; the second column starts at the concept's stride (284)
        // when it leaves room, else as far left as the first column allows.
        float[] Col(int n) => Enumerable.Range(0, n).Select(c => Mathf.Max(104f * s, rows.Where((_, i) => i % n == c).Select(LabelOf).DefaultIfEmpty(0f).Max() + 12f * s)).ToArray();
        // A row with no label of its own (the HUD tab's preview and action rows) starts at the column's left edge: it needs only its controls' width.
        float RowNeed(Control r, float lab) => r is IConceptRow cr && cr.ConceptLabelWidth(s) <= 0f ? cr.ConceptControlWidth(s) : lab + CtlNeed(r);
        float[] Need(int n, float[] lab) => Enumerable.Range(0, n).Select(c => rows.Where((_, i) => i % n == c).Select(r => RowNeed(r, lab[c])).DefaultIfEmpty(lab[c]).Max()).ToArray();
        var two2 = Col(2); var need2 = Need(2, two2);
        float avail = (ContentWidth - RowsLeft - 6f) * s, gap = 8f * s;
        bool two = rows.Count > 1 && need2[0] + gap + need2[1] <= avail;
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--dump-rows") >= 0) GD.Print($"options rows: need {need2[0] / s:0.0} + {need2[1] / s:0.0} + gap vs {avail / s:0.0}; labels {two2[0] / s:0.0} {two2[1] / s:0.0}");
        float stride = two ? Mathf.Clamp(ColStride * s, need2[0] + gap, avail - 100f * s) : 0f;   // the second column starts at the same x on every tab
        var labelWs = two ? two2 : [Mathf.Max(Col(1)[0], 150f * s)];
        var colWs = two ? new[] { need2[0], Mathf.Min(need2[1], avail - stride) } : [(ContentWidth - RowsLeft - 12f) * s];
        if (!two && _under.Count > 0) { PlaceUnder(1); rows = _grid.GetChildren().OfType<Control>().ToList(); }
        _grid.Columns = two ? 2 : 1;
        _grid.AddThemeConstantOverride("h_separation", two ? Mathf.RoundToInt(stride - colWs[0]) : 0); _grid.AddThemeConstantOverride("v_separation", 0);
        _rowsMargin.AddThemeConstantOverride("margin_left", Mathf.RoundToInt(RowsLeft * s)); _rowsMargin.AddThemeConstantOverride("margin_top", Mathf.RoundToInt(RowsTop * s));
        _rowsMargin.AddThemeConstantOverride("margin_right", 0); _rowsMargin.AddThemeConstantOverride("margin_bottom", Mathf.RoundToInt(6f * s));
        RowLayout = (two ? 2 : 1, labelWs[0], colWs[0]);
        StyleTop(s, labelWs[0]);   // batch 11: NICKNAME takes the first column's label width (OptionsView.Nickname.cs)
        // One pill width, one slider width and one start x for every control of a column (Opus review 1): the widest pill the tab needs, a track as long as the tightest column leaves.
        float pillW = rows.OfType<UiKit.MenuChoice>().Select(c => c.ConceptControlWidth(s)).DefaultIfEmpty(0f).Max();
        float trackW = (two ? 140f : 220f) * s;
        // ui-slice1 repair (Fable review 1): with the value right-aligned at the column's edge, a column whose long label leaves little room (CONTROLS: GAMEPAD LOOK SENSITIVITY) takes a track down to 48 instead of 56,
        // so "1.00x" fits between the track and the edge instead of running into the scroll bar's gutter. --old-ui-slice1 keeps 56.
        float trackFloor = (UiSlice1.Old ? 56f : 48f) * s;
        float trackAll = sliders.Count == 0 ? trackW : sliders.Min(x => { int k = rows.IndexOf(x); return Mathf.Min(trackW, Mathf.Max(trackFloor, colWs[k % colWs.Length] - labelWs[k % labelWs.Length] - valueAll - 16f * s)); });
        bool slice1 = !UiSlice1.Old;
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i]; float labelW = labelWs[i % labelWs.Length], colW = colWs[i % colWs.Length], ctlW = colW - labelW;
            r.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
            // ui-slice1-build-1208 (owner-approved plate 3): one value column per side. Every control starts at the label column plus 8 and the numbers end at one edge: the wider of the pill and the track with its value.
            float pillCol = Mathf.Min(ctlW, Mathf.Max(pillW, 117f * s)) - Mathf.Min(8f * s, ctlW);
            float valueEdge = labelW + 8f * s + Mathf.Min(ctlW - 8f * s, Mathf.Max(pillCol, trackAll + 6f * s + valueAll));
            switch (r)
            {
                case UiKit.MenuChoice c: c.ConceptPitch = RowPitch; c.FixedPill = true; c.FocusRing = slice1; c.StartInset = slice1 ? 8f * s : -1f; c.UseConcept(s, labelW, Mathf.Min(ctlW, Mathf.Max(pillW, 117f * s))); break;
                case UiKit.MenuSlider sl:
                    sl.ConceptPitch = RowPitch; sl.FocusRing = slice1; sl.UseConcept(s, labelW, trackAll, valueAll, slice1 ? valueEdge : 0f);
                    break;
                case HudRow hr: hr.ValueColumn = slice1 ? valueEdge - labelW - 8f * s : 0f; hr.UseConcept(s, labelW, colW, RowPitch); break;
                case IConceptRow cr: cr.UseConcept(s, labelW, colW, RowPitch); break;   // HUD options: the HUD tab's own rows (OptionsView.Hud.cs)
            }
            r.CustomMinimumSize = new Vector2(colW, RowPitch * s);
        }
        float labelW0 = labelWs[0];
        foreach (var w in _wide.GetChildren().OfType<Control>()) StyleWide(w, s, labelW0);
        _grid.UpdateMinimumSize(); _wide.UpdateMinimumSize();
        StyleScrollBar(s);
        DumpRows();
    }

    /// <summary>
    /// shared-menu-1217: the value column of a tab's sliders (window px): the concept's reserve (<paramref name="reserveConcept"/> concept px: 32, 88 with FIELD OF VIEW), or the widest value words the sliders
    /// show at the row lettering's value level if wider, never narrower than "100%" (every percentage up to 100 % and the 1.00x factors fit it). The value level of classic-ui-1210 M1 made "100%" wider than
    /// the 32 px reserve, so the right-aligned values ran past the column's edge and their rows. <c>--old-ui-slice1</c>: the reserve alone, as before.
    /// </summary>
    static float ValueColumnWidth(System.Collections.Generic.IReadOnlyList<UiKit.MenuSlider> sliders, float s, float reserveConcept)
    {
        float reserve = reserveConcept * s;
        if (UiSlice1.Old || sliders.Count == 0) return reserve;
        // release-aids-61 (review N1): also the words at both ends of each slider's range (FIELD OF VIEW's "66° (ORIGINAL)"), so the column does not follow the value shown when the tab was laid out.
        return Mathf.Max(reserve, sliders.Max(x => x.RangeValueWords.Append("100%").Max(w => x.ConceptValueWidth(w))));
    }

    /// <summary>
    /// ui-slice1-build-1208 (owner-approved plate 3): the rows' scroll bar in the frame's own steel, in the gutter the columns leave at the rows area's right (they end 13 grid px before it, and the bar is 6 wide, so it
    /// never covers a control and the layout does not move when it shows): a recessed channel with a thin steel lip and a gold grabber, warmer under the pointer. <c>--old-ui-slice1</c>: Godot's own bar.
    /// </summary>
    void StyleScrollBar(float s)
    {
        if (UiSlice1.Old) return;
        var bar = _list.GetVScrollBar();
        float w = Mathf.Max(4f, Mathf.Round(6f * s));
        Steel.SteelStyle Box(Steel.Kind kind) { var b = new Steel.SteelStyle(kind, Mathf.Max(1f, 1.5f * s), w / 2f, w / 2f); return b; }
        bar.AddThemeStyleboxOverride("scroll", Box(Steel.Kind.Recess)); bar.AddThemeStyleboxOverride("scroll_focus", Box(Steel.Kind.Recess));
        bar.AddThemeStyleboxOverride("grabber", Box(Steel.Kind.Gold)); bar.AddThemeStyleboxOverride("grabber_highlight", Box(Steel.Kind.Gold)); bar.AddThemeStyleboxOverride("grabber_pressed", Box(Steel.Kind.Gold));
        bar.SelfModulate = Colors.White;
        bar.CustomMinimumSize = new Vector2(w, 0f);
        bar.SetMeta("ui_slice1_bar", true);
    }

    /// <summary>Screenshot and measuring aid (<c>--dump-rows &lt;file&gt;</c>): once the page has settled, writes each row control's rectangle in the concept's screen pixels (kind, label, x, y, w, h), for <c>--ui-compare-panel ... --rows</c>.</summary>
    void DumpRows()
    {
        var args = OS.GetCmdlineUserArgs(); int i = Array.IndexOf(args, "--dump-rows");
        if (i < 0 || i + 1 >= args.Length || GetTree() is not { } tree) return;
        string path = args[i + 1];
        tree.CreateTimer(1.2).Timeout += () =>
        {
            if (!IsInstanceValid(this)) return;
            var (s, o) = PanelMap();   // written in v2 pixels (the reference's own)
            Rect2 Sc(Control row, Rect2 local) { var p = (row.GlobalPosition - GlobalPosition + local.Position - o) / (s * UiTextureBuilder.GridPerV2); return new Rect2(p, local.Size / (s * UiTextureBuilder.GridPerV2)); }
            var lines = new System.Collections.Generic.List<string>();
            foreach (var r in _grid.GetChildren().OfType<Control>())
            {
                switch (r)
                {
                    case UiKit.MenuChoice c: { var q = Sc(c, c.ConceptControlRect); lines.Add(FormattableString.Invariant($"{(c.Values.Count == 2 && c.Values[0] == "OFF" ? "switch" + c.Index : "pill")}|{c.Text}|{q.Position.X:0.##}|{q.Position.Y:0.##}|{q.Size.X:0.##}|{q.Size.Y:0.##}")); break; }
                    case UiKit.MenuSlider sl: { var q = Sc(sl, sl.ConceptTrackRect); lines.Add(FormattableString.Invariant($"slider|{sl.LabelText}|{q.Position.X:0.##}|{q.Position.Y:0.##}|{q.Size.X:0.##}|{q.Size.Y:0.##}")); break; }
                }
            }
            System.IO.File.WriteAllLines(path, lines);
        };
    }

    /// <summary>The one lettering of the plates (tabs, APPLY, REVERT, BACK): the row face at <paramref name="size"/> (concept pixels), light on a dark plate, dark ink on gold (the pressed tab, the gold APPLY).</summary>
    static void PlateText(Button b, float s, float size, bool goldPressed, bool goldRest = false)
    {
        b.AddThemeFontOverride("font", UiKit.ConceptFont());
        b.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Plate));
        b.AddThemeConstantOverride("outline_size", 0);
        b.ClipText = false;
        Color light = UiText.Old ? new Color(0.84f, 0.83f, 0.80f) : UiText.Bone, dark = UiText.Old ? new Color(0.10f, 0.06f, 0.02f) : UiText.InkOnGold;   // classic-ui-1210 M1: bone on steel, ink on gold
        foreach (var c in new[] { "font_color", "font_hover_color", "font_focus_color", "font_disabled_color" }) b.AddThemeColorOverride(c, goldRest ? dark : light);
        foreach (var c in new[] { "font_pressed_color", "font_hover_pressed_color" }) b.AddThemeColorOverride(c, goldPressed ? dark : light);
    }

    /// <summary>A row under the columns: the RENDERER note in the row lettering, KEYBINDS as one of the concept's own plates.</summary>
    void StyleWide(Control w, float s, float labelW)
    {
        _wide.AddThemeConstantOverride("separation", 0);
        if (w is Button b)
        {
            b.CustomMinimumSize = new Vector2(Mathf.Max(190f * s, 150f * s), 26.5f * s);
            b.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
            b.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Plate));
            if (ConceptArt.Get("opt-plate-blank") is not null && ConceptArt.Get("opt-plate-gold-blank") is not null)
            {
                PaintedButtons.Apply(b, "opt-plate-blank", "opt-plate-gold-blank", new PaintedButtons.Pad(3, 4, 3, 4), new PaintedButtons.Pad(3, 4, 3, 5), s, true, paintedText: false, noGlow: false);
                foreach (var c in new[] { "font_color", "font_hover_color", "font_focus_color" }) b.AddThemeColorOverride(c, UiText.Old ? new Color(0.84f, 0.83f, 0.80f) : UiText.Bone);
                foreach (var c in new[] { "font_pressed_color", "font_hover_pressed_color" }) b.AddThemeColorOverride(c, UiText.Old ? new Color(0.10f, 0.06f, 0.02f) : UiText.InkOnGold);
            }
            return;
        }
        w.CustomMinimumSize = new Vector2(0f, RowPitch * s);
        foreach (var l in w.GetChildren().OfType<Label>())
        {
            bool caption = UiText.SameText(l.Text, "Renderer");
            l.AddThemeFontSizeOverride("font_size", UiType.Px(caption ? UiType.Label : UiType.Value)); l.AddThemeFontOverride("font", UiKit.ConceptFont());
            l.VerticalAlignment = VerticalAlignment.Center;
            if (caption) { l.OffsetRight = labelW; l.AddThemeColorOverride("font_color", new Color(0.93f, 0.92f, 0.89f)); }
            else { l.OffsetLeft = labelW; l.AutowrapMode = TextServer.AutowrapMode.Off; }
        }
    }
}
