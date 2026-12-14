using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmClient.Customizer;
using SmClient.Customizer.Model;
using SmContent;
using SmContent.Customization;
using SmSim;

namespace SmClient.FrontEnd;

/// <summary>Which screen the front end opens on (<c>--menu</c>, <c>--customizer</c>, <c>--appearance</c>).</summary>
public enum StartScreen { Join, Creator, Appearance }

/// <summary>What a join hands over: the server, the plan for the active loadout (class, item indices, perks, looks) and the shared services.</summary>
/// <param name="Content">The content profile the match is joined with (added content E2: the lobby's choice, or <c>--content</c>); null: <c>--content</c> / the default.</param>
/// <param name="Online">classic-ui-m4: a join from the online pages (the CONNECTING page stands over it, and a cancel or failure returns to its page); null: any other join.</param>
public sealed record JoinRequest(string Host, JoinPlan Plan, CustomizerServices Services, SmSim.ContentExtras? Content = null, bool Spectate = false, OnlineJoin? Online = null);

/// <summary>
/// The front end (ui/menu-rebuild, the owner's Half-Life 2 style menu): a shell that waits for the install to be read, then shows the main menu (PLAYER VERSUS PLAYER, WARFRONT, OPTIONS,
/// CUSTOMIZER, QUIT) over the shared background image and its pages in turn; the customizer keeps its own dark background. It owns the 1920 x 1080 UI space of the window while it is shown
/// and gives it back when a match starts. A join goes through <see cref="JoinRequest"/>; <c>ModelViewer</c> turns it into the existing connect path.
/// </summary>
public sealed partial class FrontEndView : Control
{
    readonly Func<CustomizerServices> _makeServices;
    readonly Action<JoinRequest> _join;
    readonly StartScreen _start;
    readonly Dictionary<string, string?> _args;
    CustomizerServices _services;

    Control? _loading;
    Label? _loadingText;
    CreatorView? _creator;
    AppearanceView? _appearance;
    ControlsView? _controls;
    UiKit.MenuPage? _main, _lobby, _hostPage, _joinLocalPage, _extrasPage, _page;
    OptionsView? _options;
    readonly Dictionary<UiKit.MenuPage, Control> _first = new();
    LineEdit? _address;
    Label? _activeLabel, _summary, _message, _contentNote;
    UiKit.MenuChoice? _sideRow, _contentRow, _spectate;
    HostPanel? _hostPanel;

    /// <summary>The menu pages (the self-test's tree and fit checks read them).</summary>
    public UiKit.MenuPage? MainPage => _main;
    public UiKit.MenuPage? LobbyPage => _lobby;
    public UiKit.MenuPage? HostPage => _hostPage;
    public UiKit.MenuPage? JoinLocalPage => _joinLocalPage;
    /// <summary>The added mode's page (WARFRONT, since 2026-11-19; Musou Mode's before it): campaign, host for friends, join; null before its row was pressed.</summary>
    public UiKit.MenuPage? ExtrasPage => _extrasPage;
    public OptionsView? Options => _options;
    /// <summary>The Host panel, or null when no server executable was found.</summary>
    public HostPanel? JoinHostPanel => _hostPanel;

    bool _built;
    int _frames;
    double _builtAt;
    bool _scripted, _warmed;
    static bool _autoJoined;   // --auto-join (test aid) joins once per run: a join that fails returns to this screen and must not retry
    int _scriptFrame;

    /// <summary>The menus are built (the install has been read) or the read failed and says so: what the blink back to the menu waits for (ui/loading-blink).</summary>
    public bool Built => _built || (_services.Failed && _frames > 2);

    /// <summary>A screenshot may be taken: the install is read, the screen is built and its preview (if any) has drawn.</summary>
    public bool ReadyForScreenshot => _services.Failed ? _frames > 30 : _built && _scripted && _frames > _scriptFrame + 25 && (CurrentPreview is not { } preview || !preview.Visible || preview.Loaded)
        && (!_args.ContainsKey("preview-switch-to") || _switchChecked) && !ScreenshotHeld();   // EXTRAS-HOOK: a scripted weapon cycle (Musou arsenal) holds the shot until it ends
    /// <summary>Hook for added content (client/Extras/Musou/Customizer/FrontEndView.WeaponCycle.cs): a scripted preview run is under way, so the screenshot waits. False without one.</summary>
    bool ScreenshotHeld() { bool hold = false; ExtrasScreenshotHold(ref hold); return hold; }   // EXTRAS-HOOK
    partial void ExtrasScreenshotHold(ref bool hold);

    /// <summary>Hook for added content: one frame of its scripted preview run (test aid <c>--preview-weapon-cycle</c>); nothing without it.</summary>
    partial void ExtrasPreviewScript();

    /// <summary>Hook for added content (client/Extras/Musou/Tfw/FrontEndView.TfwScreens.cs): screenshot aids for its menu-type pages (<c>--menu-screen tfw-...</c>); nothing without it.</summary>
    partial void ExtrasMenuScreen(string name, ref bool handled);   // EXTRAS-HOOK
    /// <summary>Hook for added content: the added mode's rows on the main menu (WARFRONT first, then its STOP SERVER row; client/Extras/FrontEndView.Extras.cs); nothing without it.</summary>
    partial void ExtrasMenuRows(UiKit.MenuPage main);
    /// <summary>Hook for added content: opens the added mode's page (the WARFRONT row's press, <c>--menu-screen warfront</c>); nothing without it.</summary>
    partial void ExtrasShowEntry();   // EXTRAS-HOOK

    /// <summary>Self-test: the services have a configuration for the content profile in effect (it is read again after a change of profile).</summary>
    internal bool ServicesReadyForTest => _services.Ready;

    int _switchedAt, _switchPhase;
    bool _switchChecked;
    PreviewStage? CurrentPreview => _creator?.Visible == true ? _creator.Preview : _appearance?.Visible == true ? _appearance.Preview : null;

    /// <summary>The player launched with <c>--content musou</c> (a test aid that keeps working and never overwrites the remembered profile).</summary>
    bool CommandLineMusou => ContentProfiles.IsMusouFamily(_args.GetValueOrDefault("content"));

    public CustomizerServices Services => _services;
    public CreatorView? Creator => _creator;
    public AppearanceView? Appearance => _appearance;
    public bool ShowsMainMenu => _main?.Visible == true;

    string? _startMessage;

    /// <param name="startMessage">Shown on the main menu when it opens (why the last join failed).</param>
    public FrontEndView(Func<CustomizerServices> makeServices, Action<JoinRequest> join, StartScreen start, Dictionary<string, string?> args, string? startMessage = null)
    {
        _makeServices = makeServices; _join = join; _start = start; _args = args; _startMessage = startMessage; _services = makeServices();
        Name = "FrontEnd";
        SetAnchorsPreset(LayoutPreset.FullRect);
        Theme = UiKit.Theme;
        TextureFilter = TextureFilterEnum.LinearWithMipmaps;   // ui/text-scale: every painted piece of the menus is shrunk once with its mipmaps (the art is 4x)
    }

    /// <summary>The screen's background: the looping video (2026-11-10) or, with <c>--menu-still</c>, the still picture.</summary>
    public Control? MenuBackground => _background;
    Control? _background;
    PerfProbe? _perfProbe;

    public override void _Ready()
    {
        UiKit.EnterVirtualSpace(GetWindow());
        _background = UiKit.MenuBackground().With(n => n.SetAnchorsPreset(LayoutPreset.FullRect));
        AddChild(_background);
        ShowLoading("Reading your Space Marine install...");
        if (PerfProbe.On) TreeExiting += () => _perfProbe?.PrintSummary();
    }

    /// <summary>Gives the window back to the game (the match draws in real pixels).</summary>
    public void Release() => UiKit.LeaveVirtualSpace(GetWindow());

    // ---- loading ----

    void ShowLoading(string text)
    {
        _loading?.QueueFree();
        var box = UiKit.VBox(12);
        _loadingText = UiKit.Text(text, UiKit.HeaderSize, UiKit.White, HorizontalAlignment.Center);
        box.AddChild(_loadingText);
        _loading = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        _loading.SetAnchorsPreset(LayoutPreset.FullRect);
        _loading.AddChild(box);
        AddChild(_loading);
    }

    void ShowFailure(string error)
    {
        _loading?.QueueFree();
        var box = UiKit.VBox(16);
        box.CustomMinimumSize = new Vector2(900, 0);
        box.AddChild(UiKit.PlateTitle("Error", new Color(1f, 0.55f, 0.48f)).With(t => t.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin));
        box.AddChild(UiKit.Text(UiText.AsWritten("The game install could not be read:"), UiKit.BodySize, UiKit.White));
        box.AddChild(UiKit.Text(UiText.AsWritten(error), UiKit.BodySize, UiKit.LightRed, HorizontalAlignment.Left, true).With(l => l.CustomMinimumSize = new Vector2(860, 0)));
        box.AddChild(UiKit.Text(UiText.AsWritten("Check that Warhammer 40,000: Space Marine is installed (or pass --game-dir), then try again."), UiKit.CaptionSize, UiKit.Grey, HorizontalAlignment.Left, true).With(l => l.CustomMinimumSize = new Vector2(860, 0)));
        var buttons = UiKit.HBox(12);
        var retry = UiKit.Button("RETRY", () => { _services = _makeServices(); _loading?.QueueFree(); ShowLoading("Reading your Space Marine install..."); }, 200);
        buttons.AddChild(retry);
        buttons.AddChild(UiKit.Button("QUIT", () => CustomizerServices.Quit(GetTree()), 200));
        box.AddChild(buttons);
        var panel = UiKit.Panel(box, 28);
        _loading = new CenterContainer();
        _loading.SetAnchorsPreset(LayoutPreset.FullRect);
        _loading.AddChild(panel);
        AddChild(_loading);
        retry.FocusLater();
    }

    public override void _Process(double delta)
    {
        _frames++;
        if (PerfProbe.On) (_perfProbe ??= new PerfProbe(GetViewport())).Frame(delta, GetTree().Root);   // perf/pass-1 test aid (--perf-probe), the menu's frames too (menu video, 2026-11-10)
        // The video pauses under the customizer, whose own dark background covers it.
        if (_background is MenuVideoBackground video) { video.Covered = (_creator?.Visible == true || _appearance?.Visible == true) && ConceptArt.Get("overlay-armoury") is null; video.MainMenuFraming = ShowsMainMenu && ConceptArt.Get("overlay-main") is not null; }
        if (!_built)
        {
            if (_services.Failed && _loading is not null && _loadingText is not null) { ShowFailure(_services.Error ?? "unknown error"); _loadingText = null; }
            else if (_services.Ready) Build();
            return;
        }
        SyncContentLock();
        SyncMusouRow();
        if (!_warmed) _warmed = _services.Previews.WarmStep();   // the default look is built while the menu is up
        if (!_scripted && _frames > 3) { _scripted = true; _scriptFrame = _frames; RunScript(); }
        else if (_scripted && !_autoJoined && _args.ContainsKey("auto-join") && _frames > _scriptFrame + 10) { _autoJoined = true; AutoJoin(); }
        if (_scripted && _args.GetValueOrDefault("preview-switch-to") is { } to) SwitchCheck(to);
        ExtrasPreviewScript();   // EXTRAS-HOOK: the scripted weapon cycle of the added arsenal (test aid)
    }

    /// <summary>
    /// <c>--preview-switch-to chaos|marines</c> (test aid; started from the other side, e.g. <c>--preview-side chaos --preview-switch-to marines</c>): once the preview has drawn,
    /// (1) switches to the named side and back two frames later (the same character stays on stage) and, 40 frames after, reports the glow quads: a Chaos preview's eye glow
    /// must restart (more than 0); (2) switches to the named side and, 40 frames after, reports the quads still on the stage (0 for Space Marines). The screenshot waits.
    /// </summary>
    void SwitchCheck(string to)
    {
        var preview = CurrentPreview;
        if (preview is null || _creator is null || _switchChecked) return;
        bool toChaos = to.StartsWith("c", StringComparison.OrdinalIgnoreCase);
        string there = toChaos ? CustomizationCatalog.Chaos : CustomizationCatalog.SpaceMarine, home = toChaos ? CustomizationCatalog.SpaceMarine : CustomizationCatalog.Chaos;
        switch (_switchPhase)
        {
            case 0:
                if (!preview.Loaded || _frames <= _scriptFrame + 25) return;
                GD.Print($"preview eye glow before the switch: {preview.EyeGlowQuads} quads ({preview.EyeGlowState})");
                _creator.SetPreviewRace(there); _switchedAt = _frames; _switchPhase = 1;
                break;
            case 1:
                if (_frames < _switchedAt + 2) return;
                _creator.SetPreviewRace(home); _switchedAt = _frames; _switchPhase = 2;
                break;
            case 2:
                if (_frames <= _switchedAt + 40 || !preview.Loaded) return;
                GD.Print($"preview eye glow after the quick switch to {to} and back: {preview.EyeGlowQuads} quads ({preview.EyeGlowState}); {(toChaos || preview.EyeGlowQuads > 0 ? "OK" : "FAIL: the glow did not restart")}");
                _creator.SetPreviewRace(there); _switchedAt = _frames; _switchPhase = 3;
                break;
            default:
                if (_frames <= _switchedAt + 40 || !preview.Loaded) return;
                _switchChecked = true;
                GD.Print($"preview eye glow after the switch to {to}: {preview.EyeGlowQuads} quads ({preview.EyeGlowState}); {(toChaos || preview.EyeGlowQuads == 0 ? "OK" : "FAIL: glow quads left on the stage")}");
                break;
        }
    }

    // ---- building ----

    void Build()
    {
        _built = true;
        _loading?.QueueFree();
        _loading = null;
        BuildPages();
        _creator = new CreatorView(_services, CreatorBack, ShowAppearance) { Visible = false };
        _appearance = new AppearanceView(_services, ShowCreatorAgain) { Visible = false };
        AddChild(_creator);
        AddChild(_appearance);
        _controls = new ControlsView(() => ShowOptions(OptionsView.Controls));   // ui/keybinds (ours)
        AddChild(_controls);
        _message = UiKit.TextKind(UiKit.MenuText("", null, clip: false), "progress");   // errors and refusals of the page
        _message.Name = "MenuMessage";
        _message.ClipText = false;
        _message.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _message.VerticalAlignment = VerticalAlignment.Bottom;
        _message.Visible = false;
        _message.SetAnchorsPreset(LayoutPreset.BottomLeft);
        _message.GrowVertical = GrowDirection.Begin;
        _message.OffsetLeft = ConceptMainPage.PillarWidth + 24f; _message.OffsetRight = ConceptMainPage.PillarWidth + 24f + 1100f; _message.OffsetBottom = -24f; _message.OffsetTop = -24f - 90f;
        AddChild(_message);
        if (_args.ContainsKey("ui-selftest")) AddChild(new UiSelfTest(this, _services));
        // The profile's own notices (a repaired, corrupt or read-only file) show once.
        var notices = _services.Session!.Notices();
        if (notices.Count > 0) Say(string.Join(" ", notices), true);
        if (_startMessage is { Length: > 0 }) Say(_startMessage, true);
        switch (_start)
        {
            case StartScreen.Creator: ShowCreator(); break;
            case StartScreen.Appearance: ShowAppearance(); break;
            default: ShowMainMenu(); break;
        }
        if (ReturnTo is { } origin) { ReturnTo = null; ReturnToOrigin(origin); }   // classic-ui-m4: a cancelled or failed online join returns to its page
        // batch 11 (plate 3): the first-start NICKNAME prompt over the main menu, before anything else; asked once, never in a test, bot, connect or scripted run (NicknamePromptRule).
        if (_start == StartScreen.Join && NicknamePromptRule.ShouldAsk(_services.Settings.Options.NicknameAsked, DisplayServer.GetName() == SmNet.LeanBot.HeadlessDisplayServer, _args.Keys))
            ShowNicknamePrompt();
    }

    NicknamePromptView? _nicknamePrompt;

    /// <summary>The open first-start NICKNAME prompt, or null (the self-test reads it).</summary>
    public NicknamePromptView? NicknamePrompt => _nicknamePrompt is { } p && IsInstanceValid(p) && !p.IsQueuedForDeletion() ? p : null;

    /// <summary>
    /// Opens the first-start NICKNAME prompt over the main menu (batch 11; the launch rule decides in <see cref="Build"/>; the self-test and <c>--nickname-prompt</c> open it directly). The asked flag is
    /// saved at once: the prompt is asked once, whatever happens next. The main menu keeps no focus while it is open.
    /// </summary>
    public void ShowNicknamePrompt()
    {
        if (!_built || NicknamePrompt is not null) return;
        _services.UpdateSettings(x => x with { Options = x.Options with { NicknameAsked = true } });
        _services.SaveNow();
        GD.Print("nickname prompt: shown (asked once)");
        if (_main is not null) _main.FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;
        _nicknamePrompt = new NicknamePromptView(_services, () =>
        {
            _nicknamePrompt = null;
            if (_main is null || !IsInstanceValid(_main)) return;
            _main.FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Inherited;
            if (_main.Visible) _first.GetValueOrDefault(_main)?.FocusLater();
        });
        AddChild(_nicknamePrompt);
    }

    /// <summary>The tree of pages (the owner's menu, 2026-11-01): main, PLAYER VERSUS PLAYER, HOST LOCAL LOBBY, JOIN LOCAL LOBBY and OPTIONS; the customizer and the keybinds are their own screens.</summary>
    void BuildPages()
    {
        // The remembered Musou of an earlier build is not a lobby profile any more: WARFRONT is the way in (a --content musou or warfront launch keeps it).
        if (_services.Settings.ContentExtras.HasFlag(ContentExtras.Musou) && !CommandLineMusou) _services.SetContent(ContentExtras.All);

        // The main menu (ui/concept-redesign, panel 01): the concept's order and words. CLASSIC PVP (the lobby: join or host Annihilation / Seize Ground), WARFRONT first and the default focus where added content is built (added content), ARMOURY (the
        // customizer), OPTIONS, EXIT; STOP WARFRONT SERVER still appears under WARFRONT while its server runs. The node names are the old rows' (the tests and test aids know them).
        var main = new ConceptMainPage();
        var joinRow = UiKit.SteelButton("Classic PvP", () => ShowPage(_lobby!), "Annihilation and Seize Ground: join a server, host one, or join a lobby", "MenuPlayerversusPlayer");
        // The concept's order again (owner, 2026-11-18: "match the menu 1:1"): WARFRONT (Musou Mode's place, 2026-11-19) first where added content is built, and the default focus; a faithful build starts with CLASSIC PVP.
        _first[main] = joinRow;
        if (ContentExtras.Compiled)   // added content: never in a faithful build
        {
            ExtrasMenuRows(main);   // EXTRAS-HOOK: Warfront's row first and the default focus, then its STOP SERVER row (client/Extras/FrontEndView.Extras.cs)
        }
        main.Rows.AddChild(joinRow);
        main.Rows.AddChild(UiKit.SteelButton("Armoury", ShowCreator, "Edit your loadouts and your armour", "MenuCustomizer"));
        main.Rows.AddChild(UiKit.SteelButton("Options", () => ShowOptions(), null, "MenuOptions"));
        main.Rows.AddChild(UiKit.SteelButton("Exit", () => CustomizerServices.Quit(GetTree()), null, "MenuQuit"));
        _main = main;

        var lobby = new ConceptPanelPage("LobbyMenu", "Join or host lobby", "Classic PvP") { PrimaryTexts = ["JOIN SERVER"] };
        // The dedicated server is bundled next to the client (beside it, in server\ below it, or in ..\server: the tester zip's game\ and server\). The UI self-test always builds the
        // panel (it never presses HOST A MATCH), with or without a server next to the client.
        string? serverExe = ServerLaunch.FindExecutable(OS.GetExecutablePath().GetBaseDir(), _args.GetValueOrDefault("server-exe"))
            ?? (_args.ContainsKey("ui-selftest") ? "SmServer (UI self-test: not started)" : null);
        var hostRow = UiKit.MenuButton("Host local lobby", () => ShowPage(_hostPage!));
        if (serverExe is null) { hostRow.Disabled = true; hostRow.TooltipText = "No server was found next to the game."; }
        if (OldOnlineMenu) _first[lobby] = hostRow;
        lobby.Rows.AddChild(hostRow);
        lobby.Rows.AddChild(UiKit.MenuButton("Join server", JoinPublicServer, "Connects to the project's server, " + JoinTargets.PublicServer));
        lobby.Rows.AddChild(UiKit.MenuButton("Join local lobby", () => ShowPage(_joinLocalPage!), "A lobby hosted on another PC: type its address"));
        // The join choices (SIDE, CONTENT, SPECTATE, the active loadout): on this page under --old-online-menu, on DIRECT JOIN's page since classic-ui-m4 (boards 01 and 02 have no place for them; the public join uses them too).
        string? hostDisabled = null;
        var choices = new System.Collections.Generic.List<Control> { UiKit.MenuGap(0.5f) };
        choices.Add(_sideRow = new UiKit.MenuChoice("Side", ["AUTO", "SPACE MARINES", "CHAOS"], (int)_services.Settings.Side, i => { _services.UpdateSettings(x => x with { Side = (SideChoice)i }); RefreshSummary(); }, "Auto lets the server balance the teams."));
        choices.Add(BuildContentRow());
        // Observer tooling (protocol 46; ours): join as a spectator (a free camera, no side, slot or score) instead of a player. Not remembered: every Join is a player's unless this is set again.
        choices.Add(_spectate = new UiKit.MenuChoice("Spectate", ["OFF", "ON"], 0, null, "Watch with a free camera instead of playing (footage tool)"));
        choices.Add(UiKit.MenuGap(0.5f));
        choices.Add(_activeLabel = UiKit.MenuText("", UiKit.White));
        choices.Add(_summary = UiKit.MenuText("", UiKit.Grey));
        choices.Add(UiKit.TextKind(_contentNote = UiKit.MenuText("", UiKit.Grey), "progress"));   // the state of the content choice
        if (OldOnlineMenu)
        {
            foreach (var c in choices) lobby.Rows.AddChild(c);
            lobby.Rows.AddChild(UiKit.MenuGap(0.5f));
            lobby.Rows.AddChild(UiKit.MenuButton("Back", () => ShowMainMenu()));
            _lobby = lobby;
        }
        else
        {
            hostDisabled = hostRow.Disabled ? hostRow.TooltipText : null;
            lobby.Free();   // classic-ui-m4: ONLINE MENU is the lobby page (built below, after the Host panel: FrontEndView.Online.cs)
        }

        var host = new ConceptPanelPage("HostMenu", "Host local lobby", "Host lobby") { PrimaryTexts = ["HOST A MATCH", "HOST WARFRONT", "JOIN YOUR SERVER"] };
        if (serverExe is not null)
        {
            _hostPanel = new HostPanel(serverExe, _services.GameDir, _args, ConnectToHost, Say, () => _services.Content, _services, () => ShowPage(UpPage));
            _hostPanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            host.Rows.AddChild(_hostPanel);
        }
        _hostPage = host;

        var joinLocal = new ConceptPanelPage("JoinLocalMenu", "Join local lobby", "Join lobby") { PrimaryTexts = ["CONNECT"] };
        _address = new LineEdit { Text = _args.GetValueOrDefault("host") ?? _services.Settings.Host, PlaceholderText = "host:port", MaxLength = 253, FocusMode = FocusModeEnum.All, SelectAllOnFocus = true, Name = "LobbyAddress" };
        _address.TextSubmitted += _ => JoinLocal();
        _address.TextChanged += _ => Say("");
        joinLocal.Rows.AddChild(UiKit.MenuField("Address", _address));
        joinLocal.Rows.AddChild(UiKit.MenuText("HOST OR HOST:PORT (DEFAULT PORT 27015)", UiKit.Grey));
        joinLocal.Rows.AddChild(UiKit.MenuGap(0.5f));
        joinLocal.Rows.AddChild(UiKit.MenuButton("Connect", JoinLocal));
        joinLocal.Rows.AddChild(UiKit.MenuButton("Back", () => ShowPage(UpPage)));
        _joinLocalPage = joinLocal;   // the address page of before M4: WARFRONT's JOIN A FRIEND (and Classic's under --old-online-menu)
        if (!OldOnlineMenu) BuildDirectJoinPage(choices);   // classic-ui-m4: Classic's DIRECT JOIN, its own page with the join choices (review B2: WARFRONT's page untouched)

        // The added mode's page (Warfront's, built by its partial when the row is pressed) is not built here.

        var foot = UiKit.VBox(2);
        foot.AddChild(new LinkButton { Text = "Builds and issues: " + ServerLaunch.ReleasesUrl.Replace("https://", ""), Uri = ServerLaunch.ReleasesUrl }.With(l => { l.AddThemeFontOverride("font", UiKit.ConceptFont()); l.AddThemeFontSizeOverride("font_size", UiType.Px(UiType.Small)); l.AddThemeColorOverride("font_color", UiKit.Grey); l.AddThemeColorOverride("font_hover_color", UiKit.White); if (GameFoundNote is { Length: > 0 }) UiTooltip.Attach(l, GameFoundNote); }));   // where the game folder was found: a hover hint, not a line of the page
        _options = new OptionsView(_services, () => ShowMainMenu(), ShowControls, foot);

        BuildHostSettingsPages();   // classic-ui-1210 M1: GAME SETTINGS and MATCH RULES (FrontEndView.HostSettings.cs)
        if (!OldOnlineMenu) BuildOnlinePages(hostDisabled);   // classic-ui-m4: ONLINE MENU, the public lobby and the private lobby fixture
        foreach (var page in new Control?[] { _main, _lobby, _hostPage, _joinLocalPage, _directJoinPage, _extrasPage, _options, _gameSettingsPage, _matchRulesPage }.Concat(OnlinePages)) { if (page is null) continue; page.Visible = false; AddChild(page); }
        RefreshContent();
    }

    // ---- the content profile (added content E2, docs/added-content.md) ----

    /// <summary>
    /// CONTENT in the lobby menu: Faithful (SM1 multiplayer alone) or Extended (the added content this build has: the Ork Boy, later gore). The choice is remembered next to the profile, is what
    /// the joins and the host use, and must match the server's (a server with another profile refuses the client and says which it runs). A build without added content has only Faithful.
    /// Warfront (and the hidden Musou) is not a choice here: it has its own row on the main menu (the owner, 2026-11-01).
    /// </summary>
    Control BuildContentRow()
    {
        string[] names = ContentExtras.Compiled ? [ContentProfiles.Faithful, ContentProfiles.Extended] : [ContentProfiles.Faithful];
        _contentRow = new UiKit.MenuChoice("Content", names.Select(n => n.ToUpperInvariant()).ToArray(), 0, i =>
        {
            ContentProfiles.TryParse(names[i], out var extras, out _);
            _services.SetContent(extras);
            RefreshContent();
            RefreshSummary();
        });
        return _contentRow;
    }

    /// <summary>The Host panel's server fixes the profile while it runs (a client with another one is refused).</summary>
    void SyncContentLock()
    {
        if (_contentRow is null) return;
        bool hosting = HostedServer.Running;
        if (hosting == _contentLocked) return;
        _contentLocked = hosting;
        _contentRow.SetDisabled(hosting);
        if (!hosting && _services.Content.HasFlag(ContentExtras.Musou) && !CommandLineMusou && !_inExtras) _services.Content = _services.Settings.ContentExtras;   // a stopped Warfront or Musou server ends the session's added mode (not while on WARFRONT's pages)
        RefreshContent();
    }

    bool _contentLocked;

    void RefreshContent()
    {
        var extras = _services.Content;
        _contentRow?.SetIndex(extras == ContentExtras.None ? 0 : 1);
        if (_contentNote is null) return;
        // The refusal stays on the page; what each choice means is the CONTENT row's hover hint (owner, 2026-11-20).
        _contentNote.Text = _contentLocked ? $"Content is fixed while your server runs ({ContentProfiles.Name(extras)}). Stop the server to change it.".AsWrittenText() : "";
        if (_contentRow is not null)
            UiTooltip.Attach(_contentRow, !ContentExtras.Compiled ? "This build has no added content: faithful only."
                : extras == ContentExtras.None ? "SM1 multiplayer alone. The server must run --content faithful."
                : "Adds the Ork Boy (and later gore). The server must run the same profile (the default).");
    }

    /// <summary>Where the game folder was found (shown small under OPTIONS); set by the launcher.</summary>
    public string? GameFoundNote { get; init; }

    /// <summary>The Host panel's hand-over: join the server it started.</summary>
    void ConnectToHost(string host) => TryJoin(host, remember: false);

    void RefreshSummary()
    {
        var session = _services.Session;
        var catalog = _services.Catalog;
        if (session is null || catalog is null || _activeLabel is null) return;
        var profile = session.Working;
        var active = LoadoutEdits.Active(profile, catalog, out bool fellBack);
        var plan = _services.PlanFor(active);
        string name = active.Kind == SelectionKind.Custom && profile.ClassAt(active.Slot) is { } c ? (UiText.Old ? $"CUSTOM {active.Slot}  \"{c.Name}\"" : $"Custom {active.Slot}  \"{c.Name}\"") : UiText.Row("Defaults");   // classic-ui-1210 M1: the loadout's name as typed
        _activeLabel.Text = name;
        _activeLabel.TooltipText = _activeLabel.Text;
        string planSummary = UiText.AsWritten(plan?.Summary ?? "");
        _summary!.Text = "";   // the plan's summary is the active loadout's hover hint, not a line of the page (the empty line keeps the page's flow)
        _activeLabel.MouseFilter = Control.MouseFilterEnum.Stop; UiTooltip.Attach(_activeLabel, planSummary);
        if (fellBack && profile.Selected.Kind == SelectionKind.Custom)
            Say($"Slot {profile.Selected.Slot} is empty, so {(active.Kind == SelectionKind.Custom ? $"slot {active.Slot}" : "the Tactical defaults")} is used.", false);
    }

    // ---- screens ----

    void HideAll()
    {
        foreach (var page in new Control?[] { _main, _lobby, _hostPage, _joinLocalPage, _directJoinPage, _extrasPage, _options, _gameSettingsPage, _matchRulesPage }.Concat(OnlinePages)) if (page is not null) page.Visible = false;
        HideConnectDemo();
        _controls?.Close();
        _creator!.Visible = false; _appearance!.Visible = false;
        _page = null;
    }

    void ShowPage(UiKit.MenuPage page)
    {
        HideAll();
        page.Visible = true;
        _page = page;
        Say("");
        RefreshSummary();
        RefreshContent();
        if (page == _hostPage) _hostPanel?.FocusFirst();
        else if (page == _joinLocalPage) { _address!.Text = _args.GetValueOrDefault("host") ?? _services.Settings.Host; _address.FocusLater(); }
        else if (page == _directJoinPage) { _directAddress!.Text = _args.GetValueOrDefault("host") ?? _services.Settings.Host; _directAddress.FocusLater(); }   // classic-ui-m4
        else if (FocusOnline(page)) { }   // classic-ui-m4: the lobbies focus their own controls
        else
        {
            var first = _first.GetValueOrDefault(page);
            if (first is Button { Disabled: true }) first = page.Rows.GetChildren().OfType<Button>().FirstOrDefault(b => b.Visible && !b.Disabled);   // a disabled row cannot hold the focus
            first?.FocusLater();
        }
    }

    /// <summary>The main menu. A session's Warfront ends here: the lobby's remembered profile is back (unless a server fixes it, or <c>--content musou|warfront</c> asked for it).</summary>
    public void ShowMainMenu()
    {
        if (!_built) return;
        _inExtras = false;
        if (_services.Content.HasFlag(ContentExtras.Musou) && !CommandLineMusou && !HostedServer.Running) _services.Content = _services.Settings.ContentExtras;
        SyncMusouRow();
        string kept = _message?.Text ?? "";
        bool wasProblem = _messageProblem;
        ShowPage(_main!);
        if (_opening) { _opening = false; if (kept.Length > 0) Say(kept, wasProblem); }   // the notices of the start stay on the first page
    }

    bool _opening = true, _messageProblem;

    /// <summary>
    /// Screenshot aid (<c>--menu-screen scoreboard|scoreboard-single</c>): the Tab scoreboard over the menu background with made-up rows (two sides, or one column). classic-ui-1210 M3: the window's title
    /// SEIZE GROUND (one column: none), the install's faction emblems in the HUD's team colours, bare pings; <c>--board-rows a,b</c> sets the rows per side (default 8,8; the single column takes a),
    /// <c>--board-side chaos</c> views from the Chaos side (Chaos first, the own row there), <c>--board-icons</c> gives the rows made-up shoulder emblems.
    /// </summary>
    void ShowScoreboardDemo(bool single)
    {
        HideAll();
        var view = new ScoreboardView { Name = "ScoreboardDemo" };
        string[] names = ["Praetor_Valen", "Brother Castus", "Sgt. Aurelian", "Lexicanum", "Thrall of Khorne", "Iron Warrior 7", "Apothecary Dray", "Vet. Sergeant Aurelianus"];   // the last a 24-character name (the longest a nickname takes)
        int[] rows = [8, 8];
        if (_args.GetValueOrDefault("board-rows") is { } spec && spec.Split(',') is { Length: >= 1 } parts)
            for (int k = 0; k < Math.Min(2, parts.Length); k++) if (int.TryParse(parts[k], out int n)) rows[k] = Math.Clamp(n, 0, 16);
        bool chaosView = string.Equals(_args.GetValueOrDefault("board-side"), "chaos", StringComparison.OrdinalIgnoreCase);
        bool withIcons = _args.ContainsKey("board-icons");
        if (_args.ContainsKey("board-long-name")) names[1] = "BROTHER MAXIMUS AURELIAN";   // classic-ui M3 aid: the own row with a 24-character name in capitals (the longest a nickname takes)
        // Made-up shoulder emblems (grey, like the real board's): a ring, a cross, a diamond, a bar.
        var icons = new Texture2D[4];
        for (int k = 0; k < 4; k++)
        {
            var img = Image.CreateEmpty(48, 48, false, Image.Format.Rgba8);
            for (int y = 0; y < 48; y++) for (int x = 0; x < 48; x++)
            {
                float dx = x - 23.5f, dy = y - 23.5f, d = Mathf.Sqrt(dx * dx + dy * dy);
                bool on = k switch { 0 => d > 13f && d < 18f, 1 => Mathf.Abs(dx) < 3f || Mathf.Abs(dy) < 3f, 2 => Mathf.Abs(dx) + Mathf.Abs(dy) < 17f, _ => Mathf.Abs(dy) < 5f };
                img.SetPixel(x, y, on ? new Color(0.6f, 0.58f, 0.53f) : new Color(0f, 0f, 0f, 0f));
            }
            icons[k] = ImageTexture.CreateFromImage(img);
        }
        var art = new HudArt(_services.GameDir);
        var (ally, enemy) = HudOptions.Current.TeamPair;
        var mine = chaosView ? SmSim.Team.Chaos : SmSim.Team.SpaceMarines;
        ScoreboardView.Side Make(int score, int n, int me, SmSim.Team team, bool mineSide)
        {
            var sprite = team == SmSim.Team.Chaos ? SmContent.HudSprites.ChaosStar : SmContent.HudSprites.Aquila;
            var side = new ScoreboardView.Side
            {
                Score = score, Name = single ? "" : team == SmSim.Team.Chaos ? "CHAOS" : "SPACE MARINES", Team = single ? SmSim.Team.None : team,
                Emblem = single ? null : ScoreboardView.EmblemPicture(art.Texture(sprite.Texture), sprite), EmblemTint = new Color(team == mine ? ally : enemy),
            };
            for (int i = 0; i < n; i++)
            {
                int k = 22 - i * 3, d = 4 + i * 2;
                string ping = i == 6 ? SmNet.RttEstimator.Display(-1) : (24 + i * 7).ToString();   // one unknown ping (the em dash)
                side.Rows.Add(new ScoreboardView.Row { Name = names[(i + (single ? 0 : me)) % names.Length], Icon = withIcons ? icons[(i + me) % 4] : null, Me = mineSide && i == 1, SkillStep = i >= 4 ? (i + me) % 5 + 1 : 0, Cells = ScoreboardView.Old ? [k.ToString(), d.ToString(), (k / (double)d).ToString("0.0"), (i + 2).ToString(), (k * 100 + 50).ToString(), ping] : [k.ToString(), d.ToString(), (k * 100 + 50).ToString(), ping] });   // owner 2026-12-11: four columns on the new look
            }
            return side;
        }
        var frame = new ScoreboardView.ScoreboardFrame { Single = single, SingleScore = true, SingleLabel = single ? "TOTAL SCORE" : "", Title = single ? "WARFRONT" : "SEIZE GROUND", Headers = ScoreboardView.Old ? ["KILLS", "DEATHS", "RATIO", "ASSISTS", "SCORE", "PING"] : ["KILLS", "DEATHS", "SCORE", "PING"], Templates = ["00", "00", "0000", "000"], NamesLeft = single };   // the one-column demo is titled WARFRONT: its names by their icons, as the owner chose for Warfront
        if (single) frame.Sides.Add(Make(5200, rows[0], 0, SmSim.Team.SpaceMarines, true));
        else
        {
            var marines = Make(41, rows[0], 0, SmSim.Team.SpaceMarines, !chaosView);
            var chaos = Make(37, rows[1], 3, SmSim.Team.Chaos, chaosView);
            frame.Sides.Add(chaosView ? chaos : marines);
            frame.Sides.Add(chaosView ? marines : chaos);
        }
        view.Frame = frame;
        AddChild(view);
        // The install's art loads in the background: the emblems are filled in once it is there (a tenth of a second at a time, as the live board does each frame).
        void FillEmblems()
        {
            if (!IsInstanceValid(view)) return;
            bool missing = false;
            foreach (var side in frame.Sides)
            {
                if (side.Team == SmSim.Team.None || side.Emblem is not null) continue;
                var sprite = side.Team == SmSim.Team.Chaos ? SmContent.HudSprites.ChaosStar : SmContent.HudSprites.Aquila;
                side.Emblem = ScoreboardView.EmblemPicture(art.Texture(sprite.Texture), sprite);
                missing |= side.Emblem is null && art.Art is null && art.Error.Length == 0;   // still loading (a missing sprite once loaded stops the wait)
            }
            if (missing) GetTree().CreateTimer(0.1).Timeout += FillEmblems;
        }
        FillEmblems();
    }

    /// <summary>The CHOOSE LOADOUT of the screenshot aid and the self-test (null until shown).</summary>
    public ChooseLoadoutPage? ChooseDemo { get; private set; }

    /// <summary>
    /// Screenshot aid and self-test route (<c>--menu-screen chooseloadout [--choose-show default:assault|1..10]</c>): CHOOSE LOADOUT over the menu's backdrop on the profile's real choices and previews (the front end's
    /// Armoury model), THIS LIFE a made-up Tactical Marine, NEXT SPAWN the profile's active loadout; the actions only say what they would do (no match, nothing sent, nothing saved).
    /// </summary>
    public ChooseLoadoutPage ShowChooseLoadoutDemo()
    {
        HideAll();
        if (ChooseDemo is not null && IsInstanceValid(ChooseDemo)) ChooseDemo.QueueFree();   // a self-test may have freed it already
        var creator = _creator!;
        string ActiveName() { var a = creator.ActiveSelection; var p = creator.PreviewOf(a); return p.ClassName; }
        var page = new ChooseLoadoutPage(new ChooseLoadoutSource
        {
            Defaults = creator.DefaultChoices, Customs = creator.CustomChoices, Preview = creator.PreviewOf, Active = () => creator.ActiveSelection, ArtReady = () => creator.PreviewArtReady,
            Heading = () => "Space Marines / Seize Ground", ThisLife = () => "Tactical Marine", NextSpawn = ActiveName, DeployRespawnsNow = () => true,
            Back = () => { ChooseDemo!.Visible = false; ShowMainMenu(); },
            Edit = sel => GD.Print($"choose loadout demo: EDIT IN ARMOURY {sel}"),
            UseNextSpawn = sel => (false, "Not in a match: nothing sent", "Not in a match: nothing is sent (screenshot aid)."),
            Deploy = sel => (false, "Not in a match: nothing is sent (screenshot aid)."),
        }) { Name = "ChooseLoadoutDemo" };
        AddChild(page);
        ChooseDemo = page;
        page.Open();
        if (_args.GetValueOrDefault("choose-show") is { } show && LaunchOptions.ParseLoadout(show, _services.Catalog!) is { } chosen) page.Select(chosen);
        return page;
    }

    /// <summary>Screenshot aid (<c>--menu-screen summary|countup</c>): the battle record or the count-up of the end-of-match screens.</summary>
    void ShowSummaryDemo(bool countUp)
    {
        HideAll();
        var view = new MatchSummaryView { Name = "SummaryDemo" };
        if (countUp)
        {
            var rows = new[] { new CountUpRow("Praetor_Valen", "Tactical Marine", 22, 4, false, 1250), new CountUpRow("Brother Castus", "Assault Marine", 19, 6, true, 1100), new CountUpRow("Sgt. Aurelian", "Devastator", 16, 8, false, 850), new CountUpRow("Lexicanum", "Tactical Marine", 13, 10, false, 700) };
            view.SetScreen(new CountUpData("Team Score", 41, "Chaos", 37, 1100, rows, new Color(0.35f, 0.55f, 1f)), null, 9.0);
        }
        else
        {
            var lines = new[] { new SummaryLine("BEST CLASS", "Assault Marine"), new SummaryLine("BEST WEAPON", "Power Sword"), new SummaryLine("ENEMY KILLS", "19"), new SummaryLine("PLAYER DEATHS", "6"), new SummaryLine("KILL RATIO", "3.2"),
                new SummaryLine("TEAM ASSISTS", "3"), new SummaryLine("BEST KILLSTREAK", "7"), new SummaryLine("NEMESIS", "Thrall of Khorne", new Color(1f, 0.2f, 0f), Written: true), new SummaryLine("SEIZED", null) };
            view.SetScreen(null, new SummaryData(lines, MatchSummaryView.SourceNote), 2.0);
        }
        AddChild(view);
    }

    /// <summary>Shows a page by name (<c>--menu-screen</c>, the self-test): lobby, host, joinlocal or a tab of options.</summary>
    public void ShowMenuPage(string name)
    {
        if (ShowOnlineScreen(name.ToLowerInvariant())) return;   // classic-ui-m4: online, public, private, connecting, connecting-failed
        switch (name.ToLowerInvariant())
        {
            case "lobby": ShowPage(_lobby!); break;
            case "host": ShowPage(_hostPage!); break;
            case "joinlocal": ShowPage(_joinLocalPage!); break;
            case "gamesettings": if (_hostPage is not null) ShowPage(_hostPage); ShowGameSettings(open: true); break;   // classic-ui-1210 M1 screenshot aids
            case "matchrules": if (_hostPage is not null) ShowPage(_hostPage); ShowGameSettings(open: true); ShowMatchRules(); break;
            case "warfront": ExtrasShowEntry(); break;   // EXTRAS-HOOK
            case "warfronthost": ExtrasShowEntry(); if (_hostPage is not null) ShowPage(_hostPage); break;   // EXTRAS-HOOK
            case "failure": HideAll(); ShowFailure("The install's data folder could not be read: made-up error for a screenshot."); break;   // screenshot aid (ui/overhaul)
            case "dialog": { HideAll(); ShowMainMenu(); UiKit.Dialog.Open(this, this, "Leave the match?", "You go back to the main menu.", ["Leave", "Stay"], _ => { }); break; }
            case var tfw when tfw.StartsWith("tfw-", StringComparison.OrdinalIgnoreCase): { bool handled = false; ExtrasMenuScreen(tfw, ref handled); break; }   // EXTRAS-HOOK
            case "scoreboard": case "scoreboard-single": ShowScoreboardDemo(name.EndsWith("single", StringComparison.OrdinalIgnoreCase)); break;   // screenshot aid (ui/overhaul): the Tab scoreboard with made-up rows
            case "pause": case "pause-dead": { HideAll(); var m = new MatchMenu(() => { }, () => { }, () => { }, () => { }) { Name = "PauseDemo" }; m.Banner = "Respawn in 3"; AddChild(m); m.Open(!name.EndsWith("dead", StringComparison.OrdinalIgnoreCase)); break; }   // screenshot aid (ui/overhaul): the in-match Esc menu; pause-dead (ui slice 1): opened as when dead (LOADOUT focused)
            case "chooseloadout": ShowChooseLoadoutDemo(); break;   // classic-ui-m2 screenshot aid: CHOOSE LOADOUT over the menu with made-up THIS LIFE (--choose-show <loadout>: the choice shown)
            case "summary": case "countup": ShowSummaryDemo(name.StartsWith("count", StringComparison.OrdinalIgnoreCase)); break;   // screenshot aid (ui/overhaul): the end-of-match screens with made-up figures
            case "graphics": ShowOptions(OptionsView.Graphics); break;
            case "graphics-end": { ShowOptions(OptionsView.Graphics); var o = _options!; GetTree().CreateTimer(0.5).Timeout += () => { if (IsInstanceValid(o)) o.ScrollToEnd(); }; break; }   // visuals-overhaul-1213 screenshot aid: the GRAPHICS page scrolled to its last rows
            case "graphics-focus": { ShowOptions(OptionsView.Graphics); var o = _options!; string row = _args.GetValueOrDefault("options-focus") ?? "VisualStyleRow"; GetTree().CreateTimer(0.5).Timeout += () => { if (IsInstanceValid(o) && o.FindChild(row, true, false) is Control c) c.GrabFocus(); }; break; }   // the same with one row focused (--options-focus <node name>, default VisualStyleRow; FollowFocus scrolls to it)
            case "sound": ShowOptions(OptionsView.Sound); break;
            case "interface": ShowOptions(OptionsView.Interface); break;
            case "interface-edit": case "interface-edit-pad": ShowOptions(OptionsView.Interface); _options!.EditNicknameForShot(name.EndsWith("pad", StringComparison.OrdinalIgnoreCase)); break;   // batch 11 screenshot aid: NICKNAME being edited (plates 2, 2b)
            case "crosshair": ShowOptions(OptionsView.Crosshair); break;   // crosshair-1201
            case "hud": ShowOptions(OptionsView.Hud); break;   // HUD options screenshot aids: the HUD tab's general screen,
            case "hud-elements": ShowOptions(OptionsView.Hud); _options!.ScrollToEnd(); break;   // its elements screen,
            case "hud-edit": case "hud-edit-drag": ShowOptions(OptionsView.Hud); _options!.OpenEditLayoutForTest(name.EndsWith("drag", StringComparison.OrdinalIgnoreCase)); break;   // edit mode over the sample frame
            case "hud-edit-points": case "hud-edit-points-end": ShowOptions(OptionsView.Hud); _options!.OpenEditLayoutForTest(false, points: true, pointsEnd: name.EndsWith("end", StringComparison.OrdinalIgnoreCase)); break;   // classic-ui-1210 M5: the same with POINT MARKERS picked and CAPTURE POINTS open
            case "controls" or "options": ShowOptions(OptionsView.Controls); break;
            default: ShowMainMenu(); break;
        }
    }

    /// <summary>OPTIONS, on a tab (null: the last one).</summary>
    public void ShowOptions(string? tab = null)
    {
        if (!_built) return;
        HideAll();
        Say("");
        _options!.Open(tab);
        _page = null;   // it takes its own Esc and B
    }

    /// <summary>The keybind screen (key and controller rebinding; ui/keybinds), reached from OPTIONS, CONTROLS.</summary>
    public void ShowControls()
    {
        if (!_built) return;
        HideAll();
        _controls!.Open();
    }

    /// <summary>The keybind screen, or null before the screens are built (the self-test and the screenshots read it).</summary>
    public ControlsView? Controls => _controls;

    public void ShowCreator()
    {
        if (!_built) return;
        HideAll();
        _creator!.Visible = true;
        _creator.Reenter();
        _creator.FocusList();
    }

    /// <summary>The creator's BACK: to WARFRONT's page when it was opened from there (the session stays Warfront), else the main menu.</summary>
    void CreatorBack()
    {
        if (CreatorBackOnline()) return;   // classic-ui-m4: back to the online page that opened it
        if (_inExtras && _extrasPage is not null) ShowExtrasPage();
        else ShowMainMenu();
    }

    void ShowCreatorAgain()
    {
        HideAll();
        _creator!.Visible = true;
        _creator.Reenter();
        _creator.FocusList();
    }

    public void ShowAppearance()
    {
        if (!_built) return;
        var open = _creator!.Open;
        if (_creator.IsOrkOpen)
        {
            // The Ork Boy has no armour or colours (ui/customizer-ork): his look choice, the creator's LOOK step, instead of the appearance editor.
            HideAll();
            _creator.Visible = true;
            _creator.OpenStep("LOOK");
            _creator.FocusList();
            return;
        }
        int slot = open.Kind == SelectionKind.Custom ? open.Slot : 0;
        if (_services.Session!.Working.ClassAt(slot) is null)
        {
            // Nothing custom open (--appearance, or a DEFAULTS loadout): use the active slot, else slot 1.
            var active = LoadoutEdits.Active(_services.Session.Working, _services.Catalog!, out _);
            slot = active.Kind == SelectionKind.Custom && _services.Session.Working.ClassAt(active.Slot) is not null ? active.Slot
                : _services.Session.Working.Classes.FirstOrDefault()?.Slot ?? 0;
            if (slot == 0)
            {
                // Make slot 1 so there is something to dress.
                _services.Session.Edit(p => LoadoutEdits.Create(p, 1, ProfileStore.FirstRole(_services.Catalog!), _services.Catalog!).Profile);
                slot = 1;
            }
            _creator.OpenSelection(Selection.CustomSlot(slot));
        }
        string race = _services.Settings.Side == SideChoice.Chaos ? CustomizationCatalog.Chaos : CustomizationCatalog.SpaceMarine;
        HideAll();
        _appearance!.Visible = true;
        _appearance.Open(slot, race);
    }

    /// <summary>Esc or B steps back one page; the main menu stays.</summary>
    public override void _Input(InputEvent e)
    {
        if (_page is null || _page == _main || !_page.IsVisibleInTree() || !PadHost.IsBack(e)) return;
        GetViewport().SetInputAsHandled();
        if (HostSettingsBack()) return;   // GAME SETTINGS: Cancel; MATCH RULES: back to GAME SETTINGS with the draft
        if (OnlineBack()) return;   // classic-ui-m4: the lobbies back to ONLINE MENU
        if (_page == _lobby || _page == _extrasPage) ShowMainMenu(); else ShowPage(UpPage);
    }

    // ---- joining ----

    /// <summary>
    /// <c>--auto-join</c> (test aid): CONNECT on the address page; <c>--auto-join public --host h</c> (classic-ui-m4): the public lobby's JOIN SERVER path aimed at <c>h</c> (never the configured server:
    /// without <c>--host</c> it does nothing).
    /// </summary>
    void AutoJoin()
    {
        if (_args.GetValueOrDefault("auto-join") is "public")
        {
            if (_args.GetValueOrDefault("host") is { Length: > 0 } h && _publicLobby is not null) { ShowPage(_publicLobby); JoinPublic(PublicLobbyPage.Preferred, h); }
            else GD.Print("auto-join public: needs --host (never the configured server)");
            return;
        }
        if (_directJoinPage is not null && !_inExtras) JoinDirect(); else JoinLocal();   // classic-ui-m4: Classic's DIRECT JOIN; WARFRONT's pages (and --old-online-menu) the address page
    }

    /// <summary>JOIN SERVER: the fixed address, nothing to type (<see cref="JoinTargets.PublicServer"/>).</summary>
    void JoinPublicServer() => TryJoin(JoinTargets.PublicServer, remember: false);

    /// <summary>CONNECT in JOIN LOCAL LOBBY: the one place an address is typed; it is remembered for next time.</summary>
    void JoinLocal()
    {
        string host = _address!.Text.Trim();
        if (FrontEndSettings.ValidateHost(host) is { } problem) { Say(problem, true); _address.GrabFocus(); return; }
        TryJoin(host, remember: true);
    }

    void TryJoin(string host, bool remember, OnlineJoin? online = null)
    {
        if (_services.Session!.Dirty)
        {
            // Unsaved edits are not part of what you join with.
            _services.Session.Revert();
        }
        if (remember) _services.UpdateSettings(x => x with { Host = host });
        var plan = _services.PlanFor();
        if (plan is null) { Say("The game data is not ready yet.", true); return; }
        var request = new JoinRequest(host, plan, _services, _services.Content, _spectate?.Index == 1, online);
        LastJoin = request;
        if (JoinOverride is { } test) test(request); else _join(request);
    }

    /// <summary>The added mode's page again (the creator's BACK, the Host panel's and JOIN's): nothing before its row was pressed.</summary>
    void ShowExtrasPage()
    {
        if (_extrasPage is null) return;
        ShowPage(_extrasPage);
    }

    /// <summary>The page one step up from the Host panel and JOIN LOCAL LOBBY: WARFRONT's while the session is on its pages, else PLAYER VERSUS PLAYER's.</summary>
    bool _inExtras;   // on WARFRONT's pages (the page, its Host panel or JOIN): the session stays on the Warfront profile there

    UiKit.MenuPage UpPage => _extrasPage is not null && _inExtras ? _extrasPage : _lobby!;

    /// <summary>The server this client started: running, listening, and Musou. (Self-test: <see cref="MusouStateForTest"/> stands in.)</summary>
    (bool Running, bool Ready, bool Musou) MusouServerState() =>
        MusouStateForTest ?? (HostedServer.Running, HostedServer.Ready, HostedServer.Options is { Content: var content } && ContentProfiles.IsMusouFamily(content));

    public (bool Running, bool Ready, bool Musou)? MusouStateForTest { get; set; }

    /// <summary>STOP WARFRONT SERVER: stops the server this client started (only that process), puts the lobby's profile back and hides the row.</summary>
    void StopMusou()
    {
        _hostPanel?.StopHosted("Server stopped.");   // HostedServer.Stop: the one process started here; the Host panel's own state is reset with it
        if (!CommandLineMusou) _services.Content = _services.Settings.ContentExtras;
        SyncMusouRow();
    }

    /// <summary>
    /// STOP WARFRONT SERVER's work without the menu (a join's silent retry, <c>ModelViewer</c>, 2026-11-07): stops the server this client started (<see cref="HostedServer.Stop"/>: only that
    /// process, by its handle) and puts the lobby's remembered profile back, as <see cref="StopMusou"/> does. <paramref name="commandLineMusou"/>: <c>--content musou</c> keeps the profile.
    /// </summary>
    public static void StopOwnMusouServer(CustomizerServices services, bool commandLineMusou)
    {
        HostedServer.Stop();
        if (!commandLineMusou) services.Content = services.Settings.ContentExtras;
    }

    /// <summary>The row follows the server: it is shown while a Warfront (or Musou) server of this client runs, wherever the player came from (a match, the Host panel) and when the server dies by itself.</summary>
    void SyncMusouRow()
    {
        if (_stopMusou is null) return;
        var (running, _, musou) = MusouServerState();
        bool show = MusouLocal.ShowStopRow(running, musou) || _args.ContainsKey("menu-stop-row-demo");   // the demo flag (screenshot aid) shows the row with no server
        if (_stopMusou.Visible == show) return;
        _stopMusou.Visible = show;
        if (!show && _stopMusou.HasFocus() && _main is not null) _first.GetValueOrDefault(_main)?.FocusLater();   // the focus must not be lost with the row
    }

    Button? _stopMusou;

    /// <summary>Self-test: receives what a join would hand over, so no match starts.</summary>
    public Action<JoinRequest>? JoinOverride { get; set; }
        /// <summary>What the last join asked for.</summary>
    public JoinRequest? LastJoin { get; private set; }

    /// <summary>Sets the message line (empty hides it).</summary>
    public void ShowMessage(string text, bool problem = false) => Say(text, problem);

    /// <summary>The front end has the Host panel (a server executable was found next to the client or given with <c>--server-exe</c>).</summary>
    public bool HasHostPanel => _hostPanel is not null;

    void Say(string text, bool problem = false)
    {
        if (_message is null) return;
        _message.Text = text;
        _message.Visible = text.Length > 0;
        _messageProblem = problem;
        _message.AddThemeColorOverride("font_color", problem ? UiKit.LightRed : UiKit.White);
    }

    // ---- scripted views (screenshots) ----

    void RunScript()
    {
        var args = _args;
        if (args.ContainsKey("demo-profile")) DemoProfile();
        // --controls-screen [keyboard|controller] [--controls-conflict]: the CONTROLS screen (ui/keybinds screenshots); with --controls-conflict an input in use is pressed, so the prompt shows.
        if (args.ContainsKey("controls-screen"))
        {
            ShowControls();
            _controls!.Open(args["controls-screen"] is { } which && which.StartsWith("c", StringComparison.OrdinalIgnoreCase) ? BindDevice.Controller : BindDevice.Keyboard);
            if (args.ContainsKey("controls-conflict")) _controls.DemoConflict();
        }
        // --menu-screen lobby|host|joinlocal|graphics|sound|controls: opens that page (screenshots).
        if (args.GetValueOrDefault("menu-screen") is { } menuScreen) ShowMenuPage(menuScreen);
        if (args.ContainsKey("demo-look")) DemoLook();
        // --loadout <default:role|1..10>: the loadout to open with (held in memory, not saved), as at a --connect launch.
        if (args.GetValueOrDefault("loadout") is { } wanted && LaunchOptions.ParseLoadout(wanted, _services.Catalog!) is { } chosen && LoadoutEdits.IsValid(_services.Session!.Working, chosen))
        {
            _services.Session.Seed(LoadoutEdits.Select(_services.Session.Working, chosen));
            _creator?.OpenSelection(chosen);
            RefreshSummary();
        }
        if (args.GetValueOrDefault("slot") is { } slotText && int.TryParse(slotText, out int slot) && slot is >= 1 and <= 10 && _creator is not null)
            _creator.OpenSelection(Selection.CustomSlot(slot));
        if (args.GetValueOrDefault("role") is { } role && LaunchOptions.ParseLoadout("default:" + role, _services.Catalog!) is { } selection) _creator?.OpenSelection(selection);
        if (args.GetValueOrDefault("step") is { } step) _creator?.OpenStep(step);
        if (args.GetValueOrDefault("show-tooltip") is { Length: > 0 } tipName)   // screenshot aid: the hover hint of a named control, shown after a second
            GetTree().CreateTimer(0.2).Timeout += () => { var tipControl = FindChild(tipName, true, false) as Control; if (tipControl is not null) UiTooltip.ShowNow(tipControl); };
        if (args.GetValueOrDefault("hover-at") is { } hoverAt && hoverAt.Split(',') is [var hx, var hy] && float.TryParse(hx, System.Globalization.CultureInfo.InvariantCulture, out float hoverX) && float.TryParse(hy, System.Globalization.CultureInfo.InvariantCulture, out float hoverY))   // screenshot aid (ui slice 1): a mouse move to window px x,y after a second, so the control there shows its hover state
            GetTree().CreateTimer(1.0).Timeout += () => Input.ParseInputEvent(new InputEventMouseMotion { Position = new Vector2(hoverX, hoverY), GlobalPosition = new Vector2(hoverX, hoverY) });
        if (args.ContainsKey("arm-back-prompt")) GetTree().CreateTimer(0.1).Timeout += () => _creator?.ShowBackPromptDemo();   // screenshot aid: BACK with an unsaved edit, so the KEEP CHANGES / DISCARD prompt shows
        if (args.GetValueOrDefault("arm-tab") is { } armTab)   // screenshot aid: the Armoury's CLASS or SLOTS tab; "match": the tab LOADOUT opens in a match (OpenInMatch: SLOTS on the active slot, an added page its own)
        {
            if (armTab.StartsWith("m", StringComparison.OrdinalIgnoreCase)) _creator?.OpenInMatch();
            else _creator?.ShowArmTab(armTab.StartsWith("s", StringComparison.OrdinalIgnoreCase));
        }
        if (args.GetValueOrDefault("armoury-focus") is { Length: > 0 } focusRow) _creator?.FocusArmouryRow(focusRow);   // screenshot aid: focus a row of the step's list (the item card shows it)
        if (args.GetValueOrDefault("preview-side") is { } side) _creator?.SetPreviewRace(side.StartsWith("c", StringComparison.OrdinalIgnoreCase) ? CustomizationCatalog.Chaos : CustomizationCatalog.SpaceMarine);
        if (_appearance?.Visible == true)
        {
            string race = args.GetValueOrDefault("race") is { } r && r.StartsWith("c", StringComparison.OrdinalIgnoreCase) ? CustomizationCatalog.Chaos : _services.Settings.Side == SideChoice.Chaos ? CustomizationCatalog.Chaos : CustomizationCatalog.SpaceMarine;
            int appearanceSlot = _creator is { Open.Kind: SelectionKind.Custom } ? _creator.Open.Slot : 1;
            _appearance.Open(appearanceSlot, race, args.GetValueOrDefault("section"));
            if (ModelViewer.EmblemFile is not null && args.ContainsKey("import")) _appearance.OpenImporter();
            if (args.GetValueOrDefault("part") is { } part) _appearance.OpenSection(args.GetValueOrDefault("section") ?? "armour", part);
        }
    }

    /// <summary>
    /// <c>--demo-look</c> (with <c>--demo-profile</c>; held in memory): a Space Marine look that uses every kind of edit, for screenshots of the appearance screens:
    /// a chapter, another helmet, a colour on the torso, a badge, an own emblem on the left pad and a red lens (<c>--demo-look r,g,b</c>: that lens colour instead).
    /// </summary>
    void DemoLook()
    {
        var catalog = _services.Catalog!;
        var session = _services.Session!;
        var race = catalog.SpaceMarines;
        var p = session.Working;
        if (p.ClassAt(1) is null) return;
        var (withLook, look) = AppearanceEdits.EnsureLook(p, 1, CustomizationCatalog.SpaceMarine);
        if (look is null) return;
        var preset = race.Presets.FirstOrDefault(x => x.Name.Contains("blood_angels", StringComparison.OrdinalIgnoreCase)) ?? race.Presets[Math.Min(3, race.Presets.Count - 1)];
        look = AppearanceEdits.SetPreset(look, preset, catalog);
        if (race.PiecesFor("head").Count > 2) look = AppearanceEdits.SetPiece(look, "head", race.PiecesFor("head")[2].Name);
        if (catalog.Palette.Count > 12) look = AppearanceEdits.SetColour(look, ["torso"], PaintChannel.Primary, catalog.Palette[12].Name, null);
        if (race.Decals.FirstOrDefault(d => !d.IsBlank) is { } badge) look = AppearanceEdits.SetDecal(look, "rightshoulder", DecalChoice.ForBadge(badge.Name));
        // An own emblem drawn here (a ring and a cross), cropped with the default margin, stored like an imported one.
        var rgba = new byte[256 * 256 * 4];
        for (int y = 0; y < 256; y++)
            for (int x = 0; x < 256; x++)
            {
                double d = Math.Sqrt((x - 128.0) * (x - 128.0) + (y - 128.0) * (y - 128.0));
                bool ring = d is > 70 and < 105, cross = Math.Abs(x - 128) < 12 && d < 60 || Math.Abs(y - 128) < 12 && d < 60;
                int i = (y * 256 + x) * 4;
                rgba[i] = (byte)(ring || cross ? 245 : 120); rgba[i + 1] = (byte)(ring ? 190 : cross ? 245 : 20); rgba[i + 2] = (byte)(ring ? 20 : cross ? 245 : 30); rgba[i + 3] = 255;
            }
        var emblem = EmblemPipeline.Add(_services.Store, EmblemPipeline.Build(rgba, 256, 256, EmblemPipeline.CropFor(256, 256, EmblemPipeline.InsetZoom(256, 256), 128f, 128f))).Hash;
        if (!emblem.IsNone) look = AppearanceEdits.ApplyEmblem(look, ["leftshoulder"], emblem.ToHex()).Look;
        var lens = new LensColour(255, 40, 40);
        if (_args.GetValueOrDefault("demo-look")?.Split(',') is { Length: 3 } c && byte.TryParse(c[0], out var lr) && byte.TryParse(c[1], out var lg) && byte.TryParse(c[2], out var lb)) lens = new LensColour(lr, lg, lb);
        look = AppearanceEdits.SetLens(look, lens);
        session.Seed(AppearanceEdits.ReplaceAppearance(withLook, look));
    }

    /// <summary>A few loadouts to look at (<c>--demo-profile</c>; held in memory, never written unless you save).</summary>
    void DemoProfile()
    {
        var catalog = _services.Catalog!;
        var session = _services.Session!;
        var p = CustomizationProfile.Default(catalog);
        var roles = ProfileStore.Roles(catalog);
        p = LoadoutEdits.Create(p, 1, "tactical", catalog).Profile;
        p = LoadoutEdits.Rename(p, 1, "Bolter line").Profile;
        p = LoadoutEdits.Create(p, 2, roles.Contains("heavy") ? "heavy" : roles[0], catalog).Profile;
        p = LoadoutEdits.Rename(p, 2, "Heavy support").Profile;
        p = LoadoutEdits.Create(p, 3, roles.Contains("assault") ? "assault" : roles[0], catalog).Profile;
        p = LoadoutEdits.Rename(p, 3, "Jump trooper").Profile;
        if (_args.GetValueOrDefault("demo-melee") is { Length: > 0 } demoMelee) p = LoadoutEdits.SetItem(p, 3, "melee", demoMelee, catalog).Profile;   // --demo-melee <neutral name>: slot 3's melee weapon (a screenshot aid for added content's items)
        if (_args.GetValueOrDefault("demo-primary") is { Length: > 0 } demoPrimary) p = LoadoutEdits.SetItem(p, 2, "primary", demoPrimary, catalog).Profile;   // --demo-primary <neutral name>: slot 2 (the Devastator)'s primary weapon (autocannon screenshots)
        if (_args.ContainsKey("demo-versatility")) p = LoadoutEdits.SetPerk(p, 1, 1, SmSim.Loadouts.SecondWeaponPerk, catalog).Profile;   // classic-ui-m2 screenshot aid: slot 1 (the Tactical) carries Weapon Versatility, its second primary empty
        p = LoadoutEdits.Select(p, Selection.CustomSlot(1));
        session.Seed(p);
        RefreshSummary();
        _creator?.Reenter();
    }
}
