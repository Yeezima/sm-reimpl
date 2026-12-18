using SmNet;
using SmNet.Extras.LaserSight;
using SmSim;
using SmSim.Extras.LaserSight;

namespace SmServer;

/// <summary>
/// The lascannon laser sight on the server (docs/added-content.md section 22). Once a tick (the envelope hook <see cref="ExtrasSend"/>, through its dispatcher), only when the match shows the laser
/// sight (<see cref="LaserSightRules.On"/>: Classic Extended, Warfront): for every connected player who holds a lascannon (<see cref="LaserSightRules.Holds"/>), where his shot would land for the input
/// the server applied last (<see cref="World.LaserSightEnd"/>), relative to the holder's position. The recipient sees only visible holders and targets. When its last visible holder disappears,
/// that recipient gets <see cref="LaserSightCodec.TrailTicks"/> empty sections to cover packet loss. The holder's own client draws its own laser from its camera each frame.
/// </summary>
public sealed partial class GameServer
{
    readonly List<(PlayerState State, PlayerInput Aim)> _laserHolders = new();
    readonly List<LaserSightWireEnd> _laserEnds = new();
    readonly Dictionary<(Team Team, int Self), ExtrasUpdate> _laserByAudience = new();
    readonly Dictionary<Peer, int> _laserTrail = new();
    /// <summary>Each connected holder's last applied client input (see <see cref="LaserSightAim"/>).</summary>
    readonly Dictionary<Peer, PlayerInput> _laserAim = new();

    // The equipment feature supplies its snapshot visibility rule only while that rule hides players.
    partial void LaserSightVisibility(ref Func<PlayerState, PlayerState, bool>? hidden);

    /// <summary>Laser sections sent, and the holders written in them (tests, logs).</summary>
    public int LaserSightSections { get; private set; }
    public int LaserSightHolders { get; private set; }

    /// <summary>This feature's part of the envelope hook (called by the dispatcher <c>GameServer.Extras.cs</c>).</summary>
    void LaserSightSend()
    {
        if (!LaserSightRules.On(World.Config)) return;
        _laserHolders.Clear();
        foreach (var peer in _peers.Values)
        {
            if (!World.Players.TryGetValue(peer.PlayerId, out var s) || !LaserSightRules.Holds(World.Config, s)) { _laserAim.Remove(peer); continue; }
            _laserHolders.Add((s, LaserSightAim(peer)));
        }
        // The peer instance distinguishes connections even if the server has reused a departed player's ID.
        foreach (var holder in _laserAim.Keys)
            if (!_peersByPlayer.TryGetValue(holder.PlayerId, out var connected) || connected != holder) _laserAim.Remove(holder);
        foreach (var recipient in _laserTrail.Keys)
            if (!_peersByPlayer.TryGetValue(recipient.PlayerId, out var connected) || connected != recipient) _laserTrail.Remove(recipient);
        if (_laserHolders.Count == 0 && _laserTrail.Count == 0) return;

        Func<PlayerState, PlayerState, bool>? hidden = null;
        LaserSightVisibility(ref hidden);
        if (hidden is null || _laserHolders.Count == 0)
        {
            var update = LaserSightUpdate(null);
            if (update.Sections[0].Payload[0] > 0)
            {
                if (!SendLaserSight(update)) return;
                foreach (var peer in _peers.Values) _laserTrail[peer] = LaserSightCodec.TrailTicks;
            }
            else foreach (var peer in _peers.Values) SendLaserSightTo(peer, update);
            return;
        }

        _laserByAudience.Clear();
        foreach (var peer in _peers.Values)
        {
            if (!peer.Spectator && !World.Players.ContainsKey(peer.PlayerId)) continue;
            var viewer = World.Players.GetValueOrDefault(peer.PlayerId);
            // A real team shares one view. Unteamed players are hostile to one another and can still see themselves.
            var audience = peer.Spectator ? (Team.None, -1) : (viewer.Team, viewer.Team == Team.None ? peer.PlayerId : 0);
            if (!_laserByAudience.TryGetValue(audience, out var update))
            {
                update = LaserSightUpdate(peer.Spectator ? null : target => !hidden(viewer, target));
                _laserByAudience.Add(audience, update);
            }
            SendLaserSightTo(peer, update);
        }
    }

    ExtrasUpdate LaserSightUpdate(Func<PlayerState, bool>? visible)
    {
        _laserEnds.Clear();
        foreach (var (holder, aim) in _laserHolders)
        {
            if (visible is not null && !visible(holder)) continue;
            if (World.LaserSightEnd(holder.PlayerId, aim, visible) is not { } end) continue;
            _laserEnds.Add(new LaserSightWireEnd(holder.PlayerId, end.Point - holder.Position, end.Kind));
        }
        return new ExtrasUpdate(World.Tick, [(LaserSightCodec.Tag, LaserSightCodec.Write(_laserEnds))]);
    }

    void SendLaserSightTo(Peer peer, ExtrasUpdate update)
    {
        if (update.Sections[0].Payload[0] > 0)
        {
            if (SendLaserSight(update, peer.PlayerId)) _laserTrail[peer] = LaserSightCodec.TrailTicks;
        }
        else if (_laserTrail.TryGetValue(peer, out int left))
        {
            if (left == 1) _laserTrail.Remove(peer);
            else _laserTrail[peer] = left - 1;
            SendLaserSight(update, peer.PlayerId);
        }
    }

    bool SendLaserSight(ExtrasUpdate update, int? toPlayer = null)
    {
        if (!SendExtras(update, toPlayer)) return false;
        LaserSightSections++;
        LaserSightHolders += update.Sections[0].Payload[0];
        return true;
    }

    /// <summary>
    /// The input the laser is computed for: the last input of the client's own that the server applied (<c>LastAppliedFromClient</c> is this tick). On a tick without one (a lost or late
    /// input repeated, a stall past <c>NeutralInputAfter</c> played as a neutral input with pitch 0 and no shot ray, and the recovery ticks after a stall, which repeat that neutral input until the
    /// client's inputs are due: recheck S1) the stored one, so the laser stays where the player aimed instead of swinging to the neutral view and back (the lead 59 test's 1.7 m flicker of a client
    /// taking screenshots). Before the first such input: the applied one.
    /// </summary>
    PlayerInput LaserSightAim(Peer peer)
    {
        if (peer.LastAppliedFromClient == World.Tick) { _laserAim[peer] = peer.LastApplied; return peer.LastApplied; }
        return _laserAim.TryGetValue(peer, out var applied) ? applied : peer.LastApplied;
    }
}
