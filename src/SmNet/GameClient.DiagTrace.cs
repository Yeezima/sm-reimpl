using System.Numerics;
using SmSim;

namespace SmNet;

/// <summary>
/// diag/flight-camera-1129 (DIAGNOSIS INSTRUMENT, never merged): the own server record of the newest snapshot and what this client had predicted for that tick, for the
/// <c>--flight-trace</c> probe (client/NetworkView.FlightTrace.cs). Read only; nothing here changes prediction or reconciliation.
/// </summary>
public sealed partial class GameClient
{
    /// <summary>The own record of the newest full snapshot (after the carries), and its server tick (0: none yet).</summary>
    public PlayerState DiagServerSelf { get; private set; }
    public uint DiagServerSelfTick { get; private set; }
    /// <summary>What this client had predicted for <see cref="DiagServerSelfTick"/> (null: no prediction kept for that tick).</summary>
    public Vector3? DiagPredictedAtServerTick { get; private set; }
    /// <summary>The predicted jump phase / power / grounded for that tick (for a phase mismatch).</summary>
    public PlayerState? DiagPredictedStateAtServerTick { get; private set; }
    /// <summary>Snapshots taken for the own player so far.</summary>
    public int DiagSelfSnapshots { get; private set; }
    /// <summary>Inputs replayed by the last reconciliation.</summary>
    public int DiagReplayed { get; private set; }

    /// <summary>The client clock now and the next scheduled tick (seconds), the tick stretch, early ticks, lead jumps, stall skips.</summary>
    /// <remarks>feel/flight-camera: two fields at the end: the clock the own draw reads (the steady frame clock's value, s) and the frame clock's error (real minus value, ms; 0 in the old mode).</remarks>
    public string DiagSchedule => $"{_clock.Now.TotalSeconds:F5} {_nextTickAt.TotalSeconds:F5} {_tickStretch:F4} {EarlyTicks} {LeadJumps} {StallSkips} {FrameClockValue:F5} {FrameClockError * 1000:F3} {DrawBlendDrops}";

    void DiagNoteSnapshot(uint tick, PlayerState mine, PlayerState? predicted, int replay)
    {
        DiagServerSelf = mine; DiagServerSelfTick = tick;
        DiagPredictedAtServerTick = predicted?.Position;
        DiagPredictedStateAtServerTick = predicted;
        DiagReplayed = replay;
        DiagSelfSnapshots++;
    }
}
