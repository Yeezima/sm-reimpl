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

    /// <summary>
    /// tuning-panel M3-P (review N17): the environment variable that points a test run's exports at a private folder, so a scripted run never writes beside the owner's saved sets. The client's
    /// panel and test aids and <c>smtool tuning</c> all read it; blank or unset: the usual folder.
    /// </summary>
    public const string FolderVariable = "SM_TUNING_CONFIGS";

    /// <summary><c>%LOCALAPPDATA%\sm-reimpl\tuning-configs\</c>, or the folder <see cref="FolderVariable"/> names (a test run's own).</summary>
    public static string DefaultFolder() =>
        Environment.GetEnvironmentVariable(FolderVariable) is { } own && own.Trim().Length > 0
            ? Path.GetFullPath(own.Trim())
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "sm-reimpl", "tuning-configs");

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
public sealed record TuneItem(int Target, string Name, string Label, IReadOnlyList<int> Twins)
{
    /// <summary>
    /// tuning-panel M3-P: the list the item belongs to: its rows' kind (the key's first segment, <c>strike</c>, <c>charge</c>, <c>weapon</c>), <see cref="TuningPanelModel.PerkList"/> for a perk of the
    /// Perks tab (<see cref="Target"/> is then the perk's index), empty for <see cref="TuningPanelModel.GeneralItem"/>. A tab may hold several lists (Melee &amp; actions: strikes, charges, pack attacks).
    /// </summary>
    public string List { get; init; } = "";
}

/// <summary>One value row of the panel: a catalog row for one target and variant, with its value in force, the original, and whether it can be edited here.</summary>
public sealed record TunePanelRow(TuneRow Row, ushort Target, byte Variant, string? TargetName, string Group, float Value, float Original, bool Changed)
{
    /// <summary>tuning-panel M3-P: the perk (an index into <see cref="SimConfig.Perks"/>) whose copy of the item this row edits, shown on the Perks tab; null: the row's own tab.</summary>
    public int? Perk { get; init; }
    /// <summary>The tab the row is shown and counted under: Perks for a perk copy, else the row's own.</summary>
    public TuneTab ShownTab => Perk is null ? Row.Tab : TuneTab.Perks;
    /// <summary>The list the row is in (<see cref="TuneItem.List"/>).</summary>
    public string List => Perk is null ? TuningPanelModel.ListOf(Row) : TuningPanelModel.PerkList;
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

    /// <summary>tuning-panel M3-P: the list name of the Perks tab's perks (<see cref="TuneItem.List"/>); no row key starts with it.</summary>
    public const string PerkList = "@perk";

    readonly HashSet<(TuneTab Tab, string List, string Stem, string Group)> _unlinked = [];

    /// <summary>tuning-panel M3-P: the perks the Perks tab lists (<see cref="TunePerks.Tunable"/>; a test passes synthetic ones).</summary>
    public Func<SimConfig, TuneCatalog, IReadOnlyList<int>> TunablePerks { get; init; } = TunePerks.Tunable;
    /// <summary>tuning-panel M3-P: a perk's editable copies (<see cref="TunePerks.SlotsOf"/>; a test passes synthetic ones).</summary>
    public Func<SimConfig, TuneCatalog, int, IReadOnlyList<TunePerkSlot>> PerkSlots { get; init; } = TunePerks.SlotsOf;

    /// <summary>tuning-panel M3-P (P6): the pad's cursor over the shown rows, UNLINK / LINK and the top bar.</summary>
    public TunePad Pad { get; } = new();

    /// <summary>A read-only panel (a spectator's, review P4): values are shown, nothing is edited, reset or copied by a link.</summary>
    public bool ReadOnly { get; set; }

    /// <summary>Whether a row can be edited here: not a read-only mirror, and not a read-only panel.</summary>
    public bool CanEdit(TunePanelRow row) => row.Editable && !ReadOnly;

    /// <summary>A target's label in the item list and headings (the client may pass the HUD's names); default <see cref="DefaultLabel"/>.</summary>
    public Func<string, string> Label { get; init; } = DefaultLabel;

    public TuneCatalog Catalog { get; } = catalog;
    /// <summary>The tab shown (ignored while <see cref="Search"/> has text: the search covers every tab).</summary>
    public TuneTab Tab { get; set; } = TuneTab.BodyRegen;
    /// <summary>The selected target of a list tab (an index into the row's list; a perk's index for <see cref="PerkList"/>).</summary>
    public int Item { get; set; }
    /// <summary>tuning-panel M3-P: the list of the selected item (<see cref="TuneItem.List"/>); empty: the tab's first list (or the general item when <see cref="Item"/> is <see cref="GeneralItem"/>).</summary>
    public string List { get; set; } = "";

    /// <summary>Selects an item of the item list (the item buttons, the pad's left / right); the pad's row cursor starts again.</summary>
    public void Select(TuneItem item)
    {
        Item = item.Target;
        List = item.List;
        Pad.Reset();
    }

    /// <summary>Shows a tab with its first item selected.</summary>
    public void SelectTab(TuneTab tab)
    {
        Tab = tab;
        Item = 0;
        List = "";
        Pad.Reset();
    }

    /// <summary>Whether <paramref name="item"/> is the selected one (<see cref="List"/> empty: the first list of <paramref name="items"/>).</summary>
    public bool IsSelected(TuneItem item, IReadOnlyList<TuneItem> items) => item.Target == Item && item.List == SelectedList(items);

    string SelectedList(IReadOnlyList<TuneItem> items)
    {
        if (List.Length > 0 || Item == GeneralItem) return List;
        return items.FirstOrDefault(i => i.Target != GeneralItem)?.List ?? "";
    }

    /// <summary>The selected item of the shown tab's item list, or null when it is not listed (the client then selects the first).</summary>
    public TuneItem? SelectedItem(SimConfig baseline)
    {
        var items = ItemList(baseline);
        return items.FirstOrDefault(i => IsSelected(i, items));
    }

    /// <summary>
    /// P6 (decision 2026-12-20, "D-pad left/right"): the next (<paramref name="delta"/> +1) or previous (-1) item of the item list, across every list of the tab, wrapping. False when the tab has
    /// no item list or only one item.
    /// </summary>
    public bool StepItem(int delta, SimConfig baseline)
    {
        var items = ItemList(baseline);
        if (items.Count < 2 || delta == 0) return false;
        int at = -1;
        for (int i = 0; i < items.Count; i++) if (IsSelected(items[i], items)) { at = i; break; }
        at = at < 0 ? (delta > 0 ? 0 : items.Count - 1) : ((at + Math.Sign(delta)) % items.Count + items.Count) % items.Count;
        Select(items[at]);
        return true;
    }

    /// <summary>The list a row is in: its key's first segment (<c>strike/{target}/damage_primary</c>: strike); empty for a global row.</summary>
    public static string ListOf(TuneRow row) => row.IsList ? row.Key[..Math.Max(0, row.Key.IndexOf('/'))] : "";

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
        // M3 review P4: a charge's or an evade's cooldown is not equipment ("CARRY AND USE" is the thrown and self-use items' heading)
        if (word == "cooldown" && ListOf(row) is "charge" or "evade") return ListOf(row).ToUpperInvariant();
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
            // M3 field words (plan m3-architect.md: the first word of the field is the group)
            "taken" => "DAMAGE TAKEN",
            "regen" => "REGENERATION",
            "deathblast" => "DEATH BLAST",
            "breakblast" => "ARMOUR BREAK BLAST",
            "pound" => "GROUND POUND",
            "dash" => "DASH ATTACK",
            "selfuse" => "SELF USE",
            "reward" => "REWARDS",
            "rapid" => "RAPID DEPLOYMENT",
            "drop" => "PICKUPS",
            "flinch" => "LIGHT MELEE FLINCH",
            _ => word.ToUpperInvariant(),
        };
    }

    /// <summary>
    /// tuning-panel M3-P (text audit, decision 2026-12-20: long lines fixed, not exempted): a row's label as the panel shows it under <paramref name="group"/>. A "Prefix: " that the group heading
    /// already says is dropped ("Hip fire: scatter at rest" under SPREAD, HIP FIRE: "Scatter at rest"); a label still past the front end's five-word rule loses its bracket ("Recoil (view climb per
    /// shot)": "Recoil"). The full label stays in the row's tooltip.
    /// </summary>
    public static string ShortLabel(TuneRow row, string group)
    {
        string label = row.Label.Trim();
        int colon = label.IndexOf(": ", StringComparison.Ordinal);
        if (colon > 0)
        {
            var heading = Words(group.ToLowerInvariant());
            if (Words(label[..colon].ToLowerInvariant()).All(heading.Contains)) label = Capital(label[(colon + 2)..].Trim());
        }
        return Shorten(label);
    }

    /// <summary>A unit as the panel shows it: past the text rule it loses its bracket ("s (at most the respawn time)": "s"); the tooltip has it whole.</summary>
    public static string ShortUnit(string unit) => Shorten(unit.Trim());

    /// <summary>
    /// The last steps of <see cref="ShortLabel"/> for a text still past the rule: without its bracket; then, for "Name: words", the name alone ("Long Shot: a weapon kill from at least": "Long Shot");
    /// then its first words (four with a colon or bracket left in them, else five). The whole text is always the tooltip.
    /// </summary>
    static string Shorten(string label)
    {
        if (TooLong(label) && label.IndexOf(" (", StringComparison.Ordinal) is int open and > 0) label = label[..open].Trim();
        if (TooLong(label) && label.IndexOf(": ", StringComparison.Ordinal) is int colon and > 0 && !TooLong(label[..colon])) label = label[..colon].Trim();
        if (TooLong(label))
        {
            var words = label.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (int n = Math.Min(5, words.Length); n > 0; n--)
            {
                string cut = string.Join(' ', words.Take(n)).TrimEnd(',', ';', ':');
                if (!TooLong(cut)) { label = cut; break; }
            }
        }
        return label;
    }

    static HashSet<string> Words(string s) => s.Split([' ', ',', ':', '(', ')'], StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);

    static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>The front end's text rule (<c>UiSelfTest.AuditBreaks</c>): more than five words, or five with a bracket or colon.</summary>
    static bool TooLong(string text)
    {
        int words = text.Split([' ', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries).Count(w => w.Any(char.IsLetterOrDigit));
        return words > 5 || (words >= 5 && (text.Contains('(') || text.Contains(':')));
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
        if (GameNames.TryGetValue(n, out var game)) return game;   // M3-P (review N16): the HUD's names, not the files'
        if (pistol && !n.Contains("pistol", StringComparison.Ordinal)) n += " (pistol)";   // sm_mp_pistol_bolter beside sm_mp_ranged_bolter: two different "bolters"
        n = n.Replace('_', ' ').Trim();
        return n.Length == 0 ? wargear : char.ToUpperInvariant(n[0]) + n[1..];
    }

    /// <summary>tuning-panel M3-P (review N16): items the game shows under another name than its files (the HUD's and the customizer's: "blind grenade", "combat stims").</summary>
    static readonly Dictionary<string, string> GameNames = new(StringComparer.Ordinal)
    {
        ["krak_grenade"] = "Blind grenade",
        ["stimpack"] = "Combat stims",
    };

    static bool IsChaos(string name) => name.StartsWith("csm_", StringComparison.OrdinalIgnoreCase);
    static bool IsRelic(string name) => TuneTargets.Split(name).Wargear.EndsWith("_gold", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// tuning-panel M3-P: a target's label: the wargear's (<see cref="Label"/>) and, for a composite target (<see cref="TuneTargets"/>), its part ("Chainsword: light 1"). The part's letters and
    /// digits are spaced (<c>light1</c>: "light 1"), underscores become spaces.
    /// </summary>
    public string ItemLabel(string name) => ItemLabelOf(name, Label);

    static string ItemLabelOf(string name, Func<string, string> labelOf)
    {
        var (wargear, part) = TuneTargets.Split(name);
        string label = labelOf(wargear);
        return part is null ? label : Fit(label + ": " + PartLabel(part));
    }

    /// <summary>A composite label past the text rule with its colon ("Chaos combat knife: light 1") reads "Chaos combat knife, light 1".</summary>
    static string Fit(string label) => TooLong(label) ? ReplaceFirst(label, ": ", ", ") : label;

    static string ReplaceFirst(string s, string what, string with) { int i = s.IndexOf(what, StringComparison.Ordinal); return i < 0 ? s : s[..i] + with + s[(i + what.Length)..]; }

    /// <summary>A composite target's part in words: <c>light1</c> "light 1", <c>heavy_2</c> "heavy 2".</summary>
    public static string PartLabel(string part)
    {
        var sb = new System.Text.StringBuilder(part.Length + 2);
        for (int i = 0; i < part.Length; i++)
        {
            char ch = part[i] == '_' ? ' ' : part[i];
            if (i > 0 && char.IsDigit(ch) && char.IsLetter(part[i - 1])) sb.Append(' ');
            sb.Append(ch);
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>A target's label with its side: "Chaos bolter", "Bolter (relic)", "Bolter".</summary>
    public string TwinLabel(string name) => SideLabel(name, Label);

    static string SideLabel(string name, Func<string, string> labelOf)
    {
        string label = ItemLabelOf(name, labelOf);
        if (IsChaos(name)) label = "Chaos " + (label.Length > 0 ? char.ToLowerInvariant(label[0]) + label[1..] : label);
        return Fit(IsRelic(name) ? label + " (relic)" : label);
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
            if (!row.IsList) { list.Add(Make(row, TuneEntry.GlobalTarget, TuneEntry.BaseVariant, null, baseline, live)); continue; }
            var names = row.TargetNames!(baseline);
            for (int t = 0; t < names.Count && t < TuneEntry.GlobalTarget; t++)
                if (row.Applies(baseline, t)) list.Add(Make(row, (ushort)t, TuneEntry.BaseVariant, names[t], baseline, live));   // M2: only targets that have the field
        }
        return list;
    }

    /// <summary>
    /// tuning-panel M3-P: the Perks tab's rows of perk <paramref name="perk"/> (every perk for null): each slot <see cref="PerkSlots"/> gives, an item row at the perk's variant, grouped under the
    /// item's name ("BOLTER"); an Advanced row keeps its Advanced group.
    /// </summary>
    public IReadOnlyList<TunePanelRow> PerkRows(SimConfig baseline, TuningSet live, int? perk = null)
    {
        var list = new List<TunePanelRow>();
        var perks = perk is { } p ? [p] : TunablePerks(baseline, Catalog);
        foreach (int k in perks)
            foreach (var slot in PanelSlots(baseline, k))
            {
                if (!Visible(slot.Row, baseline) || !slot.Row.IsList) continue;
                var names = slot.Row.TargetNames!(baseline);
                if (slot.Target >= names.Count) continue;
                var r = Make(slot.Row, slot.Target, slot.Variant, names[slot.Target], baseline, live);
                list.Add(r with { Perk = k, Group = slot.Row.Advanced ? AdvancedHeading : slot.ItemName.ToUpperInvariant() });
            }
        return list;
    }

    /// <summary>
    /// M3 review P3: a perk's slots as the panel lists them under the perk: every <see cref="PerkSlots"/> slot but a blueprint upgrade's own rows (a Perks-tab list row without variants, at the base),
    /// which the <c>upgrade</c> list already shows under the perk's name; so Iron Halo, Final Vengeance or a resistance perk is listed once, and search and Changed only show each row once.
    /// </summary>
    IReadOnlyList<TunePerkSlot> PanelSlots(SimConfig baseline, int perk) =>
        PerkSlots(baseline, Catalog, perk).Where(s => !(s.Row.Tab == TuneTab.Perks && s.Row.VariantNames is null && s.Variant == TuneEntry.BaseVariant)).ToArray();

    static TunePanelRow Make(TuneRow row, ushort target, byte variant, string? name, SimConfig baseline, TuningSet live)
    {
        float original = row.Get(baseline, target, variant);
        bool changed = live.TryGet(row.Id, target, variant, out float v);
        return new TunePanelRow(row, target, variant, name, GroupOf(row), changed ? v : original, original, changed)
        {
            DataValue = row.DataDiffers(baseline, target, variant) ? row.DataValue(baseline, target, variant) : null,
        };
    }

    /// <summary>The Original column's text: the build default and, where they differ, the SM1 data value ("10  SM1 25").</summary>
    public static string OriginalText(TunePanelRow r) => Format(r.Row, r.Original) + (r.DataValue is { } d ? "  SM1 " + Format(r.Row, d) : "");

    /// <summary>
    /// The shown list tab's item list (empty for a tab of global rows): for each list of the tab (M3-P: a tab may hold several, in catalog order) one entry per twin family under its Loyalist name
    /// (the first that is neither Chaos nor relic), the twins listed on their own as soon as a group of the family is unlinked; on the Perks tab then every perk with a copy to edit
    /// (<see cref="PerkList"/>); then <see cref="GeneralItem"/> when the tab has global rows. Order: the config's list order.
    /// </summary>
    public IReadOnlyList<TuneItem> ItemList(SimConfig baseline)
    {
        var items = new List<TuneItem>();
        var listRows = Catalog.InTab(Tab).Where(r => r.IsList && Visible(r, baseline)).ToArray();
        foreach (var list in listRows.Select(ListOf).Distinct(StringComparer.Ordinal))
        {
            var tabRows = listRows.Where(r => ListOf(r) == list).ToArray();
            var names = tabRows[0].TargetNames!(baseline);
            bool HasRows(int t) => tabRows.Any(r => r.Applies(baseline, t));   // review P5: an item none of the tab's rows applies to (a self-use item) is not listed
            for (int t = 0; t < names.Count && t < TuneEntry.GlobalTarget; t++)
            {
                if (!HasRows(t)) continue;
                var family = TuneTwins.Of(names, t).Where(HasRows).ToArray();
                int primary = family.FirstOrDefault(i => !IsChaos(names[i]) && !IsRelic(names[i]), family.Length > 0 ? family[0] : t);
                bool split = _unlinked.Any(k => k.Tab == Tab && k.List == list && k.Stem == TuneTwins.Stem(names[t]));
                if (t != primary && !split) continue;
                var twins = family.Where(i => i != t).ToArray();
                items.Add(new TuneItem(t, names[t], PerkLabel(names[t], baseline) ?? (t == primary && !split ? ItemLabel(names[t]) : TwinLabel(names[t])), twins) { List = list });
            }
        }
        if (Tab == TuneTab.Perks)
            foreach (int perk in TunablePerks(baseline, Catalog))
                if (perk >= 0 && perk < baseline.Perks.Count && PanelSlots(baseline, perk).Count > 0)
                    items.Add(new TuneItem(perk, baseline.Perks[perk].Name, Perks.NameOf(baseline.Perks[perk]), []) { List = PerkList });
        if (items.Count > 0 && Catalog.InTab(Tab).Any(r => !r.IsList && Visible(r, baseline))) items.Add(new TuneItem(GeneralItem, "", "All " + TabName(Tab).ToLowerInvariant(), []));
        return items;
    }

    /// <summary>A target that is a perk's upgrade string (M3b's blueprint-upgrade list: <c>mp_perk_iron_halo</c>) under the perk's English name ("Iron Halo"); null for any other name.</summary>
    static string? PerkLabel(string name, SimConfig baseline)
    {
        foreach (var perk in baseline.Perks)
            if (perk.UpgradeString is { } up && string.Equals(up, name, StringComparison.OrdinalIgnoreCase)) return Perks.NameOf(perk);
        return null;
    }

    IReadOnlyList<string> NamesOf(TuneItem item, SimConfig baseline) =>
        Catalog.InTab(Tab).First(r => r.IsList && Visible(r, baseline) && ListOf(r) == item.List).TargetNames!(baseline);

    /// <summary>The heading over an item's rows: "BOLTER  (Loyalist; Chaos twin: Chaos bolter)", the twins named by side; "ALL WEAPONS" for the global rows; a perk's name.</summary>
    public string ItemHeading(TuneItem item, SimConfig baseline)
    {
        var (head, side) = ItemHeadingParts(item, baseline, full: true);
        return side.Length == 0 ? head : $"{head}  ({side})";
    }

    /// <summary>
    /// tuning-panel M3-P (text audit): the heading in two short parts for the panel: the item ("BOLT PISTOL") and its side with its twins ("Loyalist; Chaos twin: Chaos bolter", or "Loyalist; 3 twins"
    /// when the names would make it long: the link line's tooltip names them). The second part is empty for an item without twins.
    /// </summary>
    public (string Head, string Side) ItemHeadingShort(TuneItem item, SimConfig baseline) => ItemHeadingParts(item, baseline, full: false);

    (string Head, string Side) ItemHeadingParts(TuneItem item, SimConfig baseline, bool full)
    {
        if (item.Target == GeneralItem || item.List == PerkList) return (item.Label.ToUpperInvariant(), "");
        string side = IsChaos(item.Name) ? "Chaos" : "Loyalist";
        if (IsRelic(item.Name)) side += " relic";
        string head = (PerkLabel(item.Name, baseline) ?? ItemLabel(item.Name)).ToUpperInvariant();
        if (item.Twins.Count == 0) return (head, "");
        var names = NamesOf(item, baseline);
        var labels = item.Twins.Select(i => names[i]).ToArray();
        string kind = labels.Length > 1 ? "twins" : IsChaos(labels[0]) ? "Chaos twin" : IsRelic(labels[0]) ? "relic twin" : "Loyalist twin";
        string named = $"{side}; {kind}: {string.Join(", ", labels.Select(TwinLabel))}";
        if (full || !TooLong(named)) return (head, named);
        return (head, labels.Length > 1 ? $"{side}; {labels.Length} twins" : $"{side}; one twin");
    }

    /// <summary>
    /// The groups to draw: with search text, the matching rows of every tab (each heading names its tab), perk copies included under Perks; else the shown tab's rows (a list tab: the selected
    /// item's, of its own list; a perk: its copies). Changed only keeps changed rows; the Advanced switch hides Advanced rows unless Changed only lists them. Groups keep catalog order; the
    /// Advanced group comes after the others of its target.
    /// </summary>
    public IReadOnlyList<TunePanelGroup> View(SimConfig baseline, TuningSet live)
    {
        string q = Search.Trim();
        bool searching = q.Length > 0;
        IEnumerable<TunePanelRow> rows;
        if (searching) rows = AllRows(baseline, live).Concat(PerkRows(baseline, live)).Where(r => Matches(r, q));
        else
        {
            var items = ItemList(baseline);
            string list = SelectedList(items);
            if (Tab == TuneTab.Perks && list == PerkList) rows = PerkRows(baseline, live, Item);
            else
            {
                rows = AllRows(baseline, live).Where(r => r.Row.Tab == Tab);
                if (items.Count > 0) rows = rows.Where(r => r.Row.IsList ? r.List == list && r.Target == Item : Item == GeneralItem);
            }
        }
        if (ChangedOnly) rows = rows.Where(r => r.Changed);
        else if (!Advanced) rows = rows.Where(r => !r.InAdvanced);

        var order = Catalog.Rows.Select(ListOf).Distinct(StringComparer.Ordinal).Select((l, i) => (l, i)).ToDictionary(x => x.l, x => x.i, StringComparer.Ordinal);
        var groups = new List<(TunePanelGroup Group, TuneTab Tab, int List, int Target, int Perk)>();
        foreach (var g in rows.GroupBy(r => (r.ShownTab, r.Perk, r.List, r.Target, r.Group)).OrderBy(g => g.First().InAdvanced))
        {
            var first = g.First();
            string heading = g.Key.Group;
            if (searching && first.TargetName is { } tn) heading = TwinLabel(tn).ToUpperInvariant() + " - " + heading;   // a search lists many items: name the item (the item list does otherwise)
            if (searching && first.Perk is { } pk && pk < baseline.Perks.Count) heading = Perks.NameOf(baseline.Perks[pk]).ToUpperInvariant() + " - " + heading;
            if (searching) heading = TabName(g.Key.ShownTab).ToUpperInvariant() + " - " + heading;
            var twins = TwinNames(first, baseline);
            groups.Add((new TunePanelGroup(heading, first.InAdvanced, g.ToList(), twins, twins.Count > 0 && IsLinked(first, baseline)),
                g.Key.ShownTab, order.GetValueOrDefault(g.Key.List, -1), first.Perk is null ? g.Key.Target : 0, first.Perk ?? -1));
        }
        // the Advanced boxes come last overall within a target, after its normal groups (stable for the rest); a perk's items keep their slot order
        return groups.OrderBy(x => x.Tab).ThenBy(x => x.Perk).ThenBy(x => x.Perk >= 0 ? 0 : x.List).ThenBy(x => x.Target).ThenBy(x => x.Group.Advanced).Select(x => x.Group).ToList();
    }

    static bool Matches(TunePanelRow r, string q)
    {
        bool Has(string? s) => s is not null && s.Contains(q, StringComparison.OrdinalIgnoreCase);
        return Has(r.Row.Label) || Has(r.Group) || Has(r.Row.Unit) || Has(r.Row.Key) || Has(r.TargetName) || Has(TabName(r.ShownTab));
    }

    /// <summary>How many values differ from the original (every entry in force, hidden Advanced ones included).</summary>
    public static int ChangedCount(TuningSet live) => live.Count;

    /// <summary>How many values of a tab differ from the original (its button's count). M3-P: a perk copy's value (a variant entry) counts under Perks, not under its item's tab.</summary>
    public int ChangedIn(TuneTab tab, TuningSet live) =>
        live.Entries.Count(e => Catalog.Row(e.Row) is { } r && (e.Variant != TuneEntry.BaseVariant ? TuneTab.Perks : r.Tab) == tab);

    /// <summary>
    /// How many values of an item of <paramref name="items"/> differ (its button's count): a list item counts its own list's entries for itself and, while its twins sit under it, for them too;
    /// a perk its copies' entries; the general item the tab's global rows.
    /// </summary>
    public int ChangedInItem(TuneItem item, IReadOnlyList<TuneItem> items, TuningSet live, SimConfig baseline)
    {
        if (item.List == PerkList)
        {
            var slots = PanelSlots(baseline, item.Target).Select(s => (s.Row.Id, s.Target, s.Variant)).ToHashSet();
            return live.Entries.Count(e => slots.Contains((e.Row, e.Target, e.Variant)));
        }
        if (item.Target == GeneralItem)
            return live.Entries.Count(e => e.Variant == TuneEntry.BaseVariant && Catalog.Row(e.Row) is { IsList: false } r && r.Tab == Tab);
        // the count covers the family: a linked edit changes the twins too, and they sit under this entry (unless they are listed on their own)
        var family = items.Any(x => x.List == item.List && item.Twins.Contains(x.Target)) ? [item.Target] : item.Twins.Append(item.Target).ToArray();
        return live.Entries.Count(e => e.Variant == TuneEntry.BaseVariant && Catalog.Row(e.Row) is { IsList: true } r && r.Tab == Tab && ListOf(r) == item.List && family.Contains(e.Target));
    }

    // ---- twins ----

    /// <summary>The names of a row's twins (its target excluded); empty for a global row or a target without twins. A perk copy's twins are the twins with the same perk's copy (<see cref="TuneTwins.LinkedVariant"/>).</summary>
    public static IReadOnlyList<string> TwinNames(TunePanelRow row, SimConfig baseline)
    {
        if (!row.Row.IsList) return [];
        var names = row.Row.TargetNames!(baseline);
        if (row.Variant != TuneEntry.BaseVariant)
            return TuneTwins.LinkedVariant(row.Entry(row.Value), row.Row, baseline).Where(e => e.Target != row.Target && e.Target < names.Count).Select(e => names[e.Target]).ToArray();
        return TuneTwins.Of(names, row.Target).Where(i => i != row.Target && row.Row.Applies(baseline, i)).Select(i => names[i]).ToArray();
    }

    /// <summary>A linked edit of a row: its twins' entries (a perk copy: the same perk's copy on each twin, M3b's <see cref="TuneTwins.LinkedVariant"/>), each twin that has the field.</summary>
    static IEnumerable<TuneEntry> LinkedEntries(TunePanelRow row, TuneEntry entry, SimConfig baseline) =>
        row.Variant != TuneEntry.BaseVariant
            ? TuneTwins.LinkedVariant(entry, row.Row, baseline)
            : TuneTwins.Linked(entry, row.Row.TargetNames!(baseline)).Where(e => e.Target == row.Target || row.Row.Applies(baseline, e.Target));

    (TuneTab, string, string, string) LinkKey(TunePanelRow row) => (row.ShownTab, row.List, TuneTwins.Stem(row.TargetName ?? ""), row.Group);

    /// <summary>Whether the row's group is linked with its twins (default linked; a row without twins counts as linked).</summary>
    public bool IsLinked(TunePanelRow row, SimConfig baseline) => !row.Row.IsList || !_unlinked.Contains(LinkKey(row));

    /// <summary>
    /// UNLINK / LINK on a group (the link is per group and shared by every twin of it). Unlinking returns no edits (each twin keeps its values). Linking returns the edits that copy the shown
    /// side's values in force (<paramref name="live"/> over the original) to its twins, for each row of the group: send them as one apply. Returns an empty list when nothing changes.
    /// </summary>
    public IReadOnlyList<TuneEntry> SetLinked(TunePanelGroup group, bool linked, SimConfig baseline, TuningSet live)
    {
        if (group.Rows.Count == 0 || group.Twins.Count == 0) return [];
        var key = LinkKey(group.Rows[0]);
        if (!linked) { _unlinked.Add(key); return []; }
        if (!_unlinked.Remove(key) || ReadOnly) return [];   // a read-only panel links its view again but copies nothing
        var edits = new List<TuneEntry>();
        foreach (var r in group.Rows)
        {
            if (!r.Editable) continue;
            foreach (var e in LinkedEntries(r, r.Entry(r.Value), baseline))
            {
                if (e.Target == r.Target) continue;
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
        return LinkedEntries(row, entry, baseline).ToArray();   // M2: a twin without the field is left out; M3-P: a perk copy goes to the same perk's copy on each twin
    }

    // ---- the panel's own texts (M3-P text audit: each at most five words, as the front end's rule; the long wording lives in tooltips) ----

    /// <summary>The title line's parts (mockup v2's title, cut into the front end's short texts): gold title, then grey notes.</summary>
    public static readonly IReadOnlyList<string> TitleParts = ["GAMEPLAY TUNING", "(F7 menu, Esc closes)", "Classic PvP", "local test server only", "edits apply live"];

    /// <summary>The note under the footer (grey parts): where edits work and what an export holds.</summary>
    public static readonly IReadOnlyList<string> FooterNotes = ["This PC only", "(--dev-tools on 127.0.0.1)", "public servers take no edits", "exports hold changes only"];

    /// <summary>The line under the heading while searching.</summary>
    public static readonly IReadOnlyList<string> SearchNote = ["Matches in every tab", BlankApplies];

    const string BlankApplies = "Blank Applies: next tick";

    /// <summary>The line under a tab's heading (each part a short text).</summary>
    public static IReadOnlyList<string> TabNote(TuneTab tab) => tab switch
    {
        TuneTab.BodyRegen => ["Every class without own body", BlankApplies],
        TuneTab.Scoring => ["Host rules: read-only here", BlankApplies],
        TuneTab.DamageRules => ["Rules for every hit", "Host rules: read-only here"],
        TuneTab.Perks => ["Perks and their item copies", BlankApplies],
        TuneTab.MeleeActions => ["Every class with that wargear", BlankApplies],
        TuneTab.Movement => ["Every class; packs by side", BlankApplies],
        TuneTab.Weapons or TuneTab.Equipment => ["Every class that carries it", BlankApplies],
        _ => [BlankApplies],
    };

    /// <summary>The count beside the top bar's filters.</summary>
    public static string CountText(int changed) => changed == 0 ? "no changes" : $"{changed} value{(changed == 1 ? "" : "s")} changed";

    /// <summary>A twin group's link line: "linked with Chaos bolter" (the twins named when short, else counted) or "unlinked, own values".</summary>
    public static string LinkLine(IReadOnlyList<string> twinLabels, bool linked)
    {
        if (!linked) return twinLabels.Count > 1 ? "unlinked, each its own" : "unlinked, own values";
        string named = "linked with " + string.Join(", ", twinLabels);
        if (!TooLong(named) && twinLabels.Count == 1) return named;
        return twinLabels.Count > 1 ? $"linked with {twinLabels.Count} twins" : "linked with its twin";
    }

    /// <summary>The link line's tooltip: what an edit does and who the twins are.</summary>
    public static string LinkTooltip(IReadOnlyList<string> twinLabels, bool linked) =>
        (linked ? $"An edit changes {(twinLabels.Count > 1 ? "all" : "both")}: " : "Unlinked: each keeps its own values: ") + string.Join(", ", twinLabels);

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
    /// tuning-panel M3-P (text audit): <see cref="Footer"/> in the panel's short parts: the sync state ("In sync (hash 7f3a91c2)", "NOT in sync (waiting)", or the first clause of why edits are
    /// off: "preview only"), who the set goes to ("to 1 player and 3 bots", "spectator: read-only"), and the server's refusal (a refusal line of its own, as the front end's error lines).
    /// <see cref="Footer"/>'s whole sentence is the tooltip.
    /// </summary>
    public static (string Sync, string Audience, string Refusal, bool Good) FooterParts(ITuneLink link)
    {
        if (!link.TuneLive)
        {
            string status = link.TuneStatus;
            int cut = status.Length;
            foreach (var mark in new[] { ":", " (", "," }) { int i = status.IndexOf(mark, StringComparison.Ordinal); if (i > 0 && i < cut) cut = i; }
            return (status[..cut].Trim(), "", "", false);
        }
        string sync = link.TuneInSync ? $"In sync (hash {link.TuneSet.Hash:x8})" : "NOT in sync (waiting)";
        string audience = !link.TuneCanEdit ? "spectator: read-only" : link.TuneInSync && link.TuneAudience.Length > 0 ? "to " + link.TuneAudience : "";
        if (TooLong(audience)) audience = "to " + link.TuneAudience.Replace(" and ", ", ", StringComparison.Ordinal);
        return (sync, audience, link.TuneRefusal, link.TuneRefusal.Length == 0 && link.TuneInSync);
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
            string times = "";
            if (System.Text.RegularExpressions.Regex.Match(key, @"^(.+) (x\d+)$") is { Success: true } folded) { key = folded.Groups[1].Value; times = " " + folded.Groups[2].Value; }   // M3-P (N12): twins folded by the server
            if (!catalog.TryParseKey(key, baseline, out ushort id, out ushort target, out _, out _) || catalog.Row(id) is not { } row) continue;
            string name = row.Label + (row.IsList && target != TuneEntry.GlobalTarget ? $" ({SideLabel(row.TargetNames!(baseline)[target], label)})" : "") + times;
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

/// <summary>tuning-panel M3-P (P6): what a pad stop is: a top-bar button, a group's UNLINK / LINK, or a value row.</summary>
public enum TunePadKind : byte { Export, Import, ResetAll, Link, Row }

/// <summary>One stop of the pad's up / down walk: its kind, the group's index in the view (-1 for the top bar) and the row's index in the group (-1 for a button).</summary>
public readonly record struct TunePadStop(TunePadKind Kind, int Group, int Row);

/// <summary>
/// tuning-panel M3-P (P6; decision 2026-12-20 "D-pad left/right"): the pad's cursor over the tuning panel, without Godot. D-pad left / right pick the item (<see cref="TuningPanelModel.StepItem"/>);
/// up / down walk the stops in screen order: the top bar (EXPORT, IMPORT, RESET ALL), then each group's UNLINK / LINK (a group with twins) and its rows. The first press down lands on the first stop
/// under the top bar, the first press up on RESET ALL; the walk stops at either end. A presses the stop (a row: edit its value), X resets a row.
/// </summary>
public sealed class TunePad
{
    static readonly TunePadKind[] TopBar = [TunePadKind.Export, TunePadKind.Import, TunePadKind.ResetAll];

    /// <summary>The stop the cursor is on (an index into <see cref="Stops"/>), -1: none.</summary>
    public int At { get; private set; } = -1;

    /// <summary>The stops of a view, in screen order.</summary>
    public static IReadOnlyList<TunePadStop> Stops(IReadOnlyList<TunePanelGroup> groups)
    {
        var list = TopBar.Select(k => new TunePadStop(k, -1, -1)).ToList();
        for (int g = 0; g < groups.Count; g++)
        {
            if (groups[g].Twins.Count > 0) list.Add(new TunePadStop(TunePadKind.Link, g, -1));
            for (int r = 0; r < groups[g].Rows.Count; r++) list.Add(new TunePadStop(TunePadKind.Row, g, r));
        }
        return list;
    }

    /// <summary>Up (-1) or down (+1) one stop.</summary>
    public void Move(int delta, IReadOnlyList<TunePadStop> stops)
    {
        if (stops.Count == 0 || delta == 0) { At = -1; return; }
        if (At < 0) At = delta > 0 ? Math.Min(TopBar.Length, stops.Count - 1) : Math.Min(TopBar.Length - 1, stops.Count - 1);
        else At = Math.Clamp(At + Math.Sign(delta), 0, stops.Count - 1);
    }

    /// <summary>The stop the cursor is on, or null.</summary>
    public TunePadStop? Current(IReadOnlyList<TunePadStop> stops) => At >= 0 && At < stops.Count ? stops[At] : null;

    /// <summary>After a redraw: keeps the cursor on the stops there are.</summary>
    public void Clamp(IReadOnlyList<TunePadStop> stops) { if (At >= stops.Count) At = stops.Count - 1; }

    /// <summary>No stop (a new tab or item).</summary>
    public void Reset() => At = -1;
}

/// <summary>One refused slot for <see cref="TuneRefusalText"/>: its row and variant, its target's name (null: a global row), its export key and the refusal in words.</summary>
public sealed record TuneRefusalPart(ushort Row, byte Variant, string? TargetName, string Key, string Words);

/// <summary>
/// tuning-panel M3-P (review N12: a refused four-twin edit was cut mid-key in the 200-byte developer state): the server's answer text. Twins refused on one row for one reason fold into one part,
/// the first one's key and "xN" ("weapon/sm_mp_pistol_bolt_pistol/falloff_start x4: conflicts with a related value"), which the panel turns into the row's label; parts are added while the
/// whole text, with "; and N more" when some are left out, fits <c>max</c> UTF-8 bytes. The keys stay whole so the panel can name each row (<see cref="TuningPanelModel.ExplainRefusal"/>); the
/// server log keeps the full list.
/// </summary>
public static class TuneRefusalText
{
    /// <summary>The text: <paramref name="prefix"/> ("Not applied: ") and the folded parts, within <paramref name="max"/> bytes.</summary>
    public static string Build(string prefix, IReadOnlyList<TuneRefusalPart> refused, int max)
    {
        var folded = refused
            .GroupBy(r => (r.Row, r.Variant, Stem: r.TargetName is { } t ? TuneTwins.Stem(t) : "", r.Words))
            .Select(g => g.First().Key + (g.Count() > 1 ? $" x{g.Count()}" : "") + ": " + g.Key.Words)
            .ToList();
        static int Bytes(string s) => System.Text.Encoding.UTF8.GetByteCount(s);
        static string Tail(int left) => left > 0 ? $"; and {left} more" : "";
        var shown = new List<string>();
        for (int i = 0; i < folded.Count; i++)
        {
            string next = prefix + string.Join("; ", shown.Append(folded[i])) + Tail(folded.Count - i - 1);
            if (Bytes(next) > max) break;
            shown.Add(folded[i]);
        }
        if (shown.Count == 0) return prefix + $"{folded.Count} row{(folded.Count == 1 ? "" : "s")} (the server log names them)";
        return prefix + string.Join("; ", shown) + Tail(folded.Count - shown.Count);
    }
}
