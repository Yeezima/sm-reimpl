using SmSim;

namespace SmNet;

/// <summary>
/// Move fire (player feel item 1b, review MIN-3): which own state is "before" a tick's input, for the own-shot picture (<see cref="GameClient.TryPredictedBefore"/>,
/// <see cref="MoveFire.ShotRay"/>). Pure, so the choice is unit-tested without a connection.
/// </summary>
public static class PredictedBefore
{
    /// <summary>
    /// The state before <paramref name="tick"/>'s input: the kept prediction after <c>tick - 1</c>; else the acknowledged server state when <c>tick - 1</c> is the acknowledged tick
    /// (a catch-up frame right after the acknowledgement); else <paramref name="previousPredicted"/> when <paramref name="tick"/> is the newest predicted tick; else none (false).
    /// </summary>
    /// <param name="history">The kept prediction after a tick (null: not kept).</param>
    /// <param name="acknowledgedTick">The newest acknowledged server tick (0: none).</param>
    public static bool Select(uint tick, Func<uint, PlayerState?> history, uint acknowledgedTick, PlayerState acknowledged, uint newestTick, PlayerState previousPredicted, out PlayerState state)
    {
        state = default;
        if (tick == 0) return false;
        if (history(tick - 1) is { } kept) { state = kept; return true; }
        if (acknowledgedTick != 0 && acknowledgedTick == tick - 1) { state = acknowledged; return true; }
        if (tick == newestTick) { state = previousPredicted; return true; }
        return false;
    }
}
