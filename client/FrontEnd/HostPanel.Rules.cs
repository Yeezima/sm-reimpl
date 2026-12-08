using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using SmClient.Customizer;
using SmContent;
using SmSim;

namespace SmClient.FrontEnd;

/// <summary>
/// Fidelity close-out (A10 part, 2026-12-08): the Host panel's MATCH RULES page for the host rules this build already applies (<see cref="RuleCatalog.Effective"/>; host rules M1/M2,
/// the server's <c>--rules SMR1-...</c>). No new rule: the variants that are catalogued but not wired (M4/M5) are not offered. After the approved mockup round 1 (decision
/// 2026-12-01-host-rules-match-chooser): a MATCH RULES row in the lobby ("ORIGINAL" or "N RULES CHANGED") opens the rules as a sub-page with BACK TO LOBBY; the score limit row follows the
/// game mode (each mode's value kept); Seize Ground rows stay editable; presets (save, load, delete by name; the built-in Original) and the share code (copy, paste) sit above the rules;
/// RESET ALL. Differences from the mockup (ours, this pass): number rules step through fixed values in the lobby's arrow rows instead of sliders (a value from a code that is not
/// one of them is kept until its row is changed; the summary line shows it), a changed value carries a "*" instead of a gold bar, and presets are picked by name. The rules last
/// while the client runs (never remembered; presets are). Musou Mode and Warfront hosts get no rules (the server refuses <c>--rules</c> there).
/// Test aids: <c>--host-rules SMR1-...</c> starts the page with that code; <c>--host-rules-open</c> opens the page (screenshots).
/// </summary>
public sealed partial class HostPanel
{
    RuleSet _rules = RuleSet.Default;
    bool _rulesOpen;
    Button? _rulesRow;
    Label? _rulesRowValue, _rulesSummary;
    LineEdit? _presetName, _shareCode;
    readonly List<Control> _rulesRows = new();
    /// <summary>The editor of each rule shown, with the values its arrows step through.</summary>
    readonly Dictionary<RuleId, (UiKit.MenuChoice Row, int[] Values)> _ruleEditors = new();
    RulePresetStore? _presetStore;

    /// <summary>The rule set the next hosted Classic match gets (the original's when nothing was changed).</summary>
    public RuleSet HostRules => _rules;

    /// <summary>Whether the MATCH RULES page is open.</summary>
    public bool RulesOpen => _rulesOpen;

    /// <summary>The lobby's MATCH RULES row (in the setup rows; hidden for Musou Mode and Warfront).</summary>
    Button BuildRulesRow()
    {
        if (_args.GetValueOrDefault("host-rules") is { Length: > 0 } code && RuleShareCode.TryDecode(code, out var fromArg, out _) && fromArg.Validate(out _)) _rules = fromArg;
        _rulesRow = UiKit.MenuButton("Match rules", OpenRules, "The host rules of the match (Classic PvP): limits, respawn, friendly fire, armour, perks, decorators, Seize Ground times and the rotation order. Every default is the original game's.");
        _rulesRow.Name = "MatchRules";
        _rulesRowValue = UiKit.MenuText("", null, clip: false);
        _rulesRowValue.Name = "RulesValue";
        _rulesRowValue.SetAnchorsPreset(LayoutPreset.LeftWide);
        _rulesRowValue.OffsetLeft = UiKit.MenuValueColumn; _rulesRowValue.OffsetRight = UiKit.MenuValueColumn + 260f;
        _rulesRow.AddChild(_rulesRowValue);
        return _rulesRow;
    }

    /// <summary>The page's rows, built once with the panel so the page's styling covers them; hidden until MATCH RULES is pressed.</summary>
    IEnumerable<Control> BuildRulesPage()
    {
        _presetStore = new RulePresetStore(_services?.SettingsDirectory ?? ProjectSettings.GlobalizePath("user://"));
        var header = UiKit.MenuText("MATCH RULES", UiKit.White);
        header.Name = "RulesHeader";
        _rulesRows.Add(header);
        _presetName = new LineEdit { Name = "PresetName", MaxLength = RulePresetStore.MaxNameLength, PlaceholderText = "preset name", FocusMode = FocusModeEnum.All, SelectAllOnFocus = true };
        _rulesRows.Add(UiKit.MenuField("Preset", _presetName));
        _rulesRows.Add(Named(UiKit.MenuButton("Load preset", LoadPreset, "Load the preset of this name (Original is built in)"), "LoadPreset"));
        _rulesRows.Add(Named(UiKit.MenuButton("Save preset", SavePreset, "Save these rules under the name (a saved preset of that name is replaced)"), "SavePreset"));
        _rulesRows.Add(Named(UiKit.MenuButton("Delete preset", DeletePreset, "Delete the saved preset of this name (the built-in presets stay)"), "DeletePreset"));
        _shareCode = new LineEdit { Name = "ShareCode", MaxLength = 80, FocusMode = FocusModeEnum.All, SelectAllOnFocus = true };
        _shareCode.TextSubmitted += t => ApplyCode(t);
        _rulesRows.Add(UiKit.MenuField("Share code", _shareCode));
        _rulesRows.Add(Named(UiKit.MenuButton("Copy code", () => { DisplayServer.ClipboardSet(RuleShareCode.Encode(_rules)); Say("Share code copied.", false); }, "Copy the rules as a share code (rules only: not the map, mode or content)"), "CopyCode"));
        _rulesRows.Add(Named(UiKit.MenuButton("Paste code", () => ApplyCode(DisplayServer.ClipboardGet()), "Use the share code on the clipboard"), "PasteCode"));
        _rulesRows.Add(Named(UiKit.MenuButton("Reset all", () => SetRules(RuleSet.Default, "All rules back to the original."), "Every rule back to the original game's value"), "ResetAllRules"));

        string? group = null;
        bool first = true;
        foreach (var e in RuleCatalog.Effective)
        {
            if (e.Group != group)
            {
                group = e.Group;
                var g = UiKit.MenuText(e.Group.ToUpperInvariant(), UiKit.Grey);
                g.Name = "RulesGroup" + e.Group.Replace(" ", "");
                if (first) g.SetMeta(UiKit.MenuColumn.BreakMeta, true);   // the rules start the second column when the page flows into two
                first = false;
                _rulesRows.Add(g);
            }
            var values = HostRuleSteps.Of(e);
            var entry = e;
            var row = new UiKit.MenuChoice(RowLabel(e), values.Select(v => ValueText(entry, v)).ToArray(), 0, i => ChangeRule(entry.Id, i), e.Source);
            row.Name = "Rule" + e.Key.Replace("-", "");
            _ruleEditors[e.Id] = (row, values);
            _rulesRows.Add(row);
        }
        _rulesSummary = UiKit.MenuText("", UiKit.Grey);
        _rulesSummary.Name = "RulesSummary";
        _rulesSummary.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _rulesRows.Add(_rulesSummary);
        _rulesRows.Add(Named(UiKit.MenuButton("Back to lobby", CloseRules), "BackToLobby"));
        foreach (var r in _rulesRows) r.Visible = false;
        ShowRules();
        return _rulesRows;
    }

    static Button Named(Button b, string name) { b.Name = name; return b; }

    /// <summary>The row's label: the catalogue's, with the score limit's mode left to the row's own showing (only the current mode's is shown).</summary>
    static string RowLabel(RuleEntry e) => e.Id is RuleId.ScoreLimit or RuleId.SeizeScoreLimit ? "Score limit" : e.Label;

    /// <summary>A value in words, with "*" when it is not the original's (an on/off switch draws its own words: no mark).</summary>
    static string ValueText(RuleEntry e, int value) => e.Format(value).ToUpperInvariant() + (e.Kind != RuleKind.Toggle && value != e.Default ? " *" : "");

    void OpenRules()
    {
        if (HostedServer.Running) return;
        _rulesOpen = true;
        ShowRules();
        Refresh();
        _ruleEditors.Values.Select(v => v.Row).FirstOrDefault(r => r.Visible)?.FocusLater();
    }

    void CloseRules()
    {
        _rulesOpen = false;
        Refresh();
        _rulesRow?.FocusLater();
    }

    /// <summary>The bottom BACK: out of the rules page first, then out of the panel.</summary>
    void BackOrCloseRules()
    {
        if (_rulesOpen) CloseRules(); else _back();
    }

    /// <summary>The rules page's rows are shown while it is open and no server runs; the score limit row of the other mode stays hidden.</summary>
    void RefreshRulesRows(bool running)
    {
        bool open = _rulesOpen && !running && !Musou;
        if (!open) _rulesOpen = false;
        foreach (var r in _rulesRows) r.Visible = open;
        if (open)
        {
            if (_ruleEditors.TryGetValue(RuleId.ScoreLimit, out var a)) a.Row.Visible = _mode != ServerLaunch.ModeSeize;
            if (_ruleEditors.TryGetValue(RuleId.SeizeScoreLimit, out var s)) s.Row.Visible = _mode == ServerLaunch.ModeSeize;
        }
    }

    void ChangeRule(RuleId id, int index)
    {
        if (!_ruleEditors.TryGetValue(id, out var ed)) return;
        var next = _rules.With(id, ed.Values[Math.Clamp(index, 0, ed.Values.Length - 1)]);
        if (!next.Validate(out string refused)) { Say(refused, true); ShowRules(); return; }
        _rules = next;
        ShowRules(editing: id);
    }

    /// <summary>Puts every editor, the share code, the lobby row and the summary in step with the rules (<paramref name="editing"/>: the row being stepped, left as it is).</summary>
    void ShowRules(RuleId? editing = null)
    {
        foreach (var (id, (row, values)) in _ruleEditors)
            if (id != editing) row.SetIndex(HostRuleSteps.Nearest(values, _rules[id]));
        int changed = _rules.Changed.Count();
        string count = changed == 0 ? "ORIGINAL" : changed == 1 ? "1 RULE CHANGED" : $"{changed} RULES CHANGED";
        if (_rulesRowValue is not null) _rulesRowValue.Text = count;
        if (_shareCode is not null && !_shareCode.HasFocus()) _shareCode.Text = RuleShareCode.Encode(_rules);
        if (_rulesSummary is not null) _rulesSummary.Text = (changed == 0 ? "The original rules. " : count + ": " + _rules.Describe() + ". ") + "* not the original's value.";
    }

    void SetRules(RuleSet rules, string message)
    {
        if (!rules.Validate(out string refused)) { Say("Those rules cannot be hosted by this build: " + refused, true); return; }
        _rules = rules;
        if (_shareCode is not null) _shareCode.Text = RuleShareCode.Encode(_rules);
        ShowRules();
        Say(message, false);
    }

    void ApplyCode(string? code)
    {
        if (!RuleShareCode.TryDecode(code?.Trim(), out var rules, out string error)) { Say("Not a share code: " + error, true); return; }
        SetRules(rules, "Share code applied: " + rules.Describe() + ".");
    }

    void LoadPreset()
    {
        string name = _presetName?.Text.Trim() ?? "";
        if (name.Length == 0) { Say("Type the name of the preset to load.", true); return; }
        if (_presetStore?.Find(name) is not { } preset) { Say($"No preset called '{name}'. Saved: {SavedPresetNames()}.", true); return; }
        SetRules(preset.Rules, $"Preset '{preset.Name}' loaded.");
    }

    void SavePreset()
    {
        if (_presetStore is null) return;
        if (_presetStore.Save(_presetName?.Text ?? "", _rules, out string error)) Say($"Preset '{_presetName!.Text.Trim()}' saved.", false);
        else Say("Not saved: " + error + ".", true);
    }

    void DeletePreset()
    {
        if (_presetStore is null) return;
        if (_presetStore.Delete(_presetName?.Text ?? "", out string error)) Say($"Preset '{_presetName!.Text.Trim()}' deleted.", false);
        else Say("Not deleted: " + error + ".", true);
    }

    string SavedPresetNames()
    {
        var names = _presetStore?.List().Select(p => p.Name).ToList() ?? [];
        return names.Count == 0 ? "none" : string.Join(", ", names);
    }

    /// <summary>The share code the hosted server gets (<c>--rules</c>), or null for the original rules and for Musou Mode / Warfront hosts.</summary>
    string? HostRulesCode() => Musou || _rules.IsDefault ? null : RuleShareCode.Encode(_rules);

    bool _rulesAidDone;

    /// <summary><c>--host-rules-open</c> (screenshot aid): opens the MATCH RULES page once, a moment after the panel shows.</summary>
    void RulesTestAid()
    {
        if (_rulesAidDone || _frames < 20 || !_args.ContainsKey("host-rules-open") || !IsVisibleInTree()) return;
        _rulesAidDone = true;
        OpenRules();
    }

    /// <summary>UI self-test: sets the rules (as a share code would) without the clipboard.</summary>
    public void ApplyRulesForTest(RuleSet rules) => SetRules(rules, "test rules");
}
