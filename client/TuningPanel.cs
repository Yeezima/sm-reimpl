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
/// sync state and the This PC only note. Pad: LB / RB tabs, D-pad rows, A edit, X reset row, Y Changed only, B back. The logic is <see cref="TuningPanelModel"/>; edits go through
/// <see cref="ITuneLink"/> (M1-T2's client state, or <see cref="LocalTuneLink"/>'s preview). Client only.
/// </summary>
public partial class TuningPanel : CanvasLayer
{
    /// <summary>Test aid: opens the tools menu's tuning panel at the start (a <c>--dev-tools</c> match).</summary>
    public const string PanelArg = "--tuning-panel";

    // the columns (px); the Advanced box uses the same, so its rows line up with the rows above (mockup v2 fix)
    const int ColDot = 22, ColLabel = 300, ColValue = 132, ColUnit = 150, ColOriginal = 120, ColApplies = 150, ColReset = 80, ItemsWidth = 270;

    readonly Func<ITuneLink?> _link;
    readonly ITuneFiles? _files;
    readonly Action _close;
    readonly TuningPanelModel _model = new(TuneCatalog.Default);
    PanelContainer? _panel;
    LineEdit? _search;
    CheckBox? _changedOnly, _advanced;
    Label? _count, _status, _message, _heading, _info;
    OptionButton? _imports;
    Button? _export, _import;
    HBoxContainer? _tabs;
    VBoxContainer? _items, _rows;
    Control? _itemsFrame;
    ScrollContainer? _scroll;
    string _drawn = "";
    int _linkVersion;
    bool _building;
    string _say = "";
    readonly List<(TunePanelRow Row, SpinBox? Spin, PanelContainer Box)> _padRows = [];
    int _padAt = -1;

    public TuningPanel(Func<ITuneLink?> link, ITuneFiles? files, Action close)
    {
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
    public string StatusText => _status?.Text ?? "";

    public override void _Ready()
    {
        var panel = new PanelContainer { Name = "Panel", MouseFilter = Control.MouseFilterEnum.Stop, Visible = false, Position = new Vector2(8, 8), CustomMinimumSize = new Vector2(1300, 0) };
        panel.AddThemeStyleboxOverride("panel", ToolsMenu.WindowStyle(1f));   // opaque (mockup v2): no match text through it
        AddChild(panel);
        _panel = panel;
        var outer = new VBoxContainer();
        outer.AddThemeConstantOverride("separation", 6);
        panel.AddChild(outer);
        outer.AddChild(new Label { Text = "GAMEPLAY TUNING   (F7 menu, Esc closes)  -  Classic PvP, local test server only, edits apply live", Modulate = ToolsMenu.TitleGold });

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
        Btn(bar, "RESET ALL", ResetAll, "Puts every value back to the original.");

        _tabs = new HBoxContainer(); _tabs.AddThemeConstantOverride("separation", 4); outer.AddChild(_tabs);
        var group = new ButtonGroup();
        foreach (var tab in TuningPanelModel.Tabs)
        {
            var t = tab;
            var b = new Button { ToggleMode = true, ButtonGroup = group, FocusMode = Control.FocusModeEnum.None, Name = "Tab" + tab };
            b.Pressed += () => { _model.Tab = t; _model.Item = 0; _padAt = -1; Redraw(true); };
            _tabs.AddChild(b);
        }

        var body = new HBoxContainer(); body.AddThemeConstantOverride("separation", 14); outer.AddChild(body);
        var itemsFrame = new VBoxContainer { CustomMinimumSize = new Vector2(ItemsWidth, 0) };
        itemsFrame.AddChild(new Label { Text = "ITEM", Modulate = ToolsMenu.Blue });
        _items = new VBoxContainer();
        itemsFrame.AddChild(_items);
        body.AddChild(itemsFrame);
        _itemsFrame = itemsFrame;
        var right = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        right.AddThemeConstantOverride("separation", 4);
        body.AddChild(right);
        _heading = new Label { Modulate = ToolsMenu.Blue };
        right.AddChild(_heading);
        _info = new Label { Modulate = Colors.White };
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
        _status = new Label { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        foot.AddChild(_status);
        Btn(foot, "CLOSE", () => _close(), "Closes the panel (Esc).");
        _message = new Label { Modulate = ToolsMenu.Grey };
        outer.AddChild(_message);
        outer.AddChild(new Label { Text = "This PC only (--dev-tools on 127.0.0.1). Public, LAN and Internet servers never take edits. Exports hold changed values only.", Modulate = ToolsMenu.Grey });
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
        if (_panel is not null) _panel.Size = Vector2.Zero;   // shrink back to the content after a taller fit
    }

    void Redraw(bool force)
    {
        if (_link() is not { } link || _rows is null) return;
        var baseline = link.TuneBaseline;
        var set = link.TuneSet;
        string sig = $"{set.Hash:x8}/{set.Count}/{_model.Tab}/{_model.Item}/{_model.Search}/{_model.ChangedOnly}/{_model.Advanced}/{_linkVersion}/{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(baseline)}/{link.TuneLive}";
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
            var items = searching ? [] : _model.Items(baseline);
            _itemsFrame!.Visible = items.Count > 0;
            if (_model.Item >= items.Count) _model.Item = 0;
            for (int i = 0; i < items.Count; i++)
            {
                int at = i;
                int changed = set.Entries.Count(e => e.Target == at && _model.Catalog.Row(e.Row) is { } r && r.Tab == _model.Tab && r.IsList);
                var b = new Button { Text = items[i] + (changed > 0 ? $"  ({changed})" : ""), ToggleMode = true, Alignment = HorizontalAlignment.Left, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(ItemsWidth - 6, 0) };
                b.SetPressedNoSignal(i == _model.Item);
                b.Pressed += () => { _model.Item = at; _padAt = -1; Redraw(true); };
                _items.AddChild(b);
            }

            _heading!.Text = searching ? "SEARCH: EVERY TAB" : items.Count > 0 ? items[_model.Item].ToUpperInvariant() : TuningPanelModel.TabName(_model.Tab).ToUpperInvariant();
            _info!.Text = searching ? "Matches in every tab.  Blank Applies = from the next tick." : TabNote(_model.Tab);

            foreach (var c in _rows!.GetChildren()) { _rows.RemoveChild(c); c.QueueFree(); }
            _padRows.Clear();
            var groups = _model.View(baseline, set);
            if (groups.Count == 0)
                _rows.AddChild(new Label { Text = searching ? "No value matches." : _model.ChangedOnly ? "No changed values here." : "No values on this tab yet.", Modulate = ToolsMenu.Grey });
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
            if (_padAt >= _padRows.Count) _padAt = _padRows.Count - 1;
            PadHighlight();
        }
        finally { _building = false; }
    }

    static string TabNote(TuneTab tab) => tab switch
    {
        TuneTab.BodyRegen => "The marine's body: every class without a body of its own.  Blank Applies = from the next tick.",
        TuneTab.Scoring => "Values the host rules set are shown read-only: change them in the host rules.",
        _ => "Blank Applies = from the next tick.",
    };

    void GroupHeading(Control into, TunePanelGroup g, bool searching, SimConfig baseline, TuningSet set)
    {
        var line = new HBoxContainer(); line.AddThemeConstantOverride("separation", 0);
        into.AddChild(line);
        string heading = searching || g.Advanced ? g.Heading : g.Rows[0].Group;
        if (!searching && g.Advanced) heading = TuningPanelModel.AdvancedHeading;
        Cell(line, heading, g.Twins.Count > 0 ? ColDot + ColLabel - 150 : ColDot + ColLabel + ColValue + ColUnit, ToolsMenu.Blue);
        if (g.Twins.Count == 0) return;
        line.AddChild(new LinkIcon { Linked = g.Linked, CustomMinimumSize = new Vector2(40, 20) });
        string twins = string.Join(", ", g.Twins);
        Cell(line, g.Linked ? $"linked with {twins}: an edit changes both" : $"unlinked: {twins} keeps its own values", 150 + ColValue + ColUnit + ColOriginal - 40, ToolsMenu.Grey);
        var b = Btn(line, g.Linked ? "UNLINK" : "LINK", () =>
        {
            var edits = _model.SetLinked(g, !g.Linked, baseline, set);
            if (edits.Count > 0) _link()?.SendTuneApply(edits);
            Say(g.Linked ? $"unlinked {g.Heading}" : $"linked {g.Heading}: {edits.Count} value(s) copied to {twins}");
            _linkVersion++;
            Redraw(true);
        }, g.Linked ? "Edit this side alone; the twins keep their own values." : "Link again: copies this side's values to the twins.");
        b.CustomMinimumSize = new Vector2(ColApplies - 10, 0);
    }

    void Row(Control into, TunePanelRow r, SimConfig baseline)
    {
        var box = new PanelContainer();
        box.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        var line = new HBoxContainer(); line.AddThemeConstantOverride("separation", 0);
        box.AddChild(line);
        into.AddChild(box);
        Cell(line, r.Changed ? "•" : "", ColDot, ToolsMenu.Gold);
        var name = Cell(line, r.Row.Label, ColLabel);
        name.TooltipText = (r.Row.Note ?? r.Row.Key) + (r.Editable ? $"\nRange {TuningPanelModel.Format(r.Row, r.Row.Min)} to {TuningPanelModel.Format(r.Row, r.Row.Max)}" : "");
        SpinBox? spin = null;
        if (r.Editable)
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
        Cell(line, r.Row.Unit, ColUnit, ToolsMenu.Grey);
        Cell(line, TuningPanelModel.Format(r.Row, r.Original), ColOriginal, ToolsMenu.Grey);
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
        if (r.Editable)
        {
            var row = r;
            var reset = Btn(line, "RESET", () => Reset(row), "Back to the original value.");
            reset.CustomMinimumSize = new Vector2(ColReset, 0);
            if (!r.Changed) reset.Modulate = new Color(1, 1, 1, 0.45f);
        }
        _padRows.Add((r, spin, box));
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
        int n = TuningPanelModel.ChangedCount(set);
        _count!.Text = n == 0 ? "no value differs from the original" : $"{n} value{(n == 1 ? "" : "s")} differ{(n == 1 ? "s" : "")} from the original";
        bool live = link.TuneLive;
        _status!.Text = !live ? link.TuneStatus : link.TuneInSync ? $"In sync with the server (tuning hash {set.Hash:x8})" : "NOT in sync with the server (waiting)" + (link.TuneStatus.Length > 0 ? " - " + link.TuneStatus : "");
        _status.Modulate = live && link.TuneInSync ? ToolsMenu.Green : new Color(1f, 0.6f, 0.3f);
        _message!.Text = _say;
        bool files = _files is not null;
        _export!.Disabled = !files || set.IsEmpty;
        _import!.Disabled = !files || _imports!.ItemCount == 0 || _imports.GetItemText(0).StartsWith('(');
        if (!files) _export.TooltipText = _import.TooltipText = "Export and import arrive with the tuning files.";
    }

    // ---- edits ----

    void Edit(TunePanelRow row, float value)
    {
        if (_link() is not { } link) return;
        var baseline = link.TuneBaseline;
        var why = TuningPanelModel.Check(row, value, baseline);
        if (why != TuneRefusal.None) { Say($"{row.Row.Label}: {TuningPanelModel.Words(why, row.Row)}"); Redraw(true); return; }
        var edits = _model.EditsFor(row, value, baseline);
        link.SendTuneApply(edits);
        Say($"{row.Row.Label}{(row.TargetName is { } t ? " (" + t + ")" : "")} -> {TuningPanelModel.Format(row.Row, value)} {row.Row.Unit}{(edits.Count > 1 ? $", {edits.Count - 1} twin(s) too" : "")}");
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
        if (_link() is not { } link) return;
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
        if (_files is null || _link() is not { } link || _imports is null || _imports.ItemCount == 0) return;
        string name = _imports.GetItemText(_imports.Selected);
        var set = _files.Import(name, link.TuneBaseline, out string note);
        if (set is null) { Say($"import refused: {note}"); return; }
        link.SendTuneResetAll();
        if (!set.IsEmpty) link.SendTuneApply(set.Entries);
        Say($"imported {name}: {set.Count} value(s)" + (note.Length > 0 ? "; " + note : ""));
    }

    // ---- the pad (mockup v1 pad plan: LB / RB tabs, A edit, X reset row, Y Changed only, B back) ----

    /// <summary>A pad button while the panel is open; true when used. B is the caller's (back to the game, as Esc).</summary>
    public bool PadPress(JoyButton button)
    {
        switch (button)
        {
            case JoyButton.LeftShoulder or JoyButton.RightShoulder:
                int at = Math.Max(0, IndexOf(TuningPanelModel.Tabs, _model.Tab)) + (button == JoyButton.RightShoulder ? 1 : -1);
                _model.Tab = TuningPanelModel.Tabs[(at + TuningPanelModel.Tabs.Count) % TuningPanelModel.Tabs.Count];
                _model.Item = 0; _model.Search = ""; if (_search is not null) _search.Text = ""; _padAt = -1;
                Redraw(true);
                return true;
            case JoyButton.DpadDown or JoyButton.DpadUp:
                if (_padRows.Count == 0) return true;
                _padAt = Math.Clamp(_padAt + (button == JoyButton.DpadDown ? 1 : -1), 0, _padRows.Count - 1);
                PadHighlight();
                return true;
            case JoyButton.A:
                if (_padAt >= 0 && _padRows[_padAt].Spin is { } spin) spin.GetLineEdit().GrabFocus();
                return true;
            case JoyButton.X:
                if (_padAt >= 0) Reset(_padRows[_padAt].Row);
                return true;
            case JoyButton.Y:
                _changedOnly?.SetPressed(!_changedOnly.ButtonPressed);
                return true;
        }
        return false;
    }

    static int IndexOf(IReadOnlyList<TuneTab> list, TuneTab tab) { for (int i = 0; i < list.Count; i++) if (list[i] == tab) return i; return -1; }

    void PadHighlight()
    {
        for (int i = 0; i < _padRows.Count; i++)
        {
            var box = _padRows[i].Box;
            if (i == _padAt) box.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(0.12f, 0.13f, 0.16f), BorderColor = Colors.White, BorderWidthLeft = 1, BorderWidthRight = 1, BorderWidthTop = 1, BorderWidthBottom = 1, ContentMarginLeft = 0, ContentMarginRight = 0 });
            else box.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        }
        if (_padAt >= 0 && _rows?.GetParent() is ScrollContainer scroll) { var b = _padRows[_padAt].Box; Callable.From(() => { if (IsInstanceValid(b)) scroll.EnsureControlVisible(b); }).CallDeferred(); }
    }

    // ---- test aids ----

    /// <summary>
    /// A test aid's word (<c>--tools-proof</c>): <c>tab:BodyRegen</c>, <c>search:TEXT</c>, <c>changed:on|off</c>, <c>advanced:on|off</c>, <c>set:KEY=VALUE</c> (a global row's key, through the
    /// same edit path as the value box), <c>reset:KEY</c>, <c>resetall</c>. False for an unknown word.
    /// </summary>
    public bool Press(string word)
    {
        int colon = word.IndexOf(':');
        string verb = colon < 0 ? word : word[..colon], arg = colon < 0 ? "" : word[(colon + 1)..];
        switch (verb)
        {
            case "tab" when Enum.TryParse<TuneTab>(arg, out var tab): _model.Tab = tab; _model.Item = 0; Redraw(true); return true;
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
