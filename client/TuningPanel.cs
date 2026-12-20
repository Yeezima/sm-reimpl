using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using SmNet;
using SmSim;

namespace SmClient;

/// <summary>
/// tuning-panel M1-T3 (brief tuning-panel v1; approved mockup v2 <c>weapons.png</c> / <c>melee.png</c>): the gameplay tuning panel, opened from the F7 tools menu on a This PC only
/// <c>--dev-tools</c> match. Opaque; the F8 panel's colours and 2 px gold border. Top bar: search over every tab, Changed only, Advanced (one switch for every tab), the count of values
/// that differ from the original, EXPORT, the export list, IMPORT, RESET ALL. Tabs in the owner's order with their change counts; a list tab has its targets on the left. Each group: a blue
/// heading (with the twin link line and UNLINK / LINK where the target has Loyalist, Chaos or relic twins), then rows of name, value, unit, original, the Applies tag (NEXT SPAWN, ...) and
/// RESET; a read-only mirror of a host rule shows its value without an editor. The Advanced rows sit in a lighter box with a 1 px grey border, aligned to the columns above. Footer: the
/// sync state and the This PC only note. Pad: LB / RB tabs, D-pad left / right items (M3-P P6), D-pad up / down rows, UNLINK / LINK and the top bar, A press or edit, X reset row, Y Changed only, B back. The logic is <see cref="TuningPanelModel"/>; edits go through
/// <see cref="ITuneLink"/> (M1-T2's client state, or <see cref="LocalTuneLink"/>'s preview). Client only.
/// </summary>
public partial class TuningPanel : CanvasLayer
{
    /// <summary>Test aid: opens the tools menu's tuning panel at the start (a <c>--dev-tools</c> match).</summary>
    public const string PanelArg = "--tuning-panel";

    // the columns (px); the Advanced box uses the same, so its rows line up with the rows above (mockup v2 fix)
    const int ColDot = 22, ColLabel = 290, ColValue = 132, ColUnit = 150, ColOriginal = 170, ColApplies = 150, ColReset = 80, ItemsWidth = 260;

    readonly Func<ITuneLink?> _link;
    readonly ITuneFiles? _files;
    readonly Action _close;
    readonly TuningPanelModel _model = new(TuneCatalog.Default);   // replaced in the constructor when the view passes its labels
    PanelContainer? _panel;
    LineEdit? _search;
    CheckBox? _changedOnly, _advanced;
    Label? _count, _status, _audience, _refusal, _message, _heading, _headingSide;
    HBoxContainer? _info;
    OptionButton? _imports;
    Button? _export, _import, _resetAll;
    HBoxContainer? _tabs;
    VBoxContainer? _items, _rows;
    Control? _itemsFrame;
    ScrollContainer? _scroll, _itemScroll;
    string _drawn = "";
    int _linkVersion;
    bool _building;
    string _say = "";
    readonly List<(TunePanelRow Row, SpinBox? Spin, PanelContainer Box)> _padRows = [];
    // M3-P (P6): the pad's stops in screen order (the model's TunePad), each with the control it highlights and what A does there
    IReadOnlyList<TunePadStop> _padStops = [];
    readonly List<(Control Control, Action? Press)> _padTargets = [];

    public TuningPanel(Func<ITuneLink?> link, ITuneFiles? files, Action close, Func<string, string>? label = null)
    {
        if (label is not null) _model = new TuningPanelModel(TuneCatalog.Default) { Label = label };
        _link = link;
        _files = files;
        _close = close;
        Layer = 96;
        Name = "TuningPanel";
    }

    public bool IsOpen => _panel?.Visible == true;
    /// <summary>The panel's model (filters and twin links; the self-test reads it).</summary>
    public TuningPanelModel Model => _model;
    /// <summary>The frame (the self-test checks it is opaque).</summary>
    public PanelContainer? Frame => _panel;
    /// <summary>The search box (the self-test checks its placeholder fits).</summary>
    public LineEdit? SearchBox => _search;
    /// <summary>The value rows drawn now, in order (the self-test counts them).</summary>
    public IReadOnlyList<TunePanelRow> DrawnRows => _padRows.Select(r => r.Row).ToArray();
    /// <summary>The status line's text.</summary>
    public string StatusText => string.Join("  ", new[] { _status?.Text, _audience?.Text, _refusal?.Text }.Where(t => t is { Length: > 0 }));

    public override void _Ready()
    {
        var panel = new PanelContainer { Name = "Panel", MouseFilter = Control.MouseFilterEnum.Stop, Visible = false, Position = new Vector2(8, 8), CustomMinimumSize = new Vector2(1340, 0) };
        panel.AddThemeStyleboxOverride("panel", ToolsMenu.WindowStyle(1f));   // opaque (mockup v2): no match text through it
        AddChild(panel);
        _panel = panel;
        var outer = new VBoxContainer();
        outer.AddThemeConstantOverride("separation", 6);
        panel.AddChild(outer);
        // the title (mockup v2's line, in the front end's short texts: M3-P text audit)
        var title = new HBoxContainer(); title.AddThemeConstantOverride("separation", 10); outer.AddChild(title);
        for (int i = 0; i < TuningPanelModel.TitleParts.Count; i++)
        {
            if (i >= 2) title.AddChild(new Label { Text = "-", Modulate = ToolsMenu.TitleGold });
            title.AddChild(new Label { Text = TuningPanelModel.TitleParts[i], Modulate = ToolsMenu.TitleGold });
        }

        var bar = new HBoxContainer(); bar.AddThemeConstantOverride("separation", 10); outer.AddChild(bar);
        _search = new LineEdit { PlaceholderText = "Search all tabs", CustomMinimumSize = new Vector2(250, 0), Name = "Search" };
        _search.TextChanged += t => { _model.Search = t; Redraw(true); };
        bar.AddChild(_search);
        _changedOnly = new CheckBox { Text = "Changed only", FocusMode = Control.FocusModeEnum.None };
        _changedOnly.Toggled += on => { _model.ChangedOnly = on; Redraw(true); };
        bar.AddChild(_changedOnly);
        _advanced = new CheckBox { Text = "Advanced", FocusMode = Control.FocusModeEnum.None, TooltipText = "Hit times and durations: they move the simulation, not the animation." };
        _advanced.Toggled += on => { _model.Advanced = on; Redraw(true); };
        bar.AddChild(_advanced);
        _count = new Label { Modulate = ToolsMenu.Blue, CustomMinimumSize = new Vector2(250, 0) };
        bar.AddChild(_count);
        _export = Btn(bar, "EXPORT", Export, "Writes the changed values to a new file in the tuning exports folder.");
        _imports = new OptionButton { CustomMinimumSize = new Vector2(250, 0) };
        bar.AddChild(_imports);
        _import = Btn(bar, "IMPORT", Import, "Loads the chosen export and applies it live.");
        _resetAll = Btn(bar, "RESET ALL", ResetAll, "Puts every value back to the original.");

        _tabs = new HBoxContainer(); _tabs.AddThemeConstantOverride("separation", 4); outer.AddChild(_tabs);
        var group = new ButtonGroup();
        foreach (var tab in TuningPanelModel.Tabs)
        {
            var t = tab;
            var b = new Button { ToggleMode = true, ButtonGroup = group, FocusMode = Control.FocusModeEnum.None, Name = "Tab" + tab };
            b.Pressed += () => { _model.SelectTab(t); Redraw(true); };
            _tabs.AddChild(b);
        }

        var body = new HBoxContainer(); body.AddThemeConstantOverride("separation", 14); outer.AddChild(body);
        var itemsFrame = new VBoxContainer { CustomMinimumSize = new Vector2(ItemsWidth, 0) };
        itemsFrame.AddChild(new Label { Text = "ITEM", Modulate = ToolsMenu.Blue });
        _items = new VBoxContainer();
        _itemScroll = new ScrollContainer { CustomMinimumSize = new Vector2(ItemsWidth, 640), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };   // M2: a long weapon list scrolls
        _itemScroll.AddChild(_items);
        itemsFrame.AddChild(_itemScroll);
        body.AddChild(itemsFrame);
        _itemsFrame = itemsFrame;
        var right = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        right.AddThemeConstantOverride("separation", 4);
        body.AddChild(right);
        var headLine = new HBoxContainer(); headLine.AddThemeConstantOverride("separation", 12); right.AddChild(headLine);
        _heading = new Label { Modulate = ToolsMenu.Blue };
        headLine.AddChild(_heading);
        _headingSide = new Label { Modulate = ToolsMenu.Blue, MouseFilter = Control.MouseFilterEnum.Pass };   // "(Loyalist; Chaos twin: ...)": its own label (text audit)
        headLine.AddChild(_headingSide);
        _info = new HBoxContainer(); _info.AddThemeConstantOverride("separation", 14);
        right.AddChild(_info);
        var header = new HBoxContainer(); header.AddThemeConstantOverride("separation", 0); right.AddChild(header);
        Cell(header, "", ColDot); Cell(header, "", ColLabel);
        Cell(header, "Value", ColValue, ToolsMenu.Grey); Cell(header, "Unit", ColUnit, ToolsMenu.Grey); Cell(header, "Original", ColOriginal, ToolsMenu.Grey); Cell(header, "Applies", ColApplies, ToolsMenu.Grey);
        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(ColDot + ColLabel + ColValue + ColUnit + ColOriginal + ColApplies + ColReset + 24, 640), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        right.AddChild(scroll);
        _scroll = scroll;
        _rows = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _rows.AddThemeConstantOverride("separation", 2);
        scroll.AddChild(_rows);

        outer.AddChild(new HSeparator());
        var foot = new HBoxContainer(); outer.AddChild(foot);
        foot.AddThemeConstantOverride("separation", 14);
        _status = new Label { MouseFilter = Control.MouseFilterEnum.Pass };   // M3-P: the sync state, who the set goes to and a refusal are three short labels (text audit); the tooltip has the whole line
        foot.AddChild(_status);
        _audience = new Label { Modulate = ToolsMenu.Grey, MouseFilter = Control.MouseFilterEnum.Pass };
        foot.AddChild(_audience);
        // the server's refusal: a refusal line, which the front end's text rule lets run long (UiKit.TextKind "refusal"); cut at the panel's width, the tooltip has it all
        _refusal = SmClient.Customizer.UiKit.TextKind(new Label { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, MouseFilter = Control.MouseFilterEnum.Pass, Modulate = new Color(1f, 0.6f, 0.3f) }, "refusal");
        foot.AddChild(_refusal);
        Btn(foot, "CLOSE", () => _close(), "Closes the panel (Esc).");
        _message = SmClient.Customizer.UiKit.TextKind(new Label { Modulate = ToolsMenu.Grey }, "progress");   // the panel's progress line (what the last edit sent)
        outer.AddChild(_message);
        var note = new HBoxContainer(); note.AddThemeConstantOverride("separation", 14); outer.AddChild(note);
        note.TooltipText = "Public, LAN and Internet servers never take edits. Exports hold changed values only.";
        foreach (var part in TuningPanelModel.FooterNotes) note.AddChild(new Label { Text = part, Modulate = ToolsMenu.Grey });
        RefreshImports();
    }

    static Button Btn(Control into, string text, Action onPress, string tip)
    {
        var b = new Button { Text = text, TooltipText = tip, FocusMode = Control.FocusModeEnum.None };
        b.Pressed += onPress;
        into.AddChild(b);
        return b;
    }

    static Label Cell(Control into, string text, int width, Color? colour = null)
    {
        var l = new Label { Text = text, CustomMinimumSize = new Vector2(width, 0), ClipText = true, VerticalAlignment = VerticalAlignment.Center, Modulate = colour ?? Colors.White, MouseFilter = Control.MouseFilterEnum.Pass };
        into.AddChild(l);
        return l;
    }

    void Say(string text) { _say = text; GD.Print("tuning: " + text); }

    // ---- opening ----

    /// <summary>Shows or hides the panel. The tools menu keeps the mouse free while any tools window is up.</summary>
    public void SetOpen(bool open)
    {
        if (_panel is null || open == _panel.Visible) return;
        _panel.Visible = open;
        if (open) { RefreshImports(); FitHeight(); Redraw(true); }
    }

    // ---- drawing ----

    /// <summary>Called every frame while open: redraws the rows when the set, a filter or a link changed, and the status line always.</summary>
    public void Sync()
    {
        FitHeight();
        Redraw(false);
    }

    /// <summary>The row area takes what the window leaves (at most 640 px): at 900 px the footer stays on screen, and a longer tab scrolls inside the row area.</summary>
    void FitHeight()
    {
        if (_scroll is null) return;
        float view = GetViewport()?.GetVisibleRect().Size.Y ?? 1080f;
        float want = Math.Clamp(view - 410f, 180f, 640f);
        if (Math.Abs(_scroll.CustomMinimumSize.Y - want) <= 0.5f) return;
        _scroll.CustomMinimumSize = new Vector2(_scroll.CustomMinimumSize.X, want);
        if (_itemScroll is not null) _itemScroll.CustomMinimumSize = new Vector2(ItemsWidth, want + 50);
        if (_panel is not null) _panel.Size = Vector2.Zero;   // shrink back to the content after a taller fit
    }

    void Redraw(bool force)
    {
        if (_link() is not { } link || _rows is null) return;
        var baseline = link.TuneBaseline;
        var set = link.TuneSet;
        string sig = $"{set.Hash:x8}/{set.Count}/{_model.Tab}/{_model.List}/{_model.Item}/{_model.Search}/{_model.ChangedOnly}/{_model.Advanced}/{_linkVersion}/{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(baseline)}/{link.TuneLive}/{link.TuneCanEdit}";
        _model.ReadOnly = !link.TuneCanEdit;   // review P4: a spectator's panel shows the values and edits nothing
        if (force || sig != _drawn)
        {
            _drawn = sig;
            Build(link, baseline, set);
        }
        UpdateStatus(link, set);
    }

    void Build(ITuneLink link, SimConfig baseline, TuningSet set)
    {
        _building = true;
        try
        {
            // tabs: the name and the count of changed values on each
            for (int i = 0; i < TuningPanelModel.Tabs.Count; i++)
            {
                var tab = TuningPanelModel.Tabs[i];
                var b = (Button)_tabs!.GetChild(i);
                int n = _model.ChangedIn(tab, set);
                b.Text = TuningPanelModel.TabName(tab) + (n > 0 ? $" ({n})" : "");
                b.SetPressedNoSignal(tab == _model.Tab && _model.Search.Trim().Length == 0);
            }

            // the item list of a list tab
            foreach (var c in _items!.GetChildren()) { _items.RemoveChild(c); c.QueueFree(); }
            bool searching = _model.Search.Trim().Length > 0;
            var items = searching ? [] : _model.ItemList(baseline);
            _itemsFrame!.Visible = items.Count > 0;
            if (items.Count > 0 && !items.Any(i => _model.IsSelected(i, items))) _model.Select(items[0]);   // a twin folded back under its Loyalist entry, or a new tab
            foreach (var item in items)
            {
                var it = item;
                int changed = _model.ChangedInItem(it, items, set, baseline);   // M3-P: per list (a strike and a charge of one wargear count apart), a perk its copies
                var b = new Button { Text = it.Label, ToggleMode = true, Alignment = HorizontalAlignment.Left, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(ItemsWidth - 14, 0), TooltipText = it.Name, ClipText = true };
                if (changed > 0)   // the count is its own label at the button's right (text audit: "Combat knife: light 1  (2)" would be one long text)
                {
                    var n = new Label { Text = $"({changed})", HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
                    n.SetAnchorsPreset(Control.LayoutPreset.FullRect);
                    n.OffsetRight = -8;
                    b.AddChild(n);
                }
                b.SetPressedNoSignal(_model.IsSelected(it, items));
                b.Pressed += () => { _model.Select(it); Redraw(true); };
                _items.AddChild(b);
            }

            var shown = items.FirstOrDefault(i => _model.IsSelected(i, items));
            var (head, side) = searching || shown is null ? (searching ? "SEARCH: EVERY TAB" : TuningPanelModel.TabName(_model.Tab).ToUpperInvariant(), "") : _model.ItemHeadingShort(shown, baseline);
            _heading!.Text = head;
            _headingSide!.Text = side.Length > 0 ? $"({side})" : "";
            _headingSide.TooltipText = shown is not null && !searching ? _model.ItemHeading(shown, baseline) : "";
            foreach (var c in _info!.GetChildren()) { _info.RemoveChild(c); c.QueueFree(); }
            foreach (var part in searching ? TuningPanelModel.SearchNote : TuningPanelModel.TabNote(_model.Tab)) _info.AddChild(new Label { Text = part, Modulate = Colors.White });

            foreach (var c in _rows!.GetChildren()) { _rows.RemoveChild(c); c.QueueFree(); }
            _padRows.Clear();
            _padTargets.Clear();
            _padTargets.Add((_export!, Export)); _padTargets.Add((_import!, Import)); _padTargets.Add((_resetAll!, ResetAll));   // the top bar's stops (TunePad.Stops order)
            var groups = _model.View(baseline, set);
            if (groups.Count == 0)
                _rows.AddChild(new Label { Text = searching ? "No value matches." : _model.ChangedOnly ? "No changed values here." : "No values here yet.", Modulate = ToolsMenu.Grey });
            foreach (var g in groups)
            {
                Control into = _rows;
                if (g.Advanced)
                {
                    var box = new PanelContainer();
                    box.AddThemeStyleboxOverride("panel", new StyleBoxFlat
                    {
                        BgColor = new Color(0.08f, 0.085f, 0.1f, 1f), BorderColor = new Color(0.4f, 0.4f, 0.42f),
                        BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1,
                        ContentMarginLeft = 0, ContentMarginRight = 0, ContentMarginTop = 2, ContentMarginBottom = 2,   // no left margin: the rows keep the columns of the rows above
                    });
                    var inner = new VBoxContainer(); inner.AddThemeConstantOverride("separation", 2);
                    box.AddChild(inner);
                    _rows.AddChild(box);
                    into = inner;
                }
                GroupHeading(into, g, searching, baseline, set);
                foreach (var r in g.Rows) Row(into, r, baseline);
            }
            _padStops = TunePad.Stops(groups);
            _model.Pad.Clamp(_padStops);
            PadHighlight();
        }
        finally { _building = false; }
    }

    void GroupHeading(Control into, TunePanelGroup g, bool searching, SimConfig baseline, TuningSet set)
    {
        var line = new HBoxContainer(); line.AddThemeConstantOverride("separation", 0);
        into.AddChild(line);
        string heading = searching || g.Advanced ? g.Heading : g.Rows[0].Group;
        if (!searching && g.Advanced) heading = TuningPanelModel.AdvancedHeading;
        int width = g.Twins.Count > 0 ? ColDot + ColLabel - 150 : ColDot + ColLabel + ColValue + ColUnit;
        if (searching)
        {
            // a search heading names tab, item and group: one short label each (text audit)
            var pieces = heading.Split(" - ");
            var holder = new HBoxContainer { CustomMinimumSize = new Vector2(width, 0) };
            holder.AddThemeConstantOverride("separation", 10);
            for (int i = 0; i < pieces.Length; i++) holder.AddChild(new Label { Text = (i > 0 ? "- " : "") + pieces[i], Modulate = ToolsMenu.Blue });
            line.AddChild(holder);
        }
        else Cell(line, heading, width, ToolsMenu.Blue);
        if (g.Twins.Count == 0) return;
        line.AddChild(new LinkIcon { Linked = g.Linked, CustomMinimumSize = new Vector2(40, 20) });
        var twinLabels = g.Twins.Select(_model.TwinLabel).ToArray();
        string twins = string.Join(", ", twinLabels);
        Cell(line, TuningPanelModel.LinkLine(twinLabels, g.Linked), 150 + ColValue + ColUnit + ColOriginal - 40, ToolsMenu.Grey).TooltipText = TuningPanelModel.LinkTooltip(twinLabels, g.Linked);
        Action toggle = () =>
        {
            var edits = _model.SetLinked(g, !g.Linked, baseline, set);
            if (edits.Count > 0) _link()?.SendTuneApply(edits);
            Say(g.Linked ? $"unlinked {g.Heading}" : $"linked {g.Heading}: {edits.Count} value(s) copied to {twins}");
            _linkVersion++;
            Redraw(true);
        };
        var b = Btn(line, g.Linked ? "UNLINK" : "LINK", toggle, g.Linked ? "Edit this side alone; the twins keep their own values." : "Link again: copies this side's values to the twins.");
        b.CustomMinimumSize = new Vector2(ColApplies - 10, 0);
        _padTargets.Add((b, toggle));   // P6: the pad reaches UNLINK / LINK
    }

    void Row(Control into, TunePanelRow r, SimConfig baseline)
    {
        var box = new PanelContainer();
        box.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        var line = new HBoxContainer(); line.AddThemeConstantOverride("separation", 0);
        box.AddChild(line);
        into.AddChild(box);
        Cell(line, r.Changed ? "•" : "", ColDot, ToolsMenu.Gold);
        var name = Cell(line, TuningPanelModel.ShortLabel(r.Row, r.Group), ColLabel);   // M3-P text audit: the heading's words are not repeated; the tooltip has the whole label
        bool editable = _model.CanEdit(r);
        name.TooltipText = r.Row.Label + "\n" + (r.Row.Note ?? r.Row.Key) + (editable ? $"\nRange {TuningPanelModel.Format(r.Row, r.Row.Min)} to {TuningPanelModel.Format(r.Row, r.Row.Max)}" : "");
        SpinBox? spin = null;
        if (editable)
        {
            spin = new SpinBox
            {
                MinValue = r.Row.Min, MaxValue = r.Row.Max, Step = r.Row.Whole ? 1 : r.Row.Step > 0 ? r.Row.Step : 0.001, Rounded = r.Row.Whole,
                CustomArrowStep = ArrowStep(r), CustomMinimumSize = new Vector2(ColValue - 8, 0), SelectAllOnFocus = true,
            };
            spin.SetValueNoSignal(r.Value);
            if (r.Changed)
            {
                var edit = spin.GetLineEdit();
                edit.AddThemeStyleboxOverride("normal", new StyleBoxFlat { BgColor = new Color(0.1f, 0.1f, 0.12f), BorderColor = ToolsMenu.Gold, BorderWidthLeft = 2, BorderWidthRight = 2, BorderWidthTop = 2, BorderWidthBottom = 2, ContentMarginLeft = 6 });
            }
            var row = r;
            spin.ValueChanged += v => { if (!_building) Edit(row, (float)v); };
            var holder = new Control { CustomMinimumSize = new Vector2(ColValue, 0) };
            holder.AddChild(spin);
            line.AddChild(holder);
        }
        else Cell(line, TuningPanelModel.Format(r.Row, r.Value), ColValue, ToolsMenu.Grey).TooltipText = r.Row.Note ?? "";
        Cell(line, TuningPanelModel.ShortUnit(r.Row.Unit), ColUnit, ToolsMenu.Grey).TooltipText = r.Row.Unit;
        var original = Cell(line, TuningPanelModel.OriginalText(r), ColOriginal, ToolsMenu.Grey);
        if (r.DataValue is not null) original.TooltipText = "The build's value, then the SM1 data value (before the owner's balance changes).";
        string tag = TuningPanelModel.TimingTag(r.Row.Timing);
        if (tag.Length > 0)
        {
            var tagBox = new PanelContainer { CustomMinimumSize = new Vector2(ColApplies - 12, 0) };
            tagBox.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(0, 0, 0, 0), BorderColor = new Color(0.8f, 0.8f, 0.8f), BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1, ContentMarginLeft = 8, ContentMarginRight = 8 });
            tagBox.AddChild(new Label { Text = tag, HorizontalAlignment = HorizontalAlignment.Center });
            var holder = new HBoxContainer { CustomMinimumSize = new Vector2(ColApplies, 0) };
            holder.AddChild(tagBox);
            line.AddChild(holder);
        }
        else Cell(line, "", ColApplies);
        if (editable)
        {
            var row = r;
            var reset = Btn(line, "RESET", () => Reset(row), "Back to the original value.");
            reset.CustomMinimumSize = new Vector2(ColReset, 0);
            if (!r.Changed) reset.Modulate = new Color(1, 1, 1, 0.45f);
        }
        _padRows.Add((r, spin, box));
        var spinNow = spin;
        _padTargets.Add((box, spinNow is null ? null : () => spinNow.GetLineEdit().GrabFocus()));   // P6: A edits the value
    }

    static double ArrowStep(TunePanelRow r)
    {
        if (r.Row.Whole) return 1;
        if (r.Row.Step > 0) return r.Row.Step;
        double scale = Math.Max(Math.Abs(r.Original), 0.01);
        return Math.Pow(10, Math.Floor(Math.Log10(scale)) - 1);
    }

    void UpdateStatus(ITuneLink link, TuningSet set)
    {
        _count!.Text = TuningPanelModel.CountText(TuningPanelModel.ChangedCount(set));
        var (footer, _) = TuningPanelModel.Footer(link);   // M2: the server's refusal (review N1) and who the set goes to; the whole sentence is the tooltip
        var parts = TuningPanelModel.FooterParts(link);
        _status!.Text = parts.Sync;
        _status.TooltipText = footer + (link.TuneLive ? "" : "\n" + link.TuneStatus);
        _status.Modulate = parts.Good || (link.TuneLive && link.TuneInSync) ? ToolsMenu.Green : new Color(1f, 0.6f, 0.3f);
        _audience!.Text = parts.Audience;
        _audience.TooltipText = footer;
        _refusal!.Text = parts.Refusal;
        _refusal.TooltipText = parts.Refusal;
        _message!.Text = _say;
        bool files = _files is not null;
        _export!.Disabled = !files || set.IsEmpty;
        _import!.Disabled = !files || _model.ReadOnly || _imports!.ItemCount == 0 || _imports.GetItemText(0).StartsWith('(');
        _resetAll!.Disabled = _model.ReadOnly;
        if (!files) _export.TooltipText = _import.TooltipText = "Export and import arrive with the tuning files.";
    }

    // ---- edits ----

    void Edit(TunePanelRow row, float value)
    {
        if (_link() is not { } link) return;
        if (!_model.CanEdit(row)) { Say("read-only: " + (row.Editable ? "a spectator cannot edit the set" : "change it in the host rules")); Redraw(true); return; }   // review P4
        var baseline = link.TuneBaseline;
        var why = TuningPanelModel.Check(row, value, baseline);
        if (why != TuneRefusal.None) { Say($"{row.Row.Label}: {TuningPanelModel.Words(why, row.Row)}"); Redraw(true); return; }
        var edits = _model.EditsFor(row, value, baseline);
        link.SendTuneApply(edits);
        Say($"{row.Row.Label}{(row.TargetName is { } t ? " (" + _model.TwinLabel(t) + ")" : "")} -> {TuningPanelModel.Format(row.Row, value)} {row.Row.Unit}{(edits.Count > 1 ? $", {edits.Count - 1} twin(s) too" : "")}");
    }

    void Reset(TunePanelRow row)
    {
        if (_link() is not { } link) return;
        var slots = _model.ResetsFor(row, link.TuneBaseline);
        if (slots.Count == 0) return;
        link.SendTuneReset(slots);
        Say($"reset {row.Row.Label}");
    }

    void ResetAll()
    {
        if (_link() is not { } link || _model.ReadOnly) return;
        link.SendTuneResetAll();
        Say("reset every value to the original");
    }

    void Export()
    {
        if (_files is null || _link() is not { } link) return;
        try { Say("exported " + _files.Export(link.TuneSet, link.TuneBaseline)); RefreshImports(); }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException) { Say("export failed: " + e.Message); }
    }

    void RefreshImports()
    {
        if (_imports is null) return;
        _imports.Clear();
        if (_files is not null) foreach (var f in _files.List()) _imports.AddItem(f);
        if (_imports.ItemCount == 0) _imports.AddItem("(no exports yet)");
    }

    void Import()
    {
        if (_files is null || _link() is not { } link || _imports is null || _imports.ItemCount == 0 || _model.ReadOnly) return;
        string name = _imports.GetItemText(_imports.Selected);
        var set = _files.Import(name, link.TuneBaseline, out string note);
        if (set is null) { Say($"import refused: {note}"); return; }
        link.SendTuneResetAll();
        if (!set.IsEmpty) link.SendTuneApply(set.Entries);
        Say($"imported {name}: {set.Count} value(s)" + (note.Length > 0 ? "; " + note : ""));
    }

    // ---- the pad (mockup v1 pad plan: LB / RB tabs, A edit, X reset row, Y Changed only, B back; M3-P P6, decision 2026-12-20: D-pad left / right pick the item, up / down walk the rows,
    // UNLINK / LINK and the top bar's EXPORT, IMPORT and RESET ALL; the cursor is the model's TunePad) ----

    /// <summary>A pad button while the panel is open; true when used. B is the caller's (back to the game, as Esc).</summary>
    public bool PadPress(JoyButton button)
    {
        switch (button)
        {
            case JoyButton.LeftShoulder or JoyButton.RightShoulder:
                int at = Math.Max(0, IndexOf(TuningPanelModel.Tabs, _model.Tab)) + (button == JoyButton.RightShoulder ? 1 : -1);
                _model.SelectTab(TuningPanelModel.Tabs[(at + TuningPanelModel.Tabs.Count) % TuningPanelModel.Tabs.Count]);
                _model.Search = ""; if (_search is not null) _search.Text = "";
                Redraw(true);
                return true;
            case JoyButton.DpadLeft or JoyButton.DpadRight:
                if (_link() is { } link && _model.Search.Trim().Length == 0 && _model.StepItem(button == JoyButton.DpadRight ? 1 : -1, link.TuneBaseline)) Redraw(true);
                return true;
            case JoyButton.DpadDown or JoyButton.DpadUp:
                _model.Pad.Move(button == JoyButton.DpadDown ? 1 : -1, _padStops);
                PadHighlight();
                return true;
            case JoyButton.A:
                if (PadTarget() is { Press: { } press } && !(PadTarget()!.Value.Control is Button { Disabled: true })) press();
                return true;
            case JoyButton.X:
                if (_model.Pad.Current(_padStops) is { Kind: TunePadKind.Row } stop && PadRow(stop) is { } row) Reset(row);
                return true;
            case JoyButton.Y:
                _changedOnly?.SetPressed(!_changedOnly.ButtonPressed);
                return true;
        }
        return false;
    }

    /// <summary>The pad cursor's stop as the panel draws it (the self-test and the proof read it): "EXPORT", "UNLINK FIRE", "row 201", or "" for none.</summary>
    public string PadFocus => _model.Pad.Current(_padStops) is not { } stop ? "" : stop.Kind switch
    {
        TunePadKind.Export => "EXPORT",
        TunePadKind.Import => "IMPORT",
        TunePadKind.ResetAll => "RESET ALL",
        TunePadKind.Link => (PadTarget()?.Control is Button b ? b.Text : "LINK") + " group " + stop.Group,
        _ => PadRow(stop) is { } r ? "row " + r.Row.Id : "row",
    };

    (Control Control, Action? Press)? PadTarget() => _model.Pad.At >= 0 && _model.Pad.At < _padTargets.Count ? _padTargets[_model.Pad.At] : null;

    TunePanelRow? PadRow(TunePadStop stop)
    {
        int i = _model.Pad.At;
        return i >= 0 && i < _padTargets.Count ? _padRows.FirstOrDefault(r => ReferenceEquals(r.Box, _padTargets[i].Control)).Row : null;
    }

    static int IndexOf(IReadOnlyList<TuneTab> list, TuneTab tab) { for (int i = 0; i < list.Count; i++) if (list[i] == tab) return i; return -1; }

    static StyleBoxFlat PadFocusStyle() => new() { BgColor = new Color(0.12f, 0.13f, 0.16f), BorderColor = Colors.White, BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1, ContentMarginLeft = 0, ContentMarginRight = 0 };

    void PadHighlight()
    {
        for (int i = 0; i < _padTargets.Count; i++)
        {
            bool on = i == _model.Pad.At;
            switch (_padTargets[i].Control)
            {
                case PanelContainer box:
                    if (on) box.AddThemeStyleboxOverride("panel", PadFocusStyle()); else box.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
                    break;
                case Button button:   // the v2 menu's pad focus outline on a button
                    if (on) { var st = PadFocusStyle(); st.ContentMarginLeft = st.ContentMarginRight = 8; button.AddThemeStyleboxOverride("normal", st); button.AddThemeStyleboxOverride("disabled", st); }
                    else { button.RemoveThemeStyleboxOverride("normal"); button.RemoveThemeStyleboxOverride("disabled"); }
                    break;
            }
        }
        if (PadTarget() is { Control: PanelContainer row } && _rows?.GetParent() is ScrollContainer scroll) Callable.From(() => { if (IsInstanceValid(row)) scroll.EnsureControlVisible(row); }).CallDeferred();
    }

    // ---- test aids ----

    /// <summary>
    /// A test aid's word (<c>--tools-proof</c>, <c>--tuning-proof</c>): <c>tab:BodyRegen</c>, <c>search:TEXT</c>, <c>changed:on|off</c>, <c>advanced:on|off</c>, <c>set:KEY=VALUE</c> (a global
    /// row's key, through the same edit path as the value box), <c>reset:KEY</c>, <c>resetall</c>; M2: <c>item:N</c> (the N-th entry of the item list), <c>setrow:ID=VALUE</c> (the shown item's row
    /// with that id), <c>unlink:GROUP</c> / <c>link:GROUP</c> (a group heading of the shown item, e.g. FIRE). False for an unknown word.
    /// </summary>
    public bool Press(string word)
    {
        int colon = word.IndexOf(':');
        string verb = colon < 0 ? word : word[..colon], arg = colon < 0 ? "" : word[(colon + 1)..];
        switch (verb)
        {
            case "tab" when Enum.TryParse<TuneTab>(arg, out var tab): _model.SelectTab(tab); Redraw(true); return true;
            case "search": _model.Search = arg; if (_search is not null) _search.Text = arg; Redraw(true); return true;
            case "changed": _changedOnly?.SetPressed(arg == "on"); return true;
            case "advanced": _advanced?.SetPressed(arg == "on"); return true;
            case "resetall": ResetAll(); return true;
            case "set" or "reset":
                if (_link() is not { } link) return false;
                int eq = arg.IndexOf('=');
                string key = verb == "set" && eq > 0 ? arg[..eq] : arg;
                var row = _model.AllRows(link.TuneBaseline, link.TuneSet).FirstOrDefault(r => r.Row.Key == key);
                if (row is null) return false;
                if (verb == "reset") { Reset(row); return true; }
                if (!float.TryParse(arg[(eq + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out float v)) return false;
                Edit(row, v);
                return true;
            case "item" when int.TryParse(arg, out int n):
                if (_link() is not { } l2) return false;
                var items = _model.ItemList(l2.TuneBaseline);
                if (n < 0 || n >= items.Count) return false;
                _model.Select(items[n]); Redraw(true); return true;
            case "setrow":   // M2 test aid: setrow:ID=VALUE on the shown item's row with that id
                int eq2 = arg.IndexOf('=');
                if (eq2 <= 0 || !ushort.TryParse(arg[..eq2], out ushort id) || !float.TryParse(arg[(eq2 + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out float v2)) return false;
                if (_padRows.FirstOrDefault(r => r.Row.Row.Id == id).Row is not { } shownRow) return false;
                Edit(shownRow, v2);
                return true;
            case "pad":   // M3-P test aid: pad:left|right|up|down|a|x, a pad button as the pad presses it
                var button = arg switch { "left" => JoyButton.DpadLeft, "right" => JoyButton.DpadRight, "up" => JoyButton.DpadUp, "down" => JoyButton.DpadDown, "a" => JoyButton.A, "x" => JoyButton.X, _ => JoyButton.Invalid };
                return button != JoyButton.Invalid && PadPress(button);
            case "unlink" or "link":   // M2 test aid: unlink:GROUP / link:GROUP on the shown item
                if (_link() is not { } l3) return false;
                var g = _model.View(l3.TuneBaseline, l3.TuneSet).FirstOrDefault(x => x.Twins.Count > 0 && x.Rows[0].Group == arg);
                if (g is null) return false;
                var edits = _model.SetLinked(g, verb == "link", l3.TuneBaseline, l3.TuneSet);
                if (edits.Count > 0) l3.SendTuneApply(edits);
                Say($"{verb}ed {arg}: {edits.Count} value(s) copied");
                _linkVersion++;
                Redraw(true);
                return true;
        }
        return false;
    }
}

/// <summary>tuning-panel M1-T3 (mockup v2): the twin link icon, a drawn shape (not text): two joined links, or the broken pair with a red bar while unlinked.</summary>
public partial class LinkIcon : Control
{
    public bool Linked { get; set; } = true;

    public override void _Draw()
    {
        var c = new Color(0.8f, 0.8f, 0.8f);
        float y = Size.Y / 2f - 4f;
        DrawRect(new Rect2(4, y, 13, 8), c, false, 1.5f);
        DrawRect(new Rect2(19, y, 13, 8), c, false, 1.5f);
        if (Linked) DrawLine(new Vector2(12, y + 4), new Vector2(24, y + 4), c, 1.5f);
        else DrawLine(new Vector2(18, y - 2), new Vector2(18, y + 10), new Color(0.85f, 0.25f, 0.25f), 2f);
    }
}

/// <summary>
/// tuning-panel M1-T3 (brief tuning-panel v1: "a TUNED badge on the HUD while any change is live"): a small gold-bordered "TUNED" plate in the top-right corner with the count of values in
/// force, shown while the match plays any tuning edit and the HUD is shown. Client only.
/// </summary>
public partial class TunedBadge : CanvasLayer
{
    PanelContainer? _plate;
    Label? _label;

    public TunedBadge() { Layer = 90; Name = "TunedBadge"; }

    /// <summary>The plate (the self-test reads its text and visibility).</summary>
    public PanelContainer? Plate => _plate;
    public string Text => _label?.Text ?? "";

    public override void _Ready()
    {
        _plate = new PanelContainer { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        var style = ToolsMenu.WindowStyle(0.85f);
        style.ContentMarginTop = 2; style.ContentMarginBottom = 2;
        _plate.AddThemeStyleboxOverride("panel", style);
        _label = new Label { Modulate = ToolsMenu.TitleGold, MouseFilter = Control.MouseFilterEnum.Ignore };
        _plate.AddChild(_label);
        AddChild(_plate);
    }

    /// <summary>Shows the badge for <paramref name="count"/> values in force (0: hidden); <paramref name="preview"/> marks a preview that the server does not play.</summary>
    public void Show(int count, bool preview, bool hudShown)
    {
        if (_plate is null || _label is null) return;
        _plate.Visible = count > 0 && hudShown;
        if (!_plate.Visible) return;
        _label.Text = preview ? $"TUNED {count} (preview)" : $"TUNED {count}";
        var size = _plate.GetCombinedMinimumSize();
        var view = GetViewport()?.GetVisibleRect().Size ?? new Vector2(1920, 1080);
        _plate.Position = new Vector2(view.X - size.X - 12, 140);
        _plate.Size = size;
    }
}
