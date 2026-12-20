using SmNet;
using SmNet.Extras.AddedEquipment;
using SmSim.Extras.AddedEquipment;

namespace SmServer;

/// <summary>
/// The overshield on the server (stims-1213 T5; docs/added-content.md section 21; Classic Extended only, from <c>AddedEquipmentSend</c>): every living player's layer as a fraction of its full
/// size (envelope tag 54 kind 3, the own entry included: a client cannot split its <c>Shield</c> into armour and layer) to every client on every change, at 1 Hz while not empty, and its change to
/// empty in 3 consecutive messages. Each start and end is logged.
/// </summary>
public sealed partial class GameServer
{
    byte[]? _overshieldLast;
    uint _overshieldNext;
    int _overshieldEmptyLeft;

    /// <summary>Overshield lists sent (messages).</summary>
    public int OvershieldListsSent { get; private set; }

    partial void OvershieldCreated() =>
        Log?.Invoke($"overshield: a layer of the class's full armour for {World.Config.AddedEquipmentTuning.OvershieldSeconds:0.#} s, one per life (rules {AddedEquipmentRules.Version})");   // tuning-panel M3e: the value in force at the start

    partial void OvershieldSend()
    {
        var w = World;
        uint tick = w.Tick;
        foreach (var l in w.OvershieldStartedThisTick) Log?.Invoke($"overshield: player {l.Player} on at tick {l.StartTick} until {l.EndTick}: {l.Full:0} armour on top");
        foreach (var (l, why) in w.OvershieldEndedThisTick) Log?.Invoke($"overshield: player {l.Player} off at tick {tick} ({why}; {l.Left:0} of {l.Full:0} left)");
        var shares = w.OvershieldLayers
            .Select(l => new OvershieldShare((ushort)l.Player, AddedEquipmentWire.Fraction(l.Left, l.Full)))
            .Where(s => s.Fraction > 0).OrderBy(s => s.Player).Take(AddedEquipmentWire.MaxEntries).ToArray();
        var list = AddedEquipmentWire.Encode(shares);
        bool changed = _overshieldLast is null ? shares.Length > 0 : !list.AsSpan().SequenceEqual(_overshieldLast);
        if (changed) _overshieldEmptyLeft = shares.Length == 0 ? AddedEquipmentWire.FlashRepeats : 0;
        if (!changed && !(shares.Length > 0 && tick >= _overshieldNext) && _overshieldEmptyLeft <= 0) return;
        if (_overshieldEmptyLeft > 0) _overshieldEmptyLeft--;
        _overshieldLast = list;
        _overshieldNext = tick + (uint)Math.Max(1, (int)Math.Round(Math.Max(1, w.Config.TickRate) / AddedEquipmentWire.ResendHz));
        if (SendExtras(new ExtrasUpdate(tick, [(AddedEquipmentWire.Tag, list)]))) OvershieldListsSent++;
    }
}
