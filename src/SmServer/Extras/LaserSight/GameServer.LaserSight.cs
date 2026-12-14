using SmNet;
using SmNet.Extras.LaserSight;
using SmSim;
using SmSim.Extras.LaserSight;

namespace SmServer;

/// <summary>
/// The lascannon laser sight on the server (docs/added-content.md section 20). Once a tick (the envelope hook <see cref="ExtrasSend"/>, through its dispatcher), only when the match shows the laser
/// sight (<see cref="LaserSightRules.On"/>: Classic Extended, Warfront): for every connected player who holds a lascannon (<see cref="LaserSightRules.Holds"/>), where his shot would land for the input
/// the server applied last (<see cref="World.LaserSightEnd"/>: the barrel rule against the level and every other player as he stands), sent to every client in the laser's own section
/// (<see cref="LaserSightCodec"/>), relative to the holder's position. Then an empty section for <see cref="LaserSightCodec.TrailTicks"/> ticks after the last holder. Reads only: the simulation is
/// not touched. The server's end is what other players see; the holder's own client draws its own laser from its camera each frame.
/// </summary>
public sealed partial class GameServer
{
    readonly List<LaserSightWireEnd> _laserEnds = new();
    /// <summary>Each holder's last input heard from his client (see <see cref="LaserSightAim"/>).</summary>
    readonly Dictionary<int, PlayerInput> _laserAim = new();
    int _laserTrail;

    /// <summary>Laser sections sent, and the holders written in them (tests, logs).</summary>
    public int LaserSightSections { get; private set; }
    public int LaserSightHolders { get; private set; }

    /// <summary>This feature's part of the envelope hook (called by the dispatcher <c>GameServer.Extras.cs</c>).</summary>
    void LaserSightSend()
    {
        if (!LaserSightRules.On(World.Config)) return;
        _laserEnds.Clear();
        foreach (var peer in _peers.Values)
        {
            if (!World.Players.TryGetValue(peer.PlayerId, out var s) || !LaserSightRules.Holds(World.Config, s)) continue;
            if (World.LaserSightEnd(peer.PlayerId, LaserSightAim(peer)) is not { } end) continue;
            var offset = end.Point - s.Position;
            if (!LaserSightCodec.Fits(offset)) continue;
            _laserEnds.Add(new LaserSightWireEnd(peer.PlayerId, offset, end.Kind));
        }
        if (_laserAim.Count > _peers.Count) foreach (int gone in _laserAim.Keys.Where(k => !_peersByPlayer.ContainsKey(k)).ToList()) _laserAim.Remove(gone);
        if (_laserEnds.Count > 0) _laserTrail = LaserSightCodec.TrailTicks;
        else if (_laserTrail > 0) _laserTrail--;
        else return;
        if (SendExtras(new ExtrasUpdate(World.Tick, [(LaserSightCodec.Tag, LaserSightCodec.Write(_laserEnds))])))
        {
            LaserSightSections++;
            LaserSightHolders += _laserEnds.Count;
        }
    }

    /// <summary>
    /// The input the laser is computed for: the one the server applied last, except while it has heard nothing from the client for <c>NeutralInputAfter</c> (a client stall: the server then
    /// plays a neutral input, pitch 0 and no shot ray, and the laser would jump to that view and back; the lead 59 test's 1.7 m flicker of a client taking screenshots): then the last input it
    /// heard, so the laser stays where the player aimed.
    /// </summary>
    PlayerInput LaserSightAim(Peer peer)
    {
        if (_clock.Now - peer.LastHeard > _options.NeutralInputAfter && _laserAim.TryGetValue(peer.PlayerId, out var heard)) return heard;
        _laserAim[peer.PlayerId] = peer.LastApplied;
        return peer.LastApplied;
    }
}
