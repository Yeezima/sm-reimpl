using SmNet;
using SmNet.Extras.AddedEquipment;
using SmSim;
using SmSim.Extras.AddedEquipment;

namespace SmServer;

/// <summary>
/// The stealth field on the server (stims-1213 T4; docs/added-content.md section 21; Classic Extended only, from the added equipment's frame):
/// <list type="bullet">
/// <item>Snapshots: a stealthed player's record is left out of every enemy's snapshot (the cheat-proof way: an enemy client or bot has nothing to draw, hear or aim at); he himself, his allies and
/// spectators keep it. Nothing else changes: hits, the kill feed, the scoreboard and his body's collision stay.</item>
/// <item>Envelope tag 54 kind 1, per recipient: the stealthed players he may know of (himself and his allies) with their end ticks, on every change, at 1 Hz while not empty, its change to
/// empty in 3 consecutive messages. Enemies never get it.</item>
/// <item>Kind 4 to every client, at each activation, in 3 consecutive messages: who and where (the shimmer and sound everyone sees and hears; lead ruling).</item>
/// </list>
/// Every activation, end and kill reset is logged.
/// </summary>
public sealed partial class GameServer
{
    readonly Dictionary<int, (byte[] Last, uint Next, int EmptyLeft)> _stealthSent = new();
    readonly List<(byte[] Payload, int Left)> _stealthFlashes = new();

    /// <summary>Snapshot records left out for stealth (one per left-out record and recipient), kind 1 lists and kind 4 flashes sent (messages).</summary>
    public int StealthRecordsHidden { get; private set; }
    public int StealthListsSent { get; private set; }
    public int StealthFlashesSent { get; private set; }

    partial void StealthCreated()
    {
        var c = World.Config;   // tuning-panel M3e: the values in force at the start (the field's times and the item's own cooldown)
        int item = AddedEquipmentRules.IndexOf(c, AddedEquipmentRules.StealthName);
        float cooldown = item >= 0 ? c.Thrown[item].Cooldown : AddedEquipmentRules.StealthCooldown;
        Log?.Invoke($"stealth: field {c.AddedEquipmentTuning.StealthSeconds:0.#} s, cooldown {cooldown:0.#} s, kill window {c.AddedEquipmentTuning.StealthKillWindow:0.#} s; hidden from enemies' snapshots (rules {AddedEquipmentRules.Version})");
    }

    partial void StealthSnapshotRecords(int self, ref PlayerState[] records)
    {
        var w = World;
        if (w.StealthFields.Count == 0 || !w.Players.TryGetValue(self, out var me)) return;   // a spectator keeps every record
        int hide = 0;
        foreach (var r in records) if (Hidden(w, me, r)) hide++;
        if (hide == 0) return;
        var kept = new PlayerState[records.Length - hide];
        int n = 0;
        foreach (var r in records) if (!Hidden(w, me, r)) kept[n++] = r;
        records = kept;
        StealthRecordsHidden += hide;
    }

    partial void ExtrasEnemyBarHidden(in PlayerState viewer, in PlayerState subject, ref bool hidden)
    {
        if (AddedEquipmentOn && Hidden(World, viewer, subject)) hidden = true;
    }

    /// <summary>Whether <paramref name="record"/> is a stealthed enemy of <paramref name="me"/>.</summary>
    static bool Hidden(World w, in PlayerState me, in PlayerState record) =>
        record.PlayerId != me.PlayerId && w.Stealthed(record.PlayerId) && World.Hostile(me.Team, record.Team);

    partial void LaserSightVisibility(ref Func<PlayerState, PlayerState, bool>? hidden)
    {
        var world = World;
        if (world.StealthFields.Count != 0) hidden = (viewer, subject) => Hidden(world, viewer, subject);
    }

    partial void StealthSend()
    {
        var w = World;
        uint tick = w.Tick;
        foreach (var f in w.StealthStartedThisTick)
        {
            var at = w.Players.TryGetValue(f.Player, out var p) ? p.Position : default;
            Log?.Invoke($"stealth: player {f.Player} on at tick {f.StartTick} until {f.EndTick} at {at.X:0.0},{at.Y:0.0},{at.Z:0.0}");
            _stealthFlashes.Add((AddedEquipmentWire.Encode(new StealthFlash((ushort)f.Player, at, f.StartTick)), AddedEquipmentWire.FlashRepeats));
        }
        foreach (var (f, why, attack) in w.StealthEndedThisTick)
            Log?.Invoke($"stealth: player {f.Player} off at tick {tick} ({why}{(attack is null ? "" : $": {attack}")}; {(tick - f.StartTick) / (float)Math.Max(1, w.Config.TickRate):0.00} s after the start)");
        foreach (var (player, victim, killTick) in w.StealthResetsThisTick)
            Log?.Invoke($"stealth: player {player} ready again: the kill of {victim} at tick {killTick} fell within the window");
        // The flashes to everyone.
        if (_stealthFlashes.Count > 0)
        {
            var sections = _stealthFlashes.Select(f => (AddedEquipmentWire.Tag, f.Payload)).ToArray();
            if (SendExtras(new ExtrasUpdate(tick, sections))) StealthFlashesSent++;
            for (int i = 0; i < _stealthFlashes.Count; i++) _stealthFlashes[i] = (_stealthFlashes[i].Payload, _stealthFlashes[i].Left - 1);
            _stealthFlashes.RemoveAll(f => f.Left <= 0);
        }
        // Each player's list: himself and his allies.
        int rate = Math.Max(1, w.Config.TickRate);
        foreach (var peer in _peers.Values)
        {
            if (peer.Spectator || !w.Players.TryGetValue(peer.PlayerId, out var me)) continue;
            var entries = new List<StealthEntry>();
            foreach (var f in w.StealthFields.Values)
                if (entries.Count < AddedEquipmentWire.MaxEntries && w.Players.TryGetValue(f.Player, out var other) && (f.Player == me.PlayerId || !World.Hostile(me.Team, other.Team)))
                    entries.Add(new StealthEntry((ushort)f.Player, f.EndTick));
            entries.Sort((a, b) => a.Player.CompareTo(b.Player));
            var list = AddedEquipmentWire.Encode(entries);
            _stealthSent.TryGetValue(peer.PlayerId, out var sent);
            bool changed = sent.Last is null ? entries.Count > 0 : !list.AsSpan().SequenceEqual(sent.Last);
            int emptyLeft = changed ? (entries.Count == 0 ? AddedEquipmentWire.FlashRepeats : 0) : sent.EmptyLeft;
            if (!changed && !(entries.Count > 0 && tick >= sent.Next) && emptyLeft <= 0) continue;
            if (emptyLeft > 0) emptyLeft--;
            _stealthSent[peer.PlayerId] = (list, tick + (uint)Math.Max(1, (int)Math.Round(rate / AddedEquipmentWire.ResendHz)), emptyLeft);
            if (SendExtras(new ExtrasUpdate(tick, [(AddedEquipmentWire.Tag, list)]), peer.PlayerId)) StealthListsSent++;
        }
    }
}
