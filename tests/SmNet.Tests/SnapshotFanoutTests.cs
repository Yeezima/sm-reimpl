using System.Numerics;
using SmSim;

namespace SmNet.Tests;

public class SnapshotFanoutTests
{
    [Fact]
    public void Prepared_records_match_ordinary_encoding_for_each_recipient_and_a_spectator()
    {
        var players = Enumerable.Range(1, 16).Select(id =>
            new PlayerState(id, new Vector3(id, 0, 0), Vector3.UnitY, 0, true)
            { Alive = true, Health = id * 5, Team = id % 2 == 0 ? Team.Chaos : Team.SpaceMarines }).ToArray();
        var prepared = Protocol.PrepareSnapshotPlayers(players);
        for (int self = 0; self <= players.Length; self++)
        {
            var message = new Snapshot(10, 8, 2, players, Self: self);
            Assert.Equal(Protocol.Write(message), Protocol.WriteSnapshot(message, prepared));
        }

        // Recipient-specific record selection can supply a different array from the common fanout.
        var reordered = new Snapshot(10, 8, 2, players.Reverse().ToArray(), Self: 2);
        Assert.Equal(Protocol.Write(reordered), Protocol.WriteSnapshot(reordered, prepared));
        var lean = reordered with { Players = players, Lean = 8 };
        Assert.Equal(Protocol.Write(lean), Protocol.WriteSnapshot(lean, prepared));
    }
}
