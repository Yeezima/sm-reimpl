using System.Numerics;
using SmSim;

namespace SmNet.Tests.Extras.FirstShot;

/// <summary>
/// barrel-shots-1213 under move fire (added content: Extended and Warfront): the barrel rule's muzzle is taken from the body before the tick's move (<see cref="MoveFire.AimedFrom"/>). Moved here
/// from <c>BarrelShotTests</c> (review repair, lead 58) so the core test file names no added-content test kit (<c>ExtrasBoundaryTests</c>).
/// </summary>
public class BarrelMoveFireTests
{
    /// <summary>Under move fire (Extended, Warfront) a converged shot leaves the muzzle of the body as it stood before the tick's move (MoveFire.AimedFrom), on the server and in the client's picture.</summary>
    [Fact]
    public void Under_move_fire_the_shot_leaves_the_muzzle_before_the_ticks_move_and_the_clients_ray_is_the_servers()
    {
        var c = BarrelShotTests.Tough(MoveFireKit.On);
        var level = BarrelShotTests.Level(BarrelShotTests.WallAcross(30f, -80f, 80f, 40f));
        var world = new World(c, level, [new SpawnPoint(Vector3.Zero, 0f)]);
        world.Spawn(1, MoveFireKit.Tactical);
        for (int t = 0; t < 20; t++) world.Step(_ => new PlayerInput(world.Tick, 0f, 1f, 0f, InputButtons.None));   // walking forward
        int fired = 0;
        for (int t = 0; t < 12; t++)
        {
            var before = world.Players[1];
            var input = BarrelShotTests.Crosshair(before, c, before.Position + new Vector3(0.5f, 25f, 1.5f), tick: world.Tick) with { MoveY = 1f };
            world.Step(_ => input);
            var after = world.Players[1];
            if (world.LastShots.Count == 0) continue;
            var shot = world.LastShots[0];
            var aimedFrom = MoveFire.AimedFrom(before, after, input, c);
            Assert.Equal(before.Position, aimedFrom.Position);
            Assert.True(Vector3.Distance(BarrelShots.Muzzle(aimedFrom, input.Yaw, input.Pitch, c)!.Value, shot.Origin) < 1e-5f);
            var (origin, direction) = MoveFire.ShotRay(before, after, input, c, level);
            Assert.True(Vector3.Distance(origin, shot.Origin) < 1e-5f);
            Assert.True(Vector3.Distance(direction, Vector3.Normalize(shot.End - shot.Origin)) < 1e-4f);
            fired++;
        }
        Assert.True(fired >= 2, $"only {fired} shots");
    }
}
