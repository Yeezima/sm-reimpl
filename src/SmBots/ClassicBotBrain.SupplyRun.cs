using System;
using System.Collections.Generic;
using SmNet;
using SmSim;
using V3 = System.Numerics.Vector3;

namespace SmBots;

/// <summary>
/// Bot rollback R2c (2026-12-06; approved profile item "supply runs"; test script, **ours**, not the original AI): a Classic PvP bot low on ammunition for its weapons or out of
/// its equipment, not in a fight, detours to a nearby live death drop it can reach before the drop's lifetime ends and presses interact in reach (<see cref="BotSupplyRules"/>;
/// the chance per drop is its profile's <see cref="BotProfile.SupplyRun"/>). A Seize Ground capper keeps its point. The drop's age is counted from when the bot first saw it (the
/// pickup message carries no spawn time). Off with <c>--bot-old-profiles</c>, <c>--bot-old-supply</c> (restore switch) and <c>--no-pickups</c>; the client's test aid
/// <c>--bot-pickups</c> still steers after the brain when it is given.
/// </summary>
public sealed partial class ClassicBotBrain
{
    bool? _botOldSupply;
    /// <summary><c>--bot-old-supply</c> (restore switch): no supply runs (as before R2c).</summary>
    bool BotOldSupply => _botOldSupply ??= CmdFlag("bot-old-supply") || CmdFlag("no-pickups");

    readonly Dictionary<int, double> _pickupFirstSeen = new();
    readonly HashSet<int> _pickupLive = new();
    readonly List<int> _pickupStale = new();
    int _supplyTarget = -1;
    int _supplyRuns, _supplyReached, _supplyGaveUp;
    bool _supplyInReach;
    double _supplyReachSince;
    readonly HashSet<int> _supplyDeclined = new();   // bot-busy-1210: drops pressed for BotBusyRules.PickupGiveUp s without being collected (not tried again while they last)

    /// <summary>The supply run's input this tick, or null (no run: the strategy goes on).</summary>
    PlayerInput? BotSupplyRunInput(PlayerState me, uint tick)
    {
        var pickups = _client?.Pickups ?? [];
        BotNotePickups(pickups);
        if (!ProfilesOn || BotOldSupply || !me.Alive || me.Team == Team.None || _config?.Pickups is not { } spec || pickups.Count == 0) return BotEndSupplyRun();
        if (_connectedFor - _lastFightAt < BotSupplyRules.Quiet) return BotEndSupplyRun();
        if (SeizeGround && !BotOldSeize && _seizeCapper) return BotEndSupplyRun();   // a capper keeps its point
        float speed = MathF.Max(_config.RunSpeed, 1f);
        PickupView? pick = null;
        float best = float.MaxValue;
        var plan = Plan;
        foreach (var p in pickups)
        {
            if (plan is not null && plan.InNoLoiterZone(p.Position)) continue;   // R2d (review polish 4): not at the enemy's door or start
            if (p.Type < 0 || p.Type >= spec.Types.Count || _supplyDeclined.Contains(p.Id)) continue;
            var type = spec.Types[p.Type];
            float d = Flat(p.Position, me.Position);
            if (d > BotSupplyRules.Range || MathF.Abs(p.Position.Z - me.Position.Z) > BotSupplyRules.MaxRise) continue;
            double age = _connectedFor - _pickupFirstSeen.GetValueOrDefault(p.Id, _connectedFor);
            if (!BotSupplyRules.InTime(d, speed, age, type.Lifetime) && p.Id != _supplyTarget) continue;   // a run under way keeps going: the drop may still be there
            if (!BotSupplyRules.Useful(_config, me, type) || !BotSupplyRules.Takes(BotSeed, p.Id, Profile.SupplyRun)) continue;
            float score = p.Id == _supplyTarget ? d - 5f : d;   // the drop under way is kept over a slightly nearer one
            if (score < best) { best = score; pick = p; }
        }
        if (pick is not { } target) return BotEndSupplyRun();
        if (BotFightTarget(me, out _) is not null) return BotEndSupplyRun();   // checked last: the sight tests cost the most
        if (target.Id != _supplyTarget)
        {
            _supplyTarget = target.Id; _supplyRuns++; _supplyInReach = false;
            GD.Print($"t {_connectedFor:F1} s: id {_client!.PlayerId} supply run to drop #{target.Id} ({spec.Types[target.Type].Blueprint}) at {Flat(target.Position, me.Position):F0} m ({Profile.Key}, chance {Profile.SupplyRun:F2})");
        }
        if (Pickups.InReach(spec.Types[target.Type], target.Position, me.Position))
        {
            if (!_supplyInReach) { _supplyInReach = true; _supplyReached++; _supplyReachSince = _connectedFor; }
            // bot-busy-1210: a drop the world does not hand over (pressed for PickupGiveUp s, still there) is given up instead of standing on it (--bot-old-busy-moves keeps pressing).
            if (BusyMovesOn && _connectedFor - _supplyReachSince >= BotBusyRules.PickupGiveUp) { _supplyDeclined.Add(target.Id); _supplyGaveUp++; return BotEndSupplyRun(); }
            _botNote = $"supply run: picking up drop #{target.Id}";
            // A press edge every other tick (the world collects on the edge).
            _busySkip = true;   // bot-busy-1210: the pick-up stands on the drop (ClassicBotBrain.Busy.cs)
            return new PlayerInput(tick, 0f, 0f, _yaw, tick % 2 == 0 ? InputButtons.Interact : InputButtons.None, 0f);
        }
        _botNote = $"supply run: to drop #{target.Id} at {Flat(target.Position, me.Position):F0} m";
        return BotWalkTo(me, tick, new V3(target.Position.X, target.Position.Y, target.Position.Z), $"drop #{target.Id}");
    }

    PlayerInput? BotEndSupplyRun()
    {
        _supplyTarget = -1;
        _supplyInReach = false;
        return null;
    }

    /// <summary>Remembers when each live drop was first seen (its age for <see cref="BotSupplyRules.InTime"/>) and forgets the ones gone.</summary>
    void BotNotePickups(IReadOnlyList<PickupView> pickups)
    {
        _pickupLive.Clear();
        foreach (var p in pickups) { _pickupLive.Add(p.Id); _pickupFirstSeen.TryAdd(p.Id, _connectedFor); }
        if (_pickupFirstSeen.Count == _pickupLive.Count) return;
        _pickupStale.Clear();
        foreach (var id in _pickupFirstSeen.Keys) if (!_pickupLive.Contains(id)) _pickupStale.Add(id);
        foreach (var id in _pickupStale) { _pickupFirstSeen.Remove(id); _supplyDeclined.Remove(id); }
    }

    /// <summary>The supply part of the "tactics:" line.</summary>
    string BotSupplyLog => $"supply runs {_supplyRuns}, reached {_supplyReached}, given up {_supplyGaveUp}, hop-swings {_hopSwings}";
}
