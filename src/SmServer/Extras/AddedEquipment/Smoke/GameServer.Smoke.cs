using SmNet;
using SmNet.Extras.AddedEquipment;
using SmSim.Extras.AddedEquipment;

namespace SmServer;

/// <summary>
/// The smoke grenade on the server (stims-1213 T3; docs/added-content.md section 21; Classic Extended only, from <c>AddedEquipmentSend</c>): the world's cloud list
/// (<see cref="SmSim.World.SmokeClouds"/>) to every client in envelope tag 54, kind 2 (<see cref="AddedEquipmentWire"/>), on every change and again at <see cref="AddedEquipmentWire.ResendHz"/>
/// while not empty (a late joiner, a lost datagram); its change to empty goes in <see cref="AddedEquipmentWire.FlashRepeats"/> consecutive messages. Each new cloud is logged.
/// </summary>
public sealed partial class GameServer
{
    byte[]? _smokeLast;
    uint _smokeNext;
    int _smokeEmptyLeft;

    /// <summary>Smoke cloud lists sent (messages).</summary>
    public int SmokeListsSent { get; private set; }

    partial void SmokeCreated()
    {
        var t = World.Config.AddedEquipmentTuning;   // tuning-panel M3e: the values in force at the start (a promoted tuning default included)
        Log?.Invoke($"smoke: clouds {t.SmokeRadius * 2f:0.#} m across, opaque to {t.SmokeOpaqueSeconds:0.#} s, gone at {t.SmokeSeconds:0.#} s, at most {AddedEquipmentRules.MaxSmokeClouds} (rules {AddedEquipmentRules.Version})");
    }

    partial void SmokeSend()
    {
        var w = World;
        uint tick = w.Tick;
        foreach (var (cloud, owner) in w.SmokeCloudsMadeThisTick)
            Log?.Invoke($"smoke: cloud #{cloud.Id} by player {owner} at {cloud.Centre.X:0.0},{cloud.Centre.Y:0.0},{cloud.Centre.Z:0.0} from tick {cloud.StartTick} to {cloud.EndTick} ({w.SmokeClouds.Count} live)");
        var clouds = w.SmokeClouds;
        var list = AddedEquipmentWire.Encode(clouds);
        bool changed = _smokeLast is null ? clouds.Count > 0 : !list.AsSpan().SequenceEqual(_smokeLast);
        if (changed) _smokeEmptyLeft = clouds.Count == 0 ? AddedEquipmentWire.FlashRepeats : 0;
        if (!changed && !(clouds.Count > 0 && tick >= _smokeNext) && _smokeEmptyLeft <= 0) return;
        if (_smokeEmptyLeft > 0) _smokeEmptyLeft--;   // the change to empty counts as the first of its repeats
        _smokeLast = list;
        _smokeNext = tick + (uint)Math.Max(1, (int)Math.Round(Math.Max(1, w.Config.TickRate) / AddedEquipmentWire.ResendHz));
        if (SendExtras(new ExtrasUpdate(tick, [(AddedEquipmentWire.Tag, list)]))) SmokeListsSent++;
    }
}
