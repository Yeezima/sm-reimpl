using SmNet;
using SmSim;

namespace SmServer;

/// <summary>
/// W4b (protocol 98; the owner's pick of 2026-12-08, item 10: "Next-map vote"; docs/changes-from-original.md "Next-map vote": a missing original feature, the original's summary screen offered a
/// vote, with our rules): a rotating server's vote for the next map, off unless <c>--map-vote on</c> (the default until a client vote screen ships; owner-confirmed 2026-12-08, lead 52 item 2) and never in the faithful
/// profile (<see cref="ServerCommandLine.MapVoteChoicesFor"/>). Its supervisor names
/// the choices (<see cref="ServerOptions.MapVoteChoices"/>: the rotation's own next map first, then up to two other maps of the rotation). From the end of the match until
/// <see cref="VoteCloseSeconds"/> before the clients rejoin, every human player gets a <see cref="MapVoteOffer"/> about once a second and may vote (<see cref="MapVote"/>; test bots and spectators
/// do not vote, ours); then the vote closes: the most votes wins, a tie is drawn at random among the tied maps, and with no vote the rotation's next map plays (the normal rotation). A winner
/// other than that goes to the supervisor as a pick (<see cref="VotedMap"/>, Program.cs), which plays it next and then goes on with the rotation. No vote while the developer tools picked a map.
/// </summary>
public sealed partial class GameServer
{
    /// <summary>Seconds before the clients rejoin that the vote closes, so the result shows a moment (ours).</summary>
    public const float VoteCloseSeconds = 2f;

    readonly Dictionary<int, int> _mapVotes = new();
    int _mapVoteResult = -1;
    Random? _mapVoteRandom;

    /// <summary>The vote's choices (2 or 3 maps), or null when this server holds no vote.</summary>
    public IReadOnlyList<string>? MapVoteChoices => _options.MapVoteChoices is { Count: >= 2 } choices && World.Rules is { RotatesAfterMatch: true } ? choices : null;

    /// <summary>Whether the vote runs now: a vote server whose match has ended, with no developer-tools pick.</summary>
    bool MapVoteActive => MapVoteChoices is not null && World.State == MatchState.Ended && PickedMap is null;

    /// <summary>Whether the vote is open (active and not yet closed).</summary>
    public bool MapVoteOpen => MapVoteActive && _mapVoteResult < 0;

    /// <summary>The closed vote's winning index (-1: open, or no vote).</summary>
    public int MapVoteResult => MapVoteActive ? _mapVoteResult : -1;

    /// <summary>Whether the restart clock has come down to the vote's close.</summary>
    bool MapVoteCloseDue => World.TicksLeft <= MatchFlowWire.RotationRejoinTicks + (uint)MathF.Round(VoteCloseSeconds * World.Config.TickRate);

    /// <summary>
    /// The map the supervisor should start instead of the rotation's next one: the vote's winner when it is not the rotation's own next map; null otherwise (no vote, nobody voted, or the next map
    /// won). Closes an open vote first.
    /// </summary>
    public string? VotedMap
    {
        get
        {
            if (!MapVoteActive) return null;
            if (_mapVoteResult < 0) CloseMapVote();
            return _mapVoteResult > 0 ? MapVoteChoices![_mapVoteResult] : null;
        }
    }

    /// <summary>The votes counted now: each human player still in the match, by choice.</summary>
    int[] MapVoteTally()
    {
        var tally = new int[MapVoteChoices?.Count ?? 0];
        foreach (var (player, choice) in _mapVotes)
            if (choice >= 0 && choice < tally.Length && PeerOf(player) is { Bot: false, Spectator: false }) tally[choice]++;
        return tally;
    }

    /// <summary>
    /// The winner of <paramref name="tally"/>: the most votes; a tie drawn by <paramref name="random"/> among the tied; no vote at all: choice 0, the rotation's own next map (ours throughout).
    /// </summary>
    public static int MapVoteWinner(IReadOnlyList<int> tally, Random random)
    {
        int best = tally.Count == 0 ? 0 : tally.Max();
        if (best <= 0) return 0;
        var tied = Enumerable.Range(0, tally.Count).Where(i => tally[i] == best).ToList();
        return tied.Count == 1 ? tied[0] : tied[random.Next(tied.Count)];
    }

    void CloseMapVote()
    {
        _mapVoteRandom ??= _options.MapVoteSeed is { } seed ? new Random(seed) : new Random();
        var tally = MapVoteTally();
        _mapVoteResult = MapVoteWinner(tally, _mapVoteRandom);
        var choices = MapVoteChoices!;
        Log?.Invoke($"map vote: {string.Join(", ", choices.Select((m, i) => $"{m} {tally[i]}"))}; {(tally.Sum() == 0 ? "nobody voted: the rotation's next map" : "the next map")} is {choices[_mapVoteResult]}");
    }

    /// <summary>About once a second (with the scoreboards): forgets the vote outside an ended match, closes it when due, and sends every human player the offer.</summary>
    void MapVoteTick()
    {
        if (!MapVoteActive)
        {
            _mapVotes.Clear(); _mapVoteResult = -1;
            return;
        }
        if (_mapVoteResult < 0 && MapVoteCloseDue) CloseMapVote();
        foreach (var (connection, peer) in _peers)
            if (!peer.Bot && !peer.Spectator) _transport.Send(connection, Protocol.Write(MapVoteOfferFor(peer.PlayerId)));
    }

    /// <summary>The offer as player <paramref name="player"/> sees it now (its own vote marked).</summary>
    public MapVoteOffer MapVoteOfferFor(int player)
    {
        var choices = MapVoteChoices!;
        var tally = MapVoteTally();
        uint close = MatchFlowWire.RotationRejoinTicks + (uint)MathF.Round(VoteCloseSeconds * World.Config.TickRate);
        int seconds = _mapVoteResult >= 0 || World.TicksLeft <= close ? 0 : (int)MathF.Ceiling((World.TicksLeft - close) / (float)World.Config.TickRate);
        return new MapVoteOffer(choices.Select((m, i) => new MapVoteChoice(m, Math.Min(tally[i], 255))).ToArray(), _mapVotes.GetValueOrDefault(player, -1), seconds, _mapVoteResult);
    }

    /// <summary>W4b review (M2): votes a second taken from one peer, and the burst (ours; a person changes a vote far less often).</summary>
    const double MapVoteRate = 4;

    /// <summary>Votes refused (closed or no vote, a bot or spectator, a choice out of range, over the rate).</summary>
    public int MapVotesRefused { get; private set; }

    /// <summary>
    /// A player's vote: taken while the vote is open, from a human player (a test bot's or spectator's is ignored), at most <see cref="MapVoteRate"/> a second per peer (W4b review M2: each taken
    /// vote is answered); -1 takes it back. The sender gets the offer at once.
    /// </summary>
    void OnMapVote(int connection, Peer peer, MapVote vote)
    {
        if (!MapVoteOpen || peer.Bot || peer.Spectator || vote.Choice >= MapVoteChoices!.Count) { MapVotesRefused++; return; }
        peer.MapVotes ??= new TokenBucket(MapVoteRate, MapVoteRate);
        if (!peer.MapVotes.TryTake(_clock.Now)) { MapVotesRefused++; return; }
        if (vote.Choice < 0) _mapVotes.Remove(peer.PlayerId); else _mapVotes[peer.PlayerId] = vote.Choice;
        _transport.Send(connection, Protocol.Write(MapVoteOfferFor(peer.PlayerId)));
    }
}
