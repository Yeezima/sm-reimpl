using SmNet;
using SmSim;

namespace SmServer;

/// <summary>
/// Death screen redesign M4 (protocol 96; owner round 4, 2026-12-01): with each snapshot, the recipient gets a <see cref="KillInfo"/> for every kill entry that snapshot carries
/// whose victim it is and that another player caused (<see cref="World.KillerAtKillOf"/>). The entries repeat until a snapshot carrying them is acknowledged
/// (<see cref="KillsFor"/>), and so does the message, then it goes out with <see cref="KillInfoAfterAck"/> more snapshots (lead 44, 2026-12-03: the acknowledgement covers the
/// snapshot, not this separate packet, which loss can drop on its own): no acknowledgement path of its own. Nobody else ever receives it.
/// </summary>
public sealed partial class GameServer
{
    /// <summary>
    /// The killer messages that go with a snapshot to <paramref name="victim"/> whose client has acknowledged every death up to <paramref name="acked"/>: one per death among the
    /// snapshot's kill entries (the same window as <see cref="KillsFor"/>) whose victim is <paramref name="victim"/> and whose killer was another player.
    /// </summary>
    public static KillInfo[] KillInfosFor(World world, int acked, int victim) => KillerRecordsFor(world, acked, victim).Select(Protocol.KillInfoOf).ToArray();

    /// <summary>The simulation's records behind <see cref="KillInfosFor"/>, with their full kill sequences (the wire's message carries only the low 16 bits).</summary>
    static KillerAtKill[] KillerRecordsFor(World world, int acked, int victim)
    {
        if (victim <= 0) return [];
        List<KillerAtKill>? records = null;
        foreach (var k in world.KillLog.Where(k => k.Sequence > acked).Take(Protocol.MaxSnapshotKills))
            if (k.Victim == victim && k.Killer > 0 && k.Killer != victim && k.Killer <= ushort.MaxValue && world.KillerAtKillOf(k.Sequence) is { } at)
                (records ??= []).Add(at);
        return records?.ToArray() ?? [];
    }

    /// <summary>Snapshots that still carry a killer message after its kill entry was acknowledged (ours, lead 44 2026-12-03).</summary>
    public const int KillInfoAfterAck = 3;

    /// <summary>
    /// One snapshot's step of the after-acknowledgement tail: <paramref name="current"/> are the sequences sent with this snapshot's kill entries (each reset to
    /// <see cref="KillInfoAfterAck"/>); every other sequence in <paramref name="tail"/> at or below <paramref name="acked"/> is returned to be sent once more and counts down,
    /// leaving the tail after its last copy. A sequence above <paramref name="acked"/> that is no longer current (pruned from the log) is dropped.
    /// </summary>
    public static List<int> KillInfoTailStep(Dictionary<int, int> tail, int acked, IReadOnlyCollection<int> current)
    {
        foreach (int s in current) tail[s] = KillInfoAfterAck;
        var again = new List<int>();
        foreach (int s in tail.Keys.ToList())
        {
            if (current.Contains(s)) continue;
            if (s > acked) { tail.Remove(s); continue; }
            again.Add(s);
            if (--tail[s] <= 0) tail.Remove(s);
        }
        return again;
    }

    /// <summary>Sends <paramref name="peer"/>'s killer messages alongside its snapshot (protocol 96), then the after-acknowledgement copies (<see cref="KillInfoTailStep"/>).</summary>
    void SendKillInfos(int connection, Peer peer)
    {
        if (peer.Spectator) { peer.KillInfoTail.Clear(); return; }
        var records = KillerRecordsFor(World, peer.AckedKill, peer.PlayerId);
        foreach (var at in records) _transport.Send(connection, Protocol.Write(Protocol.KillInfoOf(at)));
        if (records.Length == 0 && peer.KillInfoTail.Count == 0) return;
        // Re-review nit (2026-12-03): the tail is keyed by the full kill sequence, as the acknowledgement and World.KillerAtKillOf are (the message's 16-bit sequence wrapped after 65,535 kills).
        foreach (int s in KillInfoTailStep(peer.KillInfoTail, peer.AckedKill, records.Select(r => r.Sequence).ToArray()))
            if (World.KillerAtKillOf(s) is { } at && at.Victim == peer.PlayerId) _transport.Send(connection, Protocol.Write(Protocol.KillInfoOf(at)));
    }
}
