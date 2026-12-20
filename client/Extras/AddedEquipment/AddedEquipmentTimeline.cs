using System;
using System.Collections.Generic;
using SmNet.Extras.AddedEquipment;
using SmSim;
using SmSim.Extras.AddedEquipment;

namespace SmClient;

/// <summary>Ordering and lifetime of the Classic Extended equipment presentation, expressed in server ticks.</summary>
internal sealed class AddedEquipmentTimeline
{
    // Two 1 Hz refresh intervals plus half an interval for jitter after an early field end or a lost shield clear.
    public const double ListLeaseSeconds = 2.5 / AddedEquipmentWire.ResendHz;
    public const double FlashSeconds = 0.6;
    /// <summary>How long after an enemy's activation his missing record is kept hidden: the field's length in force plus 1 s (tuning-panel M3e: set by <see cref="Advance"/>).</summary>
    double HiddenKeepSeconds => _stealthSeconds + 1.0;

    readonly uint?[] _listTicks = new uint?[AddedEquipmentWire.OvershieldKind + 1];
    readonly Dictionary<int, uint> _activationTicks = new();
    readonly Dictionary<int, uint> _inactiveThrough = new();
    double _now;
    int _rate = 1;
    double _stealthSeconds = AddedEquipmentRules.DefaultStealthSeconds;

    public double ServerTick => _now;

    /// <summary>Moves the clock to <paramref name="tick"/>; <paramref name="stealthSeconds"/> is the stealth field's length in force (the config's <c>AddedEquipmentTuning.StealthSeconds</c>).</summary>
    public void Advance(double tick, int tickRate, float stealthSeconds = AddedEquipmentRules.DefaultStealthSeconds)
    {
        _now = Math.Max(_now, tick);
        _rate = Math.Max(1, tickRate);
        _stealthSeconds = Math.Max(0f, stealthSeconds);
    }

    /// <summary>Record only decoded lists. A duplicate or late packet cannot extend their lifetime or replace a clear.</summary>
    public bool AcceptList(byte kind, uint tick)
    {
        if (_listTicks[kind] is { } latest && tick <= latest) return false;
        _listTicks[kind] = tick;
        return true;
    }

    /// <summary>A flash is an event, ordered for each player separately from all of the state lists.</summary>
    public bool AcceptFlash(StealthFlash flash)
    {
        if (_activationTicks.TryGetValue(flash.Player, out uint tick) && flash.Tick <= tick) return false;
        if (_now >= flash.Tick + HiddenKeepSeconds * _rate) return false;
        _activationTicks[flash.Player] = flash.Tick;
        return true;
    }

    public double FlashAge(StealthFlash flash) => Math.Max(0d, (_now - flash.Tick) / _rate);

    public bool KeepAbsent(int player) =>
        _activationTicks.TryGetValue(player, out uint tick) && _now < tick + HiddenKeepSeconds * _rate;

    /// <summary>An inactive snapshot retires prior entries for the player even when the empty list was lost.</summary>
    public void MarkInactive(int player, uint tick)
    {
        if (!_inactiveThrough.TryGetValue(player, out uint previous) || tick > previous) _inactiveThrough[player] = tick;
    }

    bool FreshList(byte kind) => _listTicks[kind] is { } listed && _now < listed + ListLeaseSeconds * _rate;

    bool ListInLife(byte kind, int player) => FreshList(kind) &&
        (!_inactiveThrough.TryGetValue(player, out uint inactive) || _listTicks[kind] > inactive);

    public bool StealthActive(int player, uint endTick) =>
        _now < endTick && ListInLife(AddedEquipmentWire.StealthKind, player);

    public bool SmokeActive(SmokeCloud cloud) => _now < cloud.EndTick;

    public float ShieldShare(int player, float share) => ListInLife(AddedEquipmentWire.OvershieldKind, player) ? share : 0f;

    /// <summary>
    /// The own stealth field's seconds left: the end tick's count, capped by what the item's cooldown says (<paramref name="cooldown"/>, the item's <c>ThrownSpec.Cooldown</c>, less the field's
    /// <paramref name="stealthSeconds"/>; tuning-panel M3e: both from the config, not the constants), 0 when the field is not listed or the item is not spent.
    /// </summary>
    public static float OwnStealthSeconds(bool listed, float remainingFromEndTick, in PlayerState state, float cooldown, float stealthSeconds)
    {
        float remainingFromCooldown = state.GrenadeCooldown - (cooldown - stealthSeconds);
        return listed && Spent(state) ? MathF.Max(0f, MathF.Min(remainingFromEndTick, remainingFromCooldown)) : 0f;
    }

    public static float OwnShieldShare(float share, in PlayerState state) =>
        Spent(state) && state.GrenadeCooldown > 0f ? share : 0f;

    static bool Spent(in PlayerState state) => state.Alive && state.Grenades == 0;

    public void Reset()
    {
        Array.Clear(_listTicks);
        _activationTicks.Clear();
        _inactiveThrough.Clear();
        _now = 0d;
        _rate = 1;
        _stealthSeconds = AddedEquipmentRules.DefaultStealthSeconds;
    }
}
