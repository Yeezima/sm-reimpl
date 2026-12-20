using System.Globalization;
using SmSim;

namespace SmNet;

/// <summary>
/// tuning-panel M1-T3 (brief tuning-panel v1, mockup v2): the windows the F7 tools menu chooses between. <see cref="None"/>: no window shown.
/// </summary>
public enum ToolWindow : byte { None, Tuning, Cancel, Sound }

/// <summary>
/// tuning-panel M1-T3 (owner card 2026-12-19: "f7 opens a small menu that lets you toggle whether the window shown is tuning panel, animatino cancel matrix editor, or sound mix editor"):
/// the state of the F7 tools menu, without Godot, so its rules are unit-tested. Rules (mockup v2 notes): F7 opens the menu; picking a row closes the menu and shows that window (one window at a
/// time); F7 from inside a window brings the menu back with the window hidden behind it, and F7 or Esc in the menu returns to that window; Esc in a window closes it. A disabled row (the
/// <c>blocked</c> function gives its reason) cannot be picked or focused. The client view keeps the panels' own visibility in step with <see cref="Shown"/> each frame
/// (<see cref="Observe"/>), so a window closed by its own CLOSE button or opened by a test aid is followed.
/// </summary>
public sealed class ToolsMenuModel
{
    /// <summary>The rows in menu order (keys 1, 2, 3).</summary>
    public static readonly IReadOnlyList<ToolWindow> Order = [ToolWindow.Tuning, ToolWindow.Cancel, ToolWindow.Sound];

    /// <summary>Whether the menu is on screen.</summary>
    public bool MenuOpen { get; private set; }
    /// <summary>The window on screen (never while the menu is open).</summary>
    public ToolWindow Shown { get; private set; }
    /// <summary>The window hidden behind the open menu (F7 or Esc returns to it); <see cref="ToolWindow.None"/> when the menu was opened from the game.</summary>
    public ToolWindow Behind { get; private set; }
    /// <summary>The window shown last (the menu marks it "last open").</summary>
    public ToolWindow Last { get; private set; }
    /// <summary>The focused row (an index into <see cref="Order"/>; the pad and the arrow keys move it).</summary>
    public int Focus { get; private set; }

    /// <summary>
    /// Whether the tools take the game's input (the menu or any of its windows is up, or a window waits behind the menu). The client folds it into its <c>PickerBusy</c>, so every input path
    /// that guards on the picker (movement, look, fire, F1, F6, the Esc menu) also stops for the tools.
    /// </summary>
    public bool TakesInput => MenuOpen || Shown != ToolWindow.None;

    /// <summary>The row's text in the menu.</summary>
    public static string Label(ToolWindow w) => w switch
    {
        ToolWindow.Tuning => "Gameplay tuning",
        ToolWindow.Cancel => "Animation cancel matrix",
        ToolWindow.Sound => "Sound mix",
        _ => "",
    };

    /// <summary>
    /// F7. Closed with no window: opens the menu (focus on the last window if it can be picked, else the first row that can). A window shown: hides it behind the menu. The menu open: closes it
    /// and shows the window that was behind it (none: back to the game).
    /// </summary>
    public void PressF7(Func<ToolWindow, string?> blocked)
    {
        if (MenuOpen) { CloseMenu(); return; }
        Behind = Shown;
        Shown = ToolWindow.None;
        MenuOpen = true;
        var start = Behind != ToolWindow.None ? Behind : Last;
        int at = Index(start);
        Focus = at >= 0 && blocked(start) is null ? at : FirstEnabled(blocked);
    }

    /// <summary>Esc (and the pad's B): the menu closes back to the window behind it; a window closes.</summary>
    public void PressEscape()
    {
        if (MenuOpen) { CloseMenu(); return; }
        Shown = ToolWindow.None;
    }

    void CloseMenu()
    {
        MenuOpen = false;
        Shown = Behind;
        Behind = ToolWindow.None;
    }

    /// <summary>Picks a row (a click, its number key, or Enter / A on the focused row): true and the window is shown; false (nothing changes) when the menu is closed or the row is blocked.</summary>
    public bool Pick(ToolWindow w, Func<ToolWindow, string?> blocked)
    {
        if (!MenuOpen || Index(w) < 0 || blocked(w) is not null) return false;
        MenuOpen = false;
        Behind = ToolWindow.None;
        Shown = w;
        Last = w;
        Focus = Index(w);
        return true;
    }

    /// <summary>Picks the focused row.</summary>
    public bool PickFocused(Func<ToolWindow, string?> blocked) => Focus >= 0 && Focus < Order.Count && Pick(Order[Focus], blocked);

    /// <summary>Up / Down (D-pad): moves the focus to the next row that can be picked, wrapping; stays when none can.</summary>
    public void MoveFocus(int delta, Func<ToolWindow, string?> blocked)
    {
        if (delta == 0) return;
        int step = Math.Sign(delta);
        int at = Focus;
        for (int i = 0; i < Order.Count; i++)
        {
            at = (at + step + Order.Count) % Order.Count;
            if (blocked(Order[at]) is null) { Focus = at; return; }
        }
    }

    /// <summary>
    /// Follows the windows' own visibility (a window closed by its CLOSE button, or opened by a test aid such as <c>--sound-tuner</c>): <paramref name="open"/> says whether a window is on
    /// screen now. A shown window that closed itself is no longer shown; with the menu closed and nothing shown, a window found open is adopted as shown.
    /// </summary>
    public void Observe(Func<ToolWindow, bool> open)
    {
        if (MenuOpen) return;
        if (Shown != ToolWindow.None && !open(Shown)) Shown = ToolWindow.None;
        if (Shown == ToolWindow.None)
            foreach (var w in Order)
                if (open(w)) { Shown = w; Last = w; break; }
    }

    /// <summary>The menu's status beside a row: the reason it is blocked, "open" for the window shown or waiting behind the menu, "last open" for the window shown last, else nothing.</summary>
    public string Status(ToolWindow w, Func<ToolWindow, string?> blocked)
    {
        if (blocked(w) is { } why) return why;
        if (w == Shown || w == Behind) return "open";
        return w == Last ? "last open" : "";
    }

    static int Index(ToolWindow w)
    {
        for (int i = 0; i < Order.Count; i++) if (Order[i] == w) return i;
        return -1;
    }

    static int FirstEnabled(Func<ToolWindow, string?> blocked)
    {
        for (int i = 0; i < Order.Count; i++) if (blocked(Order[i]) is null) return i;
        return 0;
    }
}

/// <summary>
/// tuning-panel M1-T3: what the tuning panel needs from the client's tuning state (M1-T2's <c>GameClient.Tune.cs</c>; the client view adapts it, and the UI self-test uses
/// <see cref="LocalTuneLink"/>, a preview that sends nothing). Read every frame; the send methods queue a request to the server.
/// </summary>
public interface ITuneLink
{
    /// <summary>Whether edits go to the server (a loopback <c>--dev-tools</c> match that takes a tuning set). False: the panel shows the values and edits nothing.</summary>
    bool TuneLive { get; }
    /// <summary>The config before any live edit (the join config the handshake hashes): the panel's "Original" column.</summary>
    SimConfig TuneBaseline { get; }
    /// <summary>The live edits in force, as the server last sent them (deltas only).</summary>
    TuningSet TuneSet { get; }
    /// <summary>Whether <see cref="TuneSet"/> equals the server's (the beacon's hash matched).</summary>
    bool TuneInSync { get; }
    /// <summary>A short line for the footer's status (the sync state, or why edits are off).</summary>
    string TuneStatus { get; }
    /// <summary>tuning-panel M2 (review N1): the server's answer to this panel's last edit when it refused something (<see cref="TuneAnswers.Line"/>), else empty.</summary>
    string TuneRefusal { get; }
    /// <summary>tuning-panel M2: who the server sends the set to (<see cref="TuningPanelModel.Audience"/>: "1 player and 3 bots"), else empty.</summary>
    string TuneAudience { get; }
    /// <summary>tuning-panel M2 repair (review P4): whether this client may edit (false for a spectator: it is sent the set but the server never takes its edits; the panel is read-only).</summary>
    bool TuneCanEdit { get; }
    /// <summary>Sets these entries (each a whole slot; the server checks every entry and applies the valid ones).</summary>
    void SendTuneApply(IReadOnlyList<TuneEntry> entries);
    /// <summary>Puts these slots back to the original (the entries' values are ignored).</summary>
    void SendTuneReset(IReadOnlyList<TuneEntry> slots);
    /// <summary>Puts every slot back.</summary>
    void SendTuneResetAll();
}

/// <summary>
/// tuning-panel M1-T3: the export and import the panel's buttons call (<see cref="TuneFileStore"/>). Null in the view: EXPORT and IMPORT are disabled.
/// </summary>
public interface ITuneFiles
{
    /// <summary>The export files, newest first (file names).</summary>
    IReadOnlyList<string> List();
    /// <summary>Writes the set (changed values only) to a new timestamped file and returns its name.</summary>
    string Export(TuningSet set, SimConfig baseline);
    /// <summary>Reads an export for this config: the set, or null with the reason; <paramref name="note"/> names any dropped keys.</summary>
    TuningSet? Import(string name, SimConfig baseline, out string note);
}

/// <summary>
/// tuning-panel M1-T3: the panel's export folder (<see cref="DefaultFolder"/>: <c>%LOCALAPPDATA%\sm-reimpl\tuning-configs\</c>, the folder <c>smtool tuning</c> reads) through M1-T1's
/// <see cref="TuningFile"/>: an export holds changed values only and never overwrites a file; an import is checked against this config, dropping (and naming) what it cannot use.
/// </summary>
public sealed class TuneFileStore(string folder, string profile, string build) : ITuneFiles
{
    /// <summary>The folder exports go to.</summary>
    public string Folder { get; } = folder;

    /// <summary><c>%LOCALAPPDATA%\sm-reimpl\tuning-configs\</c>.</summary>
    public static string DefaultFolder() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "sm-reimpl", "tuning-configs");

    public IReadOnlyList<string> List() =>
        Directory.Exists(Folder) ? Directory.EnumerateFiles(Folder, "*.json").Select(Path.GetFileName).OfType<string>().OrderByDescending(n => n, StringComparer.Ordinal).ToArray() : [];

    public string Export(TuningSet set, SimConfig baseline)
    {
        Directory.CreateDirectory(Folder);
        string name = TuningFile.ExportName(DateTime.Now);
        for (int n = 2; File.Exists(Path.Combine(Folder, name)); n++) name = Path.GetFileNameWithoutExtension(TuningFile.ExportName(DateTime.Now)) + "-" + n + ".json";
        using (var f = new FileStream(Path.Combine(Folder, name), FileMode.CreateNew, FileAccess.Write))   // never overwrites
        using (var w = new StreamWriter(f)) w.Write(TuningFile.Write(set, baseline, Path.GetFileNameWithoutExtension(name), profile, build));
        return name;
    }

    public TuningSet? Import(string name, SimConfig baseline, out string note)
    {
        string path = Path.IsPathRooted(name) ? name : Path.Combine(Folder, name);
        TuningDoc doc;
        try { doc = TuningFile.Parse(File.ReadAllText(path)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { note = e.Message; return null; }
        var set = TuningFile.Resolve(doc, baseline, out var problems);
        note = problems.Count == 0 ? "" : $"dropped {problems.Count}: {string.Join("; ", problems.Take(4))}{(problems.Count > 4 ? "; ..." : "")}";
        return set;
    }
}

/// <summary>
/// tuning-panel M1-T3: a preview link for a client without the tuning wire (before M1-T2 lands, or a test): edits are held here and never sent, so the panel and its TUNED badge can be
/// seen; <see cref="TuneLive"/> is false and the footer says so.
/// </summary>
public sealed class LocalTuneLink(SimConfig baseline) : ITuneLink
{
    public bool TuneLive => false;
    public SimConfig TuneBaseline { get; } = baseline;
    public TuningSet TuneSet { get; private set; } = TuningSet.Empty;
    public bool TuneInSync => false;
    public string TuneStatus => "preview only: this client has no tuning link to the server, edits are not sent";
    public string TuneRefusal => "";
    public string TuneAudience => "";
    public bool TuneCanEdit => true;

    public void SendTuneApply(IReadOnlyList<TuneEntry> entries)
    {
        var set = TuneSet;
        foreach (var e in entries) if (TuningApply.Check(TuneBaseline, e) == SmSim.TuneRefusal.None) set = set.With(e, TuneBaseline);
        TuneSet = set;
    }

    public void SendTuneReset(IReadOnlyList<TuneEntry> slots)
    {
        var set = TuneSet;
        foreach (var e in slots) set = set.Reset(e.Row, e.Target, e.Variant);
        TuneSet = set;
    }

    public void SendTuneResetAll() => TuneSet = TuningSet.Empty;
}

/// <summary>
/// tuning-panel M2 (review N1: a server refusal never reached the panel): the server's answer to this panel's edits, read from the developer state every client gets (<see cref="DevState.Note"/>,
/// <see cref="DevState.NoteSerial"/>, <see cref="DevState.Text"/>). <see cref="Sent"/> records the note serial when an edit goes out; the first note with another serial is the answer. The state is
/// shared by every client of the server, so an answer to another client's request in between could be taken for this one (rare on a This PC only match; the line says what was refused).
/// </summary>
public sealed class TuneAnswers
{
    byte? _sentAt;

    /// <summary>The refusal to show (empty: none, or the last edit was applied).</summary>
    public string Line { get; private set; } = "";

    /// <summary>An edit went out while the state's note serial was <paramref name="serialNow"/>.</summary>
    public void Sent(byte serialNow) { _sentAt = serialNow; Line = ""; }

    /// <summary>The developer state as it arrives: the first note after a send answers it.</summary>
    public void Observe(DevNote note, byte serial, string text)
    {
        if (_sentAt is not { } at || serial == at) return;
        _sentAt = null;
        Line = note switch
        {
            DevNote.BadValue => "refused: " + (text.Length > 0 ? text : "a value was refused"),
            DevNote.TooFast => "refused: too many edits at once; wait a moment and send it again",
            DevNote.NotInThisMode => "refused: " + (text.Length > 0 ? text : "this mode takes no tuning"),
            _ => "",
        };
    }
}

/// <summary>
/// One item of a list tab's item list (tuning-panel M2, mockup v2): a target index (or <see cref="TuningPanelModel.GeneralItem"/> for the tab's global rows), its label and the indices of its twins
/// (empty: none). While every group of the item is linked its twins are not listed on their own: the Loyalist entry stands for them (its heading names them).
/// </summary>
public sealed record TuneItem(int Target, string Name, string Label, IReadOnlyList<int> Twins);

/// <summary>One value row of the panel: a catalog row for one target and variant, with its value in force, the original, and whether it can be edited here.</summary>
public sealed record TunePanelRow(TuneRow Row, ushort Target, byte Variant, string? TargetName, string Group, float Value, float Original, bool Changed)
{
    /// <summary>tuning-panel M2 (brief: "the SM1 data value marked where they differ"): the install's value where the owner's overrides changed it (<see cref="TuneRow.DataDiffers"/>), else null.</summary>
    public float? DataValue { get; init; }
    /// <summary>The (row, target, variant) slot as an entry with this value.</summary>
    public TuneEntry Entry(float value) => new(Row.Id, Target, Variant, value);
    /// <summary>Whether the panel lets this row be edited (a read-only mirror of a host rule cannot).</summary>
    public bool Editable => !Row.ReadOnly;
    /// <summary>A row behind the Advanced switch.</summary>
    public bool InAdvanced => Row.Advanced;
}

/// <summary>A heading and its rows. <see cref="Twins"/>: the other twins' names when the group is over a target that has twins (the link line); <see cref="Linked"/>: whether an edit changes them too.</summary>
public sealed record TunePanelGroup(string Heading, bool Advanced, IReadOnlyList<TunePanelRow> Rows, IReadOnlyList<string> Twins, bool Linked);

/// <summary>
/// tuning-panel M1-T3 (brief tuning-panel v1; architect notes section 3.1; mockup v2): the panel's logic without Godot: which rows a tab shows, search across every tab, Changed only, the
/// Advanced switch (melee and jump hit times and durations: owner card "Behind Advanced"), the twin link (owner card "Linked, can unlink": an edit of a linked group writes one entry per
/// twin; unlinking keeps each twin's own values; linking again copies the shown side's values to its twins), read-only mirrors of host rules (never edited here), and the counts.
/// Rows whose added content is not loaded (<see cref="TuneRow.Loaded"/>, e.g. <c>--content faithful</c>) are hidden.
/// </summary>
public sealed class TuningPanelModel(TuneCatalog catalog)
{
    /// <summary>The heading of the Advanced box (mockup v2: combo-window rows stay in the cancel matrix and are not offered here).</summary>
    public const string AdvancedHeading = "ADVANCED: HIT TIME, DURATION";
    /// <summary>The heading of the read-only mirrors of host rules.</summary>
    public const string HostRulesHeading = "SET BY HOST RULES";

    /// <summary>The item of a list tab that holds its global rows (the throw's times, the lascannon's tap reload).</summary>
    public const int GeneralItem = -1;

    readonly HashSet<(TuneTab Tab, string Stem, string Group)> _unlinked = [];

    /// <summary>A read-only panel (a spectator's, review P4): values are shown, nothing is edited, reset or copied by a link.</summary>
    public bool ReadOnly { get; set; }

    /// <summary>Whether a row can be edited here: not a read-only mirror, and not a read-only panel.</summary>
    public bool CanEdit(TunePanelRow row) => row.Editable && !ReadOnly;

    /// <summary>A target's label in the item list and headings (the client may pass the HUD's names); default <see cref="DefaultLabel"/>.</summary>
    public Func<string, string> Label { get; init; } = DefaultLabel;

    public TuneCatalog Catalog { get; } = catalog;
    /// <summary>The tab shown (ignored while <see cref="Search"/> has text: the search covers every tab).</summary>
    public TuneTab Tab { get; set; } = TuneTab.BodyRegen;
    /// <summary>The selected target of a list tab (an index into the row's list).</summary>
    public int Item { get; set; }
    /// <summary>The search text (case-insensitive; matches a row's label, group, unit, key, target and tab).</summary>
    public string Search { get; set; } = "";
    /// <summary>Only rows whose value differs from the original (Advanced rows included even with the switch off: an edit there is never hidden from this list).</summary>
    public bool ChangedOnly { get; set; }
    /// <summary>Shows the Advanced rows (one switch for every tab; off by default).</summary>
    public bool Advanced { get; set; }

    /// <summary>The tabs in the owner's order.</summary>
    public static readonly IReadOnlyList<TuneTab> Tabs = [TuneTab.Weapons, TuneTab.MeleeActions, TuneTab.Perks, TuneTab.Equipment, TuneTab.BodyRegen, TuneTab.Movement, TuneTab.DamageRules, TuneTab.Scoring];

    /// <summary>A tab's name on its button.</summary>
    public static string TabName(TuneTab tab) => tab switch
    {
        TuneTab.Weapons => "Weapons",
        TuneTab.MeleeActions => "Melee & actions",
        TuneTab.Perks => "Perks",
        TuneTab.Equipment => "Equipment",
        TuneTab.BodyRegen => "Body & regen",
        TuneTab.Movement => "Movement & jump pack",
        TuneTab.DamageRules => "Damage rules",
        TuneTab.Scoring => "Scoring & pickups",
        _ => tab.ToString(),
    };

    /// <summary>The Applies column's tag for a timing (blank: from the next tick).</summary>
    public static string TimingTag(TuneTiming timing) => timing switch
    {
        TuneTiming.NextAction => "NEXT ACTION",
        TuneTiming.NextSpawn => "NEXT SPAWN",
        TuneTiming.NextMatch => "NEXT MATCH",
        TuneTiming.NextReload => "NEXT RELOAD",
        TuneTiming.NextDeath => "NEXT DEATH",
        _ => "",
    };

    /// <summary>
    /// The group a row is listed under: <see cref="AdvancedHeading"/> for an Advanced row, <see cref="HostRulesHeading"/> for a mirror, else the first word of the key's field
    /// (<c>body/marine/armour_regen_rate</c>: ARMOUR). Later tabs may refine it.
    /// </summary>
    public static string GroupOf(TuneRow row)
    {
        if (row.Advanced) return AdvancedHeading;
        if (row.Mirrors is not null) return HostRulesHeading;
        string field = row.Key[(row.Key.LastIndexOf('/') + 1)..];
        int cut = field.IndexOf('_');
        string word = cut > 0 ? field[..cut] : field;
        if (word.Length > 6 && word.StartsWith("charge", StringComparison.Ordinal) && int.TryParse(word[6..], out int stage)) return "CHARGE STAGE " + stage;
        return word switch
        {
            "falloff" => "FALL-OFF",
            "hit" => "HIT MULTIPLIERS",
            "pierce" => "PENETRATION",
            "splash" => "BLAST",
            "splash2" => "SECOND BLAST",
            "recharge" => "CLIP REFILL",
            "brace" => "BRACED",
            "hip" => "SPREAD, HIP FIRE",
            "aimed" => "SPREAD, AIMED",
            "count" or "initial" or "cooldown" => "CARRY AND USE",
            "lascannon" => "LASCANNON TAP",
            _ => word.ToUpperInvariant(),
        };
    }

    /// <summary>
    /// A wargear name as a label: the part after <c>_mp_</c> without its category (<c>ranged_</c>, <c>pistol_</c>, ...), else without the side prefix (<c>sm_</c>, <c>csm_</c>), without
    /// <c>_gold</c>, spaced and capitalised (<c>sm_mp_ranged_bolter</c>: "Bolter"). The side is added by <see cref="TwinLabel"/>.
    /// </summary>
    public static string DefaultLabel(string wargear)
    {
        string n = wargear.ToLowerInvariant();
        int mp = n.IndexOf("_mp_", StringComparison.Ordinal);
        if (mp >= 0) n = n[(mp + 4)..];
        else foreach (var side in new[] { "csm_", "sm_" }) if (n.StartsWith(side, StringComparison.Ordinal)) { n = n[side.Length..]; break; }
        bool pistol = n.StartsWith("pistol_", StringComparison.Ordinal);
        foreach (var category in new[] { "ranged_", "pistol_", "exotic_", "melee_", "eq_" }) if (n.StartsWith(category, StringComparison.Ordinal)) { n = n[category.Length..]; break; }
        if (n.EndsWith("_gold", StringComparison.Ordinal)) n = n[..^5];
        if (pistol && !n.Contains("pistol", StringComparison.Ordinal)) n += " (pistol)";   // sm_mp_pistol_bolter beside sm_mp_ranged_bolter: two different "bolters"
        n = n.Replace('_', ' ').Trim();
        return n.Length == 0 ? wargear : char.ToUpperInvariant(n[0]) + n[1..];
    }

    static bool IsChaos(string name) => name.StartsWith("csm_", StringComparison.OrdinalIgnoreCase);
    static bool IsRelic(string name) => name.EndsWith("_gold", StringComparison.OrdinalIgnoreCase);

    /// <summary>A target's label with its side: "Chaos bolter", "Bolter (relic)", "Bolter".</summary>
    public string TwinLabel(string name) => SideLabel(name, Label);

    static string SideLabel(string name, Func<string, string> labelOf)
    {
        string label = labelOf(name);
        if (IsChaos(name)) label = "Chaos " + (label.Length > 0 ? char.ToLowerInvariant(label[0]) + label[1..] : label);
        return IsRelic(name) ? label + " (relic)" : label;
    }

    /// <summary>A value as the panel writes it: whole rows without decimals, others with up to three (invariant culture).</summary>
    public static string Format(TuneRow row, float value) =>
        row.Whole ? MathF.Round(value).ToString("0", CultureInfo.InvariantCulture) : value.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Whether a row exists for this config (its added content is loaded).</summary>
    public static bool Visible(TuneRow row, SimConfig baseline) => row.Loaded is not { } loaded || loaded(baseline);

    /// <summary>Every row of the catalog for this config, each target and the base variant, with the value in force (<paramref name="live"/> over <paramref name="baseline"/>).</summary>
    public IReadOnlyList<TunePanelRow> AllRows(SimConfig baseline, TuningSet live)
    {
        var list = new List<TunePanelRow>();
        foreach (var row in Catalog.Rows)
        {
            if (!Visible(row, baseline)) continue;
            if (!row.IsList) { list.Add(Make(row, TuneEntry.GlobalTarget, null, baseline, live)); continue; }
            var names = row.TargetNames!(baseline);
            for (int t = 0; t < names.Count && t < TuneEntry.GlobalTarget; t++)
                if (row.Applies(baseline, t)) list.Add(Make(row, (ushort)t, names[t], baseline, live));   // M2: only targets that have the field
        }
        return list;
    }

    static TunePanelRow Make(TuneRow row, ushort target, string? name, SimConfig baseline, TuningSet live)
    {
        float original = row.Get(baseline, target, TuneEntry.BaseVariant);
        bool changed = live.TryGet(row.Id, target, TuneEntry.BaseVariant, out float v);
        return new TunePanelRow(row, target, TuneEntry.BaseVariant, name, GroupOf(row), changed ? v : original, original, changed)
        {
            DataValue = row.DataDiffers(baseline, target, TuneEntry.BaseVariant) ? row.DataValue(baseline, target, TuneEntry.BaseVariant) : null,
        };
    }

    /// <summary>The Original column's text: the build default and, where they differ, the SM1 data value ("10  SM1 25").</summary>
    public static string OriginalText(TunePanelRow r) => Format(r.Row, r.Original) + (r.DataValue is { } d ? "  SM1 " + Format(r.Row, d) : "");

    /// <summary>
    /// The shown list tab's item list (empty for a tab of global rows): one entry per twin family under its Loyalist name (the first that is neither Chaos nor relic), the twins listed on their own
    /// as soon as a group of the family is unlinked, then <see cref="GeneralItem"/> when the tab has global rows. Order: the config's list order.
    /// </summary>
    public IReadOnlyList<TuneItem> ItemList(SimConfig baseline)
    {
        var listRow = Catalog.InTab(Tab).FirstOrDefault(r => r.IsList && Visible(r, baseline));
        if (listRow is null) return [];
        var names = listRow.TargetNames!(baseline);
        var tabRows = Catalog.InTab(Tab).Where(r => r.IsList && Visible(r, baseline)).ToArray();
        bool HasRows(int t) => tabRows.Any(r => r.Applies(baseline, t));   // review P5: an item none of the tab's rows applies to (a self-use item) is not listed
        var items = new List<TuneItem>();
        for (int t = 0; t < names.Count && t < TuneEntry.GlobalTarget; t++)
        {
            if (!HasRows(t)) continue;
            var family = TuneTwins.Of(names, t).Where(HasRows).ToArray();
            int primary = family.FirstOrDefault(i => !IsChaos(names[i]) && !IsRelic(names[i]), family.Length > 0 ? family[0] : t);
            bool split = _unlinked.Any(k => k.Tab == Tab && k.Stem == TuneTwins.Stem(names[t]));
            if (t != primary && !split) continue;
            var twins = family.Where(i => i != t).ToArray();
            items.Add(new TuneItem(t, names[t], t == primary && !split ? Label(names[t]) : TwinLabel(names[t]), twins));
        }
        if (Catalog.InTab(Tab).Any(r => !r.IsList && Visible(r, baseline))) items.Add(new TuneItem(GeneralItem, "", "All " + TabName(Tab).ToLowerInvariant(), []));
        return items;
    }

    /// <summary>The heading over an item's rows: "BOLTER  (Loyalist; Chaos twin: Chaos bolter)", the twins named by side; "ALL WEAPONS" for the global rows.</summary>
    public string ItemHeading(TuneItem item, SimConfig baseline)
    {
        if (item.Target == GeneralItem) return item.Label.ToUpperInvariant();
        string side = IsChaos(item.Name) ? "Chaos" : "Loyalist";
        if (IsRelic(item.Name)) side += " relic";
        string head = Label(item.Name).ToUpperInvariant();
        if (item.Twins.Count == 0) return head;
        var listRow = Catalog.InTab(Tab).First(r => r.IsList && Visible(r, baseline));
        var names = listRow.TargetNames!(baseline);
        var labels = item.Twins.Select(i => names[i]).ToArray();
        string kind = labels.Length > 1 ? "twins" : IsChaos(labels[0]) ? "Chaos twin" : IsRelic(labels[0]) ? "relic twin" : "Loyalist twin";
        return $"{head}  ({side}; {kind}: {string.Join(", ", labels.Select(TwinLabel))})";
    }

    /// <summary>
    /// The groups to draw: with search text, the matching rows of every tab (each heading names its tab); else the shown tab's rows (a list tab: the selected <see cref="Item"/>'s). Changed only
    /// keeps changed rows; the Advanced switch hides Advanced rows unless Changed only lists them. Groups keep catalog order; the Advanced group comes after the others of its target.
    /// </summary>
    public IReadOnlyList<TunePanelGroup> View(SimConfig baseline, TuningSet live)
    {
        string q = Search.Trim();
        bool searching = q.Length > 0;
        IEnumerable<TunePanelRow> rows = AllRows(baseline, live);
        if (searching) rows = rows.Where(r => Matches(r, q));
        else
        {
            rows = rows.Where(r => r.Row.Tab == Tab);
            if (ItemList(baseline).Count > 0) rows = rows.Where(r => r.Row.IsList ? r.Target == Item : Item == GeneralItem);
        }
        if (ChangedOnly) rows = rows.Where(r => r.Changed);
        else if (!Advanced) rows = rows.Where(r => !r.InAdvanced);

        var groups = new List<TunePanelGroup>();
        foreach (var g in rows.GroupBy(r => (r.Row.Tab, r.Target, r.Group)).OrderBy(g => g.First().InAdvanced))
        {
            var first = g.First();
            string heading = g.Key.Group;
            if (searching && first.TargetName is { } tn) heading = TwinLabel(tn).ToUpperInvariant() + " - " + heading;   // a search lists many items: name the item (the item list does otherwise)
            if (searching) heading = TabName(g.Key.Tab).ToUpperInvariant() + " - " + heading;
            var twins = TwinNames(first, baseline);
            groups.Add(new TunePanelGroup(heading, first.InAdvanced, g.ToList(), twins, twins.Count > 0 && IsLinked(first, baseline)));
        }
        // the Advanced boxes come last overall within a target, after its normal groups (stable for the rest)
        return groups.OrderBy(x => x.Rows[0].Row.Tab).ThenBy(x => x.Rows[0].Target).ThenBy(x => x.Advanced).ToList();
    }

    static bool Matches(TunePanelRow r, string q)
    {
        bool Has(string? s) => s is not null && s.Contains(q, StringComparison.OrdinalIgnoreCase);
        return Has(r.Row.Label) || Has(r.Group) || Has(r.Row.Unit) || Has(r.Row.Key) || Has(r.TargetName) || Has(TabName(r.Row.Tab));
    }

    /// <summary>How many values differ from the original (every entry in force, hidden Advanced ones included).</summary>
    public static int ChangedCount(TuningSet live) => live.Count;

    /// <summary>How many values of a tab differ from the original (its button's count).</summary>
    public int ChangedIn(TuneTab tab, TuningSet live) => live.Entries.Count(e => Catalog.Row(e.Row) is { } r && r.Tab == tab);

    // ---- twins ----

    /// <summary>The names of a row's twins (its target excluded); empty for a global row or a target without twins.</summary>
    public static IReadOnlyList<string> TwinNames(TunePanelRow row, SimConfig baseline)
    {
        if (!row.Row.IsList || row.Variant != TuneEntry.BaseVariant) return [];
        var names = row.Row.TargetNames!(baseline);
        return TuneTwins.Of(names, row.Target).Where(i => i != row.Target && row.Row.Applies(baseline, i)).Select(i => names[i]).ToArray();
    }

    (TuneTab, string, string) LinkKey(TunePanelRow row, SimConfig baseline) => (row.Row.Tab, TuneTwins.Stem(row.TargetName ?? ""), row.Group);

    /// <summary>Whether the row's group is linked with its twins (default linked; a row without twins counts as linked).</summary>
    public bool IsLinked(TunePanelRow row, SimConfig baseline) => !row.Row.IsList || !_unlinked.Contains(LinkKey(row, baseline));

    /// <summary>
    /// UNLINK / LINK on a group (the link is per group and shared by every twin of it). Unlinking returns no edits (each twin keeps its values). Linking returns the edits that copy the shown
    /// side's values in force (<paramref name="live"/> over the original) to its twins, for each row of the group: send them as one apply. Returns an empty list when nothing changes.
    /// </summary>
    public IReadOnlyList<TuneEntry> SetLinked(TunePanelGroup group, bool linked, SimConfig baseline, TuningSet live)
    {
        if (group.Rows.Count == 0 || group.Twins.Count == 0) return [];
        var key = LinkKey(group.Rows[0], baseline);
        if (!linked) { _unlinked.Add(key); return []; }
        if (!_unlinked.Remove(key) || ReadOnly) return [];   // a read-only panel links its view again but copies nothing
        var edits = new List<TuneEntry>();
        foreach (var r in group.Rows)
        {
            if (!r.Editable) continue;
            foreach (var e in TuneTwins.Linked(r.Entry(r.Value), r.Row.TargetNames!(baseline)))
            {
                if (e.Target == r.Target || !r.Row.Applies(baseline, e.Target)) continue;
                float twinNow = live.TryGet(e.Row, e.Target, e.Variant, out float v) ? v : r.Row.Get(baseline, e.Target, e.Variant);
                if (twinNow != r.Value) edits.Add(e);
            }
        }
        return edits;
    }

    // ---- edits ----

    /// <summary>
    /// The entries an edit of <paramref name="row"/> to <paramref name="value"/> sends: the row's own and, while its group is linked, one per twin with the same value. Throws for a read-only
    /// row (a mirror of a host rule: edited in host rules).
    /// </summary>
    public IReadOnlyList<TuneEntry> EditsFor(TunePanelRow row, float value, SimConfig baseline)
    {
        if (!CanEdit(row)) throw new InvalidOperationException($"{row.Row.Key} is read-only here");
        var entry = row.Entry(value);
        if (!row.Row.IsList || !IsLinked(row, baseline)) return [entry];
        return TuneTwins.Linked(entry, row.Row.TargetNames!(baseline)).Where(e => e.Target == row.Target || row.Row.Applies(baseline, e.Target)).ToArray();   // M2: a twin without the field is left out
    }

    // ---- footer ----

    /// <summary>
    /// Who the server sends the set to, from the developer state (players on a side, humans and bots, and the bot list): "1 player and 3 bots"; empty for none. The state counts no spectators,
    /// although they are sent the set too (review 1), so the line says "players", not "clients".
    /// </summary>
    public static string Audience(int players, int bots)
    {
        int humans = Math.Max(0, players - bots);
        var parts = new List<string>();
        if (humans > 0) parts.Add($"{humans} player{(humans == 1 ? "" : "s")}");
        if (bots > 0) parts.Add($"{bots} bot{(bots == 1 ? "" : "s")}");
        return string.Join(" and ", parts);
    }

    /// <summary>
    /// The footer's status line and whether it is good news: the sync state with the hash and who the set goes to, the server's refusal of this panel's last edit (review N1), or why edits are off.
    /// The counts say who the server sends the set to; whether each of those clients is in sync is not reported back (no wire field; lead 62, M2).
    /// </summary>
    public static (string Text, bool Good) Footer(ITuneLink link)
    {
        if (!link.TuneLive) return (link.TuneStatus, false);
        string sync = link.TuneInSync
            ? $"In sync with the server (tuning hash {link.TuneSet.Hash:x8})" + (link.TuneAudience.Length > 0 ? "; the set goes to " + link.TuneAudience : "")
            : "NOT in sync with the server (waiting)" + (link.TuneStatus.Length > 0 ? " - " + link.TuneStatus : "");
        if (!link.TuneCanEdit) sync += "; a spectator cannot edit the set";   // review P4
        if (link.TuneRefusal.Length > 0) return (sync + "  -  " + link.TuneRefusal, false);
        return (sync, link.TuneInSync);
    }

    /// <summary>
    /// A server refusal in the panel's words (review 1): each "<c>key: words</c>" part of the server's text ("Not applied: ...", "2 applied, 1 refused: ...") names its row by label and item,
    /// and a relational refusal ("conflicts with a related value") gives the row's own <see cref="TuneRow.RelationNote"/> ("fall-off start at most its end"). Parts it cannot read stay as sent.
    /// </summary>
    public static string ExplainRefusal(string text, TuneCatalog catalog, SimConfig baseline, Func<string, string>? label = null)
    {
        label ??= DefaultLabel;
        int head = text.IndexOf(": ", StringComparison.Ordinal);
        if (head < 0) return text;
        string relational = TuningFile.Words(SmSim.TuneRefusal.Relational);
        var parts = text[(head + 2)..].Split("; ");
        for (int i = 0; i < parts.Length; i++)
        {
            int colon = parts[i].IndexOf(": ", StringComparison.Ordinal);
            if (colon <= 0) continue;
            string key = parts[i][..colon], words = parts[i][(colon + 2)..];
            if (!catalog.TryParseKey(key, baseline, out ushort id, out ushort target, out _, out _) || catalog.Row(id) is not { } row) continue;
            string name = row.Label + (row.IsList && target != TuneEntry.GlobalTarget ? $" ({SideLabel(row.TargetNames!(baseline)[target], label)})" : "");
            parts[i] = name + ": " + (words == relational && row.RelationNote is { Length: > 0 } note ? note : words);
        }
        return text[..(head + 2)] + string.Join("; ", parts);
    }

    /// <summary>The slots RESET on a row puts back: the row's own and, while linked, its twins'. Empty for a read-only row.</summary>
    public IReadOnlyList<TuneEntry> ResetsFor(TunePanelRow row, SimConfig baseline) =>
        CanEdit(row) ? EditsFor(row, row.Original, baseline) : [];

    /// <summary>Whether a typed value would be taken (the server checks again): <see cref="TuneRefusal.None"/> or why not.</summary>
    public static TuneRefusal Check(TunePanelRow row, float value, SimConfig baseline) => TuningApply.Check(baseline, row.Entry(value));

    /// <summary>A refusal in words for the status line.</summary>
    public static string Words(TuneRefusal why, TuneRow row) => why switch
    {
        TuneRefusal.None => "",
        TuneRefusal.ReadOnly => "read-only here: change it in the host rules",
        TuneRefusal.OutOfRange => $"outside {Format(row, row.Min)} to {Format(row, row.Max)}",
        TuneRefusal.NotWhole => "a whole number only",
        TuneRefusal.OffStep => $"in steps of {Format(row, row.Step)}",
        TuneRefusal.NotFinite => "not a number",
        TuneRefusal.WireLimit => row.WireNote ?? "past what the network carries",
        TuneRefusal.Relational => row.RelationNote ?? "conflicts with another value",
        TuneRefusal.NotLoaded => "that content is not loaded in this match",
        TuneRefusal.NotInThisMode => "this mode takes no tuning",
        _ => why.ToString(),
    };
}
