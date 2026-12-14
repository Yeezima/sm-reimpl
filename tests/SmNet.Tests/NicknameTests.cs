using SmNet;
using SmServer;
using SmSim;

namespace SmNet.Tests;

/// <summary>
/// Batch 11, the player nickname (protocol 99; owner cards 38 and 39, 2026-12-09: "Up to 24, anything ASCII"): the name rule (printable ASCII, 24 at most, trimmed, empty is "P&lt;id&gt;"),
/// the Hello's nickname block (round trip, one size, malformed lengths refused, a Challenge still no larger), and the server giving a human its own name while bots keep the pools'.
/// Synthetic data only.
/// </summary>
public class NicknameTests
{
    [Fact]
    public void The_name_rule_keeps_printable_ascii_trims_and_caps_at_24()
    {
        Assert.Equal(24, PlayerNameText.MaxLength);
        Assert.Equal(PlayerNames.MaxLength, PlayerNameText.MaxLength);
        string every = new([.. Enumerable.Range(0x21, 0x7E - 0x21 + 1).Select(c => (char)c)]);   // every printable ASCII character but the space
        for (int i = 0; i < every.Length; i += 24) Assert.Equal(every.Substring(i, Math.Min(24, every.Length - i)), PlayerNameText.Clean(every.Substring(i, Math.Min(24, every.Length - i))));
        Assert.Equal("A B", PlayerNameText.Clean("A B"));
        Assert.Equal("Brother Example", PlayerNameText.Clean("   Brother Example   "));   // trimmed both ends
        Assert.Equal("a  b", PlayerNameText.Clean("a  b"));   // inner spaces stay as typed
        Assert.Equal("", PlayerNameText.Clean(null));
        Assert.Equal("", PlayerNameText.Clean(""));
        Assert.Equal("", PlayerNameText.Clean(" \t\r\n\u0000\u007f  "));   // nothing printable: empty
        Assert.Equal("Grk", PlayerNameText.Clean("Gér€k"));   // outside ASCII: dropped (not replaced)
        Assert.Equal(new string('x', 24), PlayerNameText.Clean(new string('x', 30)));
        Assert.Equal(new string('x', 24), PlayerNameText.Clean("      " + new string('x', 30)));   // leading spaces do not count against the 24
        Assert.Equal("abc", PlayerNameText.Clean("abc" + new string(' ', 21) + "def"));   // the 24 kept end in spaces: trimmed
        // While typing: the characters a name may hold, spaces where they are, 24 at most.
        Assert.Equal(" ab ", PlayerNameText.Typing(" aéb\t "));
        Assert.Equal(24, PlayerNameText.Typing(new string('y', 40)).Length);
        // Empty is the player number, as before.
        Assert.Equal("P3", PlayerNames.Display(3, PlayerNames.Sanitise("   ")));
        Assert.Equal("~[Ty]~ Grim|7", PlayerNames.Display(3, PlayerNames.Sanitise("~[Ty]~ Grim|7")));
    }

    [Fact]
    public void The_hello_carries_the_nickname_in_one_size()
    {
        Assert.Equal(100, Protocol.Version);
        Assert.Equal(203, Protocol.HelloBytes);
        Assert.Equal(25, Protocol.HelloNicknameBytes);
        foreach (string name in new[] { "", "B", "Brother Example", "~[Ty]~ {Grim}|7 \"x\" `\\", new string('z', 24) })
        {
            var hello = new Hello(Protocol.Version, 1, 2, 3, RequestedClass: 2, Flags: 0, Nickname: name);
            var bytes = Protocol.Write(hello);
            Assert.Equal(Protocol.HelloBytes, bytes.Length);   // every Hello one size: the nickname's field is padded
            var back = Assert.IsType<Hello>(Protocol.Read(bytes));
            Assert.Equal(name, back.Nickname);
            Assert.Equal(hello, back);
            Assert.Equal(name.Length, bytes[^Protocol.HelloNicknameBytes]);
        }
        // An unclean name is cleaned when the message is made (and so before it is written).
        Assert.Equal("Brother", new Hello(Protocol.Version, 1, 2, 3, Nickname: "  Brother\u0007  ").Nickname);
        Assert.Equal(new string('q', 24), new Hello(Protocol.Version, 1, 2, 3, Nickname: new string('q', 40)).Nickname);
        // The default Hello (a bot, an old caller) has no name.
        Assert.Equal("", Assert.IsType<Hello>(Protocol.Read(Protocol.Write(new Hello(Protocol.Version, 1, 2, 3)))).Nickname);
        // The largest Challenge is still no larger than the Hello it answers (no amplification).
        var challenge = Protocol.Write(new Challenge(uint.MaxValue, ulong.MaxValue, uint.MaxValue, new string('m', Protocol.MaxMapName)));
        Assert.True(challenge.Length <= Protocol.HelloBytes);
    }

    [Fact]
    public void A_malformed_nickname_block_is_refused_or_cleaned()
    {
        var bytes = Protocol.Write(new Hello(Protocol.Version, 1, 2, 3, Nickname: "Skarne"));
        int at = bytes.Length - Protocol.HelloNicknameBytes;
        var tooLong = bytes.ToArray(); tooLong[at] = PlayerNames.MaxLength + 1;
        Assert.Null(Protocol.Read(tooLong));   // a length above 24: refused
        Assert.Null(Protocol.Read(bytes[..^1]));   // a short Hello (an older protocol's or a cut one): refused
        Assert.Null(Protocol.Read([.. bytes, 0]));   // a longer one too
        var control = bytes.ToArray(); control[at + 1] = 0x07; control[at + 2] = 0xE9;   // a control byte and a byte above ASCII on the wire: dropped by the reader
        Assert.Equal("arne", Assert.IsType<Hello>(Protocol.Read(control)).Nickname);
        var padded = bytes.ToArray(); padded[at + 10] = (byte)'x';   // bytes after the length in the padding are not read
        Assert.Equal("Skarne", Assert.IsType<Hello>(Protocol.Read(padded)).Nickname);
    }

    [Fact]
    public void A_protocol_98_client_with_the_old_hello_is_told_another_version()
    {
        // An older client's Hello (protocol 98: 178 bytes, no nickname block) no longer parses; the server still says "another version" instead of leaving it to time out.
        var h = new Harness(new LinkConditions(TimeSpan.FromMilliseconds(10), TimeSpan.Zero, 0), seed: 1, clients: 0);
        var raw = h.Net.Connect(new System.Net.IPEndPoint(System.Net.IPAddress.Parse("10.0.0.98"), 4000));
        var old = Protocol.Write(new Hello(98, Harness.Fingerprint, h.Config.Hash(), 98))[..^Protocol.HelloNicknameBytes];
        Assert.Equal(178, old.Length);
        Assert.Null(Protocol.Read(old));
        raw.Send(old);
        CustomFixture.RunUntil(h, () => false, TimeSpan.FromMilliseconds(30));
        var reject = Assert.IsType<Reject>(Assert.Single(CustomFixture.Drain(raw)));
        Assert.Equal((RejectReason.ProtocolMismatch, "server protocol 100", 98u), (reject.Reason, reject.Detail, reject.Nonce));
    }

    static Harness Match()
    {
        var options = CustomFixture.Options with
        {
            NameSeed = 77, Match = CustomFixture.Options.Match! with { HonorSideRequests = true },
            MaxPlayersPerAddress = 0, JoinInterval = TimeSpan.Zero,   // every test client shares one loopback address
        };
        return new Harness(LinkConditions.Perfect, 5, clients: 0, CustomFixture.Config, options);
    }

    [Fact]
    public void The_server_names_a_human_by_its_nickname_and_bots_keep_the_pools()
    {
        var h = Match();
        var log = new List<string>();
        h.Server.Log += log.Add;
        var named = h.AddClient(nonce: 400, options: new ClientOptions { RequestedSide = Team.SpaceMarines, Nickname = "  Brother Example  " });
        var twin = h.AddClient(nonce: 401, options: new ClientOptions { RequestedSide = Team.Chaos, Nickname = "Brother Example" });   // no duplicate suffix: two humans may share a name
        var plain = h.AddClient(nonce: 402, options: new ClientOptions { RequestedSide = Team.Chaos });
        var bot = h.AddClient(nonce: 403, options: new ClientOptions { Bot = true, RequestedSide = Team.SpaceMarines, RequestedClass = (byte)CustomFixture.SmTac, Nickname = "Not My Name" });
        var spectator = h.AddClient(nonce: 404, options: new ClientOptions { Observer = true, Nickname = "Watcher" });
        h.Run(TimeSpan.FromSeconds(3));
        Assert.All(h.Clients, c => Assert.Equal(ClientStatus.Connected, c.Status));

        Assert.Equal("Brother Example", h.Server.DisplayNameOf(named.PlayerId));   // sanitised again by the server: trimmed
        Assert.Equal("Brother Example", h.Server.DisplayNameOf(twin.PlayerId));
        Assert.Null(h.Server.DisplayNameOf(plain.PlayerId));   // no nickname: "P<id>"
        Assert.Contains(h.Server.DisplayNameOf(bot.PlayerId), PlayerNames.SpaceMarines);   // a test bot keeps its pool name whatever its Hello says
        Assert.NotEqual("Not My Name", h.Server.DisplayNameOf(bot.PlayerId));
        Assert.Equal($"Spectator {spectator.PlayerId}", h.Server.DisplayNameOf(spectator.PlayerId));
        Assert.Contains(log, l => l.Contains($"player {named.PlayerId} joins as \"Brother Example\""));

        // Every player sees the names in the scoreboard (kill feed, tags and the rest read the same table).
        foreach (var viewer in new[] { named, twin, plain, bot })
        {
            Assert.Equal("Brother Example", viewer.NameOf(named.PlayerId));
            Assert.Equal("Brother Example", viewer.NameOf(twin.PlayerId));
            Assert.Equal($"P{plain.PlayerId}", viewer.NameOf(plain.PlayerId));
            Assert.Equal(h.Server.DisplayNameOf(bot.PlayerId), viewer.NameOf(bot.PlayerId));
        }
        Assert.Equal($"player {named.PlayerId} (Brother Example)", h.Server.Describe(named.PlayerId));
    }

    [Fact]
    public void A_bot_never_takes_a_humans_nickname()
    {
        var h = Match();
        // A human named like the first pool pick of the seed: the bot that would have drawn it takes the next free name.
        var probe = Match();
        var first = probe.AddClient(nonce: 500, options: new ClientOptions { Bot = true, RequestedSide = Team.SpaceMarines, RequestedClass = (byte)CustomFixture.SmTac });
        probe.Run(TimeSpan.FromSeconds(2));
        string poolPick = probe.Server.DisplayNameOf(first.PlayerId)!;
        var human = h.AddClient(nonce: 499, options: new ClientOptions { RequestedSide = Team.Chaos, Nickname = poolPick.ToUpperInvariant() });
        h.Run(TimeSpan.FromSeconds(1));
        var bot = h.AddClient(nonce: 500, options: new ClientOptions { Bot = true, RequestedSide = Team.SpaceMarines, RequestedClass = (byte)CustomFixture.SmTac });
        h.Run(TimeSpan.FromSeconds(2));
        Assert.Equal(poolPick.ToUpperInvariant(), h.Server.DisplayNameOf(human.PlayerId));
        Assert.False(string.Equals(poolPick, h.Server.DisplayNameOf(bot.PlayerId), StringComparison.OrdinalIgnoreCase));
    }
}
