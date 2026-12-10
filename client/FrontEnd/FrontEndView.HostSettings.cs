using Godot;
using SmClient.Customizer;
using SmContent;

namespace SmClient.FrontEnd;

/// <summary>
/// classic-ui-1210 M1: the two approved host screens over the Host page. The Host page's GAME SETTINGS row opens GAME SETTINGS on a fresh draft; MORE MATCH RULES opens MATCH RULES on the same draft;
/// MATCH RULES' Back (Esc / B) returns to GAME SETTINGS with the draft intact; GAME SETTINGS' Accept commits the draft and Cancel (Esc / B) discards it, both back on the Host page.
/// </summary>
public sealed partial class FrontEndView
{
    GameSettingsPage? _gameSettingsPage;
    MatchRulesPage? _matchRulesPage;

    /// <summary>GAME SETTINGS, or null without a Host panel (the self-test reads it).</summary>
    public GameSettingsPage? GameSettingsPage => _gameSettingsPage;
    /// <summary>MATCH RULES, or null without a Host panel.</summary>
    public MatchRulesPage? MatchRulesPage => _matchRulesPage;
    /// <summary>The Host panel, or null without a server next to the client.</summary>
    public HostPanel? HostPanelView => _hostPanel;

    void BuildHostSettingsPages()
    {
        if (_hostPanel is not { } panel) return;
        _gameSettingsPage = new GameSettingsPage(panel.Settings, () => panel.MapChoices,
            accepted: () => { panel.ApplySettings(); BackToHost(); },
            cancelled: BackToHost,
            moreRules: ShowMatchRules);
        _matchRulesPage = new MatchRulesPage(panel.Settings, new RulePresetStore(_services.SettingsDirectory), () => ShowGameSettings(open: false), Say);
        panel.OpenGameSettings = () => ShowGameSettings(open: true);
        if (_args.ContainsKey("host-rules-open")) CallDeferred(nameof(OpenRulesForShot));
    }

    void OpenRulesForShot() { if (_hostPage is not null) ShowPage(_hostPage); ShowGameSettings(open: true); ShowMatchRules(); }

    void BackToHost()
    {
        if (_hostPage is null) return;
        ShowPage(_hostPage);
        _hostPanel?.FocusSettingsRow();
    }

    /// <summary>GAME SETTINGS: <paramref name="open"/> starts a fresh draft from the committed configuration (from the Host page); false keeps the draft (back from MATCH RULES).</summary>
    public void ShowGameSettings(bool open)
    {
        if (_gameSettingsPage is not { } page || _hostPanel is null) return;
        if (open) _hostPanel.Settings.Open();
        page.Refresh();
        ShowPage(page);
        if (open) page.FocusFirst(); else page.More.FocusLater();
    }

    /// <summary>MATCH RULES on the open draft.</summary>
    public void ShowMatchRules()
    {
        if (_matchRulesPage is not { } page) return;
        page.Refresh();
        ShowPage(page);
        page.FocusFirst();
    }

    /// <summary>Esc or B on the host screens: Cancel on GAME SETTINGS, back to GAME SETTINGS on MATCH RULES. False on any other page.</summary>
    bool HostSettingsBack()
    {
        if (_page is null) return false;
        if (_page == _matchRulesPage) { ShowGameSettings(open: false); return true; }
        if (_page == _gameSettingsPage) { _gameSettingsPage!.Cancel.EmitSignal(BaseButton.SignalName.Pressed); return true; }
        return false;
    }
}
