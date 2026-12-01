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
/// </summary>
public sealed partial class GameServer
{
    /// <summary>Bot statuses taken per peer per second (a bot repeats its status once a second and sends each change at once; ours).</summary>
    const double BotStatusRate = 4;

    /// <summary>Statuses taken; refused (not a bot, not Classic PvP, a spectator, an unknown key, over the rate); stale (an older revision than the last taken).</summary>
    public int BotStatusAccepted { get; private set; }
    public int BotStatusRefused { get; private set; }
    public int BotStatusStale { get; private set; }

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
            if (status.Revision == last) { BotStatusAccepted++; return; }
            if (!SpawnChoiceRules.Newer(status.Revision, last)) { BotStatusStale++; return; }
        }
        BotPreset? preset = null;
        if (status.Key.Length > 0 && (preset = BotLoadouts.FindAny(World.Config, status.Key)) is null) { BotStatusRefused++; return; }
        peer.BotStatusRevision = status.Revision;
        BotStatusAccepted++;
        peer.SkillStep = Math.Clamp((int)status.Step, 0, Protocol.MaxSkillStep);
        if (preset is null || string.Equals(preset.Key, peer.BotKey, StringComparison.OrdinalIgnoreCase)) { peer.BotKeyPending = null; return; }
        if (peer.BotKey is null) { NameLoadoutBot(peer, preset.Key, "first report"); return; }   // the first key replaces the join's pool name at once
        peer.BotKeyPending = preset.Key;
        peer.BotKeySawDead = !(World.Players.TryGetValue(peer.PlayerId, out var p) && p.Alive);
        Log?.Invoke($"{Describe(peer.PlayerId)} bot loadout {peer.BotKey} -> {preset.Key}: renamed at its next respawn");
    }

    /// <summary>Each tick: a bot whose preset changed takes its new name once it has died and is alive again (its respawn, when its new loadout applies too).</summary>
    void ApplyPendingBotNames()
    {
        foreach (var peer in _peers.Values)
        {
            if (peer.BotKeyPending is not { } key) continue;
            bool alive = World.Players.TryGetValue(peer.PlayerId, out var p) && p.Alive;
            if (!alive) { peer.BotKeySawDead = true; continue; }
            if (!peer.BotKeySawDead) continue;
            peer.BotKeyPending = null;
            NameLoadoutBot(peer, key, "respawn");
        }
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

    /// <summary>Before a scoreboard: a loadout bot now on the other side (moved at a respawn) takes its preset's name for that side.</summary>
    void RefreshLoadoutBotNames()
    {
        foreach (var peer in _peers.Values)
            if (peer.BotKey is { } key && peer.BotKeyPending is null && World.Players.TryGetValue(peer.PlayerId, out var p) && p.Team != peer.BotKeyTeam) NameLoadoutBot(peer, key, "side change");
    }
}
