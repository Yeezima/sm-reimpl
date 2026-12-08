namespace SmNet;

/// <summary>
/// W4b (protocol 98; ours): the next-map vote of a rotating server. <see cref="CurrentMapVote"/> is the newest <see cref="MapVoteOffer"/> (null: none this match); <see cref="VoteForMap"/> sends the own
/// vote. These are the hook for a vote screen: no client screen shows the vote yet (a new UI element needs the owner's approved mockup first); until then nobody's client votes and the server
/// plays its rotation's next map.
/// </summary>
public sealed partial class GameClient
{
    /// <summary>The newest next-map vote the server sent (about once a second while its match has ended), or null.</summary>
    public MapVoteOffer? CurrentMapVote { get; private set; }

    void OnMapVoteOffer(MapVoteOffer o) => CurrentMapVote = o;

    /// <summary>
    /// Votes for choice <paramref name="choice"/> of <see cref="CurrentMapVote"/> (-1: takes the vote back). False when not connected, a spectator, or the index is outside the offer. The server takes it only
    /// while the vote is open and only from a human player; send again to change it (idempotent; a screen repeats it until <see cref="MapVoteOffer.Own"/> shows it).
    /// </summary>
    public bool VoteForMap(int choice)
    {
        if (Status != ClientStatus.Connected || _options.Observer || CurrentMapVote is not { } offer || choice < -1 || choice >= offer.Choices.Length) return false;
        _transport.Send(Protocol.Write(new MapVote(_session, choice)));
        return true;
    }
}
