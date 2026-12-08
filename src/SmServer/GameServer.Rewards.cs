using SmNet;
using SmSim;

namespace SmServer;

/// <summary>
/// W4b fidelity close-out (protocol 98): with each snapshot, a player who earned server rewards in the last <see cref="World.RewardMemoryTicks"/> ticks (<see cref="World.RecentRewards"/>: capture,
/// uncapture, savior, reinforcement, death from above, long shot) gets a <see cref="RewardEvents"/> naming them. No acknowledgement: each reward goes out with every snapshot while it is recent
/// (several times at any snapshot rate), and the client keeps the first copy of each sequence. Nobody else receives a player's rewards; a spectator receives none.
/// </summary>
public sealed partial class GameServer
{
    /// <summary>The rewards that go with a snapshot to <paramref name="player"/>: its recent ones, the newest <see cref="Protocol.MaxRewardViews"/> (oldest first); empty for none.</summary>
    public static RewardView[] RewardsFor(World world, int player)
    {
        if (player <= 0 || world.RecentRewards.Count == 0) return [];
        var mine = new List<RewardView>();
        foreach (var r in world.RecentRewards)
            if (r.Player == player && r.Player <= ushort.MaxValue) mine.Add(new RewardView(r.Sequence & 0xFFFF, r.Player, r.Kind));
        return mine.Count > Protocol.MaxRewardViews ? mine.GetRange(mine.Count - Protocol.MaxRewardViews, Protocol.MaxRewardViews).ToArray() : mine.ToArray();
    }

    /// <summary>Sends <paramref name="peer"/>'s recent rewards alongside its snapshot (nothing without any).</summary>
    void SendRewardsTo(int connection, Peer peer)
    {
        if (peer.Spectator) return;
        var rewards = RewardsFor(World, peer.PlayerId);
        if (rewards.Length > 0) _transport.Send(connection, Protocol.Write(new RewardEvents(rewards)));
    }
}
