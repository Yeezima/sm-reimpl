using System.Linq;
using System.Threading.Tasks;
using Godot;
using SmClient.Customizer;
using SmContent;
using SmSim;

namespace SmClient.FrontEnd;

// classic-ui-1210 M1: the owner-approved host screens (GAME SETTINGS, MATCH RULES) and the menu text ramp on them.
public sealed partial class UiSelfTest
{
    async Task HostSettingsChecks()
    {
        _front.ShowMenuPage("host");
        await Frames(4);
        var panel = _front.HostPanelView;
        if (panel is null || _front.GameSettingsPage is not { } gs || _front.MatchRulesPage is not { } mr) { GD.Print("SELFTEST SKIP host settings: no Host panel (pass --server-exe <SmServer>)"); return; }
        var settingsRow = FindButton(panel, b => b.Name == "GameSettings");
        Check("host settings: the Host page has a GAME SETTINGS row (Classic PvP)", settingsRow is { Visible: true });
        settingsRow!.EmitSignal(BaseButton.SignalName.Pressed);
        await Frames(4);
        Check("host settings: GAME SETTINGS opens over the Host page with its ten rows", gs.Visible && !_front.HostPage!.Visible && gs.Rows2.Count == 10, $"{gs.Visible} {gs.Rows2.Count}");
        Check("host settings: the labels are the board's, in Title Case, in the row face at the row level",
            gs.Rows2.Select(r => r.LabelText).SequenceEqual(HostSettingsRows.GameSettings.Select(d => d.Label)) && gs.Rows2.All(r => r.GetNode<Label>("Label").GetThemeFontSize("font_size") == UiText.Px(UiText.Role.Row)),
            string.Join(", ", gs.Rows2.Select(r => r.LabelText)));
        Check("host settings: the values read in the ramp's words", gs.Rows2.First(r => r.Key == "respawn").ValueText == "5 seconds" && gs.Rows2.First(r => r.Key == "time-limit").ValueText == "10 minutes"
            && gs.Rows2.First(r => r.Key == "armour-max").ValueText == "Normal", string.Join(", ", gs.Rows2.Select(r => r.ValueText)));
        // Cancel discards the draft.
        gs.Rows2.First(r => r.Key == "respawn").Step(1);
        await Frames(2);
        Check("host settings: a step changes the draft only", panel.Settings.DraftRules[RuleId.RespawnTime] != RuleCatalog.Of(RuleId.RespawnTime).Default && panel.HostRules.IsDefault);
        await SendKey(Key.Escape);
        await Frames(3);
        Check("host settings: Esc on GAME SETTINGS is Cancel: back on the Host page, nothing committed", _front.HostPage!.Visible && !gs.Visible && panel.HostRules.IsDefault && panel.Settings.DraftRules.IsDefault);
        // A draft through MATCH RULES and back, then Accept.
        settingsRow.EmitSignal(BaseButton.SignalName.Pressed);
        await Frames(3);
        gs.Rows2.First(r => r.Key == HostSettingsRows.GameTypeKey).Step(1);   // Seize Ground
        await Frames(2);
        Check("host settings: the score limit row follows the mode (Seize Ground's own value)", gs.Rows2.First(r => r.Key == "score-limit").ValueText == "1,000 pts", gs.Rows2.First(r => r.Key == "score-limit").ValueText);
        gs.More.EmitSignal(BaseButton.SignalName.Pressed);
        await Frames(4);
        Check("host settings: MORE MATCH RULES opens MATCH RULES on the same draft", mr.Visible && !gs.Visible && mr.Heading.Contains("SEIZE GROUND"), mr.Heading);
        var respawn = mr.RuleRows.First(r => r.Key == "respawn");
        respawn.Step(1);
        await Frames(2);
        Check("host settings: a changed rule shows its gold bar and Reset, the count says so", respawn.Changed && respawn.Reset is { Visible: true } && mr.ChangedText == "1 rule changed", mr.ChangedText);
        Check("host settings: Original is built in and cannot be deleted", mr.Delete.Disabled);
        await SendKey(Key.Escape);
        await Frames(3);
        Check("host settings: Esc on MATCH RULES goes back to GAME SETTINGS with the draft intact", gs.Visible && !mr.Visible && gs.Rows2.First(r => r.Key == "respawn").LabelText.EndsWith(" *") && panel.Settings.DraftMode == ServerLaunch.ModeSeize);
        gs.Accept.EmitSignal(BaseButton.SignalName.Pressed);
        await Frames(3);
        Check("host settings: Accept commits the draft once (mode and rule) and returns to the Host page", _front.HostPage!.Visible && panel.Settings.Mode == ServerLaunch.ModeSeize && !panel.HostRules.IsDefault && panel.HostRules[RuleId.RespawnTime] == panel.Settings.DraftRules[RuleId.RespawnTime]);
        Check("host settings: the title plates are Oswald capitals, the rows DejaVu", UiText.Old || (gs.GetNode<Label>("PanelTitle").Text == "GAME SETTINGS" && gs.Rows2[0].GetNode<Label>("Label").GetThemeFont("font") == UiText.RowFont));
        // Put the host back as it was for the checks after this one.
        panel.Settings.SetCommitted(ServerLaunch.ModeAnnihilation, rules: RuleSet.Default);
        panel.ApplySettings();
        _front.ShowMainMenu();
        await Frames(2);
    }
}
