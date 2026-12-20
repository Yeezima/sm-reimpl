using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmClient.Looks;
using SmNet;
using SmSim;

namespace SmClient;

/// <summary>
/// Death screen redesign (lead 43; owner brief and answers 2026-12-01, plan of record revision 2): the wiring of the Classic death screen.
/// <list type="bullet">
/// <item>M1: <see cref="DeathScreenView"/> places SLAIN, the countdown, the panel and its footer in one coordinate system; the "[class] accepted: applies when you respawn" line and the 4 s
/// "You are now playing X" line are gone with nothing in their place; the death texts hide while the Tab scoreboard is up.</item>
/// <item>M2: <see cref="DeathFade"/>, the black layer of the respawn transition.</item>
/// <item>M3: the killer panel from what the client already knows (name, emblem, side and class, the killing blow), frozen at the kill's receipt (<see cref="DeathCard"/>); the compact panels.</item>
/// <item>M4 (protocol 96): the server's <see cref="KillInfo"/> for the own death fills the frozen card's vitals, perk and distance rows (matched by the kill's sequence), whether it arrives
/// before or after the kill entry; until it arrives those rows are not drawn (never placeholders).</item>
/// <item>M3b (owner rounds 5 and 6: copy the original layout): Classic Faithful and Extended show the original's layout (<see cref="ClassicDeathScreenView"/>): the spawn list at the left with its timers
/// (<see cref="SpawnListRules"/>), the killer card at the right, the ARMORY button at the bottom right, nothing in the centre, and the world grey while dead. The M1-M3 panel
/// (<see cref="DeathScreenView"/>) is no longer shown in Classic; the class stays for added content (Warfront's fallen screen draws its frame with it).</item>
/// </list>
/// Switches: <c>--old-death-screen</c> (everything as before: KILLED, the old hint label and its lines, no panel, no fade), <c>--no-killer-panel</c> (the panel shows only its footer),
/// <c>--no-death-fade</c>, <c>--no-death-grey</c> (M3b: the world keeps its colours). Test aid: <c>--death-screen-demo &lt;prefix&gt;</c> (made-up cards, one screenshot each; placeholder demonstration).
/// Added content with its own death presentation (Musou Mode; Warfront) claims the death through <see cref="ExtrasDeathScreen"/>: the core then keeps today's lines there and draws none of this.
/// </summary>
public partial class NetworkView
{
    static readonly string[] DeathArgs = OS.GetCmdlineUserArgs();
    /// <summary><c>--old-death-screen</c>: today's death screen exactly (KILLED, RESPAWN IN, the hint label with its accepted and respawned lines; no panel, no fade).</summary>
    static bool OldDeathScreen => DeathArgs.Contains("--old-death-screen");
    /// <summary><c>--old-death-positions</c>: the Classic screen's spawn list and killer card at the original's places (before the owner's alignment and centring of 2026-12-05).</summary>
    static bool OldDeathPositions => DeathArgs.Contains("--old-death-positions");
    /// <summary>The mouse on the Classic death screen (owner 2026-12-05: the cursor shown by default, Space toggles the camera orbit; <see cref="DeathCursor"/>).</summary>
    readonly DeathCursor _deathCursor = new();
    static bool NoKillerPanel => DeathArgs.Contains("--no-killer-panel");
    static bool NoDeathFade => DeathArgs.Contains("--no-death-fade");
    /// <summary>M3b: <c>--no-death-grey</c>: the world keeps its colours while dead (the vignette as before); <c>--old-death-screen</c> also keeps them.</summary>
    static bool NoDeathGrey => DeathArgs.Contains("--no-death-grey");
    /// <summary>
    /// M3b test aid <c>--death-screen-as-human</c> (with <c>--bot</c>; windowed captures): the bot's own deaths show the human's death screen, fade, grey world and spawn list, and it sends its pick, so a scripted
    /// bot can be the screenshot's victim. Nothing else of the bot changes.
    /// </summary>
    static bool DeathScreenAsHumanArg => DeathArgs.Contains("--death-screen-as-human");
    /// <summary>M3b test aid <c>--spawn-pick-test &lt;steps&gt;</c>: 0.4 s into each death the pick moves that many rows down the spawn list (as E pressed that often), logged as <c>SPAWNPICK</c>.</summary>
    static int SpawnPickTestSteps => Array.IndexOf(DeathArgs, "--spawn-pick-test") is var k && k >= 0 && k + 1 < DeathArgs.Length && int.TryParse(DeathArgs[k + 1], out int n) ? n : 0;
    /// <summary>Whether this client draws the human death screen (not a bot, or a bot with <c>--death-screen-as-human</c>).</summary>
    bool DsHuman => !_bot || DeathScreenAsHumanArg;
    /// <summary>
    /// Test aid <c>--death-screen-shots &lt;prefix&gt;</c> (M4; real deaths, real values): per death on the new screen, <c>&lt;prefix&gt;-dN-panel.png</c> once the panel has shown 0.5 s with its
    /// killer message (or 2 s without one), and a burst <c>&lt;prefix&gt;-dN-fade-&lt;ms&gt;.png</c> at 15 a second from 2.5 s of respawn time left to 1.5 s alive, each logged as <c>DEATHSHOT</c> with the
    /// fade's opacity and the respawn time left (the fade's length can be read from the log).
    /// </summary>
    static string? DeathShotsPrefix => Array.IndexOf(DeathArgs, "--death-screen-shots") is var j && j >= 0 && j + 1 < DeathArgs.Length && !DeathArgs[j + 1].StartsWith("--", StringComparison.Ordinal) ? DeathArgs[j + 1] : null;
    /// <summary>
    /// classic-ui-m2f test aid <c>--armory-press-test</c> (with <c>--death-screen-shots</c>; windowed captures): on the first death, 1 s after the panel shot, the ARMORY button's own handler runs (as a click on it);
    /// 1.5 s later <c>&lt;prefix&gt;-dN-armory.png</c>, then CHOOSE LOADOUT's BACK, and 1 s later <c>&lt;prefix&gt;-dN-armory-back.png</c>; each step logged as <c>ARMORYPRESS</c> with the shown pages.
    /// </summary>
    static bool ArmoryPressTest => DeathArgs.Contains("--armory-press-test");
    /// <summary>With <c>--armory-press-test</c>: the press is the death screen's key, Esc, sent through <c>Input.ParseInputEvent</c> (the path a person's key takes), not the click.</summary>
    static bool ArmoryPressEsc => DeathArgs.Contains("--armory-press-esc");
    static string? DeathDemoPrefix => Array.IndexOf(DeathArgs, "--death-screen-demo") is var i && i >= 0 && i + 1 < DeathArgs.Length && !DeathArgs[i + 1].StartsWith("--", StringComparison.Ordinal) ? DeathArgs[i + 1] : null;

    ClassicDeathScreenView? _deathView;   // M3b: the Classic screen (the original's layout)
    DeathFade? _deathFade;
    /// <summary>The death screen's canvas layer (<see cref="DeathFadeLayers.DeathScreen"/>, over the respawn fade); added content's own death screens draw in it too.</summary>
    CanvasLayer? _deathLayer;
    readonly SpawnTimerClock _spawnClock = new();   // M3b: the seconds dead since the respawn time ran out (a point's extra 5 s)
    SpawnListModel? _spawnList;
    DeathCard? _dsCard;
    double _dsCardAt = double.NegativeInfinity, _dsDeathAt;
    bool _dsDead, _boardUp;
    // The error lines, from UpdateLoadoutHint (this frame).
    // M4: the newest killer messages of the own deaths, by 16-bit kill sequence (a message may come before its kill entry).
    readonly Dictionary<int, KillInfo> _dsInfos = new();
    readonly Queue<int> _dsInfoOrder = new();
    string _dsError = "", _dsLateError = "";

    /// <summary>
    /// Hook for added content: a mode with its own death presentation sets <paramref name="handled"/> (Musou Mode and Warfront). The core's death screen (the title, the panel, the footer and the
    /// fade) then stays out of that mode, which keeps the lines it had before (the HUD's KILLED line, the hint label). Implemented in an <c>Extras/</c> folder.
    /// </summary>
    partial void ExtrasDeathScreen(PlayerState me, ref bool handled);

    /// <summary>Whether the new death screen is the one in use this frame: not <c>--old-death-screen</c>, and no added content's mode claims the death.</summary>
    bool DeathScreenNewOn(PlayerState me)
    {
        if (OldDeathScreen) return false;
        bool handled = false;
        ExtrasDeathScreen(me, ref handled);   // EXTRAS-HOOK: Musou Mode and Warfront keep their own death presentation
        return !handled;
    }

    /// <summary>Called from <c>AddHud</c>: the death screen over the HUD (any client with a HUD) and the fade layer (humans only).</summary>
    void AddDeathScreen(CanvasLayer hudLayer)
    {
        if (Lean || _hudView is null) return;
        _deathView = new ClassicDeathScreenView { Art = _hudView, Visible = false };
        _deathView.ArmoryPressed += ArmoryClicked;
        // Hide HUD hides everything 2D (owner 2026-12-03): the death screen sits in its own layer, outside the HUD holder; ApplyHudShown hides it by name with the other presentation layers
        // (NetworkView.HudOptions.cs HideLayers). A separate check: ClassicDeathUp and the layout rules are untouched. Bug batch 10 (owner 2026-12-09: the picker and the menus stay on top of the
        // fade): the layer is DeathFadeLayers.DeathScreen, over the HUD's layer and over the respawn fade (DeathFadeLayers.Fade), under every menu; Warfront's fallen screen joins it.
        var deathLayer = new CanvasLayer { Name = "DeathScreen", Layer = DeathFadeLayers.DeathScreen, Visible = HudShown };
        AddChild(deathLayer);
        deathLayer.AddChild(_deathView);
        _deathLayer = deathLayer;
        if (!DsHuman) return;
        _deathFade = new DeathFade();
        AddChild(_deathFade);
    }

    /// <summary>A kill entry as the feed takes it: one whose victim is the own player becomes the death screen's card, frozen now.</summary>
    void NoteDeathCard(KillView k)
    {
        if (_client is null || _config is null || k.Victim != _client.PlayerId || k.Victim <= 0) return;
        var killerTeam = TeamOf(k.Killer);
        string sideClass = k.Killer > 0 && k.Killer != k.Victim && ClassOf(k.Killer) is { } cls ? DeathCardRules.SideClass(killerTeam, ClassDisplayName(cls)) : "";
        _dsCard = DeathCardRules.Build(k.Sequence, k.Killer, k.Victim, (byte)k.Cause, k.Headshot, killerTeam, _client.Predicted.Team,
            k.Killer > 0 ? HudName(k.Killer) : "", sideClass, CardWeapon(k), CauseWargear(k));
        _dsCardAt = _connectedFor;
        GD.Print($"t {_connectedFor:F1} s: id {_client.PlayerId} death card #{k.Sequence}: {_dsCard.Kind} '{_dsCard.Header}' killer P{k.Killer} '{_dsCard.KillerName}' {_dsCard.SideClass} weapon '{_dsCard.Weapon}'{(_dsCard.Headshot ? " HEADSHOT" : "")}");
        ApplyKillInfo();   // M4: a killer message that came first
    }

    /// <summary>M4: takes the client's new killer messages (kept by sequence) and fills the frozen card from the one that matches it.</summary>
    void NoteKillInfos()
    {
        if (_client is null) return;
        foreach (var info in _client.TakeKillInfo())
        {
            int seq = info.Sequence & 0xFFFF;
            if (_dsInfos.TryAdd(seq, info)) _dsInfoOrder.Enqueue(seq); else _dsInfos[seq] = info;
            while (_dsInfoOrder.Count > GameClient.MaxKeptKillInfos) _dsInfos.Remove(_dsInfoOrder.Dequeue());
        }
        ApplyKillInfo();
    }

    /// <summary>M4: fills the card's vitals, perk and distance rows from the killer message of its kill (once; the card stays frozen afterwards).</summary>
    void ApplyKillInfo()
    {
        if (_dsCard is not { Compact: false, Vitals: null } card || _config is null || !_dsInfos.TryGetValue(card.Sequence & 0xFFFF, out var info)) return;
        var c = _config;
        (string, string)? Perk(int i) => i >= 0 && i < c.Perks.Count ? (Perks.NameOf(c.Perks[i]), c.Perks[i].Name) : null;
        _dsCard = DeathCardRules.WithKillInfo(card, info.Sequence, info.Killer, info.Health, info.Shield, info.HealthMax, info.ShieldMax, info.KillerAlive, info.Distance, Perk(info.Perk1), Perk(info.Perk2));
        if (_dsCard.Vitals is null) return;   // another killer: not this card's
        // M3b: the killer's equipment slot (an index into the config's thrown items; -1 none): its name and the install's picture key, the item's wargear file.
        _dsCard = DeathCardRules.WithEquipment(_dsCard, info.Equipment >= 0 && info.Equipment < c.Thrown.Count ? (EquipmentLabel(c.Thrown[info.Equipment]), c.Thrown[info.Equipment].Name) : null);
        GD.Print($"t {_connectedFor:F1} s: id {_client?.PlayerId} kill info #{info.Sequence}: killer P{info.Killer} " +
                 (info.KillerAlive ? $"health {info.Health:F2}/{info.HealthMax:F0} ({_dsCard.Vitals?.HealthText}) armour {info.Shield:F2}/{info.ShieldMax:F0} ({_dsCard.Vitals?.ArmourText})" : "KILLER SLAIN") +
                 $", perks '{_dsCard.Perks[0].Name}' + '{_dsCard.Perks[1].Name}', equipment {info.Equipment} '{_dsCard.Equipment?.Name}', distance {info.Distance:F2} m ('{_dsCard.DistanceText}')");
    }

    /// <summary>The killing blow's name on the card: the weapon, the thrown item, the killer's melee weapon, the jump pack (a ground pound), the perk.</summary>
    string CardWeapon(KillView k)
    {
        var c = _config!;
        return k.Cause switch
        {
            KillCause.World => "",
            KillCause.JumpPack => k.Index >= 0 && k.Index < c.JumpPacks.Count ? WeaponLabel(c.JumpPacks[k.Index].Name) : "jump pack",
            _ => CauseLabel(k),
        };
    }

    /// <summary>
    /// The one error line (new screen): while dead under the spawn list, after the respawn alone. M3b: the M1 footer's hint lines are gone (the spawn list, its pick key's cap and the ARMORY button with
    /// the loadout key's cap say the same).
    /// </summary>
    void DeathScreenHints(PlayerState me, bool down, string error)
    {
        _dsError = down ? error : "";
        // A refused or remapped change after the respawn: alone at the old place, for up to 8 s after the change was sent (owner-approved).
        _dsLateError = !down && error.Length > 0 && _connectedFor - _setupSentAt < 8.0 ? error : "";
    }

    /// <summary>Once a frame after added content's frame (its overrides of the HUD's frame are in): the death screen's state, the card's life, the spawn list, the fade, the grey world and the view.</summary>
    void DeathScreenFrame(PlayerState me, double delta)
    {
        NoteServerRewards();   // W4b (protocol 98): the server's reward lines (NetworkView.ServerRewards.cs)
        if (_deathView is null && _deathFade is null) return;
        bool connected = _client is { Status: ClientStatus.Connected } && !Left && _config is not null;
        bool newScreen = connected && DeathScreenNewOn(me);
        bool ended = connected && _client!.Match.State == MatchState.Ended;
        bool dead = connected && me.PlayerId > 0 && !me.Alive && Spectate is null && !Observe;
        if (connected) NoteKillInfos();   // M4 (protocol 96)
        if (dead && !_dsDead) _dsDeathAt = _connectedFor;
        if (!dead && _dsDead) { _dsCard = null; _dsCardAt = double.NegativeInfinity; }   // the card belongs to one death
        _dsDead = dead;
        // M3b: the spawn list (its timers run on the own record's respawn time; a point's extra 5 s after it runs out on a monotonic wall clock, anchored to the moment the server's time runs out:
        // summed frame times fell behind the server under stalls, timer fix 2026-12-03).
        _spawnClock.Step(dead, me.RespawnLeft, Time.GetTicksMsec() / 1000.0);
        _spawnList = newScreen && dead ? SpawnList(me) : null;
        SpawnPickTestFrame(dead);
        // Batch 4 (owner 2026-12-01 "HUD options"; follow-up card 2026-12-04): the screen follows the Options' HUD scale (the global one; the death screen has no part scale of its own).
        if (_deathView is not null) { _deathView.Hud = HudOptions.Current; _deathView.OldPositions = OldDeathPositions; }
        if (_hudView is not null)
        {
            _hudView.Data.NewDeathScreen = newScreen || DeathDemoActive;
            // M3b: while dead the HUD's reward lines and banner sit in the reward zone at the bottom centre, between the columns (Hud.DrawEvents). Batch 4 review S1: the HUD draws them in the Prompts
            // part's frame, so the values are the zone taken back through that placement (the zone itself sized for the lines' drawn scale).
            if (_deathView?.HudRewardValues() is { } v)
            {
                _hudView.Data.DeadRewardTop = v.Top; _hudView.Data.DeadMovieRewardShift = v.MovieShift; _hudView.Data.DeadBannerLowest = v.BannerLowest;
                _hudView.Data.DeadRewardDx = v.Dx; _hudView.Data.DeadRewardLines = v.MaxLines;   // re-review SF1: beside the score panel, or capped above it
            }   // review nit: from the window, before the first draw too
        }
        // The fade follows the picked row's time left (a point 5 s after the spawn room); its length the spawn room's respawn time (1 s with Rapid Deployment, as approved).
        _deathFade?.Step(newScreen && !NoDeathFade && DsHuman && Spectate is null && !Observe && !ended && !DeathDemoActive, dead, _spawnList?.PickedLeft ?? me.RespawnLeft, (float)delta, me.RespawnLeft);
        _deathGreyWanted = (newScreen && dead && !ended && !NoDeathGrey && DsHuman) || DeathDemoActive && !NoDeathGrey;   // M3b: the original's grey world (NetworkView.Death.cs)
        if (_deathView is null) return;
        if (_hudView is not null) _hudView.Data.ClassicDeathUp = ClassicDeathLayout.HudCentreHidden(newScreen, dead, ended, DeathDemoActive);   // owner 2026-12-03 ("hide both")
        if (_hudView is not null) _hudView.Data.DemoDeadRewards = DeathDemoActive;   // test aid: the demo's reward lines where they go while dead
        if (DeathDemoFrame()) return;
        _deathView.DemoCaption = false;
        bool show = newScreen && dead && !ended && _connectedFor - _dsDeathAt >= DeathCardRules.ShowAfterSeconds && !_boardUp && !PickerOpen && !PickerBusy;
        // Owner 2026-12-05: the cursor is shown while the screen is up with the HUD (a human's window); Space toggles the orbit; Hide HUD keeps the captured, orbiting mouse.
        ApplyDeathMouse(_deathCursor.Step(show && HudShown && DsHuman && !_bot && _demoPlayback is null, dead, PickerOpen || PickerBusy || _pickerWanted));
        _deathView.CursorRows = _deathCursor.CursorActive;
        string cursorHint = _deathCursor.Hint(!NoDeathOrbit);
        if (show)
        {
            var card = NoKillerPanel ? null : _dsCard is { } c && DeathCardRules.Belongs(_dsCardAt, _dsDeathAt) ? c : DeathCardRules.Unknown();
            _deathView.Inputs = new ClassicDeathInputs
            {
                List = _spawnList,
                PickKey = _spawnList is { } l && l.Rows.Count(r => r.Pickable) > 1 ? ControlsInput.Prompt(GameAction.Use) : "",
                Card = card,
                Error = _dsError,
                Armory = _pickerWanted && _pickerLayer is null ? "LOADING..." : ClassicDeathLayout.ArmoryWord,
                ArmoryKey = DsHuman ? PadHost.Hint("ESC", "START") : "",
                HintKey = cursorHint.Length > 0 ? DeathCursor.ToggleKey : "",
                Hint = cursorHint,
            };
            _deathView.LateError = "";
        }
        else
        {
            _deathView.Inputs = null;
            _deathView.LateError = newScreen && !dead && !PickerOpen && !_boardUp ? _dsLateError : "";
        }
        _deathView.Visible = show || _deathView.LateError.Length > 0;
        DeathShotsFrame(show, dead, _spawnList?.PickedLeft ?? me.RespawnLeft);
        DeathCursorTestFrame(show);
    }

    /// <summary>
    /// M3b review fix: the respawn time left of the picked place while dead (what "RESPAWN IN" says on the old screen's HUD line and the loadout picker's banner): the spawn list's picked row, else
    /// (<c>--old-death-screen</c>, whose standing choice may be a held point) a point's time (<see cref="SpawnTimes.PointLeft"/>; the same as the respawn time with <c>--old-spawn-times</c>). Alive: the own record's.
    /// </summary>
    float PickedRespawnLeft(PlayerState me)
    {
        if (me.Alive || _config is null) return me.RespawnLeft;
        if (_spawnList is { } list) return list.PickedLeft;
        var picked = SpawnChoiceRules.Effective(_spawnOptions, _spawnWanted);
        return picked.Kind == SpawnChoiceKind.ControlPoint ? SpawnTimes.PointLeft(me.RespawnLeft, SpawnTimes.PointExtra(_config, me), _spawnClock.Overtime) : me.RespawnLeft;
    }

    /// <summary>M3b: the spawn list of the own dead player (<see cref="SpawnListRules.Build"/>): the offered choices, every control point in Seize Ground, the carriers' names, the timers.</summary>
    SpawnListModel SpawnList(PlayerState me)
    {
        var board = _client!.Scoreboard;
        string Name(int id) => PlayerNames.Display(id, board?.Players.FirstOrDefault(r => r.PlayerId == id).Name);
        return SpawnListRules.Build(_spawnOptions, board?.Seize is not null, _client.Points, Name, _spawnWanted, me.RespawnLeft, _spawnClock.Overtime, SpawnTimes.PointExtra(_config!, me));
    }

    bool _spawnPickTested;

    /// <summary>M3b test aid <c>--spawn-pick-test</c>: once per death, 0.4 s in, moves the pick down the list.</summary>
    void SpawnPickTestFrame(bool dead)
    {
        if (!dead) { _spawnPickTested = false; return; }
        if (SpawnPickTestSteps == 0 || _spawnPickTested || _spawnList is null || _connectedFor - _dsDeathAt < 0.4) return;
        _spawnPickTested = true;
        for (int k = 0; k < Math.Abs(SpawnPickTestSteps); k++)
        {
            _spawnWanted = SpawnListRules.Next(_spawnList, Math.Sign(SpawnPickTestSteps));
            _spawnList = SpawnList(_client!.Predicted);
        }
        _spawnSentAt = double.MinValue;
        GD.Print($"t {_connectedFor:F1} s: SPAWNPICK {SpawnPickTestSteps} steps: picked {SpawnChoiceRules.Label(_spawnWanted, _client?.Scoreboard)}; rows {string.Join(", ", _spawnList.Rows.Select(r => $"{r.Label}{(r.Pickable ? "" : " (grey)")}{(r.Picked ? " [picked]" : "")}"))}; home {_spawnList.HomeTimer} point {_spawnList.PointTimer}");
    }

    /// <summary>Makes the death cursor's change (<see cref="DeathCursor.Want"/>): the cursor freed, or the mouse captured again (never on a test window, as the game's own capture).</summary>
    void ApplyDeathMouse(DeathCursor.Want change)
    {
        if (change == DeathCursor.Want.Free) Input.MouseMode = Input.MouseModeEnum.Visible;
        else if (change == DeathCursor.Want.Capture) RestoreMouse(leaving: false); // the same guard as every recapture: never a test window, a bot, a replay, an error or a lost connection
    }

    /// <summary>
    /// Owner 2026-12-05 ("press spacebar to toggle mouse movement in the death screen, default to mouse being shown, space bar to orbit with mouse"): Space while the Classic screen is up toggles the
    /// cursor and the camera orbit (nothing with <c>--no-death-orbit</c>: the cursor stays). With the cursor free a left click on a pickable row picks it exactly as E or the wheel step does (the
    /// respawn still waits for its timer); any other mouse press on the screen is taken here so that it never reaches the game (no capture, no fire or melee). The wheel and the keys pass on.
    /// </summary>
    bool DeathCursorInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Space })
        {
            if (!_deathCursor.Toggle(!NoDeathOrbit, out var change)) return false;
            ApplyDeathMouse(change);
            GD.Print($"t {_connectedFor:F1} s: death cursor: {(_deathCursor.Orbit ? "orbit (mouse captured)" : "cursor shown")}");
            return true;
        }
        if (!_deathCursor.CursorActive || Input.MouseMode == Input.MouseModeEnum.Captured) return false;
        if (e is not InputEventMouseButton mb || mb.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown or MouseButton.WheelLeft or MouseButton.WheelRight) return false;
        if (mb.Pressed && mb.ButtonIndex == MouseButton.Left && _client is not null && _spawnList is { } list && _deathView?.RowUnder(mb.Position) is int n && n >= 0 && n < list.Rows.Count && list.Rows[n].Pickable)
        {
            _spawnWanted = list.Rows[n].Choice;
            _spawnList = SpawnList(_client.Predicted);
            _spawnSentAt = double.MinValue;   // send at once, as a key step does
            GD.Print($"t {_connectedFor:F1} s: id {_client.PlayerId} respawn choice (click): {SpawnChoiceRules.Label(_spawnWanted, _client.Scoreboard)}");
        }
        return true;
    }

    // ---- --death-cursor-test <prefix> (batch 4 round 2 test aid; a human client's real deaths, windowed) ----

    /// <summary>
    /// Test aid <c>--death-cursor-test &lt;prefix&gt;</c> (a human client, not <c>--bot</c>; windowed: <c>godot.cmd --windowed -- ...</c>): on each real death, once the Classic screen is up, the mouse
    /// is moved onto the first pickable row that is not picked (a warp and a motion event through <see cref="Input.ParseInputEvent"/>), then a left press and release go in there, then Space, then
    /// Space again; each step is logged as <c>DEATHCURSOR ...</c> (mouse mode, the row under the mouse, the outlined row, the picked row, the hint) and shot as <c>&lt;prefix&gt;-dN-&lt;step&gt;.png</c>.
    /// The events take the same path as a person's (<c>_UnhandledInput</c>, <see cref="DeathCursorInput"/>); nothing is set directly.
    /// </summary>
    static string? DeathCursorTestPrefix => Array.IndexOf(DeathArgs, "--death-cursor-test") is var j && j >= 0 && j + 1 < DeathArgs.Length && !DeathArgs[j + 1].StartsWith("--", StringComparison.Ordinal) ? DeathArgs[j + 1] : null;

    int _dcStep, _dcDeath, _dcRow = -1;
    double _dcUpAt;
    bool _dcWasShown;
    Vector2 _dcAt;

    void DeathCursorTestFrame(bool shown)
    {
        if (DeathCursorTestPrefix is not { } prefix || _bot || _deathView is null || _client is null) return;
        if (!shown) { if (_dcWasShown && _dcStep < 8) GD.Print($"DEATHCURSOR d{_dcDeath} screen gone at step {_dcStep}"); _dcWasShown = false; return; }
        var list = _spawnList;
        if (!_dcWasShown)
        {
            _dcWasShown = true; _dcDeath++; _dcStep = 0; _dcRow = -1; _dcUpAt = _connectedFor;
            GD.Print($"DEATHCURSOR d{_dcDeath} screen up: {DcState()} rows [{(list is null ? "" : string.Join(", ", list.Rows.Select(r => $"{r.Label}{(r.Pickable ? "" : " (grey)")}{(r.Picked ? " (picked)" : "")}")))}]");
        }
        double age = _connectedFor - _dcUpAt;
        void Shot(string step) => DeathShot(prefix, $"d{_dcDeath}-{step}", list?.PickedLeft ?? 0f);
        void Space()
        {
            Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.Space, Keycode = Key.Space, Pressed = true });
            Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.Space, Keycode = Key.Space, Pressed = false });
        }
        switch (_dcStep)
        {
            case 0 when age >= 0.4:
                _dcRow = list is null ? -1 : list.Rows.Select((r, i) => (r, i)).Where(x => x.r.Pickable && !x.r.Picked).Select(x => x.i).DefaultIfEmpty(-1).First();
                if (_dcRow < 0 || _deathView.RowCentre(_dcRow) is not { } at) { GD.Print($"DEATHCURSOR d{_dcDeath} no pickable row that is not picked; stopping"); _dcStep = 8; return; }
                _dcAt = at;
                GetViewport().WarpMouse(at);
                Input.ParseInputEvent(new InputEventMouseMotion { Position = at, GlobalPosition = at });
                GD.Print($"DEATHCURSOR d{_dcDeath} hover: mouse moved to ({at.X:F0}, {at.Y:F0}) over row {_dcRow} '{list!.Rows[_dcRow].Label}'");
                _dcStep = 1; break;
            case 1 when age >= 0.8:
                GD.Print($"DEATHCURSOR d{_dcDeath} hover check: {DcState()} row under the mouse {_deathView.RowUnder(_deathView.MouseAt())} (OS cursor at {GetViewport().GetMousePosition().X:F0}, {GetViewport().GetMousePosition().Y:F0}), outlined row {_deathView.HoverRow}");
                Shot("hover"); _dcStep = 2; break;
            case 2 when age >= 1.0:
                Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = _dcAt, GlobalPosition = _dcAt });
                Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = _dcAt, GlobalPosition = _dcAt });
                GD.Print($"DEATHCURSOR d{_dcDeath} click: left press and release at ({_dcAt.X:F0}, {_dcAt.Y:F0})");
                _dcStep = 3; break;
            case 3 when age >= 1.4:
                GD.Print($"DEATHCURSOR d{_dcDeath} click check: picked row {(list is null ? -1 : list.Rows.Select((r, i) => (r, i)).Where(x => x.r.Picked).Select(x => x.i).DefaultIfEmpty(-1).First())} (wanted {_dcRow}) {DcState()}");
                Shot("picked"); _dcStep = 4; break;
            case 4 when age >= 1.6:
                Space(); GD.Print($"DEATHCURSOR d{_dcDeath} space 1 pressed"); _dcStep = 5; break;
            case 5 when age >= 2.0:
                GD.Print($"DEATHCURSOR d{_dcDeath} space 1 check: {DcState()}"); Shot("orbit"); _dcStep = 6; break;
            case 6 when age >= 2.2:
                Space(); GD.Print($"DEATHCURSOR d{_dcDeath} space 2 pressed"); _dcStep = 7; break;
            case 7 when age >= 2.6:
                GD.Print($"DEATHCURSOR d{_dcDeath} space 2 check: {DcState()}"); Shot("cursor"); _dcStep = 8; break;
        }
    }

    string DcState() => $"mouse mode {Input.MouseMode}, cursor {(_deathCursor.CursorActive ? "free" : "off")}, orbit {_deathCursor.Orbit}, hint '{_deathView?.Inputs?.HintKey} {_deathView?.Inputs?.Hint}',";

    /// <summary>Whether the Classic death screen is up with its spawn list and ARMORY button (classic-ui-m2f: its key, Esc / START, then opens CHOOSE LOADOUT).</summary>
    bool DeathScreenUp => _deathView is { Visible: true, Inputs: not null };

    /// <summary>M3b: a click on the ARMORY button opens the loadout picker (as the loadout key does) while dead; classic-ui-m2f: on CHOOSE LOADOUT in Classic PvP.</summary>
    void ArmoryClicked()
    {
        if (_client is null || _bot || !OwnDead || PickerOpen) return;
        // classic-ui-m2f (owner, 2026-12-11): in Classic PvP with CHOOSE LOADOUT on, one press opens that page (its BACK returns here); else the pause menu as before (--old-loadout-picker, Musou Mode, Warfront).
        if (!_pickerWanted) _pickerRoute = ChooseLoadoutOn ? PickerRules.ChooseRoute.ArmoryClick : PickerRules.ChooseRoute.None;
        GD.Print($"t {_connectedFor:F1} s: id {_client.PlayerId} ARMORY clicked: opening the loadout picker{(_pickerRoute != PickerRules.ChooseRoute.None ? " on CHOOSE LOADOUT" : "")}");
        OpenPicker(forced: true);
    }

    // ---- --death-screen-shots <prefix> (test aid; real deaths) ----

    int _dsShotDeath;
    bool _dsShotPanel, _dsShotWasDead;
    double _dsShotNext, _dsShotAliveAt = double.NegativeInfinity;

    void DeathShotsFrame(bool shown, bool dead, float respawnLeft)
    {
        if (DeathShotsPrefix is not { } prefix || !DsHuman) return;
        if (dead && !_dsShotWasDead) { _dsShotDeath++; _dsShotPanel = false; _dsShotNext = 0; }
        if (!dead && _dsShotWasDead) _dsShotAliveAt = _connectedFor;
        _dsShotWasDead = dead;
        if (dead && shown && !_dsShotPanel && (_dsCard?.Vitals is not null ? _connectedFor - _dsDeathAt >= DeathCardRules.ShowAfterSeconds + 0.5 : _connectedFor - _dsDeathAt >= 2.0))
        {
            _dsShotPanel = true;
            DeathShot(prefix, $"d{_dsShotDeath}-panel", respawnLeft);
        }
        bool burst = (dead && respawnLeft <= 2.5f) || (!dead && _connectedFor - _dsShotAliveAt <= 1.5);
        if (_dsShotDeath > 0 && burst && _connectedFor >= _dsShotNext)
        {
            _dsShotNext = _connectedFor + 1.0 / 15.0;
            DeathShot(prefix, $"d{_dsShotDeath}-fade-{(long)(Time.GetTicksMsec()):D9}", respawnLeft);
        }
        ArmoryPressFrame(prefix, dead, respawnLeft);
    }

    int _apStep;
    double _apAt;

    string ApState() => $"dead {OwnDead}, picker {(PickerOpen ? "open" : "closed")}, pause menu {(_pickerMenu?.Visible == true ? "shown" : "hidden")}, choose loadout {(_pickerChoose?.Visible == true ? "shown" : "hidden")}, " +
                        $"armoury {(_pickerCreator?.Visible == true ? "shown" : "hidden")}, death screen {(_deathView?.Visible == true ? "shown" : "hidden")}";

    /// <summary>The <c>--armory-press-test</c> steps (first death only).</summary>
    void ArmoryPressFrame(string prefix, bool dead, float respawnLeft)
    {
        if (!ArmoryPressTest || _dsShotDeath != 1) return;
        switch (_apStep)
        {
            case 0 when dead && _dsShotPanel:
                _apStep = 1; _apAt = _connectedFor; break;
            case 1 when _connectedFor - _apAt >= 1.0:
                GD.Print($"ARMORYPRESS before: {ApState()}");
                if (ArmoryPressEsc)
                {
                    Input.ParseInputEvent(new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = true });
                    Input.ParseInputEvent(new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = false });
                }
                else ArmoryClicked();
                _apStep = 2; _apAt = _connectedFor; break;
            case 2 when _connectedFor - _apAt >= 1.5:
                GD.Print($"ARMORYPRESS after one press: {ApState()}");
                DeathShot(prefix, $"d{_dsShotDeath}-armory", respawnLeft);
                if (_pickerChoose?.Visible == true) ChooseBack(); else ClosePicker();   // review N3: without the page (--old-loadout-picker) the pause menu's BACK, which closes it
                _apStep = 3; _apAt = _connectedFor; break;
            case 3 when _connectedFor - _apAt >= 1.0:
                GD.Print($"ARMORYPRESS after BACK: {ApState()}");
                DeathShot(prefix, $"d{_dsShotDeath}-armory-back", respawnLeft);
                _apStep = 4; break;
        }
    }

    void DeathShot(string prefix, string name, float respawnLeft)
    {
        string path = DeathDemoPath(prefix, name);
        bool ok = GetViewport().GetTexture().GetImage().SavePng(path) == Error.Ok;
        var v = _dsCard?.Vitals;
        GD.Print($"DEATHSHOT {name} {(ok ? "saved" : "FAILED")} ms {Time.GetTicksMsec()} alpha {(_deathFade?.Alpha ?? 0f):F3} respawn_left {respawnLeft:F3} " +
                 $"card {(_dsCard is null ? "none" : $"{_dsCard.Kind} #{_dsCard.Sequence} vitals {(v is null ? "-" : v.KillerAlive ? $"{v.ArmourText}/{v.HealthText}" : "slain")} perks {_dsCard.Perks.Count} dist '{_dsCard.DistanceText}'")} {path}");
    }

    /// <summary>The killer's shoulder emblem now (his look's emblem, else his badge); null while his look is not resolved (the side emblem stands in).</summary>
    Texture2D? KillerEmblem(int killer) => killer > 0 && _looks is not null && CurrentIcon(killer) is { } decal ? _looks.DecalIcon(decal) : null;

    // ---- --death-screen-demo <prefix> (test aid; placeholder demonstration: made-up cards over the live scene, one screenshot each) ----

    int _dsDemoStep = -1;
    double _dsDemoAt;
    bool DeathDemoActive => DeathDemoPrefix is not null && !_bot && _dsDemoStep >= 0;

    const double DeathDemoHold = 1.5, DeathDemoShotAt = 1.0, DeathDemoStart = 4.0;

    /// <summary>The demo's frame: true while it owns the view (from 4 s after connecting; each card 1.5 s, a screenshot at 1.0 s; then it lets go).</summary>
    bool DeathDemoFrame()
    {
        if (DeathDemoPrefix is not { } prefix || _bot || _deathView is null || _client is null || _config is null) return false;
        if (_dsDemoStep < 0)
        {
            if (_connectedFor < DeathDemoStart || _dsDemoStep == -2) return false;
            _dsDemoStep = 0; _dsDemoAt = _connectedFor;
        }
        var demos = DeathDemoCards();
        if (_dsDemoStep >= demos.Count) { _dsDemoStep = -2; _deathView.DemoHover = -1; GD.Print("DEATHDEMO done"); return false; }
        var (name, input, late) = demos[_dsDemoStep];
        if (_connectedFor - _dsDemoAt < 0.05 && _hudView is not null && !_dsDemoRewards)
        {
            // Batch 4 review stills: four made-up reward lines per card (placeholder; the HUD keeps four), drawn in the reward zone (Hud.Data.DemoDeadRewards).
            _dsDemoRewards = true;
            _hudView.AddEvent("+ Kill P1");
            _hudView.AddEvent("+ Savior");
            _hudView.AddEvent("+ Headshot");
            _hudView.AddEvent("+ Revenge");
        }
        _deathView.DemoCaption = true;
        _deathView.DemoHover = name == "hover" && input?.List is { } hl ? hl.Rows.Select((r, i) => (r, i)).Where(x => x.r.Pickable && !x.r.Picked).Select(x => x.i).DefaultIfEmpty(-1).First() : -1;
        _deathView.Inputs = input;
        _deathView.LateError = late;
        _deathView.Visible = true;
        double t = _connectedFor - _dsDemoAt;
        if (t >= DeathDemoShotAt && !_dsDemoShot)
        {
            _dsDemoShot = true;
            string path = DeathDemoPath(prefix, name);
            bool ok = GetViewport().GetTexture().GetImage().SavePng(path) == Error.Ok;
            var l = _deathView.LastLayout;
            GD.Print($"DEATHDEMO shot {name} {(ok ? "saved" : "FAILED")} {path}; window {GetViewport().GetVisibleRect().Size}; list {l?.List}; card {l?.Card}; armory {l?.ArmoryZone}; items {l?.Items.Count ?? 0}");
        }
        if (t >= DeathDemoHold) { _dsDemoStep++; _dsDemoAt = _connectedFor; _dsDemoShot = false; _dsDemoRewards = false; }
        return true;
    }

    bool _dsDemoShot, _dsDemoRewards;

    static string DeathDemoPath(string prefix, string name)
    {
        string file = prefix + "-" + name + ".png";
        if (!System.IO.Path.IsPathRooted(file))
            file = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "sm-reimpl", "screenshots", file);
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        return file;
    }

    /// <summary>The demo's made-up screens (every value invented; the weapons, equipment and perks are the match's own so their pictures show).</summary>
    List<(string Name, ClassicDeathInputs? Input, string Late)> DeathDemoCards()
    {
        var c = _config!;
        string Wargear(string part) => c.Weapons.FirstOrDefault(w => w.Name.Contains(part, StringComparison.OrdinalIgnoreCase))?.Name ?? (c.Weapons.Count > 0 ? c.Weapons[0].Name : "");
        string Label(string wargear) => wargear.Length > 0 ? WeaponLabel(wargear).ToUpperInvariant() : "BOLTER";
        string bolter = Wargear("heavy_bolter"), grenade = c.Thrown.Count > 0 ? c.Thrown[0].Name : "";
        string grenadeLabel = c.Thrown.Count > 0 ? EquipmentLabel(c.Thrown[0]) : "Frag Grenades";
        (string, string)? DemoPerk(int i) => i < c.Perks.Count ? (Perks.NameOf(c.Perks[i]), c.Perks[i].Name) : null;
        DeathCard Full(DeathCard card, float health, float shield, bool alive, int perk2, bool equipment = true)
        {
            var d = DeathCardRules.WithKillInfo(card, card.Sequence, card.KillerId, health, shield, 100f, 100f, alive, 23f, DemoPerk(0), perk2 >= 0 ? DemoPerk(perk2) : null);
            return equipment ? DeathCardRules.WithEquipment(d, grenade.Length > 0 ? (grenadeLabel, grenade) : null) : d;
        }
        var killer = Full(new DeathCard(DeathCardKind.Killer, DeathCardRules.SlainBy, "Kasthrax the Unbroken", "CHAOS RAPTOR", Team.Chaos, 0, Label(bolter), bolter, true, 1), 62.4f, 0f, true, 1);
        var slain = Full(new DeathCard(DeathCardKind.Killer, DeathCardRules.SlainBy, "Kasthrax the Unbroken", "CHAOS RAPTOR", Team.Chaos, 0, Label(bolter), bolter, false, 2), 0f, 0f, false, -1);
        var longName = Full(new DeathCard(DeathCardKind.Killer, DeathCardRules.SlainBy, "XxGRIMDARK WARMASTER OF THE EYExX", "CHAOS HAVOC", Team.Chaos, 0, Label(bolter), bolter, false, 3), 140f, 87f, true, 1);
        var noInfo = new DeathCard(DeathCardKind.Killer, DeathCardRules.SlainBy, "Kasthrax the Unbroken", "CHAOS RAPTOR", Team.Chaos, 0, Label(bolter), bolter, false, 4);
        // Made-up lists: Seize Ground with A and C held (one picked), Annihilation with two carriers.
        ControlPointView P(Team owner) => new(owner, owner, 1f, false);
        IReadOnlyList<ControlPointView> points = [P(Team.SpaceMarines), P(Team.Chaos), P(Team.SpaceMarines), P(Team.None)];
        SpawnChoice A = new(SpawnChoiceKind.ControlPoint, 0), C = new(SpawnChoiceKind.ControlPoint, 2), H1 = new(SpawnChoiceKind.Homer, 7), H2 = new(SpawnChoiceKind.Homer, 9);
        string Name(int id) => id == 7 ? "Brother Castor" : "Brother Aurex";
        SpawnListModel Seize(SpawnChoice picked, float left) => SpawnListRules.Build([SpawnChoice.SpawnRoom, A, C], true, points, Name, picked, left, 0f, c.Tunables.Scoring.PointExtraSeconds);
        SpawnListModel Annihilation(SpawnChoice picked, float left) => SpawnListRules.Build([SpawnChoice.SpawnRoom, H1, H2], false, [], Name, picked, left, 0f, c.Tunables.Scoring.PointExtraSeconds);
        string key = PadHost.Hint("ESC", "START"), use = ControlsInput.Prompt(GameAction.Use);
        // Owner 2026-12-05: the death cursor's hint under the list (the cursor shown: Space orbits the camera).
        ClassicDeathInputs Screen(SpawnListModel list, DeathCard? card, string error = "") => new() { List = list, PickKey = use, Card = card, Error = error, ArmoryKey = key, HintKey = DeathCursor.ToggleKey, Hint = DeathCursor.OrbitWords };
        SpawnListModel ManyHomers()
        {
            var options = new List<SpawnChoice> { SpawnChoice.SpawnRoom };
            for (int i = 0; i < 7; i++) options.Add(new SpawnChoice(SpawnChoiceKind.Homer, 20 + i));
            string[] names = ["Brother Castor", "Brother Aurex", "Brother Varro", "Brother Teodric", "Brother Malchus", "Brother Ishmael", "Brother Corvan"];
            return SpawnListRules.Build(options, false, [], id => id >= 20 && id < 27 ? names[id - 20] : "Brother", options[3], 3f, 0f, c.Tunables.Scoring.PointExtraSeconds);
        }
        return
        [
            ("seize-killer", Screen(Seize(SpawnChoice.SpawnRoom, 2f), killer), ""),
            ("seize-point-picked", Screen(Seize(C, 1f), killer), ""),
            ("annihilation-homers", Screen(Annihilation(H1, 3f), longName), ""),
            ("annihilation-many-homers", Screen(ManyHomers(), killer), ""),
            ("hover", Screen(Seize(SpawnChoice.SpawnRoom, 2f), killer), ""),   // the hover outline on the second pickable row (test aid: ClassicDeathScreenView.DemoHover)
            ("killer-slain", Screen(Seize(SpawnChoice.SpawnRoom, 4f), slain), ""),
            ("no-killinfo", Screen(Seize(SpawnChoice.SpawnRoom, 4f), noInfo), ""),
            ("ally", Screen(Annihilation(SpawnChoice.SpawnRoom, 3f), new DeathCard(DeathCardKind.Ally, DeathCardRules.SlainByAlly, "Brother Castor", "TACTICAL MARINE", Team.SpaceMarines, 0, Label(bolter), bolter, false, 5)), ""),
            ("own-hand", Screen(Annihilation(SpawnChoice.SpawnRoom, 3f), new DeathCard(DeathCardKind.OwnHand, DeathCardRules.OwnHand, "", "", Team.None, 0, grenadeLabel.ToUpperInvariant(), grenade, false, 6)), ""),
            ("fall", Screen(Seize(SpawnChoice.SpawnRoom, 3f), new DeathCard(DeathCardKind.Fall, DeathCardRules.Fell, "", "", Team.None, 0, "", "", false, 7)), ""),
            ("error", Screen(Seize(SpawnChoice.SpawnRoom, 3f), killer, "RAPTOR IS NOT A CLASS OF THE SPACE MARINES: YOU RESPAWN AS ASSAULT MARINE"), ""),
            ("no-killer-panel", Screen(Seize(SpawnChoice.SpawnRoom, 3f), null), ""),
            ("late-error", null, "YOUR EMBLEM WAS REFUSED; THE BADGE SHOWS INSTEAD"),
        ];
    }
}
