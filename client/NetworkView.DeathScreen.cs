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
/// </list>
/// Switches: <c>--old-death-screen</c> (everything as before: KILLED, the old hint label and its lines, no panel, no fade), <c>--no-killer-panel</c> (the panel shows only its footer),
/// <c>--no-death-fade</c>. Test aid: <c>--death-screen-demo &lt;prefix&gt;</c> (made-up cards, one screenshot each; placeholder demonstration).
/// Added content with its own death presentation (Musou Mode; Warfront) claims the death through <see cref="ExtrasDeathScreen"/>: the core then keeps today's lines there and draws none of this.
/// </summary>
public partial class NetworkView
{
    static readonly string[] DeathArgs = OS.GetCmdlineUserArgs();
    /// <summary><c>--old-death-screen</c>: today's death screen exactly (KILLED, RESPAWN IN, the hint label with its accepted and respawned lines; no panel, no fade).</summary>
    static bool OldDeathScreen => DeathArgs.Contains("--old-death-screen");
    static bool NoKillerPanel => DeathArgs.Contains("--no-killer-panel");
    static bool NoDeathFade => DeathArgs.Contains("--no-death-fade");
    /// <summary>
    /// Test aid <c>--death-screen-shots &lt;prefix&gt;</c> (M4; real deaths, real values): per death on the new screen, <c>&lt;prefix&gt;-dN-panel.png</c> once the panel has shown 0.5 s with its
    /// killer message (or 2 s without one), and a burst <c>&lt;prefix&gt;-dN-fade-&lt;ms&gt;.png</c> at 15 a second from 2.5 s of respawn time left to 1.5 s alive, each logged as <c>DEATHSHOT</c> with the
    /// fade's opacity and the respawn time left (the fade's length can be read from the log).
    /// </summary>
    static string? DeathShotsPrefix => Array.IndexOf(DeathArgs, "--death-screen-shots") is var j && j >= 0 && j + 1 < DeathArgs.Length && !DeathArgs[j + 1].StartsWith("--", StringComparison.Ordinal) ? DeathArgs[j + 1] : null;
    static string? DeathDemoPrefix => Array.IndexOf(DeathArgs, "--death-screen-demo") is var i && i >= 0 && i + 1 < DeathArgs.Length && !DeathArgs[i + 1].StartsWith("--", StringComparison.Ordinal) ? DeathArgs[i + 1] : null;

    DeathScreenView? _deathView;
    DeathFade? _deathFade;
    DeathCard? _dsCard;
    double _dsCardAt = double.NegativeInfinity, _dsDeathAt;
    bool _dsDead, _boardUp;
    // The footer's lines and the error, from UpdateLoadoutHint (this frame).
    readonly List<DeathHint> _dsHints = new();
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
        _deathView = new DeathScreenView { Art = _hudView, Visible = false };
        hudLayer.AddChild(_deathView);
        if (_bot) return;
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
        GD.Print($"t {_connectedFor:F1} s: id {_client?.PlayerId} kill info #{info.Sequence}: killer P{info.Killer} " +
                 (info.KillerAlive ? $"health {info.Health:F2}/{info.HealthMax:F0} ({_dsCard.Vitals.HealthText}) armour {info.Shield:F2}/{info.ShieldMax:F0} ({_dsCard.Vitals.ArmourText})" : "KILLER SLAIN") +
                 $", perks '{_dsCard.Perks[0].Name}' + '{_dsCard.Perks[1].Name}', distance {info.Distance:F2} m ('{_dsCard.DistanceText}')");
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

    /// <summary>The footer's lines while dead (new screen): the loadout key, the spawn place; and the one error line, while dead in the footer and after the respawn alone.</summary>
    void DeathScreenHints(PlayerState me, bool down, string error)
    {
        _dsHints.Clear();
        if (_pickerWanted && _pickerLayer is null) _dsHints.Add(new DeathHint("", "LOADING YOUR LOADOUTS..."));
        else if (down && !PickerOpen && !_bot) _dsHints.Add(new DeathHint(PadHost.Hint("ESC", "START"), "CHANGE LOADOUT"));
        if (_spawnOptions.Count > 0 && !UiAlive(me) && !_bot)   // fix/pvp-deploy-spawn's choice, the key only when there is more than one place
            _dsHints.Add(new DeathHint(_spawnOptions.Count > 1 ? PadHost.Hint("X", "D-PAD") : "", "SPAWN AT", SpawnChoiceRules.Label(SpawnChoiceRules.Effective(_spawnOptions, _spawnWanted), _client?.Scoreboard)));
        _dsError = down ? error : "";
        // A refused or remapped change after the respawn: alone at the old place, for up to 8 s after the change was sent (owner-approved).
        _dsLateError = !down && error.Length > 0 && _connectedFor - _setupSentAt < 8.0 ? error : "";
    }

    /// <summary>Once a frame after added content's frame (its overrides of the HUD's frame are in): the death screen's state, the card's life, the fade and the view.</summary>
    void DeathScreenFrame(PlayerState me, double delta)
    {
        if (_deathView is null && _deathFade is null) return;
        bool connected = _client is { Status: ClientStatus.Connected } && !Left && _config is not null;
        bool newScreen = connected && DeathScreenNewOn(me);
        bool ended = connected && _client!.Match.State == MatchState.Ended;
        bool dead = connected && me.PlayerId > 0 && !me.Alive && Spectate is null && !Observe;
        if (connected) NoteKillInfos();   // M4 (protocol 96)
        if (dead && !_dsDead) _dsDeathAt = _connectedFor;
        if (!dead && _dsDead) { _dsCard = null; _dsCardAt = double.NegativeInfinity; }   // the card belongs to one death
        _dsDead = dead;
        if (_hudView is not null) _hudView.Data.NewDeathScreen = newScreen || DeathDemoActive;
        _deathFade?.Step(newScreen && !NoDeathFade && !_bot && Spectate is null && !Observe && !ended && !DeathDemoActive, dead, me.RespawnLeft, (float)delta);
        if (_deathView is null) return;
        if (DeathDemoFrame()) return;
        _deathView.DemoCaption = false;
        bool show = newScreen && dead && !ended && _connectedFor - _dsDeathAt >= DeathCardRules.ShowAfterSeconds && !_boardUp && !PickerOpen && !PickerBusy;
        if (show)
        {
            var card = NoKillerPanel ? null : _dsCard is { } c && DeathCardRules.Belongs(_dsCardAt, _dsDeathAt) ? c : DeathCardRules.Unknown();
            _deathView.Inputs = new DeathScreenInputs
            {
                Title = DeathCardRules.Title,
                Countdown = $"RESPAWN IN {MathF.Ceiling(me.RespawnLeft):F0}",
                Card = card,
                Hints = _dsHints.ToArray(),
                Error = _dsError,
            };
            _deathView.Emblem = card is { Compact: false } ? KillerEmblem(card.KillerId) : null;
            _deathView.LateError = "";
        }
        else
        {
            _deathView.Inputs = null;
            _deathView.LateError = newScreen && !dead && !PickerOpen && !_boardUp ? _dsLateError : "";
        }
        _deathView.Visible = show || _deathView.LateError.Length > 0;
        DeathShotsFrame(show, dead, me.RespawnLeft);
    }

    // ---- --death-screen-shots <prefix> (test aid; real deaths) ----

    int _dsShotDeath;
    bool _dsShotPanel, _dsShotWasDead;
    double _dsShotNext, _dsShotAliveAt = double.NegativeInfinity;

    void DeathShotsFrame(bool shown, bool dead, float respawnLeft)
    {
        if (DeathShotsPrefix is not { } prefix || _bot) return;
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
        if (_dsDemoStep >= demos.Count) { _dsDemoStep = -2; GD.Print("DEATHDEMO done"); return false; }
        var (name, input, late) = demos[_dsDemoStep];
        _deathView.DemoCaption = true;
        _deathView.Inputs = input;
        _deathView.LateError = late;
        _deathView.Emblem = null;
        _deathView.Visible = true;
        double t = _connectedFor - _dsDemoAt;
        if (t >= DeathDemoShotAt && !_dsDemoShot)
        {
            _dsDemoShot = true;
            string path = DeathDemoPath(prefix, name);
            bool ok = GetViewport().GetTexture().GetImage().SavePng(path) == Error.Ok;
            var l = _deathView.LastLayout;
            GD.Print($"DEATHDEMO shot {name} {(ok ? "saved" : "FAILED")} {path}; window {GetViewport().GetVisibleRect().Size}; panel {l?.Panel}; items {l?.Items.Count ?? 0}");
        }
        if (t >= DeathDemoHold) { _dsDemoStep++; _dsDemoAt = _connectedFor; _dsDemoShot = false; }
        return true;
    }

    bool _dsDemoShot;

    static string DeathDemoPath(string prefix, string name)
    {
        string file = prefix + "-" + name + ".png";
        if (!System.IO.Path.IsPathRooted(file))
            file = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "sm-reimpl", "screenshots", file);
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        return file;
    }

    /// <summary>The demo's made-up cards (every value invented; the weapons are the match's own so their pictures show).</summary>
    List<(string Name, DeathScreenInputs? Input, string Late)> DeathDemoCards()
    {
        var c = _config!;
        string Wargear(string part) => c.Weapons.FirstOrDefault(w => w.Name.Contains(part, StringComparison.OrdinalIgnoreCase))?.Name ?? (c.Weapons.Count > 0 ? c.Weapons[0].Name : "");
        string Label(string wargear) => wargear.Length > 0 ? WeaponLabel(wargear).ToUpperInvariant() : "BOLTER";
        string bolter = Wargear("heavy_bolter"), rifle = Wargear("bolter"), grenade = c.Thrown.Count > 0 ? c.Thrown[0].Name : "";
        string grenadeLabel = c.Thrown.Count > 0 ? EquipmentLabel(c.Thrown[0]).ToUpperInvariant() : "FRAG GRENADE";
        var keys = new DeathHint[] { new("ESC", "CHANGE LOADOUT"), new("X", "SPAWN AT", "SPAWN ROOM") };
        var pad = new DeathHint[] { new("START", "CHANGE LOADOUT"), new("D-PAD", "SPAWN AT", "CAPTURE POINT B") };
        DeathScreenInputs Screen(DeathCard? card, DeathHint[] hints, string error = "") => new() { Title = DeathCardRules.Title, Countdown = "RESPAWN IN 3", Card = card, Hints = hints, Error = error };
        // M4 rows (made up): the match's first two perks, so their pictures show.
        (string, string)? DemoPerk(int i) => i < c.Perks.Count ? (Perks.NameOf(c.Perks[i]), c.Perks[i].Name) : null;
        DeathCard WithInfo(DeathCard card, float health, float shield, bool alive, float distance, int perk2) =>
            DeathCardRules.WithKillInfo(card, card.Sequence, card.KillerId, health, shield, 100f, 100f, alive, distance, DemoPerk(0), perk2 >= 0 ? DemoPerk(perk2) : null);
        var killer = WithInfo(new DeathCard(DeathCardKind.Killer, DeathCardRules.SlainBy, "Kasthrax the Unbroken", "CHAOS RAPTOR", Team.Chaos, 0, Label(bolter), bolter, true, 1), 62.4f, 0f, true, 23.4f, 1);
        var slain = WithInfo(new DeathCard(DeathCardKind.Killer, DeathCardRules.SlainBy, "Kasthrax the Unbroken", "CHAOS RAPTOR", Team.Chaos, 0, grenade.Length > 0 ? grenadeLabel : Label(bolter), grenade, false, 7), 0f, 0f, false, 9f, -1);
        var longName = new DeathCard(DeathCardKind.Killer, DeathCardRules.SlainBy, "XxGRIMDARK WARMASTER OF THE EYExX", "CHAOS HAVOC", Team.Chaos, 0, Label(rifle), rifle, false, 2);
        var ally = new DeathCard(DeathCardKind.Ally, DeathCardRules.SlainByAlly, "Brother Castor", "TACTICAL MARINE", Team.SpaceMarines, 0, Label(bolter), bolter, false, 3);
        var own = new DeathCard(DeathCardKind.OwnHand, DeathCardRules.OwnHand, "", "", Team.None, 0, grenadeLabel, grenade, false, 4);
        return
        [
            ("killer", Screen(killer, keys), ""),
            ("killer-slain", Screen(slain, keys), ""),
            ("long-name-pad", Screen(longName, pad), ""),
            ("ally", Screen(ally, keys), ""),
            ("own-hand", Screen(own, keys), ""),
            ("fall", Screen(new DeathCard(DeathCardKind.Fall, DeathCardRules.Fell, "", "", Team.None, 0, "", "", false, 5), keys), ""),
            ("unknown", Screen(DeathCardRules.Unknown(6), [keys[0]]), ""),
            ("error", Screen(longName, pad, "RAPTOR IS NOT A CLASS OF THE SPACE MARINES: YOU RESPAWN AS ASSAULT MARINE"), ""),
            ("no-killer-panel", Screen(null, keys), ""),
            ("late-error", null, "YOUR EMBLEM WAS REFUSED; THE BADGE SHOWS INSTEAD"),
        ];
    }
}
