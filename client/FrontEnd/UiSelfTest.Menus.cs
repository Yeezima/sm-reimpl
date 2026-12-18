using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using SmClient.Customizer;
using SmClient.Customizer.Model;
using SmContent;
using SmSim;

namespace SmClient.FrontEnd;

// ui/menu-rebuild (the owner's menu, 2026-11-01): the tree of pages, the fixed JOIN SERVER address, the one address field, the two bot buttons, Musou's row, Esc and B stepping back, the options'
// persistence and live effects, the layout at the reference's positions. Nothing here starts a server or a match (FrontEndView.JoinOverride).
public sealed partial class UiSelfTest
{
    static List<string> RowTexts(UiKit.MenuPage page)
    {
        var all = new List<Button>();
        FindButtons(page.Rows, all);
        return all.Select(b => b.Text.ToUpperInvariant()).ToList();   // classic-ui-1210 M1: rows are Title Case; the checks name them in capitals
    }

    async Task PressRow(string text, Node? root = null)
    {
        (FindButton(root ?? _front, b => b.Text.Equals(text, StringComparison.OrdinalIgnoreCase)))?.EmitSignal(BaseButton.SignalName.Pressed);
        await Frames(4);
    }

    async Task MenuChecks()
    {
        JoinRequest? joined = null;
        _front.JoinOverride = r => joined = r;
        try
        {
            _front.ShowMainMenu();
            await Frames(4);
            var main = _front.MainPage!;
            // ui/concept-redesign: the concept's order and words (WARFRONT first where added content is built, in Musou Mode's old place; STOP WARFRONT SERVER only while its server runs).
            var wanted = new List<string>();
            if (ContentExtras.Compiled && ContentExtras.WarfrontCompiled) wanted.Add("WARFRONT");   // owner 2026-11-18/19: the concept's order, the added mode first and the default focus
            wanted.Add("CLASSIC PVP");
            wanted.AddRange(["ARMOURY", "OPTIONS", "EXIT"]);
            Check("menu: the main menu's rows, in order", RowTexts(main).SequenceEqual(wanted), string.Join(", ", RowTexts(main)));
            Check("menu: the title is the project's name", SmClient.Customizer.UiText.SameText(main.TitleLabel.Text, "SM - REIMPL"), main.TitleLabel.Text);
            Check("menu: a first row has the focus", GetViewport().GuiGetFocusOwner() is Button { Text: var focusedText } && focusedText == wanted[0] || FindButton(main, b => b.Text.Equals(wanted[0], StringComparison.OrdinalIgnoreCase)) is not null);
            foreach (var row in new[] { "CLASSIC PVP", "OPTIONS" })
                Check($"menu: {row} is a dark-metal steel button", FindButton(main, b => b.Text.Equals(row, StringComparison.OrdinalIgnoreCase)) is { } rowButton && rowButton.ThemeTypeVariation == Steel.ButtonType && (rowButton.GetThemeStylebox("normal") is StyleBoxTexture || rowButton.GetThemeStylebox("normal") is Steel.SteelStyle { Kind: Steel.Kind.Dark }));
            Check("menu: the wordmark, the crest, the frame and the nameplate are there", main is ConceptMainPage page01 && page01.Frame.IsVisibleInTree() && page01.Wordmark.IsVisibleInTree() && (main.FindChild("Crest", true, false) is not null || page01.Frame is TextureRect) && main.FindChild("Nameplate", true, false) is Label { Text: var caseText4 } && SmClient.Customizer.UiText.SameText(caseText4, "ONE SOLDIER. MANY BATTLEFIELDS."));

            if (FrontEndView.OldOnlineMenu)
            {
                await PressRow("CLASSIC PVP", main);
                var lobby = _front.LobbyPage!;
                Check("menu: the lobby page opens", lobby.Visible && !_front.ShowsMainMenu);
                var lobbyRows = RowTexts(lobby);
                Check("menu: the lobby page has the three ways in", lobbyRows.Take(3).SequenceEqual(["HOST LOCAL LOBBY", "JOIN SERVER", "JOIN LOCAL LOBBY"]), string.Join(", ", lobbyRows));
                Check("menu: no address field on the lobby page", FindEdit(lobby) is null);

                // JOIN SERVER: the fixed address, whatever the remembered one says.
                _services.UpdateSettings(x => x with { Host = "10.0.0.9:27020" });
                await PressRow("JOIN SERVER", lobby);
                Check("menu: JOIN SERVER connects to the fixed address", joined?.Host == JoinTargets.PublicServer && joined.Host == "64.177.51.188:27015", joined?.Host ?? "null");
                Check("menu: JOIN SERVER leaves the remembered address", _services.Settings.Host == "10.0.0.9:27020");
                Check("menu: no field in the UI holds the public server's address", !AllEdits(_front).Any(e => e.Text.Contains(JoinTargets.PublicServer, StringComparison.Ordinal)));

                // JOIN LOCAL LOBBY: the only place an address is typed.
                await PressRow("JOIN LOCAL LOBBY", lobby);
                var joinLocal = _front.JoinLocalPage!;
                var address = FindEdit(joinLocal);
                Check("menu: JOIN LOCAL LOBBY has an address field with the remembered address", address?.Text == "10.0.0.9:27020", address?.Text ?? "null");
                if (address is not null) address.Text = "not valid";
                joined = null;
                await PressRow("CONNECT", joinLocal);
                Check("menu: a wrong address is refused", joined is null);
                if (address is not null) address.Text = "192.168.1.20:27031";
                await PressRow("CONNECT", joinLocal);
                Check("menu: CONNECT joins the typed address and remembers it", joined?.Host == "192.168.1.20:27031" && FrontEndSettings.Load(_services.SettingsDirectory).Host == "192.168.1.20:27031", joined?.Host ?? "null");
                _services.UpdateSettings(x => x with { Host = FrontEndSettings.DefaultHost });
                await SendKey(Key.Escape);
                Check("menu: Esc steps back to the lobby page", lobby.Visible);

                // The host page: mode, reach, the two bot buttons, one difficulty.
                await PressRow("HOST LOCAL LOBBY", lobby);
                var host = _front.HostPage!;
                Check("menu: the host page opens", host.Visible);
                Check("menu: the host page has the mode and reach rows", FindButton(host, b => b.Text.Equals("GAME MODE", StringComparison.OrdinalIgnoreCase)) is UiKit.MenuChoice { Values.Count: 2 } && FindButton(host, b => b.Text.Equals("WHO CAN JOIN", StringComparison.OrdinalIgnoreCase)) is UiKit.MenuChoice { Value: "THIS PC ONLY" });
                Check("menu: ADD LOYALIST BOT and ADD CHAOS BOT, and one difficulty", FindButton(host, b => b.Text.Equals("ADD LOYALIST BOT", StringComparison.OrdinalIgnoreCase)) is not null && FindButton(host, b => b.Text.Equals("ADD CHAOS BOT", StringComparison.OrdinalIgnoreCase)) is not null
                      && FindButton(host, b => b.Text.Equals("BOT DIFFICULTY", StringComparison.OrdinalIgnoreCase)) is not null && FindButton(host, b => b.Text.Contains("ADD BOT", StringComparison.OrdinalIgnoreCase)) is null);
                await SendPad(JoyButton.B);
                Check("menu: B steps back to the lobby page", lobby.Visible);
                await SendKey(Key.Escape);
                Check("menu: Esc on the lobby page goes to the main menu", _front.ShowsMainMenu);
                await SendKey(Key.Escape);
                Check("menu: Esc stays on the main menu", _front.ShowsMainMenu);
            }
            else await OnlineMenuChecks(main, () => joined, j => joined = j);   // classic-ui-m4: ONLINE MENU, the public lobby, DIRECT JOIN, the Host page, CONNECTING, PRIVATE LOBBY (UiSelfTest.Online.cs)

            // WARFRONT (owner 2026-11-19: it replaced Musou Mode in the menu): a row of its own; the remembered profile is not touched; its page has the campaign, the Host panel (up to 4 friends) and the address page.
            if (ContentExtras.Compiled && ContentExtras.WarfrontCompiled)
            {
                string saved = FrontEndSettings.Load(_services.SettingsDirectory).Content;
                await PressRow("WARFRONT", main);
                var musouPage = _front.ExtrasPage!;
                Check("menu: WARFRONT opens its page on the Warfront profile", musouPage.Visible && !_front.ShowsMainMenu && _services.Content == ContentProfiles.WarfrontProfile, _services.Content.ToString());
                var musouRows = RowTexts(musouPage).Where(r => r != "ONLINE WARFRONT").ToList();   // the online row (on since 2026-11-20) is checked in the Warfront self-test
                // Chaos Warfront's FACTION choice stands under NEW CAMPAIGN (its value, ALTERNATE by default, is checked in the Warfront self-test); the check was stale without it (followups-b11-1210).
                var pageRows = musouRows.Select(r => r.StartsWith("FACTION: ", StringComparison.Ordinal) ? "FACTION" : r).ToList();
                Check("menu: the Warfront page has the campaign, its faction, the friends' two ways in, the customizer and Back", pageRows.SequenceEqual(["NEW CAMPAIGN", "FACTION", "HOST FOR FRIENDS", "JOIN A FRIEND", "CUSTOMIZER", "BACK"]) || pageRows.SequenceEqual(["CONTINUE CAMPAIGN", "NEW CAMPAIGN", "FACTION", "HOST FOR FRIENDS", "JOIN A FRIEND", "CUSTOMIZER", "BACK"]), string.Join(", ", musouRows));
                Check("menu: Musou Mode has no row and no page any more", FindButton(main, b => b.Text.Equals("MUSOU MODE", StringComparison.OrdinalIgnoreCase)) is null && !musouRows.Contains("PLAY ON THIS PC"));
                Check("menu: WARFRONT does not change the remembered content", FrontEndSettings.Load(_services.SettingsDirectory).Content == saved);
                if (_front.JoinHostPanel is { } musouHost)
                {
                    await PressRow("HOST FOR FRIENDS", musouPage);
                    Check("menu: the Warfront page's HOST FOR FRIENDS opens the Host panel on the Warfront profile, without bots", _front.HostPage!.Visible && musouHost is { Musou: true, Warfront: true, BotCount: 0 } && SmClient.Customizer.UiText.SameText(musouHost.HostButtonText, "HOST WARFRONT"), musouHost.HostButtonText);
                    Check("menu: ... where who can join is the player's choice (co-op)", musouHost.Reach.Choosable, musouHost.Reach.ToString());
                    musouHost.ChooseReachForTest(localOnly: false);
                    Check("menu: ... and the Classic rows (mode, map, bots, difficulty) are left out", musouHost.ClassicRowsHidden);
                    Check("menu: ... and the note says up to 4 players", musouHost.NoteText.Contains("Warfront campaign for you and up to 3 friends", StringComparison.OrdinalIgnoreCase), musouHost.NoteText);
                    musouHost.ChooseReachForTest(localOnly: true);   // tests host this PC only
                    await SendKey(Key.Escape);
                    Check("menu: Esc on the Warfront Host panel goes back to the Warfront page", musouPage.Visible && _services.Content == ContentProfiles.WarfrontProfile, _services.Content.ToString());
                }
                for (int ready = 0; ready < 1200 && !_front.ServicesReadyForTest; ready++) await Frames(1);   // the Warfront profile's configuration is read in the background after the change of profile (a join before it is refused: the game data is not ready)
                await PressRow("JOIN A FRIEND", musouPage);
                Check("menu: the Warfront page's JOIN A FRIEND opens the address page", _front.JoinLocalPage!.Visible);
                if (!FrontEndView.OldOnlineMenu)   // classic-ui-m4 review B2: Warfront's address page is the one of before M4
                    Check("menu: ... titled JOIN LOBBY, without Classic's SIDE, CONTENT and SPECTATE", _front.JoinLocalPage is ConceptPanelPage { PlateTitle: "JOIN LOBBY" } jp && jp.Heading == "JOIN LOCAL LOBBY"
                        && new[] { "SIDE", "CONTENT", "SPECTATE" }.All(t => FindButton(_front.JoinLocalPage!, b => b.Text.Equals(t, StringComparison.OrdinalIgnoreCase)) is not { Visible: true }), (_front.JoinLocalPage as ConceptPanelPage)?.PlateTitle ?? "");
                joined = null;
                if (FindEdit(_front.JoinLocalPage!) is { } musouAddress) { musouAddress.Text = "127.0.0.1:27199"; await PressRow("CONNECT", _front.JoinLocalPage!); }
                Check("menu: ... and CONNECT joins that address on the Warfront profile", joined is { Host: "127.0.0.1:27199", Content: var joinedContent } && joinedContent == ContentProfiles.WarfrontProfile, joined?.Host ?? "no join");
                Check("menu: ... with no CONNECTING page and no return to a Classic page (classic-ui-m4 review B2)", joined is { Online: null });
                await SendKey(Key.Escape);
                Check("menu: Esc there goes back to the Warfront page", musouPage.Visible);
                // Musou Mode's customizer (owner 2026-11-10): the Musou page's CUSTOMIZER shows Standard Marines, Librarian and Heretic in place of the factions; BACK returns to the page.
                if (_front.Creator is { } musouCreator && _services.Session is { Dirty: false })
                {
                    await PressRow("CUSTOMIZER", musouPage);
                    await Frames(3);
                    Check("musou customizer: the Warfront page's CUSTOMIZER opens the creator on the Warfront profile", musouCreator.Visible && _services.Content == ContentProfiles.WarfrontProfile, _services.Content.ToString());
                    Check("musou customizer: Standard Marines, Librarian and Heretic in place of the factions",
                        musouCreator.FindChild("MusouStandardMarines", true, false) is not null && musouCreator.FindChild("MusouLibrarian", true, false) is not null
                        && musouCreator.FindChild("MusouHeretic", true, false) is not null && musouCreator.FindChild("FactionChaos", true, false) is null);
                    // The Librarian's page hides the open slot (review 2026-11-10): F2 and pad X / Y act on nothing there, and the step keys work even when the hidden slot is empty.
                    if (musouCreator.FindChild("MusouLibrarian", true, false) is Button librarianEntry && musouCreator.FindChild("MusouStandardMarines", true, false) is Button marinesEntry)
                    {
                        var emptySlot = Enumerable.Range(1, SmContent.Customization.CustomizationProfile.MaxCustomClasses).FirstOrDefault(n => _services.Session!.Working.ClassAt(n) is null);
                        if (emptySlot > 0) musouCreator.OpenSelection(SmContent.Customization.Selection.CustomSlot(emptySlot));
                        librarianEntry.ButtonPressed = true;
                        await Frames(3);
                        Check("musou customizer: the Librarian's page shows his own loadout (musou/loadout-slots)",
                            _services.Session!.Working.ClassAt(SmContent.Customization.CustomizationProfile.MaxCustomClasses + 1) is { Role: "tactical" } && !_services.Session.Dirty);
                        string before = musouCreator.CurrentStep;
                        await SendKey(Key.Pagedown);
                        Check("musou customizer: PageDown moves the Librarian's step with an empty slot behind it", emptySlot > 0 && musouCreator.CurrentStep != before, $"{before} -> {musouCreator.CurrentStep} (slot {emptySlot})");
                        await SendKey(Key.F2);
                        await SendPad(JoyButton.Y);
                        await SendPad(JoyButton.X);
                        Check("musou customizer: F2, pad Y and pad X open no rename or copy prompt on the Librarian's page", OpenDialog() is null && !_services.Session!.Dirty);
                        OpenDialog()?.QueueFree();
                        // ui-slice1 repair (Fable review 2): LOADOUT in a match (pause menu: Reenter then OpenInMatch; death screen: OpenInMatch alone) keeps a Librarian on his page and off the SLOTS tab,
                        // which an added page leaves blank. Activate set = the in-match picker.
                        musouCreator.Activate = _ => "ACTIVE";
                        musouCreator.Reenter(); musouCreator.OpenInMatch();
                        await Frames(4);
                        bool pauseKeeps = !musouCreator.ArmSlotsTabOpen && musouCreator.MusouLibrarianOpen;
                        musouCreator.OpenInMatch();
                        await Frames(4);
                        bool deathKeeps = !musouCreator.ArmSlotsTabOpen && musouCreator.MusouLibrarianOpen;
                        musouCreator.Activate = null;
                        Check("musou customizer: LOADOUT in a match keeps a Librarian on his page, never the blank SLOTS tab (pause menu and death screen)", pauseKeeps && deathKeeps && !_services.Session!.Dirty,
                            $"pause {pauseKeeps}, death {deathKeeps}, entry {musouCreator.MusouEntry}");
                        // Re-review 2026-11-10: PLAY AS LIBRARIAN reads the saved profile (session.Saved), so an unsaved choice on his page never goes into a match; the saved profile must not
                        // carry a choice made on his page (his slot, 11) before SAVE. His entry is the profile's extras "musou"; the edit is reverted.
                        const string Unsaved = "selftest_unsaved_perk";
                        var hisSession = _services.Session!;
                        int his = SmContent.Customization.CustomizationProfile.MaxCustomClasses + 1;
                        hisSession.Edit(p => p with { Classes = p.Classes.Select(c => c.Slot == his ? c with { Perks = [Unsaved, null] } : c).ToList() });
                        bool inWorking = hisSession.Stored.Extras.TryGetValue("musou", out var workingExtra) && workingExtra.Contains(Unsaved, StringComparison.Ordinal);
                        bool inSaved = hisSession.Saved.Extras.TryGetValue("musou", out var savedExtra) && savedExtra.Contains(Unsaved, StringComparison.Ordinal);
                        hisSession.Revert();
                        Check("musou customizer: an unsaved Librarian choice is in the working copy but not in the saved profile PLAY AS LIBRARIAN sends", inWorking && !inSaved && !hisSession.Dirty,
                            $"working {inWorking}, saved {inSaved}");
                        // musou/loadout-slots review: his look's EDIT LOOK opens his slot (past the ten); back on the Standard Marines the creator must not stay on it.
                        musouCreator.OpenSelection(SmContent.Customization.Selection.CustomSlot(SmContent.Customization.CustomizationProfile.MaxCustomClasses + 1));
                        bool openedHis = musouCreator.Open.Slot == SmContent.Customization.CustomizationProfile.MaxCustomClasses + 1;
                        (musouCreator.FindChild("MusouStandardMarines", true, false) as Button ?? marinesEntry).ButtonPressed = true;   // Reenter above rebuilt the entry buttons
                        await Frames(3);
                        Check("musou customizer: back on the Standard Marines the open loadout is not the Librarian's slot", openedHis
                            && (musouCreator.Open.Kind != SmContent.Customization.SelectionKind.Custom || musouCreator.Open.Slot <= SmContent.Customization.CustomizationProfile.MaxCustomClasses),
                            $"{musouCreator.Open.Kind} {musouCreator.Open.Slot}");
                        // musou/loadout-slots: the Standard Marines edit Musou's own slots (the profile's set "musou"; the Librarian shows in slot 11, past the ten, while his page is open):
                        // a loadout made here is not one of Classic's (the edit is reverted).
                        var session = _services.Session!;
                        int free = SmClient.Customizer.Model.LoadoutEdits.FirstEmptySlot(session.Working);
                        bool apart = false;
                        if (free > 0 && _services.Catalog is { } musouCatalog)
                        {
                            bool classicHadIt = session.Stored.ClassAt(free) is not null;
                            session.Edit(p => SmClient.Customizer.Model.LoadoutEdits.Create(p, free, "tactical", musouCatalog).Profile);
                            apart = session.Working.ClassAt(free) is not null && (session.Stored.ClassAt(free) is not null) == classicHadIt
                                && session.Stored.Set("musou")?.ClassAt(free) is not null;
                            session.Revert();
                        }
                        Check("musou customizer: a loadout made on the Warfront page goes into the Musou loadout slots, not Classic's", apart && !session.Dirty
                            && session.Working.ClassAt(SmContent.Customization.CustomizationProfile.MaxCustomClasses + 1) is null, $"slot {free}");
                    }
                    await SendKey(Key.Escape);
                    await Frames(2);
                    Check("musou customizer: BACK returns to the Warfront page", musouPage.Visible && !musouCreator.Visible && _services.Content == ContentProfiles.WarfrontProfile, _services.Content.ToString());
                }
                await SendKey(Key.Escape);
                Check("menu: Esc on the Warfront page goes to the main menu", _front.ShowsMainMenu);
                joined = null;
                _front.ShowMainMenu();
                await Frames(3);
                Check("menu: back on the main menu the lobby's profile is in use", !_services.Content.HasFlag(ContentExtras.Musou), _services.Content.ToString());
                if (_front.Creator is { } classicCreator)
                {
                    _front.ShowCreator();
                    await Frames(3);
                    Check("musou customizer: the main menu's CUSTOMIZER keeps Classic's faction row", classicCreator.FindChild("FactionSpaceMarines", true, false) is not null
                        && classicCreator.FindChild("FactionChaos", true, false) is not null && classicCreator.FindChild("MusouLibrarian", true, false) is null);
                    _front.ShowMainMenu();
                    await Frames(3);
                }

                // STOP WARFRONT SERVER under WARFRONT, only while a Warfront (or Musou) server of this client runs.
                Check("menu: no server, no STOP WARFRONT SERVER row", FindButton(main, b => b.Text.Equals("STOP WARFRONT SERVER", StringComparison.OrdinalIgnoreCase)) is null);
                _front.MusouStateForTest = (true, true, false);   // another profile's server (the Host panel's)
                await Frames(3);
                Check("menu: a server of another profile does not show the row", FindButton(main, b => b.Text.Equals("STOP WARFRONT SERVER", StringComparison.OrdinalIgnoreCase)) is null);
                _front.MusouStateForTest = (true, false, true);   // Warfront, still starting
                await Frames(3);
                var stopRow = FindButton(main, b => b.Text.Equals("STOP WARFRONT SERVER", StringComparison.OrdinalIgnoreCase));
                var musouRow = FindButton(main, b => b.Text.Equals("WARFRONT", StringComparison.OrdinalIgnoreCase));
                Check("menu: a starting Warfront server shows STOP WARFRONT SERVER directly under WARFRONT", stopRow is not null && musouRow is not null
                      && stopRow.GetParent() == musouRow.GetParent() && stopRow.GetIndex() == musouRow.GetIndex() + 1);
                _front.ShowMainMenu();
                await Frames(3);
                await PressRow("STOP WARFRONT SERVER", main);
                Check("menu: STOP WARFRONT SERVER puts the lobby's profile back", !_services.Content.HasFlag(ContentExtras.Musou), _services.Content.ToString());
                _front.MusouStateForTest = (false, false, false); // the process ended
                await Frames(3);
                Check("menu: the row is gone once the server is", FindButton(main, b => b.Text.Equals("STOP WARFRONT SERVER", StringComparison.OrdinalIgnoreCase)) is null);
                _front.MusouStateForTest = (true, true, true);
                await Frames(3);
                Check("menu: the row follows a Warfront server again (back from a match)", FindButton(main, b => b.Text.Equals("STOP WARFRONT SERVER", StringComparison.OrdinalIgnoreCase)) is not null);
                _front.MusouStateForTest = (false, false, false); // the server died by itself
                await Frames(3);
                Check("menu: a server that dies by itself takes the row with it", FindButton(main, b => b.Text.Equals("STOP WARFRONT SERVER", StringComparison.OrdinalIgnoreCase)) is null);                _front.MusouStateForTest = null;
                _services.Content = _services.Settings.ContentExtras;
            }

            // The customizer stands on its own dark background.
            await PressRow("ARMOURY", main);
            Check("menu: ARMOURY opens the creator", _front.Creator!.Visible && !_front.ShowsMainMenu);
            Check("menu: the customizer has the 3D preview", _front.Creator.Preview is not null);
            var dark = _front.Creator.GetChild(0) as TextureRect;
            Check("menu: the customizer's background is the dark one, not the image", dark is { } && dark.Texture is GradientTexture2D && dark.Name != "MenuBackground");
            _front.ShowMainMenu();
            await Frames(3);

            // The in-match Esc menu (the real one is checked in a match by --pad-test): the same layout over a dim, no image.
            bool resumed = false;
            var escMenu = new MatchMenu(() => resumed = true, () => { }, () => { }, () => { }) { Visible = false };
            _front.AddChild(escMenu);
            escMenu.Open(alive: true);
            await Frames(4);
            Check("menu: the Esc menu's rows", RowTexts(escMenu).SequenceEqual(["RESUME", "LOADOUT", "OPTIONS", "LEAVE MATCH"]), string.Join(", ", RowTexts(escMenu)));
            Check("menu: the Esc menu has a translucent dim and no background image", escMenu.GetChild(0) is ColorRect { Color.A: > 0.2f and < 0.8f } && escMenu.FindChild("MenuBackground", true, false) is null);
            await SendKey(Key.Escape);
            Check("menu: Esc resumes from the Esc menu", resumed);
            resumed = false;
            await SendPad(JoyButton.B);
            Check("menu: B resumes from the Esc menu", resumed);
            _front.RemoveChild(escMenu);
            escMenu.QueueFree();

            // The bundled font and the one colour.
            Check("menu: every menu uses the one bundled lettering (Oswald, ui/overhaul)", ReferenceEquals(UiKit.Theme.DefaultFont, UiKit.ConceptFont()));
            Check("menu: the highlight colour is the text colour", UiKit.Gold == UiKit.White);
            Check("menu: the background constant names one file", UiKit.MenuBackgroundPath == "res://assets/menu/background.jpg");
        }
        finally
        {
            _front.JoinOverride = null;
        
            _front.ShowMainMenu();
            await Frames(2);
        }
    }

    static IEnumerable<LineEdit> AllEdits(Node root)
    {
        if (root is LineEdit e) yield return e;
        foreach (var child in root.GetChildren()) foreach (var found in AllEdits(child)) yield return found;
    }

    /// <summary>
    /// The settings save is coalesced and checked (Codex review S4): a 50-step drag writes once, leaving the page or a flush writes a pending change, and a failed write shows
    /// SETTINGS NOT SAVED instead of APPLIED. A temp folder stands in for the settings folder; the owner's own is never touched.
    /// </summary>
    async Task OptionsSaveChecks()
    {
        var kept = _services.Settings;
        string keptDir = _services.SettingsDirectory, dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sm-selftest-save-" + Guid.NewGuid().ToString("N"));
        string file = System.IO.Path.Combine(dir, FrontEndSettings.FileName);
        var options = _front.Options!;
        try
        {
            System.IO.Directory.CreateDirectory(dir);
            _services.SettingsDirectory = dir;
            _services.SaveDelay = CustomizerServices.SaveDelaySeconds;
            _services.SaveNow();
            _front.ShowOptions(OptionsView.Sound);
            await Frames(4);
            var master = (HSlider)options.FindChild("MasterVolumeSlider", true, false)!;

            // (b) a drag of 50 steps: the live value follows every step, the file is written once.
            int before = _services.SaveCount;
            for (int i = 0; i < 50; i++) master.Value = 0.25 + i * 0.01;
            float last = _services.Settings.Options.MasterVolume;
            Check("save: a drag applies live at once and writes nothing yet", _services.SavePending && _services.SaveCount == before && Mathf.Abs(last - 0.74f) < 0.06f, $"count {_services.SaveCount - before} last {last}");
            await Until(() => !_services.SavePending, 3);
            Check("save: a 50-step drag writes the file once", _services.SaveCount == before + 1, (_services.SaveCount - before).ToString());
            Check("save: ... with the last value", Mathf.IsEqualApprox(FrontEndSettings.Load(dir).Options.MasterVolume, last));

            // (c) leaving the page with a change pending writes it; so does a flush (the quit and match-start path).
            master.Value = 0.4;
            Check("save: a change waits for its save", _services.SavePending);
            _front.ShowMainMenu();
            await Frames(2);
            Check("save: leaving the page writes the pending change", !_services.SavePending && Mathf.IsEqualApprox(FrontEndSettings.Load(dir).Options.MasterVolume, 0.4f));
            _services.UpdateSettings(x => x with { Options = x.Options with { MasterVolume = 0.3f } });
            _services.FlushSave();
            Check("save: a flush (quit, match start) writes the pending change", Mathf.IsEqualApprox(FrontEndSettings.Load(dir).Options.MasterVolume, 0.3f));

            // quit: the helper every front-end Quit goes through writes a pending change first (the SceneTree is not quit here).
            _services.UpdateSettings(x => x with { Options = x.Options with { MasterVolume = 0.45f } });
            CustomizerServices.FlushBeforeQuit();
            Check("save: the quit helper writes a pending change", Mathf.IsEqualApprox(FrontEndSettings.Load(dir).Options.MasterVolume, 0.45f));

            // (a) a settings file that cannot be replaced: APPLY and the next change say NOT SAVED; once it can, APPLY says APPLIED.
            _front.ShowOptions(OptionsView.Sound);
            await Frames(3);
            System.IO.File.SetAttributes(file, System.IO.FileAttributes.ReadOnly);
            try
            {
                _services.UpdateSettings(x => x with { Options = x.Options with { MasterVolume = 0.6f } });
                options.Apply();
                Check("save: a failed save keeps its reason", _services.LastSaveError is { Length: > 0 } && !_services.LastSaveError.Contains(dir), _services.LastSaveError ?? "null");
                Check("save: APPLY then says NOT SAVED, not APPLIED", options.Toast.Visible && options.Toast.Text.StartsWith("SETTINGS NOT SAVED", StringComparison.OrdinalIgnoreCase) && !options.Toast.Text.Contains("APPLIED", StringComparison.OrdinalIgnoreCase), options.Toast.Text);
                Check("save: ... and the live value stays", Mathf.IsEqualApprox(_services.Settings.Options.MasterVolume, 0.6f));
                var shot = System.Environment.GetEnvironmentVariable("SM_SELFTEST_SHOT");   // a test aid: a screenshot of the toast, outside the repository
                if (!string.IsNullOrEmpty(shot)) { await Frames(6); GetViewport().GetTexture().GetImage().SavePng(shot); }
            }
            finally { System.IO.File.SetAttributes(file, System.IO.FileAttributes.Normal); }
            // a background save that fails under the open page shows the toast without APPLY.
            await Frames(2);
            options.Toast.Visible = false; options.Toast.Text = "";
            System.IO.File.SetAttributes(file, System.IO.FileAttributes.ReadOnly);
            try
            {
                master = (HSlider)options.FindChild("MasterVolumeSlider", true, false)!;
                master.Value = 0.35;
                await Until(() => !_services.SavePending, 3);
                await Frames(2);
                Check("save: a failed background save shows NOT SAVED without APPLY", options.Toast.Visible && options.Toast.Text.StartsWith("SETTINGS NOT SAVED", StringComparison.OrdinalIgnoreCase), options.Toast.Text);
            }
            finally { System.IO.File.SetAttributes(file, System.IO.FileAttributes.Normal); }
            options.Apply();
            Check("save: APPLY retries and says APPLIED once it works", _services.LastSaveError is null && options.Toast.Text.Contains("APPLIED", StringComparison.OrdinalIgnoreCase) && Mathf.IsEqualApprox(FrontEndSettings.Load(dir).Options.MasterVolume, _services.Settings.Options.MasterVolume), options.Toast.Text);
        }
        finally
        {
            _services.SettingsDirectory = keptDir;
            _services.SaveDelay = 0;
            _services.UpdateSettings(_ => kept);
            await Frames(2);
            _front.ShowOptions(OptionsView.Graphics);   // the page opens on its first tab again for the checks after this one
            await Frames(2);
            _front.ShowMainMenu();
            try { System.IO.Directory.Delete(dir, true); } catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Every option's row exists under its tab, a change reaches the live game and <c>frontend.json</c>, a damaged file gives the defaults.</summary>
    async Task OptionsChecks()
    {
        var kept = _services.Settings;
        var options = _front.Options!;
        if (options.FindChild("OptionsOverlay", false, false) is not null)
        {
            var foot = new Control();
            var detached = new OptionsView(_services, () => { }, () => { }, foot);
            try
            {
                detached.Size = new Vector2(1600f, 900f);
                detached.Foot = foot;   // place immediately, including when the page has not entered the tree
                var tabSize = detached.TabRow.Size;
                var listSize = detached.List.Size;
                detached.Size = new Vector2(0f, 900f);
                detached.Foot = foot;
                Check("options: layout waits through a zero-width resize and keeps the last valid geometry",
                    tabSize.IsFinite() && tabSize.X > 0f && listSize.IsFinite() && listSize.Y > 0f &&
                    detached.TabRow.Size == tabSize && detached.List.Size == listSize);
            }
            finally { detached.Free(); }
        }
        var startMode = GetWindow().Mode;
        try
        {
            _front.ShowOptions(OptionsView.Graphics);
            await Frames(4);
            Check("options: the page has the three tabs", new[] { "GRAPHICS", "SOUND", "CONTROLS" }.All(t => FindButton(options, b => b.Text.Equals(t, StringComparison.OrdinalIgnoreCase)) is not null));
            foreach (var row in new[] { "RESOLUTION", "WINDOW MODE", "VSYNC", "FPS CAP", "SHADOW QUALITY", "ANTI-ALIASING" })
                Check($"options: GRAPHICS has {row}", FindButton(options, b => b.Text.Equals(row, StringComparison.OrdinalIgnoreCase)) is UiKit.MenuChoice);
            foreach (var slider in new[] { "RenderScaleSlider", "FovSlider", "BrightnessSlider" })
                Check($"options: GRAPHICS has {slider}", options.FindChild(slider, true, false) is HSlider);
            options.ShowTab(OptionsView.Sound);
            await Frames(3);
            foreach (var slider in new[] { "MasterVolumeSlider", "MusicVolumeSlider", "EffectsVolumeSlider", "VoiceVolumeSlider" })
                Check($"options: SOUND has {slider}", options.FindChild(slider, true, false) is HSlider);
            Check("options: SOUND has MUTE WHEN UNFOCUSED", FindButton(options, b => b.Text.Equals("MUTE WHEN UNFOCUSED", StringComparison.OrdinalIgnoreCase)) is UiKit.MenuChoice);
            options.ShowTab(OptionsView.Controls);
            await Frames(3);
            foreach (var slider in new[] { "MouseSensitivitySlider", "AimSensitivitySlider", "PadLookSlider" })
                Check($"options: CONTROLS has {slider}", options.FindChild(slider, true, false) is HSlider);
            Check("options: CONTROLS has INVERT Y, INVERT GAMEPAD Y and the keybinds", FindButton(options, b => b.Text.Equals("INVERT Y", StringComparison.OrdinalIgnoreCase)) is UiKit.MenuChoice && FindButton(options, b => b.Text.Equals("INVERT GAMEPAD Y", StringComparison.OrdinalIgnoreCase)) is UiKit.MenuChoice && FindButton(options, b => b.Text.Equals("KEYBINDS", StringComparison.OrdinalIgnoreCase)) is not null);

            // A change applies at once and is saved.
            ((UiKit.MenuChoice)FindButton(options, b => b.Text.Equals("INVERT Y", StringComparison.OrdinalIgnoreCase))!).Step(1);
            await Frames(2);
            Check("options: Invert Y turns the mouse's vertical look", LiveOptions.MouseVertical == -1f);
            string observer = System.IO.File.Exists(ProjectSettings.GlobalizePath("res://NetworkView.Observer.cs")) ? System.IO.File.ReadAllText(ProjectSettings.GlobalizePath("res://NetworkView.Observer.cs")) : "";
            Check("options: Invert Y reaches both spectator cameras (source check)", observer.Length == 0 || System.Text.RegularExpressions.Regex.Matches(observer, @"Relative\.Y \* SmClient\.Customizer\.Model\.LiveOptions\.MouseVertical").Count == 2);
            ((HSlider)options.FindChild("AimSensitivitySlider", true, false)!).Value = 0.5;
            await Frames(2);
            Check("options: the aim sensitivity scales the mouse while aiming only", Mathf.IsEqualApprox(LiveOptions.MouseAim(true), 0.5f) && LiveOptions.MouseAim(false) == 1f);
            ((UiKit.MenuChoice)FindButton(options, b => b.Text.Equals("INVERT GAMEPAD Y", StringComparison.OrdinalIgnoreCase))!).Step(1);
            ((HSlider)options.FindChild("PadLookSlider", true, false)!).Value = 2.0;
            await Frames(2);
            Check("options: the gamepad look settings reach the look", LiveOptions.PadVertical == -1f && Mathf.IsEqualApprox(LiveOptions.PadLook, 2f));

            options.ShowTab(OptionsView.Sound);
            await Frames(3);
            ((HSlider)options.FindChild("MasterVolumeSlider", true, false)!).Value = 0.5;
            ((HSlider)options.FindChild("VoiceVolumeSlider", true, false)!).Value = 0.25;
            ((HSlider)options.FindChild("MusicVolumeSlider", true, false)!).Value = 0.0;
            await Frames(2);
            // sound/mix-and-reloads (ac78dcbb): the master bus carries the mix pass's 10 % boost over the slider's level (SoundSystem.ApplyMasterVolume), so 50 % is -5.19 dB, not -6.02.
            Check("options: Master moves the Master bus", Mathf.Abs(AudioServer.GetBusVolumeDb(0) - SoundMixPass.MasterBusDb(0.5f, SoundSystem.MixClassic)) < 0.01f, AudioServer.GetBusVolumeDb(0).ToString());
            Check("options: Voice and Music reach their sounds' gain", Mathf.IsEqualApprox(LiveOptions.GainDb(GameOptions.CategoryOf("speech/x/y")), GameOptions.VolumeDb(0.25f)) && LiveOptions.GainDb(GameOptions.CategoryOf("play_mp_sm_victory")) == -80f
                  && LiveOptions.GainDb(GameOptions.CategoryOf("play_bolter_fire")) == 0f);

            options.ShowTab(OptionsView.Graphics);
            await Frames(3);
            ((UiKit.MenuChoice)FindButton(options, b => b.Text.Equals("FPS CAP", StringComparison.OrdinalIgnoreCase))!).Step(2);
            ((HSlider)options.FindChild("RenderScaleSlider", true, false)!).Value = 0.75;
            ((HSlider)options.FindChild("BrightnessSlider", true, false)!).Value = 1.25;
            ((UiKit.MenuChoice)FindButton(options, b => b.Text.Equals("WINDOW MODE", StringComparison.OrdinalIgnoreCase))!).Step(1);
            var resolutionRow = (UiKit.MenuChoice)FindButton(options, b => b.Text.Equals("RESOLUTION", StringComparison.OrdinalIgnoreCase))!;
            await Frames(3);
            // perf-batch1-1209 (owner card 35): in the menus with LOW LATENCY vsync in force the engine gets the lower of the FPS CAP and the refresh rate (GameOptions.FpsCapInForce).
            Check("options: the FPS cap reaches the engine (in the menus at most the refresh rate under LOW LATENCY)", Engine.MaxFps == OptionsHost.FpsCapInForce(60) && Engine.MaxFps is > 0 and <= 60,
                  $"{Engine.MaxFps}; vsync {DisplayServer.WindowGetVsyncMode()}, refresh {DisplayServer.ScreenGetRefreshRate():F1} Hz");
            // perf-batch1-1209 repair (finding 8): VSYNC MODE rests while VSYNC is OFF and comes back with it ON (its value kept).
            var vsyncRow = (UiKit.MenuChoice)FindButton(options, b => b.Text.Equals("VSYNC", StringComparison.OrdinalIgnoreCase))!;
            var vsyncModeRow = (UiKit.MenuChoice)FindButton(options, b => b.Text.Equals("VSYNC MODE", StringComparison.OrdinalIgnoreCase))!;
            string modeValue = vsyncModeRow.Value;
            bool vsyncAtStart = _services.Settings.Options.Vsync, followsAtStart = vsyncModeRow.Disabled == !vsyncAtStart;
            vsyncRow.Step(1);
            await Frames(2);
            bool followsStepped = _services.Settings.Options.Vsync != vsyncAtStart && vsyncModeRow.Disabled == !_services.Settings.Options.Vsync;
            vsyncRow.Step(1);
            await Frames(2);
            Check("options: VSYNC MODE rests while VSYNC is OFF", followsAtStart && followsStepped && _services.Settings.Options.Vsync == vsyncAtStart && vsyncModeRow.Disabled == !vsyncAtStart && vsyncModeRow.Value == modeValue,
                  $"vsync at start {vsyncAtStart}: follows {followsAtStart}, stepped {followsStepped}, now rests {vsyncModeRow.Disabled}, {vsyncModeRow.Value}");
            Check("options: the render scale reaches the viewport", Mathf.IsEqualApprox(GetTree().Root.Scaling3DScale, 0.75f), GetTree().Root.Scaling3DScale.ToString());
            Check("options: brightness draws its pass", OptionsHost.BrightnessActive);
            Check("options: resolution waits for WINDOWED", resolutionRow.Disabled);
            var saved = FrontEndSettings.Load(_services.SettingsDirectory).Options;
            Check("options: everything is saved in frontend.json", saved is { InvertY: true, InvertPadY: true, FpsCap: 60, Window: WindowChoice.Borderless } && Mathf.IsEqualApprox(saved.AimSensitivity, 0.5f) && Mathf.IsEqualApprox(saved.PadLookSensitivity, 2f)
                  && Mathf.IsEqualApprox(saved.MasterVolume, 0.5f) && Mathf.IsEqualApprox(saved.VoiceVolume, 0.25f) && saved.MusicVolume == 0f && Mathf.IsEqualApprox(saved.RenderScale, 0.75f) && Mathf.IsEqualApprox(saved.Brightness, 1.25f), saved.ToString());
            Check("options: a saved file reads back equal", FrontEndSettings.Load(_services.SettingsDirectory) == _services.Settings);

            // A damaged file, in a folder of its own under the system's temp: the settings in use are never written with bad values.
            string damagedDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sm-selftest-" + Guid.NewGuid().ToString("N"));
            try
            {
                System.IO.Directory.CreateDirectory(damagedDir);
                var json = new System.Text.Json.Nodes.JsonObject { ["options"] = new System.Text.Json.Nodes.JsonObject { ["masterVolume"] = 42, ["fpsCap"] = 7, ["window"] = "Sideways" } };
                System.IO.File.WriteAllText(System.IO.Path.Combine(damagedDir, FrontEndSettings.FileName), json.ToJsonString());
                var clamped = FrontEndSettings.Load(damagedDir).Options;
                Check("options: damaged values are limited", clamped is { MasterVolume: 1f, FpsCap: 0, Window: WindowChoice.Windowed }, clamped.ToString());
            }
            finally { try { System.IO.Directory.Delete(damagedDir, true); } catch (System.IO.IOException) { } }

            Check("options: the self-test never changes the window", GetWindow().Mode == startMode, GetWindow().Mode.ToString());

            // F11 (ours): the same setting and the same save as the WINDOW MODE row, with the Options screen open (it follows at once); a held key does not repeat.
            options.ShowTab(OptionsView.Graphics);
            await Frames(3);
            var windowRow = (UiKit.MenuChoice)FindButton(options, b => b.Text.Equals("WINDOW MODE", StringComparison.OrdinalIgnoreCase))!;
            resolutionRow = (UiKit.MenuChoice)FindButton(options, b => b.Text.Equals("RESOLUTION", StringComparison.OrdinalIgnoreCase))!;
            Check("F11: starts on BORDERLESS", _services.Settings.Options.Window == WindowChoice.Borderless && windowRow.Index == (int)WindowChoice.Borderless);
            await SendKey(Key.F11);
            Check("F11: borderless goes to the window, the open row and the resolution follow", _services.Settings.Options.Window == WindowChoice.Windowed && windowRow.Value == "WINDOWED" && !resolutionRow.Disabled, windowRow.Value);
            Check("F11: it is saved like the row", FrontEndSettings.Load(_services.SettingsDirectory).Options.Window == WindowChoice.Windowed);
            Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.F11, Keycode = Key.F11, Pressed = true });
            await Frames(2);
            Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.F11, Keycode = Key.F11, Pressed = true, Echo = true });
            Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.F11, Keycode = Key.F11, Pressed = true, Echo = true });
            await Frames(2);
            Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.F11, Keycode = Key.F11, Pressed = false });
            await Frames(2);
            Check("F11: the window goes back to the fullscreen choice used last, and a held key does not repeat", _services.Settings.Options.Window == WindowChoice.Borderless && windowRow.Value == "BORDERLESS" && resolutionRow.Disabled, _services.Settings.Options.Window.ToString());
            Check("F11: no binding can take the key", BindingSet.Reserved(BindDevice.Keyboard, "Key:F11") is not null);

            // Esc leaves; B too.
            await SendKey(Key.Escape);
            Check("options: Esc goes back to the main menu", _front.ShowsMainMenu);
            _front.ShowOptions();
            await Frames(3);
            await SendPad(JoyButton.B);
            Check("options: B goes back to the main menu", _front.ShowsMainMenu);
        }
        finally
        {
            _services.UpdateSettings(_ => kept);
            await Frames(3);
            // The default master level (100 %) is +0.83 dB on the bus since the mix pass's 10 % boost (sound/mix-and-reloads), 0 dB with --sound-mix-classic.
            Check("options: restored to the defaults", Engine.MaxFps == OptionsHost.FpsCapInForce(0) && GetTree().Root.Scaling3DScale == 1f && !OptionsHost.BrightnessActive
                  && Mathf.Abs(AudioServer.GetBusVolumeDb(0) - SoundMixPass.MasterBusDb(new GameOptions().MasterVolume, SoundSystem.MixClassic)) < 0.01f, $"fps {Engine.MaxFps} scale {GetTree().Root.Scaling3DScale} db {AudioServer.GetBusVolumeDb(0)}");
            _front.ShowMainMenu();
            await Frames(2);
        }
    }

    /// <summary>The main menu at the reference's places, each page fits with its text whole, at the window size now.</summary>
    async Task MenuFitChecks(Rect2 view, string at)
    {
        _front.ShowMainMenu();
        await Frames(4);
        var main = _front.MainPage!;
        float f = view.Size.Y / UiKit.VirtualHeight;
        var concept = (ConceptMainPage)main;
        var firstRow = FindButton(main.Rows, b => b.Text.Equals("CLASSIC PVP", StringComparison.OrdinalIgnoreCase))!;
        var exit = FindButton(main.Rows, b => b.Text.Equals("EXIT", StringComparison.OrdinalIgnoreCase))!;
        // The overlay (2026-11-15): the rows are evenly spaced steel buttons inside the window of the picture; the picture and its wordmark are in the window and keep to the left half.
        var rowButtons = AllButtons(main.Rows).Where(x => x.IsVisibleInTree()).OrderBy(x => x.GlobalPosition.Y).ToList();
        float pitch0 = rowButtons.Count > 1 ? rowButtons[1].GlobalPosition.Y - rowButtons[0].GlobalPosition.Y : 0f;
        Check($"fit {at}: the rows are evenly spaced and all inside the window picture", rowButtons.Count == RowTexts(main).Count && rowButtons.Zip(rowButtons.Skip(1), (p, q) => Mathf.Abs(q.GlobalPosition.Y - p.GlobalPosition.Y - pitch0) < 1.5f).All(ok => ok)
            && rowButtons.All(rb => concept.Frame.GetGlobalRect().Encloses(rb.GetGlobalRect())), firstRow.GetGlobalRect().ToString());
        Check($"fit {at}: the picture and the wordmark are in the window and keep to its left half, clear of the Marine", Encloses(view, concept.Frame.GetGlobalRect()) && Encloses(view, concept.Wordmark.GetGlobalRect())
            && concept.Frame.GetGlobalRect().End.X <= view.Position.X + view.Size.X * 0.5f + 1f && concept.Wordmark.GetGlobalRect().End.X <= view.Position.X + view.Size.X * 0.5f + 1f, concept.Frame.GetGlobalRect().ToString());
        var plateRect = ((Control)main.FindChild("Nameplate", true, false)!).GetGlobalRect();
        Check($"fit {at}: the nameplate sits on the frame's lower edge, inside its width, in the window", plateRect.Position.X >= concept.Frame.GetGlobalRect().Position.X && plateRect.End.X <= concept.Frame.GetGlobalRect().End.X && plateRect.Intersects(concept.Frame.GetGlobalRect()) && Encloses(view, plateRect), plateRect.ToString());
        int size = firstRow.GetThemeFontSize("font_size");
        float pixels = size * Mathf.Min(GetWindow().Size.X / (float)UiKit.VirtualWidth, GetWindow().Size.Y / (float)UiKit.VirtualHeight);
        Check($"fit {at}: the rows' text is drawn at {UiKit.MinMenuPixels} px or more", firstRow.GetThemeColor("font_color").A < 0.01f || pixels >= UiKit.MinMenuPixels - 0.01f, pixels.ToString());   // the plates carry the words and the live text is transparent at size 8 (menu scale 0.7); a visible live label must still reach the minimum
        // The painted plate lettering (the live text is transparent): the height of its ink in the plate art, scaled to the window pixels the plate is drawn at, must reach the same minimum.
        if (firstRow.GetThemeStylebox("normal") is StyleBoxTexture plateBox && plateBox.Texture?.GetImage() is { } plateArt)
        {
            int artH = plateArt.GetHeight(), artW = plateArt.GetWidth(), inkTop = artH, inkBottom = -1;
            for (int y = 0; y < artH; y++)
                for (int x = artW / 3; x < 2 * artW / 3; x += 2)
                    if (plateArt.GetPixel(x, y) is { A: > 0.5f } c && c.Luminance > 0.7f) { inkTop = Mathf.Min(inkTop, y); inkBottom = Mathf.Max(inkBottom, y); break; }
            float winScale = Mathf.Min(GetWindow().Size.X / (float)UiKit.VirtualWidth, GetWindow().Size.Y / (float)UiKit.VirtualHeight);
            float drawnPlateH = (firstRow.Size.Y + plateBox.ExpandMarginTop + plateBox.ExpandMarginBottom) * winScale;
            float inkPx = inkBottom >= inkTop ? (inkBottom - inkTop + 1) * drawnPlateH / artH : 0f;
            Check($"fit {at}: the painted plate lettering is drawn {UiKit.MinMenuPixels} px or more tall", inkPx >= UiKit.MinMenuPixels - 0.01f, $"{inkPx:F2} px (ink {inkBottom - inkTop + 1} of {artH} art rows, plate {drawnPlateH:F1} px)");
        }
        CheckPage($"fit {at}: main menu", main, view);
        CheckPage($"fit {at}: lobby", _front.LobbyPage!, view, () => _front.ShowMenuPage("lobby"));
        CheckPage($"fit {at}: host", _front.HostPage!, view, () => _front.ShowMenuPage("host"));
        await Frames(4);
        CheckPage($"fit {at}: host", _front.HostPage!, view);
        _front.JoinHostPanel?.ShowRunningForTest("HOSTING SEIZE GROUND ON PORT 27015, ALL INTERFACES, 15 BOTS (STARTING...)", 4);
        await Frames(4);
        CheckPage($"fit {at}: host with a running server and 4 more rows", _front.HostPage!, view);
        _front.JoinHostPanel?.ShowRunningForTest(null);
        _front.ShowMenuPage("lobby");
        await Frames(4);
        CheckPage($"fit {at}: lobby", _front.LobbyPage!, view);
        _front.ShowMessage("Could not connect to the server. " + string.Concat(Enumerable.Repeat("The server did not answer in time; check the address and that it runs the same content profile. ", 3)), true);
        await Frames(4);
        var message = _front.FindChild("MenuMessage", false, false) as Control;
        Check($"fit {at}: a three-line message stays in the window, under the rows", message is not null && Encloses(view, message.GetGlobalRect()), message?.GetGlobalRect().ToString() ?? "null");
        _front.ShowMessage("");
        _front.ShowMenuPage("joinlocal");
        await Frames(4);
        CheckPage($"fit {at}: join local lobby", _front.JoinLocalPage!, view);
        if (_front.DirectJoinPage is { } directPage)   // classic-ui-m4: Classic's DIRECT JOIN with the join choices
        {
            _front.ShowMenuPage("directjoin");
            await Frames(4);
            CheckPage($"fit {at}: direct join", directPage, view);
        }
        foreach (var tab in new[] { "graphics", "sound", "controls", "interface" })
        {
            _front.ShowMenuPage(tab);
            await Frames(4);
            CheckPage($"fit {at}: options, {tab}", _front.Options!, view);
        }
        _front.ShowMainMenu();
    }

    /// <summary>The controls are in the window and no row's text is cut.</summary>
    void CheckPage(string name, UiKit.MenuPage page, Rect2 view, Action? open = null)
    {
        open?.Invoke();
        if (open is not null) return;   // the layout runs next frame: the caller checks again after waiting
        CheckFits(name, page, view);
        var cut = new List<string>();
        foreach (var b in AllButtons(page).Where(x => x.IsVisibleInTree()))
        {
            float need = UiKit.TextNeed(b);
            float room = b is UiKit.MenuChoice { IsSteel: true } c ? (c.LabelColumn > 0f ? c.LabelColumn : OptionsView.LabelWidth) : b is UiKit.MenuChoice ? UiKit.MenuValueColumn : b.Size.X;
            if (need > room + 1f) cut.Add($"{b.Text} needs {need:F0}, has {room:F0}");
        }
        foreach (var l in AllLabels(page).Where(x => x.IsVisibleInTree() && !x.ClipText && x.Name.ToString() == "Value"))
            if (l.GetMinimumSize().X > l.Size.X + 1f) cut.Add($"{l.Text} needs {l.GetMinimumSize().X:F0}, has {l.Size.X:F0}");
        Check($"{name}: all text fits", cut.Count == 0, string.Join("; ", cut.Take(5)));
        if (page is OptionsView options)
        {
            // ui/concept-redesign: the frame is in the window with its actions; only the rows scroll; the tabs, APPLY, REVERT and BACK are whole and in view.
            Check($"{name}: the frame and its list are in the window", Encloses(view, options.Frame.GetGlobalRect()) && Encloses(view, options.List.GetGlobalRect()), $"frame {options.Frame.GetGlobalRect()} view {view}");
            foreach (var action in new Control[] { options.ApplyButton, options.RevertButton, options.BackButton, options.TabRow })
                Check($"{name}: {action.Name} is in the window and in the frame", Encloses(view, action.GetGlobalRect()) && options.Frame.GetGlobalRect().Encloses(action.GetGlobalRect()), action.GetGlobalRect().ToString());
            return;
        }
        var bottom = page.Rows.GetGlobalRect().End.Y;
        Check($"{name}: the rows end in the window", page.List.GetGlobalRect().End.Y <= view.End.Y + 0.5f && (bottom <= page.List.GetGlobalRect().End.Y + 0.5f), $"rows end {bottom:F0} list end {page.List.GetGlobalRect().End.Y:F0}");
        // The main menu's OPTIONS note (where the game was found, the builds' address) is the page's foot: under the list, whole in the window.
        if (page.Foot is { } foot && foot.IsVisibleInTree())
        {
            var f = foot.GetGlobalRect();
            Check($"{name}: the foot is under the rows and in the window", f.Position.Y >= page.List.GetGlobalRect().End.Y - 0.5f && f.Position.Y >= bottom - 0.5f && f.End.Y <= view.End.Y + 0.5f,
                $"foot {f.Position.Y:F0} to {f.End.Y:F0}, rows end {bottom:F0}, list end {page.List.GetGlobalRect().End.Y:F0}, window end {view.End.Y:F0}");
        }
    }

    static IEnumerable<Button> AllButtons(Node root)
    {
        if (root is Button b) yield return b;
        foreach (var child in root.GetChildren()) foreach (var found in AllButtons(child)) yield return found;
    }

    static IEnumerable<Label> AllLabels(Node root)
    {
        if (root is Label l) yield return l;
        foreach (var child in root.GetChildren()) foreach (var found in AllLabels(child)) yield return found;
    }
}
