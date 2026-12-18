using System.Collections.Generic;
using System.Linq;
using Godot;
using SmNet;
using SmNet.Extras.AddedEquipment;
using SmSim;
using SmSim.Extras.AddedEquipment;

namespace SmClient;

/// <summary>
/// The overshield in the networked view (stims-1213 T5; docs/added-content.md section 21; Classic Extended only). The look is Warfront's overshield, reused in place (the owner 2026-12-13: "use the
/// warfront overshield visuals for this equipment effects"). The server's kind 3 share drives the shell for each living player and the own armour tint, including an activation with depleted armour.
/// </summary>
public partial class NetworkView
{
    readonly Dictionary<int, float> _overshieldShares = new();
    readonly Dictionary<int, OvershieldShell> _eqShells = new();

    /// <summary>Kind 3 lists taken (the log's counter).</summary>
    public int OvershieldListsHeard { get; private set; }

    /// <summary>Player <paramref name="id"/>'s added layer as the server last listed it (0..1; 0 without one).</summary>
    float AddedOvershieldOf(int id) => _equipmentTimeline.ShieldShare(id, _overshieldShares.GetValueOrDefault(id));

    float OwnAddedOvershield(PlayerState me) =>
        _config is { } c && AddedEquipmentRules.IsOvershield(Loadouts.Equipment(c, me))
            ? AddedEquipmentTimeline.OwnShieldShare(AddedOvershieldOf(me.PlayerId), me) : 0f;

    partial void OvershieldSection(ExtrasSection section)
    {
        if (!AddedEquipmentWire.TryDecode(section.Payload, out OvershieldShare[] shares)) { AddedEquipmentUnknownKinds++; return; }
        if (!_equipmentTimeline.AcceptList(AddedEquipmentWire.OvershieldKind, section.ServerTick)) return;
        OvershieldListsHeard++;
        bool changed = shares.Length != _overshieldShares.Count || shares.Any(s => !_overshieldShares.ContainsKey(s.Player));
        _overshieldShares.Clear();
        foreach (var s in shares) _overshieldShares[s.Player] = s.Fraction / 255f;
        if (changed && _bot)
            GD.Print($"t {_connectedFor:F1} s: id {_client?.PlayerId} overshield: {(shares.Length == 0 ? "nobody" : string.Join(", ", shares.Select(s => $"P{s.Player} {s.Fraction / 255f:P0}")))} (lists heard {OvershieldListsHeard})");
    }

    partial void OvershieldFrame(PlayerState? me, IReadOnlyList<PlayerState> others)
    {
        if (Lean) return;
        if (me is { } own && _local is not null)
            AddedShellFor(own.PlayerId, _local, _executionsOwnShellSelected ? 0f : OwnAddedOvershield(own));
        foreach (var other in others)
            if (_remotes.TryGetValue(other.PlayerId, out var character))
                AddedShellFor(other.PlayerId, character, other.Alive ? AddedOvershieldOf(other.PlayerId) : 0f);

        foreach (var id in _eqShells.Keys.ToArray())
            if (id != me?.PlayerId && (!_remotes.ContainsKey(id) || !others.Any(other => other.PlayerId == id)))
                RemoveAddedShell(id);
    }

    void AddedShellFor(int id, CharacterViewer character, float fraction)
    {
        if (fraction <= 0f) { RemoveAddedShell(id); return; }
        if (_eqShells.TryGetValue(id, out var shell) && !shell.Matches(character))
        {
            RemoveAddedShell(id);
            shell = null;
        }
        if (shell is null)
        {
            if (OvershieldShell.Attach(character) is not { } made) return;
            _eqShells[id] = shell = made;
        }
        shell.Set(fraction);
    }

    void RemoveAddedShell(int id)
    {
        if (_eqShells.Remove(id, out var shell))
        {
            shell.Set(0f);
            shell.Free();
        }
    }

    partial void ResetAddedOvershield()
    {
        _overshieldShares.Clear();
        foreach (var id in _eqShells.Keys.ToArray()) RemoveAddedShell(id);
    }
}
