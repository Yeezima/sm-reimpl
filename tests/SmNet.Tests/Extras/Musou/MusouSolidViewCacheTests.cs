using System.Numerics;
using SmNet.Extras.Musou;
using SmSim;
using SmSim.Extras.Musou;

namespace SmNet.Tests.Extras.Musou;

/// <summary>
/// perf-1221 P5: <see cref="MusouSolidView"/> keeps the big Orks per body tick while the client's crowd record is unchanged, so a reconcile's replay stops rescanning every
/// crowd track at every step. The kept answers must equal a fresh build (a new view with nothing kept) after every kind of change to the record.
/// </summary>
public class MusouSolidViewCacheTests
{
    static readonly MusouBox Box = new(new Vector3(-64f, -64f, -4f), new Vector3(64f, 64f, 12f));
    static readonly SimConfig Config = MusouSimTests.Base;

    static ExtrasSection Director(uint tick) =>
        new(tick, MusouWire.DirectorTag, MusouWire.WriteDirector(new MusouDirectorView(1, 3, default, 0, 10, 10, 0, 0f, 0f, 3, Box)));

    static ExtrasSection Entities(uint tick, IReadOnlyList<MusouEntity> list) => new(tick, MusouWire.EntitiesTag, MusouWire.WriteEntities(list, Box));

    static ExtrasSection Death(uint tick, ushort enemy) =>
        new(tick, MusouWire.EventsTag, MusouWire.WriteEvents([new MusouEvent(MusouEventKind.Death, tick, enemy, 0, 0, Vector3.Zero)], Box));

    static BodyView Base(Vector3? self) => BodyView.Of([new PlayerBody(2, new Vector3(1f, 2f, 0f), new Vector3(1f, 2f, 0f))], self);

    /// <summary>A crowd: big Orks of several kinds (some blocking, some only lockable) among Boyz, a few of them dying.</summary>
    static List<MusouEntity> Crowd(Random rng, int count)
    {
        MusouEnemyType[] kinds = [MusouEnemyType.Warboss, MusouEnemyType.BossNob, MusouEnemyType.Nob, MusouEnemyType.Weirdboy, MusouEnemyType.Boy, MusouEnemyType.Boy, MusouEnemyType.ShootaBoy];
        var list = new List<MusouEntity>();
        var used = new HashSet<ushort>();
        while (list.Count < count)
        {
            ushort id = (ushort)rng.Next(1, 40);
            if (!used.Add(id)) continue;
            var pos = new Vector3(rng.Next(-60, 60) * 0.5f, rng.Next(-60, 60) * 0.5f, 0f);
            var state = rng.Next(8) == 0 ? MusouEnemyState.Dying : MusouEnemyState.Seek;
            list.Add(new MusouEntity(id, pos, 0f, kinds[id % kinds.Length], state));
        }
        return list;
    }

    static void AssertSame(BodyView? expected, BodyView? actual)
    {
        Assert.Equal(expected is null, actual is null);
        if (expected is null) return;
        Assert.Equal(expected.Self, actual!.Self);
        Assert.Equal(expected.Bodies, actual.Bodies);
    }

    static void AssertSameLock(IReadOnlyDictionary<int, PlayerState> expected, IReadOnlyDictionary<int, PlayerState> actual) =>
        Assert.Equal(expected.OrderBy(p => p.Key), actual.OrderBy(p => p.Key));

    [Fact]
    public void A_replay_asking_again_for_the_same_tick_gets_the_kept_answer()
    {
        var state = new MusouClientState();
        Assert.True(state.Apply(Director(100), 0));
        Assert.True(state.Apply(Entities(100, Crowd(new Random(1), 20)), 0));
        var view = new MusouSolidView(state, Config);

        // Two replays of the same input (same base view) and an input with an equal Self: one scan, one body view.
        var baseView = Base(new Vector3(0f, 0f, 0f));
        BodyView? first = baseView, second = baseView, other = Base(new Vector3(0f, 0f, 0f));
        view.AddBodies(100, ref first);
        view.AddBodies(100, ref second);
        view.AddBodies(100, ref other);
        Assert.Same(first, second);
        Assert.Same(first, other);

        // A new section changes the record: the answer is built again.
        Assert.True(state.Apply(Entities(101, Crowd(new Random(2), 20)), 0));
        BodyView? third = baseView;
        view.AddBodies(100, ref third);
        Assert.NotSame(first, third);
    }

    [Fact]
    public void The_crowd_is_scanned_once_per_body_tick_until_the_record_changes()
    {
        var state = new MusouClientState();
        Assert.True(state.Apply(Director(100), 0));
        Assert.True(state.Apply(Entities(100, Crowd(new Random(1), 20)), 0));
        var view = new MusouSolidView(state, Config);
        var self = new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true) { Alive = true, Team = Team.SpaceMarines, Health = 1f };
        var players = new Dictionary<int, PlayerState>();
        for (int replay = 0; replay < 5; replay++)
            for (uint body = 90; body <= 100; body++)
            {
                BodyView? v = Base(Vector3.Zero);
                view.AddBodies(body, ref v);
                view.WithLockTargets(body, self, players);
            }
        Assert.Equal(11, view.Scans);   // one per body tick, not 110
        Assert.True(state.Apply(Death(100, 1), 0));
        BodyView? after = Base(Vector3.Zero);
        view.AddBodies(100, ref after);
        Assert.Equal(12, view.Scans);
    }

    [Fact]
    public void Kept_answers_equal_a_fresh_build_through_every_change_to_the_record()
    {
        var rng = new Random(1221);
        var state = new MusouClientState();
        var kept = new MusouSolidView(state, Config);
        double now = 0;
        uint tick = 1000;
        Assert.True(state.Apply(Director(tick), now));
        var self = new PlayerState(1, new Vector3(0f, -3f, 0f), Vector3.Zero, 0f, true) { Alive = true, Team = Team.SpaceMarines, Health = 1f };
        var players = new Dictionary<int, PlayerState> { [2] = new PlayerState(2, new Vector3(2f, 2f, 0f), Vector3.Zero, 0f, true) { Alive = true, Team = Team.SpaceMarines, Health = 1f } };
        var changes = new int[7];

        for (int step = 0; step < 400; step++)
        {
            int change = rng.Next(10);
            switch (change)
            {
                case <= 3:   // a tick's records (most steps)
                    tick += (uint)rng.Next(1, 3);
                    now += 1.0 / 30;
                    state.Apply(Entities(tick, Crowd(rng, rng.Next(0, 25))), now);
                    changes[0]++;
                    break;
                case 4:      // a late section (older tick)
                    state.Apply(Entities(tick - Math.Min(tick - 1, (uint)rng.Next(1, 20)), Crowd(rng, 8)), now);
                    changes[1]++;
                    break;
                case 5:      // a death
                    state.Apply(Death(tick, (ushort)rng.Next(1, 40)), now);
                    changes[2]++;
                    break;
                case 6:      // the view samples; now and then after a silence, which drops the silent ids
                    if (rng.Next(4) == 0) now += MusouClientState.SilenceSeconds + 0.5;
                    state.Sample(tick, now);
                    changes[3]++;
                    break;
                case 7:      // a new run: the enemies forgotten
                    if (rng.Next(3) == 0) { state.ForgetEnemies(); changes[4]++; }
                    break;
                case 8:      // the server's clock restarted
                    if (rng.Next(4) == 0 && tick > MusouClientState.RestartTicks * 2)
                    {
                        tick = (uint)rng.Next(10, 50);
                        state.Apply(Entities(tick, Crowd(rng, 10)), now);
                        changes[5]++;
                    }
                    break;
                default:     // the view rebuilt: everything forgotten, a new director
                    if (rng.Next(4) == 0) { state.Clear(); state.Apply(Director(tick), now); changes[6]++; }
                    break;
            }

            // A replay's asks: several body ticks, each asked more than once, from two base views (one shared Self, one not).
            for (int k = 0; k < 6; k++)
            {
                uint body = tick - (uint)Math.Min(tick, (uint)rng.Next(0, 40));
                var selfAt = k % 2 == 0 ? new Vector3(0f, 0f, 0f) : new Vector3(rng.Next(-5, 5), 1f, 0f);
                for (int again = 0; again < 2; again++)
                {
                    var fresh = new MusouSolidView(state, Config);
                    BodyView? expected = Base(selfAt), actual = Base(selfAt);
                    fresh.AddBodies(body, ref expected);
                    kept.AddBodies(body, ref actual);
                    AssertSame(expected, actual);
                    AssertSameLock(fresh.WithLockTargets(body, self, players), kept.WithLockTargets(body, self, players));
                }
                BodyView? none = null;
                kept.AddBodies(body, ref none);
                Assert.Null(none);
            }
        }
        // Every kind of change happened.
        Assert.All(changes, n => Assert.True(n > 0, string.Join(",", changes)));
    }
}
