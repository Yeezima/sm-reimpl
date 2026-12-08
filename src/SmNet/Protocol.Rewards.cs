using SmSim;

namespace SmNet;

/// <summary>One server reward on the wire (W4b, protocol 98): its 16-bit <paramref name="Sequence"/> (repeat detection), the player who earned it (1..65535) and the reward.</summary>
public readonly record struct RewardView(int Sequence, int Player, RewardKind Kind);

/// <summary>
/// Server to client (W4b fidelity close-out, protocol 98; the owner's picks of 2026-12-08): the rewards only the server decides (<see cref="RewardKind"/>: capture, uncapture, savior, reinforcement,
/// death from above, long shot) that the recipient earned in the last <see cref="World.RewardMemoryTicks"/> ticks, sent with each snapshot while there are any (unreliable like the kill entries,
/// so each goes out several times; the client keeps the first copy of each sequence). Kind 27, count u8 (1..<see cref="Protocol.MaxRewardViews"/>), then per reward sequence u16, player u16 and
/// kind u8: 7 to 42 bytes.
/// </summary>
public sealed record RewardEvents(RewardView[] Rewards) : Message;

public static partial class Protocol
{
    /// <summary>Most rewards one <see cref="RewardEvents"/> carries (the newest; ours: far more than a player earns in half a second).</summary>
    public const int MaxRewardViews = 8;
    /// <summary>Bytes of one reward in a <see cref="RewardEvents"/>.</summary>
    public const int RewardViewBytes = 5;

    static void WriteRewards(Writer w, RewardEvents m)
    {
        if (m.Rewards.Length is 0 or > MaxRewardViews) throw new ArgumentException($"A reward message carries 1 to {MaxRewardViews} rewards.");
        foreach (var r in m.Rewards)
            if (!PlayerId16(r.Player) || !ServerRewards.IsKnown(r.Kind)) throw new ArgumentException("A reward names a player 1..65535 and a known reward.");
        w.U8((byte)Kind.RewardEvents); w.U8((byte)m.Rewards.Length);
        foreach (var r in m.Rewards) { w.U16((ushort)(r.Sequence & 0xFFFF)); w.U16((ushort)r.Player); w.U8((byte)r.Kind); }
    }

    static RewardEvents? ReadRewards(ref Reader r)
    {
        int n = r.U8();
        if (n is 0 or > MaxRewardViews) return null;
        var rewards = new RewardView[n];
        for (int k = 0; k < n; k++)
        {
            int sequence = r.U16(), player = r.U16();
            var kind = (RewardKind)r.U8();
            if (!PlayerId16(player) || !ServerRewards.IsKnown(kind)) return null;
            rewards[k] = new RewardView(sequence, player, kind);
        }
        return new RewardEvents(rewards);
    }
}
