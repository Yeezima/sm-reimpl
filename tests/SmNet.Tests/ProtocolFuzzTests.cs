using System.Numerics;
using SmSim;

namespace SmNet.Tests;

/// <summary>
/// SEC-1 (protocol 98; agent-coordination specifications/2026-12-07-player-security-plan.md): packet fuzz for every message reader. A valid sample of every message kind
/// is truncated, extended, corrupted byte by byte and in bursts, given a random body under its kind byte and blown up past a datagram; <see cref="Protocol.Read"/>
/// (and the peeks the server and client use before it) must never throw, only answer null or a message. Synthetic data only; seeded, so a failure reproduces.
/// </summary>
public class ProtocolFuzzTests
{
    static readonly EmblemHash Hash = new(7, 9);

    /// <summary>One valid message of every kind the protocol has (kind bytes 1..29; W4b added 27 to 29), the rich ones with every block filled.</summary>
    internal static Message[] EveryKind() =>
    [
        new Hello(Protocol.Version, 0xDEADBEEFUL, 0x1234UL, 9, 123456, 0xC00C1E, 0xAB0DE, 1, 2, 3, 4, 5, 2, 6, 7,
            AppearanceCode.Default.WithPiece(ArmourSlot.Head, 3).WithDecals(1, AppearanceCode.DecalEmblem, 4).WithEmblem(Hash), AppearanceCode.Default.WithLens((1, 2, 3))),
        new Welcome(3, 1000, 30, 9, 123456, 0x5E55),
        new Reject(RejectReason.ConfigMismatch, "gameplay tuning differs", 9),
        new InputBatch([new PlayerInput(5, 0.5f, -1f, 1.25f, InputButtons.Jump | InputButtons.Sprint | InputButtons.Fire, -0.3f, 3), new PlayerInput(4, 0, 0, 0, InputButtons.Reload)], 0x5E55, 77),
        Protocol91GoldenTests.ClassicSnapshot(),
        new Challenge(9, 0xC00C1E, 123456, "mp_dlc2_map4", ContentExtras.None, RuleSetCodec.Encode(RuleSet.Default)),
        new Leave(0x5E55),
        Protocol91GoldenTests.ClassicBoard(),
        new Setup(0x5E55, 4, new LoadoutChoice(1, 0, -1, 2, 1, 0, 3), AppearanceCode.Default.WithPredefinedSet(2), AppearanceCode.Default),
        new SetupAck(4, new LoadoutChoice(1, 0, -1, 2, 1, 0, -1), SetupFlags.Pending | SetupFlags.Defaulted, 77),
        new AppearanceQuery(0x5E55, [1, 2, 65535]),
        new Appearance(2, 77, Race.Chaos, AppearanceCode.Default.WithPalette(ArmourSlot.Torso, 1, 2, 3)),
        new BlobRequest(0x5E55, Hash, 15),
        new BlobChunk(Hash, 3, 16, [.. Enumerable.Range(0, 1024).Select(i => (byte)i)], 0x5E55),
        new PickupUpdate(500, [new PickupView(1, 2, new Vector3(1, 2, 3)), new PickupView(9, 0, new Vector3(-4, 0, 7))],
            [new PickupEventView(12, 3, 1, PickupEnd.Collected, 4, new Vector3(1, 1, 1)), new PickupEventView(13, 5, 0, PickupEnd.Expired, 0, Vector3.Zero)]),
        new ExtrasUpdate(600, [(1, [1, 2, 3]), (200, new byte[40])]),
        new ExtrasCommandMessage(0x5E55, 3, [9, 8, 7]),
        new EnemyBars(700, [new EnemyBarView(2, 200, 10), new EnemyBarView(5, 0, 255)]),
        new SpawnRequest(0x5E55, SpawnChoiceKind.ControlPoint, 1, 3),
        new DevCommand(0x5E55, DevCommandKind.AddBot, 1, true, 2),
        new DevState(DevToolsFlags.None, 1, 2, 3, 4, DevNote.Applied, 5, Text: "ok", NextMapFile: "", QueuedLoyalists: 1, Bots: [new DevBotEntry(4, Team.Chaos, true)]),
        new DevCancelEdit(0x5E55, DevCancelOp.Apply, [new CancelWire(1, 2, 3, 4, CancelState.Window, 100, 300)]),
        new DevCancelSync(0xABCD, 0, 1, [new CancelWire(CancelWire.AnyClass, CancelWire.AnyWeapon, 1, 2, CancelState.No, 0, 0)]),
        new KillInfo(42, 3, 50f, 20f, 100f, 100f, 1, 2, 12.5f, true, 1),
        new BotStatus(0x5E55, 3, 2, "tactical"),
        new DevNewMatch(0x5E55, GameMode.SeizeGround, DevMatchMap.Current, "", 0, 0, ContentExtras.None, RuleSetCodec.Encode(RuleSet.Default)),
        new RewardEvents([new RewardView(65535, 3, RewardKind.Capture), new RewardView(1, 3, RewardKind.LongShot)]),   // W4b (protocol 98): kinds 27 to 29
        new MapVoteOffer([new MapVoteChoice("mp_tdm_09", 2), new MapVoteChoice("mp_dlc2_map4", 0), new MapVoteChoice("mp_dlc1_map2", 1)], 0, 9, -1),
        new MapVote(0x5E55, 2),
    ];

    static byte[][] EncodedSamples() => [.. EveryKind().Select(m => Protocol.Write(m))];

    [Fact]
    public void Every_kind_has_a_sample_that_round_trips()
    {
        var samples = EncodedSamples();
        Assert.Equal(Enumerable.Range(1, 29).Select(k => (byte)k), samples.Select(s => s[0]).Distinct().Order());
        foreach (var bytes in samples) Assert.NotNull(Protocol.Read(bytes));
        // A lean block too (protocol 94): the golden snapshot with its last records lean.
        var lean = Protocol91GoldenTests.ClassicSnapshot() with { Lean = 6 };
        Assert.NotNull(Protocol.Read(Protocol.Write(lean)));
    }

    /// <summary>Reads must answer, never throw; the peeks too.</summary>
    static void ReadSafely(ReadOnlySpan<byte> packet)
    {
        _ = Protocol.Read(packet);
        _ = Protocol.PeekHello(packet);
        _ = Protocol.PeekChallengeNonce(packet);
        _ = Protocol.IsSnapshot(packet);
    }

    [Fact]
    public void Truncations_and_trailing_bytes_of_every_kind_read_as_null()
    {
        foreach (var good in EncodedSamples())
        {
            for (int length = 0; length < good.Length; length++)
            {
                ReadSafely(good.AsSpan(0, length));
                Assert.Null(Protocol.Read(good.AsSpan(0, length)));
            }
            Assert.Null(Protocol.Read([.. good, 0]));
            Assert.Null(Protocol.Read([.. good, .. new byte[700]]));
        }
    }

    [Fact]
    public void Corrupted_bytes_of_every_kind_never_throw()
    {
        var rng = new Random(20261208);
        long reads = 0;
        foreach (var good in EncodedSamples())
        {
            var bad = new byte[good.Length];
            for (int i = 0; i < 1500; i++)
            {
                good.CopyTo(bad, 0);
                int flips = i % 3 == 0 ? 1 : rng.Next(2, 9);
                for (int f = 0; f < flips; f++)
                {
                    int at = f == 0 && i % 5 == 0 ? rng.Next(1, Math.Min(bad.Length, 24)) : rng.Next(bad.Length);   // the headers (counts, lengths) are hit more often
                    bad[at] = rng.Next(4) switch { 0 => 0, 1 => 0xFF, 2 => (byte)(bad[at] ^ (1 << rng.Next(8))), _ => (byte)rng.Next(256) };
                }
                bad[0] = good[0];   // keep the kind: the reader under test
                ReadSafely(bad);
                reads++;
            }
        }
        Assert.True(reads >= 29 * 1500);
    }

    [Fact]
    public void Random_bodies_under_every_kind_byte_never_throw()
    {
        var rng = new Random(98);
        for (int kind = 0; kind < 256; kind++)
            for (int i = 0; i < 300; i++)
            {
                var bytes = new byte[rng.Next(1, i % 10 == 0 ? 1300 : 160)];
                rng.NextBytes(bytes);
                bytes[0] = (byte)kind;
                if (i % 4 == 0) for (int k = 1; k < bytes.Length; k++) bytes[k] = (byte)(rng.Next(3) == 0 ? 0xFF : 0);   // extreme counts and lengths
                ReadSafely(bytes);
            }
    }

    [Fact]
    public void Oversized_datagrams_never_throw_and_read_as_null()
    {
        foreach (var good in EncodedSamples())
        {
            var big = new byte[65_507];   // the largest UDP payload
            good.CopyTo(big, 0);
            ReadSafely(big);
            Assert.Null(Protocol.Read(big));
        }
        ReadSafely([]);
        Assert.Null(Protocol.Read([]));
    }
}
