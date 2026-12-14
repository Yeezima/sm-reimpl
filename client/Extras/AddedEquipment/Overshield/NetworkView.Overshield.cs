using System.Collections.Generic;
using System.Linq;
using Godot;
using SmNet.Extras.AddedEquipment;
using SmSim;

namespace SmClient;

/// <summary>
/// The overshield in the networked view (stims-1213 T5; docs/added-content.md section 21; Classic Extended only). The look is Warfront's overshield, reused in place (the owner 2026-12-13: "use the
/// warfront overshield visuals for this equipment effects"; a documented cross-feature dependency on <c>client/Extras/Executions/</c>): the own player's shell and the HUD's deeper-blue armour bar
/// come from the executions view already (its own armour above the bar; Classic Extended carries the executions flag), and this file dresses the other players from the server's list (kind 3) with
/// <see cref="OvershieldShell"/> at their layer's fraction, freed when it ends, at death or when they leave.
/// </summary>
public partial class NetworkView
{
    readonly Dictionary<int, float> _overshieldShares = new();
    readonly Dictionary<int, OvershieldShell> _eqShells = new();

    /// <summary>Kind 3 lists taken (the log's counter).</summary>
    public int OvershieldListsHeard { get; private set; }

    /// <summary>Player <paramref name="id"/>'s added layer as the server last listed it (0..1; 0 without one).</summary>
    internal float AddedOvershieldOf(int id) => _overshieldShares.GetValueOrDefault(id);

    partial void OvershieldSection(byte[] payload)
    {
        if (!AddedEquipmentWire.TryDecode(payload, out OvershieldShare[] shares)) { AddedEquipmentUnknownKinds++; return; }
        OvershieldListsHeard++;
        bool changed = shares.Length != _overshieldShares.Count || shares.Any(s => !_overshieldShares.ContainsKey(s.Player));
        _overshieldShares.Clear();
        foreach (var s in shares) _overshieldShares[s.Player] = s.Fraction / 255f;
        if (changed && _bot)
            GD.Print($"t {_connectedFor:F1} s: id {_client?.PlayerId} overshield: {(shares.Length == 0 ? "nobody" : string.Join(", ", shares.Select(s => $"P{s.Player} {s.Fraction / 255f:P0}")))} (lists heard {OvershieldListsHeard})");
    }

    partial void OvershieldFrame(PlayerState me, IReadOnlyList<PlayerState> others, double delta)
    {
        if (_client is null || Lean) return;
        int own = _client.PlayerId;
        foreach (var o in others)
        {
            if (o.PlayerId == own || !_remotes.TryGetValue(o.PlayerId, out var character)) continue;
            float f = o.Alive ? _overshieldShares.GetValueOrDefault(o.PlayerId) : 0f;
            _eqShells.TryGetValue(o.PlayerId, out var shell);
            if (!(f > 0f)) { if (shell is not null) { shell.Free(); _eqShells.Remove(o.PlayerId); } continue; }
            if (shell is not null && !shell.Matches(character)) { shell.Free(); _eqShells.Remove(o.PlayerId); shell = null; }
            if (shell is null)
            {
                if (OvershieldShell.Attach(character) is not { } made) continue;
                _eqShells[o.PlayerId] = shell = made;
            }
            shell.Set(f);
        }
        if (_eqShells.Count == 0) return;
        foreach (var id in _eqShells.Keys.ToList())
            if (!_remotes.ContainsKey(id) || !GodotObject.IsInstanceValid(_eqShells[id].Root) || !others.Any(o => o.PlayerId == id))
            {
                _eqShells[id].Free();
                _eqShells.Remove(id);
            }
    }
}
