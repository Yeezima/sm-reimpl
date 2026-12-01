using SmNet;
using SmSim;

namespace SmServer;

/// <summary>
/// Death screen redesign M4 (protocol 96; owner round 4, 2026-12-01): with each snapshot, the recipient gets a <see cref="KillInfo"/> for every kill entry that snapshot carries
/// whose victim it is and that another player caused (<see cref="World.KillerAtKillOf"/>). The entries repeat until a snapshot carrying them is acknowledged
/// (<see cref="KillsFor"/>), and so does the message: no acknowledgement path of its own. Nobody else ever receives it.
/// </summary>
public sealed partial class GameServer
{
    /// <summary>
    /// The killer messages that go with a snapshot to <paramref name="victim"/> whose client has acknowledged every death up to <paramref name="acked"/>: one per death among the
    /// snapshot's kill entries (the same window as <see cref="KillsFor"/>) whose victim is <paramref name="victim"/> and whose killer was another player.
    /// </summary>
    public static KillInfo[] KillInfosFor(World world, int acked, int victim)
    {
        if (victim <= 0) return [];
        List<KillInfo>? infos = null;
        foreach (var k in world.KillLog.Where(k => k.Sequence > acked).Take(Protocol.MaxSnapshotKills))
            if (k.Victim == victim && k.Killer > 0 && k.Killer != victim && k.Killer <= ushort.MaxValue && world.KillerAtKillOf(k.Sequence) is { } at)
                (infos ??= []).Add(Protocol.KillInfoOf(at));
        return infos?.ToArray() ?? [];
    }

    /// <summary>Sends <paramref name="peer"/>'s killer messages alongside its snapshot (protocol 96).</summary>
    void SendKillInfos(int connection, Peer peer)
    {
        if (peer.Spectator) return;
        foreach (var info in KillInfosFor(World, peer.AckedKill, peer.PlayerId)) _transport.Send(connection, Protocol.Write(info));
    }
}
