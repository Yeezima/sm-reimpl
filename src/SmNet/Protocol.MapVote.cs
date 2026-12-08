using System.Text;

namespace SmNet;

/// <summary>One map a <see cref="MapVoteOffer"/> offers: its name (a Classic map's archive name, as a Challenge names it) and the votes it has.</summary>
public readonly record struct MapVoteChoice(string Map, int Votes);

/// <summary>
/// Server to client (W4b, protocol 98; the owner's pick of 2026-12-08, item 10: "Next-map vote"; ours, docs/changes-from-original.md "Next-map vote"): a rotating server's vote for the next map,
/// sent about once a second to every human player while its match has ended. <paramref name="Choices"/>: 2 or 3 maps, the first the rotation's own next map; <paramref name="Own"/> the
/// recipient's vote (an index, -1 none); <paramref name="SecondsLeft"/> until the vote closes (0..255); <paramref name="Result"/> the winning index once closed (-1 still open). Kind 28, count u8,
/// per choice name length u8, ASCII name and votes u8, then own u8 (255 none), seconds u8 and result u8 (255 open): at most 83 bytes.
/// </summary>
public sealed record MapVoteOffer(MapVoteChoice[] Choices, int Own, int SecondsLeft, int Result) : Message
{
    public bool Open => Result < 0;
}

/// <summary>
/// Client to server (W4b, protocol 98): the sender's vote in the current <see cref="MapVoteOffer"/> (<paramref name="Choice"/> an index; -1 takes the vote back). Idempotent: the client may repeat it;
/// a later one replaces it. Taken only from a joined human player (not a test bot or a spectator) while the vote is open. Kind 29, session u32, choice u8 (255 none): 6 bytes.
/// </summary>
public sealed record MapVote(uint Session, int Choice) : Message;

public static partial class Protocol
{
    /// <summary>Most maps a <see cref="MapVoteOffer"/> offers (the owner's pick: three).</summary>
    public const int MaxVoteChoices = 3;
    /// <summary>Bytes of a <see cref="MapVote"/>, the kind byte included.</summary>
    public const int MapVoteBytes = 6;
    const byte NoVoteByte = 255;

    static byte VoteIndex(int index) => index is >= 0 and < MaxVoteChoices ? (byte)index : NoVoteByte;

    static void WriteMapVoteOffer(Writer w, MapVoteOffer o)
    {
        if (o.Choices.Length is < 2 or > MaxVoteChoices) throw new ArgumentException($"A map vote offers 2 to {MaxVoteChoices} maps.");
        foreach (var c in o.Choices)
            if (!IsMapName(c.Map) || c.Votes is < 0 or > 255) throw new ArgumentException($"A vote's map is a map name (at most {MaxMapName}) with 0..255 votes.");
        if (o.Own >= o.Choices.Length || o.Result >= o.Choices.Length) throw new ArgumentException("A vote's own choice and result index its maps.");
        w.U8((byte)Kind.MapVoteOffer); w.U8((byte)o.Choices.Length);
        foreach (var c in o.Choices)
        {
            var name = Encoding.ASCII.GetBytes(c.Map);
            w.U8((byte)name.Length); w.Bytes(name); w.U8((byte)c.Votes);
        }
        w.U8(VoteIndex(o.Own)); w.U8((byte)Math.Clamp(o.SecondsLeft, 0, 255)); w.U8(VoteIndex(o.Result));
    }

    static MapVoteOffer? ReadMapVoteOffer(ref Reader r)
    {
        int n = r.U8();
        if (n is < 2 or > MaxVoteChoices) return null;
        var choices = new MapVoteChoice[n];
        for (int k = 0; k < n; k++)
        {
            int length = r.U8();
            if (length is 0 or > MaxMapName) return null;
            string map = Encoding.ASCII.GetString(r.Bytes(length));
            if (!IsMapName(map)) return null;
            choices[k] = new MapVoteChoice(map, r.U8());
        }
        int own = r.U8(), seconds = r.U8(), result = r.U8();
        if ((own != NoVoteByte && own >= n) || (result != NoVoteByte && result >= n)) return null;
        return new MapVoteOffer(choices, own == NoVoteByte ? -1 : own, seconds, result == NoVoteByte ? -1 : result);
    }

    static void WriteMapVote(Writer w, MapVote v)
    {
        if (v.Choice < -1 || v.Choice >= MaxVoteChoices) throw new ArgumentException($"A vote is -1 (none) or 0..{MaxVoteChoices - 1}.");
        w.U8((byte)Kind.MapVote); w.U32(v.Session); w.U8(VoteIndex(v.Choice));
    }

    static MapVote? ReadMapVote(ref Reader r)
    {
        uint session = r.U32();
        int choice = r.U8();
        if (choice != NoVoteByte && choice >= MaxVoteChoices) return null;
        return new MapVote(session, choice == NoVoteByte ? -1 : choice);
    }
}
