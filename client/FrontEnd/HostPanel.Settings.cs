using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmClient.Customizer;
using SmContent;
using SmSim;

namespace SmClient.FrontEnd;

/// <summary>
/// classic-ui-1210 M1 (owner-approved host screens, 2026-12-10; restores the W4b host rules of b3f4438ca that were held on 2026-12-08): the Host page's GAME SETTINGS row opens GAME SETTINGS (and from it MATCH
/// RULES, HostSettingsPages.cs) on a draft of the host's mode, map and rules (<see cref="Settings"/>); Accept commits it here. The hosted server gets the rules as one share code (<c>--rules SMR1-...</c>; the
/// original rules send nothing). Classic PvP only: Musou Mode and Warfront hosts get no rules (the row is hidden and the server refuses <c>--rules</c> there). The rules last while the client runs (presets are
/// remembered). Test aids: <c>--host-rules SMR1-...</c> starts with that code (a refused code is ignored); <c>--menu-screen gamesettings|matchrules</c> or <c>--host-rules-open</c> open the screens.
/// </summary>
public sealed partial class HostPanel
{
    readonly Button? _settingsRow;
    Label? _settingsValue;

    /// <summary>The pre-launch configuration and the draft the host screens edit.</summary>
    public HostSettingsSession Settings { get; private set; } = null!;

    /// <summary>Opens GAME SETTINGS (set by the front end, which owns the pages).</summary>
    public Action? OpenGameSettings { get; set; }

    /// <summary>The map choices of the MAP row (GAME SETTINGS' Change Map uses the same list).</summary>
    public IReadOnlyList<HostMapChoices.Choice> MapChoices => _mapChoices;

    /// <summary>The rule set the next hosted Classic match gets (the original's when nothing was changed).</summary>
    public RuleSet HostRules => Settings.Rules;

    RuleSet InitialRules() =>
        _args.GetValueOrDefault("host-rules") is { Length: > 0 } code && RuleShareCode.TryDecode(code, out var fromArg, out _) && fromArg.Validate(out _) ? fromArg : RuleSet.Default;

    Button BuildSettingsRow()
    {
        var row = UiKit.MenuButton("Game settings", () => { if (!HostedServer.Running) OpenGameSettings?.Invoke(); },
            "The match's mode, map and host rules: respawn, limits, armour, perks, decorators, Seize Ground timings, presets and share codes. Every default is the original game's.");
        row.Name = "GameSettings";
        _settingsValue = UiKit.MenuText("", null, clip: false);
        _settingsValue.Name = "SettingsValue";
        _settingsValue.SetAnchorsPreset(LayoutPreset.LeftWide);
        _settingsValue.OffsetLeft = UiKit.MenuValueColumn; _settingsValue.OffsetRight = UiKit.MenuValueColumn + 260f;
        row.AddChild(_settingsValue);
        return row;
    }

    /// <summary>The row's value: "Original" or "N rules changed".</summary>
    void RefreshSettingsRow()
    {
        if (_settingsValue is null || Settings is null) return;
        _settingsValue.Text = UiText.Value(HostRuleWords.ChangedText(Settings.Rules));
    }

    /// <summary>GAME SETTINGS was accepted: the lobby's mode and map rows and the row's value follow the committed configuration.</summary>
    public void ApplySettings()
    {
        if (!Musou) _mode = Settings.Mode;
        _modeRow.SetIndex(_mode == ServerLaunch.ModeSeize ? 1 : 0);
        if (_mapRow is not null && _mapChoices.Count > 0)
        {
            _map = Settings.Map;
            _mapRow.SetIndex(Math.Max(0, _mapChoices.ToList().FindIndex(c => c.Value == _map)));
        }
        RefreshSettingsRow();
        GD.Print($"host: game settings accepted ({HostRuleWords.ModeName(_mode)}, {_map}, {HostRuleWords.ChangedText(Settings.Rules)})");
    }

    /// <summary>The focus back on the GAME SETTINGS row (after the screens close).</summary>
    public void FocusSettingsRow() => (_settingsRow is { Visible: true } r ? r : (Control)_modeRow).FocusLater();

    /// <summary>The share code the hosted server gets (<c>--rules</c>), or null for the original rules and for Musou Mode / Warfront hosts.</summary>
    string? HostRulesCode() => Musou || Settings.Rules.IsDefault ? null : RuleShareCode.Encode(Settings.Rules);

    /// <summary>UI self-test: sets the committed rules (as an accepted draft would), without the screens.</summary>
    public void ApplyRulesForTest(RuleSet rules) { Settings.SetCommitted(rules: rules); RefreshSettingsRow(); }
}
