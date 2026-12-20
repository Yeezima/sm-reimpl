using System;
using System.Collections.Generic;
using SmNet;
using SmNet.Extras.AddedEquipment;
using SmSim;
using SmSim.Extras.AddedEquipment;

namespace SmClient;

/// <summary>
/// The added equipment in the networked view (stims-1213 T2, the shared frame; docs/added-content.md section 21). Envelope tag 54 (<see cref="AddedEquipmentWire"/>) is taken only on a
/// Classic Extended match (<see cref="AddedEquipmentRules.On"/> of the match config) and handed by kind to the item that owns it; each frame the items' looks run in a fixed order. Each
/// item's part is a partial method its own task implements in <c>Smoke/</c>, <c>Stealth/</c> or <c>Overshield/</c> beside this file (unimplemented, it compiles away). A section of an
/// unknown kind is counted and skipped (a newer server's).
/// </summary>
public partial class NetworkView
{
    /// <summary>Tag-54 sections of a kind this build does not know (skipped).</summary>
    public int AddedEquipmentUnknownKinds { get; private set; }

    readonly AddedEquipmentTimeline _equipmentTimeline = new();

    bool AddedEquipmentOn => _config is { } c && AddedEquipmentRules.On(c.Extras);

    partial void AddedEquipmentBeginFrame()
    {
        if (!AddedEquipmentOn || _client is not { } client || _config is not { } config) return;
        // The interpolated clock advances between snapshots and during a receive stall.
        double estimated = _othersTick > 0d ? _othersTick + client.CurrentInterpolationDelay.TotalSeconds * config.TickRate : 0d;
        _equipmentTimeline.Advance(Math.Max(client.LatestSnapshotTick, estimated), config.TickRate, config.AddedEquipmentTuning.StealthSeconds);   // tuning-panel M3e: the field's length in force
    }

    partial void AddedEquipmentEnvelope(ExtrasSection section, ref bool handled)
    {
        if (!AddedEquipmentWire.Owns(section.Tag) || !AddedEquipmentOn) return;
        handled = true;
        switch (AddedEquipmentWire.KindOf(section.Payload))
        {
            case AddedEquipmentWire.StealthKind: StealthSection(section); break;
            case AddedEquipmentWire.SmokeKind: SmokeSection(section); break;
            case AddedEquipmentWire.OvershieldKind: OvershieldSection(section); break;
            case AddedEquipmentWire.FlashKind: StealthFlashSection(section.Payload); break;
            default: AddedEquipmentUnknownKinds++; break;
        }
    }

    partial void AddedEquipmentFrame(PlayerState? me, IReadOnlyList<PlayerState> others)
    {
        if (!AddedEquipmentOn || _client is not { } client) return;

        uint drawnTick = Math.Min(GameClient.ViewOf(_othersTick).Tick, client.LatestSnapshotTick);
        foreach (var other in others)
            if (!other.Alive) _equipmentTimeline.MarkInactive(other.PlayerId, drawnTick);

        if (me is { } local && client.LatestSnapshotTick != 0 &&
            client.TryPredictedBefore(client.LatestSnapshotTick + 1, out var acknowledged) &&
            (!acknowledged.Alive || acknowledged.Grenades > 0 || acknowledged.GrenadeCooldown <= 0f))
            _equipmentTimeline.MarkInactive(local.PlayerId, client.LatestSnapshotTick);

        if (me is { } player) AddedEquipmentHudFrame(player);
        SmokeFrame();
        StealthFrame(me, others);
        OvershieldFrame(me, others);
    }

    void AddedEquipmentReset()
    {
        if (!AddedEquipmentOn) return;
        _equipmentTimeline.Reset();
        ResetSmoke();
        ResetStealth();
        ResetAddedOvershield();
        if (_hudView is not null)
        {
            _hudView.AddedEquipmentColumn = null;
            _hudView.AddedEquipmentShieldFraction = null;
        }
    }

    // ---- Core hooks (stims-1213 T3; each returns at once outside Classic Extended): dispatched to the items in a fixed order. ----

    /// <summary>A detonation before the core's sound and effects: the smoke grenade draws its own (no frag blast).</summary>
    partial void ExtrasDetonationFx(SmNet.ProjectileView detonation, ref bool handled)
    {
        if (!AddedEquipmentOn) return;
        SmokeDetonationFx(detonation, ref handled);
    }

    /// <summary>The enemy under the crosshair: hidden behind or in smoke.</summary>
    partial void ExtrasFoeHidden(PlayerState foe, ref bool hidden)
    {
        if (!AddedEquipmentOn) return;
        SmokeFoeHidden(foe, ref hidden);
    }

    /// <summary>A bot's sight line: blocked by smoke.</summary>
    partial void ExtrasSightBlocked(System.Numerics.Vector3 from, System.Numerics.Vector3 to, ref bool blocked)
    {
        if (!AddedEquipmentOn) return;
        SmokeSightBlocked(from, to, ref blocked);
    }

    /// <summary>A remote missing from the snapshot: an enemy hidden by his stealth field is kept, hidden (T4).</summary>
    partial void ExtrasKeepAbsent(int id, ref bool keep)
    {
        if (!AddedEquipmentOn) return;
        StealthKeepAbsent(id, ref keep);
    }

    partial void StealthKeepAbsent(int id, ref bool keep);
    partial void SmokeDetonationFx(SmNet.ProjectileView detonation, ref bool handled);
    partial void SmokeFoeHidden(PlayerState foe, ref bool hidden);
    partial void SmokeSightBlocked(System.Numerics.Vector3 from, System.Numerics.Vector3 to, ref bool blocked);
    partial void SmokeSection(ExtrasSection section);
    partial void StealthSection(ExtrasSection section);
    partial void StealthFlashSection(byte[] payload);
    partial void OvershieldSection(ExtrasSection section);
    partial void SmokeFrame();
    partial void ResetSmoke();
    partial void StealthFrame(PlayerState? me, IReadOnlyList<PlayerState> others);
    partial void ResetStealth();
    partial void OvershieldFrame(PlayerState? me, IReadOnlyList<PlayerState> others);
    partial void ResetAddedOvershield();
}
