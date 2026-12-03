using SmNet;
using SmSim;

namespace SmServer;

/// <summary>
/// Protocol 96 (the Classic bot overhaul M0; ours): a test bot's preset key and skill step (<see cref="BotStatus"/>).
/// <para>
/// **Who may send it:** a peer whose Hello set <see cref="Hello.BotFlag"/> (protocol 37; every bot launcher sets it through <c>--bot</c>), in a Classic PvP match (Annihilation or Seize Ground, not Musou
/// Mode or Warfront). Anything else is dropped and counted (<see cref="BotStatusRefused"/>): a human is never renamed this way and always shows no pip. The flag is self-declared, so the key must
/// name a preset this match offers (<see cref="BotLoadouts.FindAny"/>): a client that claims to be a bot can only take a loadout's name, never free text.
/// </para>
/// <para>
/// **Names (the owner, 2026-12-01):** the bot is named after its preset on the side it plays (<see cref="BotPreset.NameFor"/>: "Breacher" for a Marine, "Scorcher" for Chaos), and the server, the one
/// place that sees every name at once, numbers duplicates with the lowest free capital Roman numeral (<see cref="PlayerNames.Numbered"/>: Breacher, Breacher II, Breacher III). A bot keeps its numeral
/// while its name stands, so the numbering is stable and two bot processes can never pick the same name. The first key a bot reports names it at once (it replaces the pool name of its join);
/// a changed key renames it at its next respawn (the server waits until it has seen the player dead and then alive again), with its new loadout, which the bot sends in a Setup the same way.
/// </para>
/// <para>**Skill step:** taken at once (0..5) and relayed in the scoreboard rows (<see cref="ScoreEntry.SkillStep"/>).</para>
/// <para>
/// **Look** (decision 2026-12-02-bot-chapters-armour): a bot's chapter colours and armour set travel the existing appearance path: in the Hello, and in a Setup that applies at the respawn,
/// checked by the server's appearance rules like anyone's. <see cref="BotStatus.LookNow"/> shows a living bot's pending Setup look at once (skill step 5's Legion of the Damned); its loadout
/// part still waits for the respawn. Only for a bot in Classic PvP, only while it lives.
/// </para>
/// </summary>
public sealed partial class GameServer
{
    /// <summary>Bot statuses taken per peer per second (a bot repeats its status once a second and sends each change at once; ours).</summary>
    const double BotStatusRate = 4;

    /// <summary>Statuses taken; refused (not a bot, not Classic PvP, a spectator, an unknown key, over the rate); stale (an older revision than the last taken).</summary>
    public int BotStatusAccepted { get; private set; }
    public int BotStatusRefused { get; private set; }
    public int BotStatusStale { get; private set; }

    /// <summary>How often an unworn first key is checked again between respawns (ours; re-review polish 2).</summary>
    static readonly TimeSpan BotKeyCheckInterval = TimeSpan.FromSeconds(1);

    /// <summary>Whether this match takes bot statuses: Classic PvP (team rules, not Musou Mode or Warfront).</summary>
    bool TakesBotStatus => World.ClassicPvp && !World.Config.Extras.HasFlag(ContentExtras.Warfront);

    void OnBotStatus(Peer peer, BotStatus status)
    {
        peer.LastHeard = _clock.Now;
        if (!peer.Bot || peer.Spectator || !TakesBotStatus) { BotStatusRefused++; return; }
        peer.BotStatusRequests ??= new TokenBucket(BotStatusRate, BotStatusRate);
        if (!peer.BotStatusRequests.TryTake(_clock.Now)) { BotStatusRefused++; return; }
        if (peer.BotStatusRevision is { } last)
        {
            if (status.Revision == last) { BotStatusAccepted++; if (status.ShowLookNow) ShowBotLookNow(peer); return; }   // a resend; the Setup it waits for may have arrived since
            if (!SpawnChoiceRules.Newer(status.Revision, last)) { BotStatusStale++; return; }
        }
        BotPreset? preset = null;
        if (status.Key.Length > 0 && (preset = BotLoadouts.FindAny(World.Config, status.Key)) is null) { BotStatusRefused++; return; }
        peer.BotStatusRevision = status.Revision;
        BotStatusAccepted++;
        peer.SkillStep = Math.Clamp((int)status.Step, 0, Protocol.MaxSkillStep);
        if (status.ShowLookNow) ShowBotLookNow(peer);
        if (preset is null || string.Equals(preset.Key, peer.BotKey, StringComparison.OrdinalIgnoreCase)) { peer.BotKeyPending = null; return; }
        if (peer.BotKey is null)
        {
            // The first key replaces the join's pool name at once, if the bot wears that loadout (Fable review L6); else as soon as it does (no death needed).
            if (WornPreset(peer, preset)) { peer.BotKeyPending = null; NameLoadoutBot(peer, preset.Key, "first report"); }
            else if (!string.Equals(peer.BotKeyPending, preset.Key, StringComparison.OrdinalIgnoreCase))
            {
                peer.BotKeyPending = preset.Key;
                peer.BotKeyNextCheck = _clock.Now + BotKeyCheckInterval;
                Log?.Invoke($"{Describe(peer.PlayerId)} bot loadout {preset.Key} (first report): not worn yet, named once it is");
            }
            return;
        }
        if (string.Equals(preset.Key, peer.BotKeyPending, StringComparison.OrdinalIgnoreCase)) return;   // the same change again (a newer revision for a step change): keep the death already seen (M0 live check)
        if (WornPreset(peer, preset))   // re-review polish 1: the status came after the respawn that already applied its Setup: the new name now, not a life later
        {
            peer.BotKeyPending = null; peer.BotKeySawDead = false;
            NameLoadoutBot(peer, preset.Key, "change, already worn");
            return;
        }
        peer.BotKeyPending = preset.Key;
        peer.BotKeySawDead = !(World.Players.TryGetValue(peer.PlayerId, out var p) && p.Alive);
        Log?.Invoke($"{Describe(peer.PlayerId)} bot loadout {peer.BotKey} -> {preset.Key}: renamed at its next respawn");
    }

    /// <summary>A living bot's pending Setup look shown now (<see cref="BotStatus.LookNow"/>): the appearance part of <see cref="PromoteAppearances"/>, early; the loadout waits for the respawn.</summary>
    void ShowBotLookNow(Peer peer)
    {
        var a = peer.Appearance;
        if (a.Pending is not { } code || !(World.Players.TryGetValue(peer.PlayerId, out var p) && p.Alive) || a.PendingRace != a.Race) return;
        if (code != a.Wanted) { a.Wanted = code; a.Version = a.PendingVersion; Log?.Invoke($"{Describe(peer.PlayerId)} bot look shown now (version {a.Version})"); }
        a.Pending = null;
    }

    /// <summary>Each tick: a bot whose preset changed takes its new name once it has died and is alive again (its respawn, when its new loadout applies too).</summary>
    void ApplyPendingBotNames()
    {
        foreach (var peer in _peers.Values)
        {
            if (peer.BotKeyPending is not { } key) continue;
            bool alive = World.Players.TryGetValue(peer.PlayerId, out var p) && p.Alive;
            if (!alive) { peer.BotKeySawDead = true; continue; }
            bool first = peer.BotKey is null;
            if (!first && !peer.BotKeySawDead) continue;
            if (first && !peer.BotKeySawDead && _clock.Now < peer.BotKeyNextCheck) continue;   // re-review polish 2: an unworn first key is checked at a respawn or once a second, not every tick
            if (first) { peer.BotKeyNextCheck = _clock.Now + BotKeyCheckInterval; peer.BotKeySawDead = false; }
            bool worn = BotLoadouts.FindAny(World.Config, key) is { } preset && WornPreset(peer, preset);
            if (first) { if (worn) { peer.BotKeyPending = null; NameLoadoutBot(peer, key, "first report, now worn"); } continue; }
            peer.BotKeyPending = null;
            peer.BotKeySawDead = false;
            // Fable review L6: a Setup the server refused or resolved to other items leaves the old loadout on: the old name stays (the bot's next status revision asks again).
            if (worn) NameLoadoutBot(peer, key, "respawn");
            else Log?.Invoke($"{Describe(peer.PlayerId)} bot loadout {peer.BotKey} -> {key}: not renamed at the respawn (the loadout worn is not {key}: its Setup was refused or defaulted)");
        }
    }

    /// <summary>
    /// Fable review L6: whether the bot's player wears <paramref name="preset"/> now (its weapons, equipment and perks as the preset resolves for its current class, every rule applied), so a name
    /// never claims a loadout the server did not give (a refused or defaulted Setup or Hello).
    /// </summary>
    bool WornPreset(Peer peer, BotPreset preset)
    {
        if (!World.Players.TryGetValue(peer.PlayerId, out var p) || !p.Alive) return false;
        var pick = BotLoadouts.Resolve(World.Config, p.Class, preset);
        if (!pick.Legal) return false;
        var want = Loadouts.Choose(World.Config, p, pick.Primary, pick.Pistol, pick.Melee, pick.Equipment, pick.Perk1, pick.Perk2, pick.Second);
        return want.Primary == p.Primary && want.Second == p.Second && want.Pistol == p.Pistol && want.MeleeChoice == p.MeleeChoice
            && want.Equipment == p.Equipment && want.Perk1 == p.Perk1 && want.Perk2 == p.Perk2;
    }

    /// <summary>Names <paramref name="peer"/> after preset <paramref name="key"/> on the side it plays, numbered against every other connected player's name.</summary>
    void NameLoadoutBot(Peer peer, string key, string why)
    {
        if (BotLoadouts.FindAny(World.Config, key) is not { } preset) return;
        var team = World.Players.TryGetValue(peer.PlayerId, out var p) ? p.Team : Team.None;
        string old = peer.Name;
        peer.BotKey = preset.Key;
        peer.BotKeyTeam = team;
        peer.Name = PlayerNames.Numbered(preset.NameFor(team), name => NameTaken(name, except: peer));
        peer.NameRace = Race.None;   // a loadout name: never renamed by race
        if (old != peer.Name) Log?.Invoke($"player {peer.PlayerId} ({(old.Length > 0 ? old : "no name")}) bot loadout {preset.Key} ({why}): named \"{peer.Name}\"");
    }

    /// <summary>
    /// Before a scoreboard: a loadout bot now on the other side (the team balance moves a player at its respawn) takes its preset's name for that side, by the same rule as every rename
    /// (re-review polish 3): only while it wears that preset on its new class. A side move whose class swap did not carry the loadout over keeps the old name until the bot's re-sent
    /// Setup applies at its next respawn.
    /// </summary>
    void RefreshLoadoutBotNames()
    {
        foreach (var peer in _peers.Values)
            if (peer.BotKey is { } key && peer.BotKeyPending is null && World.Players.TryGetValue(peer.PlayerId, out var p) && p.Team != peer.BotKeyTeam
                && BotLoadouts.FindAny(World.Config, key) is { } preset && WornPreset(peer, preset))
                NameLoadoutBot(peer, key, "side change");
    }
}
