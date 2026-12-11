using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmClient.Customizer;
using SmClient.Customizer.Model;
using SmClient.Looks;
using SmSim;

namespace SmClient.FrontEnd;

/// <summary>
/// classic-ui-m4: the Classic PvP door's pages (approved boards 01 to 04). CLASSIC PVP on the main menu opens ONLINE MENU; VERSUS opens the public lobby, whose JOIN SERVER joins the configured server
/// with the CONNECTING page over the attempt (ModelViewer.Connecting.cs); HOST LOCAL and DIRECT JOIN keep their pages (DIRECT JOIN's page now also holds SIDE, CONTENT and SPECTATE, which the
/// public join uses too); CUSTOMIZER opens the Armoury and its BACK returns to the page it came from. PRIVATE LOBBY is a fixture (<c>--menu-screen private</c>), not reachable from the menu.
/// <c>--old-online-menu</c> restores the lobby page of before (one page with every row, no CONNECTING page).
/// </summary>
public sealed partial class FrontEndView
{
    /// <summary>The restore switch's name.</summary>
    public const string OldOnlineSwitch = "old-online-menu";

    /// <summary>The lobby page of before M4 (<c>--old-online-menu</c>).</summary>
    public static bool OldOnlineMenu => OS.GetCmdlineUserArgs().Contains("--" + OldOnlineSwitch);

    /// <summary>The page a cancelled or failed join returns to (<see cref="OnlineJoin.Origin"/>), set by the launcher before it makes the front end again; taken once.</summary>
    public static string? ReturnTo { get; set; }

    /// <summary>Review C7: the cancelled or failed join was a spectator's (the SPECTATE row is not saved; it is seeded again on the return page); taken with <see cref="ReturnTo"/>.</summary>
    public static bool ReturnSpectate { get; set; }

    /// <summary>
    /// Classic's DIRECT JOIN (classic-ui-m4): the address, the join choices (SIDE, CONTENT, SPECTATE, the active loadout: boards 01 and 02 have no place for them; owner card 2026-12-11), CONNECT and
    /// BACK. Its own page since the review (B2): WARFRONT's JOIN A FRIEND keeps the plain address page of before M4 (<see cref="JoinLocalPage"/>), with no CONNECTING page and its profile.
    /// </summary>
    void BuildDirectJoinPage(System.Collections.Generic.List<Control> choices)
    {
        var page = new ConceptPanelPage("DirectJoinMenu", "Direct join", "Direct join") { PrimaryTexts = ["CONNECT"] };
        _directAddress = new LineEdit { Text = _args.GetValueOrDefault("host") ?? _services.Settings.Host, PlaceholderText = "host:port", MaxLength = 253, FocusMode = FocusModeEnum.All, SelectAllOnFocus = true, Name = "DirectAddress" };
        _directAddress.TextSubmitted += _ => JoinDirect();
        _directAddress.TextChanged += _ => Say("");
        page.Rows.AddChild(UiKit.MenuField("Address", _directAddress));
        page.Rows.AddChild(UiKit.MenuText("HOST OR HOST:PORT (DEFAULT PORT 27015)", UiKit.Grey));
        foreach (var c in choices) page.Rows.AddChild(c);
        page.Rows.AddChild(UiKit.MenuGap(0.5f));
        page.Rows.AddChild(_connectButton = UiKit.MenuButton("Connect", JoinDirect));
        page.Rows.AddChild(UiKit.MenuButton("Back", () => ShowPage(_lobby!)));
        _directJoinPage = page;
    }

    UiKit.MenuPage? _directJoinPage;
    LineEdit? _directAddress;

    /// <summary>Classic's DIRECT JOIN page (null under <c>--old-online-menu</c>).</summary>
    public UiKit.MenuPage? DirectJoinPage => _directJoinPage;

    /// <summary>CONNECT on DIRECT JOIN: the typed address (remembered, as the address page does), with the CONNECTING page.</summary>
    void JoinDirect()
    {
        string host = _directAddress!.Text.Trim();
        if (FrontEndSettings.ValidateHost(host) is { } problem) { Say(problem, true); _directAddress.GrabFocus(); return; }
        TryJoin(host, remember: true, new OnlineJoin(OnlineJoin.Direct, "Direct join", null, "Checking the address you entered…", Identity()));
    }

    OnlineMenuPage? _onlineMenu;
    PublicLobbyPage? _publicLobby;
    PrivateLobbyPage? _privateLobby;
    ConnectingPage? _connectDemo;
    UiKit.MenuPage? _creatorReturn;
    Button? _connectButton;

    public OnlineMenuPage? OnlineMenu => _onlineMenu;
    public PublicLobbyPage? PublicLobby => _publicLobby;
    public PrivateLobbyPage? PrivateLobby => _privateLobby;
    public ConnectingPage? ConnectDemo => _connectDemo;

    /// <summary>The page with the join choices (SIDE, CONTENT, SPECTATE): DIRECT JOIN's, or the lobby page under <c>--old-online-menu</c>.</summary>
    public UiKit.MenuPage? ChoicesPage => OldOnlineMenu ? _lobby : _directJoinPage;

    Control?[] OnlinePages => [_publicLobby, _privateLobby];

    /// <summary>Builds ONLINE MENU, the public lobby and the private lobby fixture; ONLINE MENU becomes the lobby page (the Host and Direct Join pages' page above).</summary>
    void BuildOnlinePages(string? hostDisabledReason)
    {
        _onlineMenu = new OnlineMenuPage(
            versus: () => ShowPage(_publicLobby!),
            customizer: () => ShowCreatorFrom(_onlineMenu!),
            hostLocal: () => ShowPage(_hostPage!),
            directJoin: () => ShowPage(_directJoinPage!),
            back: () => ShowMainMenu(),
            hostDisabledReason);
        _publicLobby = new PublicLobbyPage(JoinPublicFromLobby, () => ShowCreatorFrom(_publicLobby!), () => ShowPage(_onlineMenu), Identity, ChoicesLine);
        _privateLobby = new PrivateLobbyPage(_hostPanel is null ? null : () => ShowGameSettings(open: true), () => ShowCreatorFrom(_privateLobby!), () => ShowPage(_onlineMenu), Identity);
        _first[_onlineMenu] = _onlineMenu.Versus;
        _lobby = _onlineMenu;
    }

    /// <summary>Who joins: the name from OPTIONS, INTERFACE ("Local player" without one) and the active loadout's class.</summary>
    OnlineIdentity Identity()
    {
        string name = _services.Settings.Options.Nickname is { Length: > 0 } n ? n : "Local player";
        if (_creator is not { } creator) return new OnlineIdentity(name, "", null);
        var preview = creator.PreviewOf(creator.ActiveSelection);
        return new OnlineIdentity(name, preview.ClassName, preview.Emblem);
    }

    string ChoicesLine() => OnlineRules.ChoicesLine((int)_services.Settings.Side, _spectate?.Index == 1);

    /// <summary>The page's own focus when it opens (true for the online pages).</summary>
    bool FocusOnline(UiKit.MenuPage page)
    {
        if (page == _publicLobby) { _publicLobby.Refresh(); _publicLobby.FocusFirst(); return true; }
        if (page == _privateLobby) { _privateLobby.Refresh(); _privateLobby.FocusFirst(); return true; }
        return false;
    }

    /// <summary>Esc or B on the online pages: the public and private lobbies go back to ONLINE MENU. False on any other page.</summary>
    bool OnlineBack()
    {
        if (_onlineMenu is null || (_page != _publicLobby && _page != _privateLobby && _page != _directJoinPage)) return false;
        ShowPage(_onlineMenu);
        return true;
    }

    /// <summary>The Armoury from an online page; its BACK returns there.</summary>
    void ShowCreatorFrom(UiKit.MenuPage page) { _creatorReturn = page; ShowCreator(); }

    /// <summary>The creator's BACK to the online page that opened it (true), or not (false).</summary>
    bool CreatorBackOnline()
    {
        if (_creatorReturn is not { } page) return false;
        _creatorReturn = null;
        ShowPage(page);
        return true;
    }

    /// <summary>JOIN SERVER on the public lobby: the configured server (<c>--auto-join public --host h</c>, a test aid, aims the same path at <c>h</c>).</summary>
    void JoinPublicFromLobby(string preferred) => JoinPublic(preferred, JoinTargets.PublicServer);

    void JoinPublic(string preferred, string host) =>
        TryJoin(host, remember: false, new OnlineJoin(OnlineJoin.Public, "Versus  /  Public server", preferred, "Checking the configured server…", Identity()));


    /// <summary>After a cancelled or failed join: the page it started from, its join control focused, and the reason (if any) on it.</summary>
    void ReturnToOrigin(string origin)
    {
        if (origin == OnlineJoin.Public && _publicLobby is not null) { ShowPage(_publicLobby); _publicLobby.JoinServer.FocusLater(); }
        else if (origin == OnlineJoin.Direct && _directJoinPage is not null) { ShowPage(_directJoinPage); _connectButton?.FocusLater(); }
        else return;
        if (ReturnSpectate) { ReturnSpectate = false; _spectate?.SetIndex(1); _publicLobby?.Refresh(); }   // review C7
        if (_startMessage is { Length: > 0 }) Say(_startMessage, true);
    }

    /// <summary>Screenshot aids and self-test routes: online, public, private, connecting, connecting-failed.</summary>
    bool ShowOnlineScreen(string name)
    {
        switch (name)
        {
            case "online": if (_onlineMenu is null) return false; ShowPage(_onlineMenu); return true;
            case "public": if (_publicLobby is null) return false; ShowPage(_publicLobby); return true;
            case "directjoin": if (_directJoinPage is null) return false; ShowPage(_directJoinPage); return true;
            case "private": if (_privateLobby is null) return false; ShowPage(_privateLobby); return true;
            case "warfrontjoin": if (!ContentExtras.Compiled) return false; ExtrasShowEntry(); if (_joinLocalPage is not null) ShowPage(_joinLocalPage); return true;   // review B2 capture aid: WARFRONT's JOIN A FRIEND page   // EXTRAS-HOOK
            case "connecting": case "connecting-failed": ShowConnectingDemo(name.EndsWith("failed", StringComparison.Ordinal)); return true;
            default: return false;
        }
    }

    /// <summary>
    /// The CONNECTING page over the menu with the public join's words and nothing joined (screenshot aid and self-test route; the real page stands over a real join, ModelViewer.Connecting.cs).
    /// CANCEL, RETRY and BACK return to the public lobby.
    /// </summary>
    public ConnectingPage ShowConnectingDemo(bool failed)
    {
        HideAll();
        void Back() { HideConnectDemo(); if (_publicLobby is not null) { ShowPage(_publicLobby); _publicLobby.JoinServer.FocusLater(); } else ShowMainMenu(); }   // review N6: no public lobby under --old-online-menu
        var page = new ConnectingPage(new OnlineJoin(OnlineJoin.Public, "Versus  /  Public server", PublicLobbyPage.Preferred, "Checking the configured server…", Identity()), Back, Back, Back) { Name = "ConnectingDemo" };
        AddChild(page);
        _connectDemo = page;
        if (failed) page.ShowFailed(OnlineRules.FailureTitle(SmNet.ClientStatus.NoAnswer, null, false), SmNet.ConnectFailure.NoAnswerText("the server"));
        return page;
    }

    void HideConnectDemo()
    {
        if (_connectDemo is { } d && IsInstanceValid(d)) d.QueueFree();
        _connectDemo = null;
    }
}
