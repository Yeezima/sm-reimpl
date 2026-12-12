using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using SmClient.Customizer;
using SmClient.Customizer.Model;
using SmClient.Looks;

namespace SmClient.FrontEnd;

// classic-ui-m4: ONLINE MENU (board 01), the public lobby (board 02), CONNECTING (board 03, the front-end fixture; the live page is checked by a real join in the capture run), PRIVATE LOBBY (board 04, a fixture),
// DIRECT JOIN with the join choices, the Host page from ONLINE MENU, and Esc / B on each.
public sealed partial class UiSelfTest
{
    async Task OnlineMenuChecks(UiKit.MenuPage main, Func<JoinRequest?> joined, Action<JoinRequest?> setJoined)
    {
        await PressRow("CLASSIC PVP", main);
        var online = _front.OnlineMenu!;
        Check("online: CLASSIC PVP opens ONLINE MENU", online.Visible && _front.LobbyPage == online && !_front.ShowsMainMenu);
        Check("online: the title plate reads ONLINE MENU and the header CLASSIC PVP", online.FindChild("PanelTitle", true, false) is Label { Text: "ONLINE MENU" } && online.Heading == "CLASSIC PVP", online.Heading);
        Check("online: the rows in the board's order", online.AllRows.Select(r => r.LabelText).SequenceEqual(["Versus", "Versus Private", "Customizer", "Leaderboards", "Challenges", "Host Local", "Direct Join"]), string.Join(", ", online.AllRows.Select(r => r.LabelText)));
        Check("online: VERSUS PRIVATE says Planned, LEADERBOARDS and CHALLENGES Unavailable, and none of them can be pressed",
            online.VersusPrivate is { Disabled: true, StatusText: "Planned" } && online.Leaderboards is { Disabled: true, StatusText: "Unavailable" } && online.Challenges is { Disabled: true, StatusText: "Unavailable" });
        await Frames(3);
        Check("online: VERSUS has the focus and its description is shown", GetViewport().GuiGetFocusOwner() == online.Versus && online.DetailTitleText == "VERSUS" && online.DetailText.Contains("configured server", StringComparison.Ordinal), online.DetailText);
        online.Customizer.GrabFocus(); await Frames(2);
        Check("online: the description follows the focus", online.DetailTitleText == "CUSTOMIZER" && online.DetailText.Contains("Armoury", StringComparison.Ordinal), online.DetailTitleText);
        Check("online: the rows' text is in the row face at the row size, status words in the hint face", online.AllRows.All(r => r.GetNode<Label>("Label").GetThemeFontSize("font_size") == UiText.Px(UiText.Role.Row))
            && online.VersusPrivate.GetNode<Label>("Status").GetThemeFontSize("font_size") == UiText.Px(UiText.Role.Small));

        // VERSUS: the public lobby.
        online.Versus.EmitSignal(BaseButton.SignalName.Pressed); await Frames(4);
        var lobby = _front.PublicLobby!;
        Check("public lobby: VERSUS opens ONLINE LOBBY, VERSUS / PUBLIC SERVER", lobby.Visible && lobby.FindChild("PanelTitle", true, false) is Label { Text: "ONLINE LOBBY" } && lobby.Heading.Replace(" ", "") == "VERSUS/PUBLICSERVER", lobby.Heading);
        Check("public lobby: Seize Ground and Annihilation, then Capture the Flag and Capture and Control Unavailable", lobby.ModeRows.Select(r => r.LabelText).SequenceEqual(["Seize Ground", "Annihilation"])
            && lobby.CaptureTheFlag is { Disabled: true, StatusText: "Unavailable" } && lobby.CaptureAndControl is { Disabled: true, StatusText: "Unavailable" } && lobby.Challenges is { Disabled: true });
        Check("public lobby: the server note says the server sets the mode", lobby.ServerNoteText == PublicLobbyPage.ServerNote);
        Check("public lobby: PLAYERS shows the local player and the active loadout's class", lobby.Player.PlayerName.Length > 0 && lobby.Player.ClassText.Length > 0, $"{lobby.Player.PlayerName} / {lobby.Player.ClassText}");
        string before = PublicLobbyPage.Preferred;
        lobby.ModeRows[1].EmitSignal(BaseButton.SignalName.Pressed); await Frames(3);
        Check("public lobby: pressing Annihilation makes it the preference and moves the focus to JOIN SERVER", PublicLobbyPage.Preferred == "annihilation" && lobby.ModeRows[1].Selected && !lobby.ModeRows[0].Selected
            && lobby.ModeTitleText == "ANNIHILATION" && GetViewport().GuiGetFocusOwner() == lobby.JoinServer);
        _services.UpdateSettings(x => x with { Host = "10.0.0.9:27020" });
        setJoined(null);
        lobby.JoinServer.EmitSignal(BaseButton.SignalName.Pressed); await Frames(3);
        var j = joined();
        Check("public lobby: JOIN SERVER joins the fixed address as a public online join with the preference", j is { Host: JoinTargets.PublicServer, Online: { Origin: OnlineJoin.Public, Preferred: "annihilation" } } && JoinTargets.PublicServer == "64.177.51.188:27015", j?.Host ?? "null");
        Check("public lobby: JOIN SERVER leaves the remembered address", _services.Settings.Host == "10.0.0.9:27020");
        Check("menu: no field in the UI holds the public server's address", !AllEdits(_front).Any(e => e.Text.Contains(JoinTargets.PublicServer, StringComparison.Ordinal)));
        await SendKey(Key.Escape);
        Check("public lobby: Esc goes back to ONLINE MENU", online.Visible && !lobby.Visible);
        online.Versus.EmitSignal(BaseButton.SignalName.Pressed); await Frames(4);
        Check("public lobby: the preference survives Back", PublicLobbyPage.Preferred == "annihilation" && lobby.ModeRows[1].Selected && GetViewport().GuiGetFocusOwner() == lobby.ModeRows[1]);
        lobby.Choose(before);
        await SendPad(JoyButton.B);
        Check("public lobby: B goes back to ONLINE MENU", online.Visible);

        // DIRECT JOIN: the only place an address is typed, and the join choices.
        online.DirectJoin.EmitSignal(BaseButton.SignalName.Pressed); await Frames(4);
        var joinLocal = _front.DirectJoinPage!;
        var address = FindEdit(joinLocal);
        Check("direct join: DIRECT JOIN opens the address page with the remembered address", joinLocal.Visible && address?.Text == "10.0.0.9:27020", address?.Text ?? "null");
        Check("direct join: titled DIRECT JOIN from ONLINE MENU", joinLocal is ConceptPanelPage { PlateTitle: "DIRECT JOIN" } && joinLocal.Heading == "DIRECT JOIN", (joinLocal as ConceptPanelPage)?.PlateTitle ?? "");
        Check("direct join: the page holds SIDE, CONTENT and SPECTATE", new[] { "SIDE", "CONTENT", "SPECTATE" }.All(t => FindButton(joinLocal, b => b.Text.Equals(t, StringComparison.OrdinalIgnoreCase)) is UiKit.MenuChoice));
        if (address is not null) address.Text = "not valid";
        setJoined(null);
        await PressRow("CONNECT", joinLocal);
        Check("menu: a wrong address is refused", joined() is null);
        if (address is not null) address.Text = "192.168.1.20:27031";
        await PressRow("CONNECT", joinLocal);
        j = joined();
        Check("direct join: CONNECT joins the typed address as a direct online join and remembers it", j is { Host: "192.168.1.20:27031", Online.Origin: OnlineJoin.Direct, Online.Preferred: null } && FrontEndSettings.Load(_services.SettingsDirectory).Host == "192.168.1.20:27031", j?.Host ?? "null");
        _services.UpdateSettings(x => x with { Host = FrontEndSettings.DefaultHost });
        await SendKey(Key.Escape);
        Check("direct join: Esc steps back to ONLINE MENU", online.Visible);

        // HOST LOCAL: the Host page (unchanged), back to ONLINE MENU.
        if (!online.HostLocal.Disabled)
        {
            online.HostLocal.EmitSignal(BaseButton.SignalName.Pressed); await Frames(4);
            var host = _front.HostPage!;
            Check("menu: the host page opens", host.Visible);
            Check("menu: the host page has the mode and reach rows", FindButton(host, b => b.Text.Equals("GAME MODE", StringComparison.OrdinalIgnoreCase)) is UiKit.MenuChoice { Values.Count: 2 } && FindButton(host, b => b.Text.Equals("WHO CAN JOIN", StringComparison.OrdinalIgnoreCase)) is UiKit.MenuChoice { Value: "THIS PC ONLY" });
            Check("menu: ADD LOYALIST BOT and ADD CHAOS BOT, and one difficulty", FindButton(host, b => b.Text.Equals("ADD LOYALIST BOT", StringComparison.OrdinalIgnoreCase)) is not null && FindButton(host, b => b.Text.Equals("ADD CHAOS BOT", StringComparison.OrdinalIgnoreCase)) is not null
                  && FindButton(host, b => b.Text.Equals("BOT DIFFICULTY", StringComparison.OrdinalIgnoreCase)) is not null && FindButton(host, b => b.Text.Contains("ADD BOT", StringComparison.OrdinalIgnoreCase)) is null);
            await SendPad(JoyButton.B);
            Check("menu: B on the host page steps back to ONLINE MENU", online.Visible);
        }

        // CUSTOMIZER: the Armoury, whose BACK returns to the page that opened it.
        if (_services.Session is { Dirty: false } && _front.Creator is { } creator)
        {
            online.Versus.EmitSignal(BaseButton.SignalName.Pressed); await Frames(4);
            lobby.Customizer.EmitSignal(BaseButton.SignalName.Pressed); await Frames(4);
            Check("public lobby: CUSTOMIZER opens the Armoury", creator.Visible && !lobby.Visible);
            await SendKey(Key.Escape); await Frames(4);
            Check("public lobby: the Armoury's Back returns to the public lobby", lobby.Visible && !creator.Visible, $"lobby {lobby.Visible}, creator {creator.Visible}");
            _front.ShowMenuPage("online"); await Frames(3);
        }

        // CONNECTING (the front-end fixture of the page that stands over a real join).
        var connecting = _front.ShowConnectingDemo(failed: false); await Frames(4);
        Check("connecting: ONLINE LOBBY, the breadcrumb, CONNECTING, the check line and the preference", connecting.Visible && connecting.FindChild("PanelTitle", true, false) is Label { Text: "ONLINE LOBBY" }
            && connecting.PhaseText == "CONNECTING" && connecting.LineText.Contains("configured server", StringComparison.Ordinal) && connecting.PreferredText.EndsWith("PREFERRED", StringComparison.Ordinal), connecting.PreferredText);
        Check("connecting: CUSTOMIZER and CHALLENGES are unavailable during the attempt, with a word", connecting.Customizer.Disabled && connecting.Challenges.Disabled && connecting.FindChild("RailNote", true, false) is Label { Text.Length: > 0 });
        Check("connecting: CANCEL has the focus; RETRY and BACK are hidden", GetViewport().GuiGetFocusOwner() == connecting.Cancel && !connecting.Retry.Visible && !connecting.Back.Visible);
        var blocker = ConnectingPage.Blocker();   // re-review RR1: the black under the page over a real join (ModelViewer.ShowConnectingPage makes it with this factory)
        var passers = connecting.ScrollPassers();   // review finding 2: CANCEL, RETRY, BACK and the rail rows too
        Check("connecting: the blocker and every control on the page that stops the mouse (CANCEL, RETRY, BACK, the rail rows) pass no scroll event on to the match",
            blocker.MouseFilter == Control.MouseFilterEnum.Stop && !blocker.MouseForcePassScrollEvents && passers.Count == 0
            && new Control[] { connecting.Cancel, connecting.Retry, connecting.Back, connecting.Customizer, connecting.Challenges }.All(b => b.MouseFilter == Control.MouseFilterEnum.Stop && !b.MouseForcePassScrollEvents),
            $"blocker filter {blocker.MouseFilter}, force pass scroll {blocker.MouseForcePassScrollEvents}; still passing: {string.Join(", ", passers.Select(p => p.Name))}");
        blocker.Free();
        Check("connecting: the phase word is in the title face, the check line in the hint face", connecting.GetNode<Label>("Phase").GetThemeFontSize("font_size") == UiText.Px(UiText.Role.Title) && connecting.GetNode<Label>("Line").GetThemeFontSize("font_size") == UiText.Px(UiText.Role.Small));
        connecting.ShowFailed(OnlineRules.FailureTitle(SmNet.ClientStatus.Rejected, SmNet.RejectReason.ServerFull, false), SmNet.ConnectFailure.RejectText(SmNet.RejectReason.ServerFull, null)); await Frames(3);
        Check("connecting: a failed join says why, with RETRY focused and BACK", connecting.Phase == ConnectPhase.Failed && connecting.PhaseText == "SERVER FULL" && connecting.LineText == "The server is full." && connecting.Retry.Visible && connecting.Back.Visible && !connecting.Cancel.Visible
            && GetViewport().GuiGetFocusOwner() == connecting.Retry, connecting.LineText);
        connecting.Back.EmitSignal(BaseButton.SignalName.Pressed); await Frames(4);
        Check("connecting: BACK returns to the public lobby with JOIN SERVER focused", lobby.Visible && GetViewport().GuiGetFocusOwner() == lobby.JoinServer && (!IsInstanceValid(connecting) || connecting.IsQueuedForDeletion()));

        // PRIVATE LOBBY (a fixture: not reachable from ONLINE MENU).
        _front.ShowMenuPage("private"); await Frames(4);
        var priv = _front.PrivateLobby!;
        Check("private lobby: PRIVATE LOBBY, SEIZE GROUND, both rosters at 8 a side with the local player first and every other slot empty", priv.Visible && priv.FindChild("PanelTitle", true, false) is Label { Text: "PRIVATE LOBBY" }
            && priv.CountText(0) == "1 / 8" && priv.CountText(1) == "0 / 8" && priv.SlotText(0, 0).Length > 0 && priv.SlotText(0, 0) != "—"
            && Enumerable.Range(1, 7).All(i => priv.SlotText(0, i) == "—") && Enumerable.Range(0, 8).All(i => priv.SlotText(1, i) == "—"), $"{priv.CountText(0)} {priv.CountText(1)} {priv.SlotText(0, 0)}");
        Check("private lobby: DEPLOY, TEAM SELECT, CHAT, MUTE ALL and INVITE FRIENDS say Planned and cannot be pressed; CHALLENGES Unavailable",
            new[] { priv.Deploy, priv.TeamSelect, priv.Chat, priv.MuteAll, priv.InviteFriends }.All(r => r is { Disabled: true, StatusText: "Planned" }) && priv.Challenges is { Disabled: true, StatusText: "Unavailable" });
        Check("private lobby: GAME SETTINGS and CUSTOMIZER work", !priv.Customizer.Disabled && (priv.GameSettings.Disabled == (_front.HostPanelView is null)));
        Check("online: VERSUS PRIVATE does not open the private lobby fixture", online.VersusPrivate.Disabled);
        await SendKey(Key.Escape);
        Check("private lobby: Esc goes back to ONLINE MENU", online.Visible && !priv.Visible);

        await SendKey(Key.Escape);
        Check("menu: Esc on ONLINE MENU goes to the main menu", _front.ShowsMainMenu);
        await SendKey(Key.Escape);
        Check("menu: Esc stays on the main menu", _front.ShowsMainMenu);
    }
}
