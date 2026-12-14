using SmNet;
using SmSim;
using SmSim.Extras.AddedEquipment;

namespace SmServer;

/// <summary>
/// The added equipment on the server (stims-1213 T2, the shared frame; docs/added-content.md section 21): reached from the dispatchers in <c>Extras/GameServer.Extras.cs</c> and returning at
/// once unless the match plays the added equipment (<see cref="AddedEquipmentRules.On"/>, Classic Extended). Each item's own part is a partial method its task implements in
/// <c>Smoke/</c>, <c>Stealth/</c> or <c>Overshield/</c> beside this file (unimplemented, it compiles away); everything they send goes in envelope tag 54
/// (<c>SmNet.Extras.AddedEquipment.AddedEquipmentWire</c>).
/// </summary>
public sealed partial class GameServer
{
    /// <summary>Whether this match plays the added equipment.</summary>
    bool AddedEquipmentOn => AddedEquipmentRules.On(World.Config.Extras);

    /// <summary>At the end of the constructor.</summary>
    partial void AddedEquipmentCreated()
    {
        if (!AddedEquipmentOn) return;
        SmokeCreated();
        StealthCreated();
        OvershieldCreated();
    }

    /// <summary>Once a server tick (from <c>ExtrasSend</c>): each item's envelope sections.</summary>
    partial void AddedEquipmentSend()
    {
        if (!AddedEquipmentOn) return;
        SmokeSend();   // Smoke/: the cloud list to every client
        StealthSend();   // Stealth/: each recipient's list (himself and his allies), the activation flash to every client
        OvershieldSend();   // Overshield/: the layer list to every client
    }

    /// <summary>A recipient's snapshot records (protocol 94), before Warfront's: the stealth field leaves a stealthed player out of his enemies' snapshots.</summary>
    partial void AddedEquipmentSnapshotRecords(int self, System.Numerics.Vector3 viewer, int points, ref PlayerState[] records, ref int lean)
    {
        if (!AddedEquipmentOn) return;
        StealthSnapshotRecords(self, ref records);
    }

    partial void SmokeCreated();
    partial void StealthCreated();
    partial void OvershieldCreated();
    partial void SmokeSend();
    partial void StealthSend();
    partial void OvershieldSend();
    partial void StealthSnapshotRecords(int self, ref PlayerState[] records);
}
