using System.Numerics;
using SmContent;
using SmNet;
using SmServer;
using SmSim;
using Xunit.Abstractions;

namespace SmNet.Tests;

/// <summary>
/// W4b fidelity close-out, protocol part (protocol 98; the owner's picks of 2026-12-08, items 9 to 11): the server rewards (capture, uncapture, savior, reinforcement, death from above, long shot) and
/// their message, the scoreboard row's captures / uncaptures / defends, and the rotation's next-map vote (ours) with its two messages. Synthetic classes, weapons, points and map names only.
/// </summary>
public class W4bRewardTests(ITestOutputHelper output)
{
    const int SmTac = 0, CsmTac = 1;
    const int PlainPerk = 0, HomerPerk = 1, ChHomer = 1;

    static readonly WeaponSpec Rifle = new("test_rifle", WeaponSlot.Ranged, TriggerKind.SemiAuto, 20f, 0.2f, 30, 90, 1f, 250f, 250f, 250f, 1f, 1f, 1f, 1f, 1f);
    static readonly WeaponSpec Sidearm = new("test_sidearm", WeaponSlot.Pistol, TriggerKind.SemiAuto, 10f, 0.2f, 10, 40, 1f, 250f, 250f, 250f, 1f, 1f, 1f, 1f, 1f);

    static ClassLoadout Tac(string name, Team side) => new(name, 0, 1, SimConfig.PlaceholderMeleeSteps)
    { PrimaryChoices = [0], PistolChoices = [1], Side = side, Role = "tactical", PerkChoices = [PlainPerk, HomerPerk], DefaultPerk = PlainPerk };

    /// <summary>Two rifle hits kill (40 health, no shield, no regeneration); a 5 s respawn.</summary>
    static readonly SimConfig Config = new()
    {
        Weapons = [Rifle, Sidearm], Classes = [Tac("sm - tactical", Team.SpaceMarines), Tac("csm - tactical", Team.Chaos)],
        Perks = [new PerkSpec("mp_perk_plain", null, PerkKind.Class, 1), new PerkSpec(Loadouts.TeleportHomerPerk, null, PerkKind.Class, 1)],
        HealthMax = 40f, ShieldMax = 0f, HealthRegenDelay = 1e6f, RespawnTime = 5f, MaxRewindTicks = 40,
    };
    static readonly MatchRules Annihilation = new() { TimeLimit = 0f, ScoreLimit = 1000 };
    static readonly MatchRules Seize = MatchRules.For(GameMode.SeizeGround) with { TimeLimit = 0f };
    const int Full = 600, Hold = 300;   // 20 s and 10 s at 30 Hz

    static readonly Vector3 MarineRoom = new(-60, 0, 0), ChaosRoom = new(60, 0, 0);
    static readonly ControlPoint A = new("mkr_objective_1", new Vector3(0, 30, 0), 5f, 10f);
    static readonly ControlPoint B = new("mkr_objective_2", new Vector3(0, -30, 0), 5f, 10f);

    static World Arena(MatchRules rules) => new(Config)
    {
        Rules = rules, ControlPoints = [A, B],
        StartAreas = [new StartArea(Team.SpaceMarines, MarineRoom, new Vector3(10, 10, 2), 0f), new StartArea(Team.Chaos, ChaosRoom, new Vector3(10, 10, 2), MathF.PI)],
    };

    static Func<int, PlayerInput> Idle(World w) => id => new PlayerInput(0, 0, 0, w.Players[id].Yaw, InputButtons.None);
    static void Run(World w, int ticks, Func<int, PlayerInput>? input = null) { for (int i = 0; i < ticks; i++) w.Step(input ?? Idle(w)); }
    static float YawTo(Vector3 from, Vector3 to) => MathF.Atan2(-(to.X - from.X), to.Y - from.Y);

    /// <summary>The rewards given over the next <paramref name="ticks"/> ticks (each sequence once; none given before).</summary>
    static List<RewardEvent> Collect(World w, int ticks, Func<int, PlayerInput>? input = null, Func<bool>? until = null)
    {
        var seen = new Dictionary<int, RewardEvent>();
        int before = w.LastRewardSequence;
        for (int i = 0; i < ticks && until?.Invoke() != true; i++)
        {
            w.Step(input ?? Idle(w));
            foreach (var r in w.RecentRewards) if (r.Sequence > before) seen.TryAdd(r.Sequence, r);
        }
        return [.. seen.Values.OrderBy(r => r.Sequence)];
    }

    /// <summary>
    /// <paramref name="shooter"/> fires at <paramref name="target"/> (a press every other tick) until the target dies (or <paramref name="until"/> holds) or <paramref name="ticks"/> pass; the rewards
    /// seen meanwhile.
    /// </summary>
    static List<RewardEvent> Shoot(World w, int shooter, int target, int ticks = 200, Func<bool>? until = null)
    {
        int k = 0;
        return Collect(w, ticks, id =>
        {
            if (id != shooter) return Idle(w)(id);
            bool fire = k++ % 2 == 0;
            return new PlayerInput(0, 0, 0, YawTo(w.Players[shooter].Position, w.Players[target].Position), fire ? InputButtons.Fire : InputButtons.None);
        }, until ?? (() => !w.Players[target].Alive));
    }

    // ---------------------------------------------------------------- the simulation's rules

    [Fact]
    public void The_kill_rules_give_death_from_above_for_a_landing_and_long_shot_for_a_weapon_kill_from_75_m()
    {
        Assert.Equal([RewardKind.DeathFromAbove], ServerRewards.ForKill(KillCause.JumpPack, 1f));
        Assert.Equal([RewardKind.DeathFromAbove], ServerRewards.ForKill(KillCause.JumpPack, 200f));   // a landing never counts as a long shot
        Assert.Equal([RewardKind.LongShot], ServerRewards.ForKill(KillCause.Weapon, 75f));
        Assert.Empty(ServerRewards.ForKill(KillCause.Weapon, 74.99f));
        foreach (var cause in new[] { KillCause.Thrown, KillCause.Melee, KillCause.Perk, KillCause.World }) Assert.Empty(ServerRewards.ForKill(cause, 500f));
        Assert.Equal(5f, ServerRewards.SaviorWindow);
        Assert.Equal(75f, ServerRewards.LongShotDistance);
    }

    [Fact]
    public void A_kill_across_the_map_is_a_long_shot_and_the_score_is_unchanged()
    {
        var w = Arena(Annihilation);
        w.Spawn(1, SmTac); w.Spawn(2, CsmTac);
        Run(w, 2);
        Assert.Equal(MatchState.Playing, w.State);
        Assert.True(Vector3.Distance(w.Players[1].Position, w.Players[2].Position) >= 75f);
        var rewards = Shoot(w, 1, 2);
        Assert.False(w.Players[2].Alive);
        Assert.Equal([(1, RewardKind.LongShot)], rewards.Select(r => (r.Player, r.Kind)));
        var s = w.Scores[1];
        Assert.Equal((1, 0, 0, 0), (s.Kills, s.Captures, s.Uncaptures, s.Defends));
        Assert.Equal(ScoreRules.KillScore, s.Score);   // the rewards add nothing to the score
        Collect(w, World.RewardMemoryTicks + 1);
        Assert.Empty(w.RecentRewards);   // they age out
    }

    [Fact]
    public void Killing_an_opponent_who_just_damaged_a_teammate_is_a_savior_and_not_otherwise()
    {
        var w = Arena(Annihilation);
        w.Spawn(1, SmTac); w.Spawn(2, SmTac); w.Spawn(3, CsmTac);
        Run(w, 2);
        Assert.True(w.DevTeleport(2, DevTeleportKind.ControlPoint, 0, out string why), why);   // the teammate on A, out of the room
        Assert.True(w.DevTeleport(3, DevTeleportKind.ControlPoint, 1, out why), why);          // the opponent on B
        Run(w, 1);
        var hurt = Shoot(w, 3, 2, ticks: 90, until: () => w.Players[2].Health < Config.HealthMax);   // one hit: 20 of 40
        Assert.Empty(hurt);
        Run(w, 1);
        Assert.Equal(20f, w.Players[2].Health);
        Assert.True(w.Players[2].Alive);
        var rewards = Shoot(w, 1, 3);
        Assert.False(w.Players[3].Alive);
        output.WriteLine(string.Join(", ", rewards.Select(r => $"{r.Player}:{r.Kind}")));
        Assert.Contains((1, RewardKind.Savior), rewards.Select(r => (r.Player, r.Kind)));
        Assert.DoesNotContain(rewards, r => r.Player == 2);

        // The next life of the opponent hurts nobody: killing it is no savior.
        for (int k = 0; k < 400 && !w.Players[3].Alive; k++) Run(w, 1);
        Assert.True(w.DevTeleport(3, DevTeleportKind.ControlPoint, 1, out why), why);
        Run(w, 1);
        Assert.DoesNotContain(Shoot(w, 1, 3), r => r.Kind == RewardKind.Savior);
    }

    [Fact]
    public void A_capture_and_an_uncapture_reward_every_player_of_the_side_in_the_point_and_count_on_the_row()
    {
        var w = Arena(Seize);
        w.Spawn(1, SmTac); w.Spawn(2, SmTac); w.Spawn(3, CsmTac);
        Run(w, 1);
        Assert.Equal(MatchState.Playing, w.State);
        Assert.True(w.DevTeleport(1, DevTeleportKind.ControlPoint, 0, out string why), why);
        Assert.True(w.DevTeleport(2, DevTeleportKind.ControlPoint, 0, out why), why);
        var capture = Collect(w, Full + 2);
        Assert.Equal(Team.SpaceMarines, w.Points[0].Owner);
        Assert.Equal([(1, RewardKind.Capture), (2, RewardKind.Capture)], capture.Select(r => (r.Player, r.Kind)));
        Assert.Equal((1, 1), (w.Scores[1].Captures, w.Scores[2].Captures));
        Assert.Equal(0, w.Scores[3].Captures);
        Assert.Equal(0, w.Scores[1].Score);   // captures add nothing to the player's score

        w.TestSetPointOwner(1, Team.Chaos);
        Assert.True(w.DevTeleport(1, DevTeleportKind.ControlPoint, 1, out why), why);
        var uncapture = Collect(w, Hold + 2);
        Assert.Equal(Team.None, w.Points[1].Owner);
        Assert.Equal([(1, RewardKind.Uncapture)], uncapture.Select(r => (r.Player, r.Kind)));
        Assert.Equal((1, 1, 0), (w.Scores[1].Uncaptures, w.Scores[1].Captures, w.Scores[2].Uncaptures));
    }

    [Fact]
    public void A_kill_on_a_point_the_killers_side_holds_counts_a_defend_without_a_reward_line()
    {
        var w = Arena(Seize);
        w.Spawn(1, SmTac); w.Spawn(2, CsmTac);
        Run(w, 1);
        w.TestSetPointOwner(0, Team.SpaceMarines);
        Assert.True(w.DevTeleport(1, DevTeleportKind.ControlPoint, 0, out string why), why);
        Assert.True(w.DevTeleport(2, DevTeleportKind.Player, 1, out why), why);   // the opponent next to him, on the point
        Run(w, 1);
        var rewards = Shoot(w, 1, 2);
        Assert.False(w.Players[2].Alive);
        Assert.Equal(1, w.Scores[1].Defends);
        Assert.Empty(rewards);   // close: no long shot; the defend is a counter only
        Assert.Equal(0, w.Scores[2].Defends);

        // The same kill in Annihilation counts nothing.
        var tdm = Arena(Annihilation);
        tdm.Spawn(1, SmTac); tdm.Spawn(2, CsmTac);
        Run(tdm, 2);
        Assert.True(tdm.DevTeleport(1, DevTeleportKind.ControlPoint, 0, out why), why);
        Assert.True(tdm.DevTeleport(2, DevTeleportKind.Player, 1, out why), why);
        Run(tdm, 1);
        Shoot(tdm, 1, 2);
        Assert.Equal(0, tdm.Scores[1].Defends);
    }

    [Fact]
    public void A_teammate_respawning_at_the_carriers_Teleport_Homer_rewards_the_carrier()
    {
        var w = Arena(Annihilation);
        w.Spawn(1, SmTac, perk1Choice: ChHomer); w.Spawn(2, SmTac); w.Spawn(3, CsmTac);
        Run(w, 2);
        Assert.True(w.DevTeleport(1, DevTeleportKind.ControlPoint, 0, out string why), why);   // out of the room
        var p = w.Players[2];
        Assert.NotNull(w.SetNextLoadout(2, new LoadoutChoice(p.Class, Primary: p.Primary, Perk1: p.Perk1)));
        Assert.True(w.RequestDeploy(2));
        Run(w, 1);
        Assert.False(w.Players[2].Alive);
        Assert.True(w.SetSpawnChoice(2, new SpawnChoice(SpawnChoiceKind.Homer, 1)));
        var rewards = Collect(w, 400, until: () => w.Players[2].Alive);
        rewards.AddRange(Collect(w, 1));
        Assert.True(w.Players[2].Alive);
        Assert.True(Vector3.Distance(w.Players[2].Position, w.Players[1].Position) < 4f);
        Assert.Equal([(1, RewardKind.Reinforcement)], rewards.Select(r => (r.Player, r.Kind)));

        // A respawn in the spawn room rewards nobody.
        Assert.NotNull(w.SetNextLoadout(2, new LoadoutChoice(p.Class, Primary: p.Primary, Perk1: p.Perk1)));
        Assert.True(w.RequestDeploy(2));
        Run(w, 1);
        Assert.Empty(Collect(w, 400, until: () => w.Players[2].Alive).Where(r => r.Kind == RewardKind.Reinforcement));
    }

    [Fact]
    public void No_reward_outside_play_and_none_in_a_world_without_rules()
    {
        var w = Arena(Seize);
        w.Spawn(1, SmTac);   // warm-up: one side only
        Assert.True(w.DevTeleport(1, DevTeleportKind.ControlPoint, 0, out string why), why);
        Assert.Empty(Collect(w, Full + 2));
        Assert.Equal(MatchState.Warmup, w.State);
        Assert.Equal(default, w.Scores.GetValueOrDefault(1));
    }

    // ---------------------------------------------------------------- the reward table and the wire

    [Fact]
    public void Each_reward_kind_has_the_installs_line()
    {
        Assert.Equal((200, 105743, "mp_bonus_capping"), (ServerRewardTable.Capture.Experience, ServerRewardTable.Capture.NameId, ServerRewardTable.Capture.Frame));
        Assert.Equal((50, 105744, "mp_bonus_uncapping"), (ServerRewardTable.Uncapture.Experience, ServerRewardTable.Uncapture.NameId, ServerRewardTable.Uncapture.Frame));
        Assert.Equal((50, 105735, "player_track_saviour"), (ServerRewardTable.Savior.Experience, ServerRewardTable.Savior.NameId, ServerRewardTable.Savior.Frame));
        Assert.Equal((50, 121088, "mp_bonus_reinforcement"), (ServerRewardTable.Reinforcement.Experience, ServerRewardTable.Reinforcement.NameId, ServerRewardTable.Reinforcement.Frame));
        Assert.Equal((35, 121347, "player_track_deathfromabove"), (ServerRewardTable.DeathFromAbove.Experience, ServerRewardTable.DeathFromAbove.NameId, ServerRewardTable.DeathFromAbove.Frame));
        Assert.Equal((25, 121086, "mp_bonus_longshot"), (ServerRewardTable.LongShot.Experience, ServerRewardTable.LongShot.NameId, ServerRewardTable.LongShot.Frame));
        for (var k = RewardKind.Capture; k <= ServerRewards.MaxKind; k++) Assert.NotNull(ServerRewardTable.For(k));
        Assert.Null(ServerRewardTable.For((RewardKind)0));
        Assert.Null(ServerRewardTable.For((RewardKind)7));
        Assert.Equal(6, ServerRewardTable.All.Count);
    }

    [Fact]
    public void RewardEvents_round_trip_and_refuse_bad_counts_players_and_kinds()
    {
        var m = new RewardEvents([new RewardView(65535, 3, RewardKind.Capture), new RewardView(0, 65535, RewardKind.LongShot)]);
        var bytes = Protocol.Write(m);
        Assert.Equal(27, bytes[0]);
        Assert.Equal(2 + 2 * Protocol.RewardViewBytes, bytes.Length);
        var back = Assert.IsType<RewardEvents>(Protocol.Read(bytes));
        Assert.Equal(m.Rewards, back.Rewards);
        Assert.Equal(70000 & 0xFFFF, Assert.IsType<RewardEvents>(Protocol.Read(Protocol.Write(new RewardEvents([new RewardView(70000, 1, RewardKind.Savior)])))).Rewards[0].Sequence);
        Assert.Throws<ArgumentException>(() => Protocol.Write(new RewardEvents([])));
        Assert.Throws<ArgumentException>(() => Protocol.Write(new RewardEvents([.. Enumerable.Range(0, 9).Select(i => new RewardView(i, 1, RewardKind.Capture))])));
        Assert.Throws<ArgumentException>(() => Protocol.Write(new RewardEvents([new RewardView(1, 0, RewardKind.Capture)])));
        Assert.Throws<ArgumentException>(() => Protocol.Write(new RewardEvents([new RewardView(1, 1, (RewardKind)7)])));
        var kind = (byte[])bytes.Clone(); kind[6] = 0; Assert.Null(Protocol.Read(kind));       // reward 0
        kind[6] = 7; Assert.Null(Protocol.Read(kind));                                         // a reward this protocol does not know
        var player = (byte[])bytes.Clone(); player[4] = 0; player[5] = 0; Assert.Null(Protocol.Read(player));   // player 0
        var count = (byte[])bytes.Clone(); count[1] = 0; Assert.Null(Protocol.Read(count));
        count[1] = 9; Assert.Null(Protocol.Read(count));
        Assert.Null(Protocol.Read(bytes[..^1]));
        Assert.Null(Protocol.Read([.. bytes, 0]));
    }

    [Fact]
    public void The_map_vote_messages_round_trip_and_refuse_bad_layouts()
    {
        var offer = new MapVoteOffer([new("mp_tdm_09", 3), new("mp_dlc2_map4", 0), new("abcdefghijklmnopqrstuvwx", 255)], 1, 9, -1);
        var bytes = Protocol.Write(offer);
        Assert.Equal(28, bytes[0]);
        Assert.Equal(2 + (1 + 9 + 1) + (1 + 12 + 1) + (1 + 24 + 1) + 3, bytes.Length);
        Assert.Equal(83, Protocol.Write(offer with { Choices = [.. Enumerable.Range(0, 3).Select(i => new MapVoteChoice(new string((char)('a' + i), Protocol.MaxMapName), 1))] }).Length);   // the largest offer
        var back = Assert.IsType<MapVoteOffer>(Protocol.Read(bytes));
        Assert.Equal(offer.Choices, back.Choices);
        Assert.Equal((1, 9, -1, true), (back.Own, back.SecondsLeft, back.Result, back.Open));
        var closed = Assert.IsType<MapVoteOffer>(Protocol.Read(Protocol.Write(offer with { Own = -1, Result = 2, SecondsLeft = 400 })));
        Assert.Equal((-1, 255, 2, false), (closed.Own, closed.SecondsLeft, closed.Result, closed.Open));
        Assert.Throws<ArgumentException>(() => Protocol.Write(new MapVoteOffer([new("mp_a", 0)], -1, 0, -1)));            // one map is no vote
        Assert.Throws<ArgumentException>(() => Protocol.Write(new MapVoteOffer([new("mp a", 0), new("mp_b", 0)], -1, 0, -1)));   // not a map name
        Assert.Throws<ArgumentException>(() => Protocol.Write(new MapVoteOffer([new("mp_a", 0), new("mp_b", 256)], -1, 0, -1)));
        Assert.Throws<ArgumentException>(() => Protocol.Write(new MapVoteOffer([new("mp_a", 0), new("mp_b", 0)], 2, 0, -1)));   // own outside the maps
        var two = Protocol.Write(new MapVoteOffer([new("mp_a", 1), new("mp_b", 2)], 0, 5, 1));
        var badOwn = (byte[])two.Clone(); badOwn[^3] = 2; Assert.Null(Protocol.Read(badOwn));
        var badResult = (byte[])two.Clone(); badResult[^1] = 3; Assert.Null(Protocol.Read(badResult));
        var badCount = (byte[])two.Clone(); badCount[1] = 1; Assert.Null(Protocol.Read(badCount));
        var badName = (byte[])two.Clone(); badName[3] = (byte)' '; Assert.Null(Protocol.Read(badName));
        var emptyName = (byte[])two.Clone(); emptyName[2] = 0; Assert.Null(Protocol.Read(emptyName));
        Assert.Null(Protocol.Read(two[..^1]));
        Assert.Null(Protocol.Read([.. two, 0]));

        var vote = Protocol.Write(new MapVote(0x5E55, 2));
        Assert.Equal((29, Protocol.MapVoteBytes), (vote[0], vote.Length));
        Assert.Equal(new MapVote(0x5E55, 2), Protocol.Read(vote));
        Assert.Equal(new MapVote(7, -1), Protocol.Read(Protocol.Write(new MapVote(7, -1))));
        Assert.Throws<ArgumentException>(() => Protocol.Write(new MapVote(7, 3)));
        var bad = (byte[])vote.Clone(); bad[5] = 3; Assert.Null(Protocol.Read(bad));
    }

    [Fact]
    public void Fuzzed_reward_and_vote_packets_never_throw_and_read_as_nothing_or_a_valid_message()
    {
        byte[][] goods =
        [
            Protocol.Write(new RewardEvents([new RewardView(9, 3, RewardKind.Capture), new RewardView(10, 3, RewardKind.Reinforcement)])),
            Protocol.Write(new MapVoteOffer([new("mp_tdm_09", 3), new("mp_dlc2_map4", 1), new("mp_dlc1_map2", 0)], 0, 7, -1)),
            Protocol.Write(new MapVote(0x5E55, 1)),
        ];
        static void Valid(Message? m)
        {
            switch (m)
            {
                case RewardEvents r:
                    Assert.InRange(r.Rewards.Length, 1, Protocol.MaxRewardViews);
                    Assert.All(r.Rewards, v => { Assert.InRange(v.Player, 1, 65535); Assert.True(ServerRewards.IsKnown(v.Kind)); Assert.InRange(v.Sequence, 0, 65535); });
                    break;
                case MapVoteOffer o:
                    Assert.InRange(o.Choices.Length, 2, Protocol.MaxVoteChoices);
                    Assert.All(o.Choices, c => { Assert.True(Protocol.IsMapName(c.Map)); Assert.InRange(c.Votes, 0, 255); });
                    Assert.InRange(o.Own, -1, o.Choices.Length - 1);
                    Assert.InRange(o.Result, -1, o.Choices.Length - 1);
                    break;
                case MapVote v:
                    Assert.InRange(v.Choice, -1, Protocol.MaxVoteChoices - 1);
                    break;
            }
        }
        var rng = new Random(9804);
        foreach (var good in goods)
        {
            for (int n = 0; n <= good.Length; n++) Valid(Protocol.Read(good[..n]));
            for (int i = 0; i < good.Length; i++)
                foreach (byte v in new byte[] { 0, 1, 2, 3, 7, 127, 128, 254, 255 })
                {
                    var b = (byte[])good.Clone(); b[i] = v;
                    Valid(Protocol.Read(b));
                }
            for (int k = 0; k < 5000; k++)
            {
                var b = new byte[rng.Next(1, 120)];
                rng.NextBytes(b);
                b[0] = good[0];
                Valid(Protocol.Read(b));
            }
        }
    }

    [Fact]
    public void A_scoreboard_row_carries_captures_uncaptures_and_defends()
    {
        Assert.Equal((19, 3, 16), (Protocol.ScoreRowBytes, Protocol.ScoreRowCounterBytes, Protocol.RowCountersFlag));
        var board = new Scoreboard(5, true, 1000, 0f, false,
            [new ScoreEntry(1, Team.SpaceMarines, 0, 3, 1, Name: "A", SkillStep: 5, Homer: true, Captures: 2, Uncaptures: 1, Defends: 4), new ScoreEntry(2, Team.Chaos, 1, 0, 3, Captures: 300, Uncaptures: -1),
             new ScoreEntry(3, Team.Chaos, 1, 1, 1)]);
        var bytes = Protocol.Write(board);
        Assert.Equal(13 + 3 * Protocol.ScoreRowBytes + 2 * Protocol.ScoreRowCounterBytes + 1, bytes.Length);   // the third row has none: protocol 64's bytes
        var back = Assert.IsType<Scoreboard>(Protocol.Read(bytes));
        Assert.Equal((2, 1, 4, 5, true), (back.Players[0].Captures, back.Players[0].Uncaptures, back.Players[0].Defends, back.Players[0].SkillStep, back.Players[0].Homer));
        Assert.Equal((255, 0, 0), (back.Players[1].Captures, back.Players[1].Uncaptures, back.Players[1].Defends));   // clamped to a byte
        Assert.Equal((0, 0, 0), (back.Players[2].Captures, back.Players[2].Uncaptures, back.Players[2].Defends));
        Assert.Equal(ScoreRules.Of(3, 0), back.Players[0].Score);   // the counters do not change the score
        // The flag without its three bytes, or an unknown flag bit, is refused.
        var cut = Protocol.Write(board with { Players = [board.Players[0]] });
        Assert.Null(Protocol.Read(cut[..^1]));
        var plain = Protocol.Write(board with { Players = [board.Players[2]] });
        int flagsAt = 13 + 15;
        Assert.Equal(0, plain[flagsAt]);
        var unknownBit = plain.ToArray(); unknownBit[flagsAt] = 32; Assert.Null(Protocol.Read(unknownBit));
        var flagged = plain.ToArray(); flagged[flagsAt] = 16; Assert.Null(Protocol.Read(flagged));   // says the counters follow, but the name's length comes
    }

    // ---------------------------------------------------------------- the server

    [Fact]
    public void Only_the_capturer_receives_its_reward_once_and_every_row_shows_the_capture()
    {
        var floor = new StaticMesh([new(-100, -100, 0), new(100, -100, 0), new(100, 100, 0), new(-100, 100, 0)], [0, 1, 2, 0, 2, 3]);
        var collision = new CollisionWorld(floor, floor);
        var pointA = new ControlPoint("mkr_objective_1", new Vector3(0, 0, 0), 5f, 10f);
        var map = new GameMap("test_seize", collision, [], floor.ContentHash, [pointA],
            [new StartArea(Team.SpaceMarines, pointA.Center, new Vector3(1, 1, 2), 0f), new StartArea(Team.Chaos, new Vector3(-30, 0, 0), new Vector3(1, 1, 2), MathF.PI)]);
        var options = new ClientOptions { LoadMap = _ => new LoadedMap(collision, floor.ContentHash) };
        var link = new LinkConditions(TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(5), 0.05);
        var h = new Harness(link, 7, 0, Config, new ServerOptions { Match = Seize with { CaptureTime = 2f } }, map: map, clientOptions: options);
        var a = h.AddClient(nonce: 100, options: options with { RequestedClass = SmTac });
        var b = h.AddClient(nonce: 101, options: options with { RequestedClass = CsmTac });
        var sent = new List<RewardEvent>();
        h.Server.Stepped += w => sent.AddRange(w.RecentRewards.Where(r => !sent.Contains(r)));
        h.Run(TimeSpan.FromSeconds(4));
        Assert.Equal(Team.SpaceMarines, h.Server.World.Points[0].Owner);
        Assert.Equal([(a.PlayerId, RewardKind.Capture)], sent.Select(r => (r.Player, r.Kind)));
        var got = a.TakeRewards();
        Assert.Equal([(a.PlayerId, RewardKind.Capture)], got.Select(r => (r.Player, r.Kind)));
        Assert.Empty(a.TakeRewards());   // handed out once though sent with several snapshots
        Assert.Empty(b.TakeRewards());   // nobody else's
        Assert.Empty(GameServer.RewardsFor(h.Server.World, b.PlayerId));
        Assert.Empty(GameServer.RewardsFor(h.Server.World, 0));   // a spectator's id
        foreach (var c in new[] { a, b })
        {
            var row = c.Scoreboard!.Players.Single(e => e.PlayerId == a.PlayerId);
            Assert.Equal((1, 0, 0), (row.Captures, row.Uncaptures, row.Defends));
        }
    }

    // ---------------------------------------------------------------- the next-map vote (ours)

    static readonly string[] Choices = ["mp_next", "mp_other", "mp_third"];

    static (Harness H, GameClient A, GameClient B, GameClient Bot) VoteMatch(int seed = 3, string[]? choices = null, bool rotates = true)
    {
        var link = new LinkConditions(TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(5), 0.0);
        var h = new Harness(link, seed, 0, Config, new ServerOptions
        {
            Match = Annihilation with { RotatesAfterMatch = rotates, HonorSideRequests = true }, MapVoteChoices = choices ?? Choices, MapVoteSeed = seed,
        });
        var a = h.AddClient(nonce: 100, options: new ClientOptions { RequestedClass = SmTac });
        var b = h.AddClient(nonce: 101, options: new ClientOptions { RequestedClass = CsmTac });
        var bot = h.AddClient(nonce: 102, options: new ClientOptions { RequestedClass = CsmTac, Bot = true });
        h.Run(TimeSpan.FromSeconds(1));
        Assert.Equal(MatchState.Playing, h.Server.World.State);
        return (h, a, b, bot);
    }

    [Fact]
    public void The_winner_is_the_most_votes_a_tie_is_drawn_and_no_vote_is_the_rotations_next_map()
    {
        var random = new Random(1);
        Assert.Equal(0, GameServer.MapVoteWinner([0, 0, 0], random));
        Assert.Equal(2, GameServer.MapVoteWinner([1, 0, 2], random));
        Assert.Equal(0, GameServer.MapVoteWinner([3, 1], random));
        var drawn = Enumerable.Range(0, 200).Select(_ => GameServer.MapVoteWinner([2, 0, 2], random)).ToHashSet();
        Assert.Equal([0, 2], drawn.Order());   // only the tied, both drawn
    }

    [Fact]
    public void Humans_vote_after_the_match_the_bots_vote_is_ignored_and_the_winner_goes_to_the_supervisor()
    {
        var (h, a, b, bot) = VoteMatch();
        Assert.Null(a.CurrentMapVote);
        Assert.False(a.VoteForMap(0));   // nothing offered while playing
        Assert.True(h.Server.World.DevEndMatch());
        h.Run(TimeSpan.FromSeconds(1.5));
        var offer = Assert.IsType<MapVoteOffer>(a.CurrentMapVote);
        Assert.Equal(Choices, offer.Choices.Select(c => c.Map));
        Assert.True(offer.Open);
        Assert.InRange(offer.SecondsLeft, 10, 13);
        Assert.Null(bot.CurrentMapVote);   // a test bot is offered nothing
        Assert.True(a.VoteForMap(2));
        Assert.True(b.VoteForMap(2));
        Assert.True(bot.CurrentMapVote is null && !bot.VoteForMap(1));
        h.Run(TimeSpan.FromSeconds(0.5));
        Assert.Equal((2, 2), (a.CurrentMapVote!.Own, a.CurrentMapVote.Choices[2].Votes));
        Assert.True(a.VoteForMap(1));   // a change of mind replaces the vote
        h.Run(TimeSpan.FromSeconds(0.5));
        Assert.Equal([0, 1, 1], a.CurrentMapVote!.Choices.Select(c => c.Votes));
        Assert.True(a.VoteForMap(2));
        h.Run(TimeSpan.FromSeconds(11));   // past the close (2 s before the rejoin)
        Assert.False(h.Server.MapVoteOpen);
        Assert.Equal(2, h.Server.MapVoteResult);
        Assert.Equal(2, a.CurrentMapVote!.Result);
        Assert.Equal("mp_third", h.Server.VotedMap);
        Assert.True(a.VoteForMap(0));   // sent, but the closed vote takes no more
        h.Run(TimeSpan.FromSeconds(0.3));
        Assert.Equal(2, h.Server.MapVoteResult);
    }

    [Fact]
    public void Nobody_voting_plays_the_rotations_next_map_and_a_server_without_a_rotation_holds_no_vote()
    {
        var (h, a, _, _) = VoteMatch();
        Assert.True(h.Server.World.DevEndMatch());
        h.Run(TimeSpan.FromSeconds(14));
        Assert.Equal(0, h.Server.MapVoteResult);
        Assert.Equal(0, a.CurrentMapVote!.Result);
        Assert.Null(h.Server.VotedMap);   // the normal rotation: no pick handed over

        var (plain, pa, _, _) = VoteMatch(rotates: false);
        Assert.Null(plain.Server.MapVoteChoices);
        Assert.True(plain.Server.World.DevEndMatch());
        plain.Run(TimeSpan.FromSeconds(2));
        Assert.Null(pa.CurrentMapVote);
        Assert.Null(plain.Server.VotedMap);
    }

    [Fact]
    public void The_supervisor_offers_the_rotations_next_map_first_and_two_others_never_the_current_unless_needed()
    {
        var turns = new RotationSupervisor.RotationTurns(["mp_a", "mp_b", "mp_c", "mp_d"]);
        Assert.Equal(("mp_a", "mp_b"), (turns.Map, turns.Upcoming));
        var random = new Random(5);
        for (int k = 0; k < 50; k++)
        {
            var choices = RotationSupervisor.VoteChoices(turns, turns.Map, random);
            Assert.Equal(3, choices.Count);
            Assert.Equal("mp_b", choices[0]);
            Assert.DoesNotContain("mp_a", choices);
            Assert.Equal(3, choices.Distinct().Count());
        }
        turns.Next(null);
        Assert.Equal(("mp_b", "mp_c"), (turns.Map, turns.Upcoming));
        turns.Next(new MatchPick("mp_d"));   // a pick (the vote's winner) plays, then the rotation goes on where it was
        Assert.Equal(("mp_d", "mp_c"), (turns.Map, turns.Upcoming));
        turns.Next(null);
        Assert.Equal("mp_c", turns.Map);

        var two = new RotationSupervisor.RotationTurns(["mp_a", "mp_b"]);
        Assert.Equal(["mp_b", "mp_a"], RotationSupervisor.VoteChoices(two, two.Map, random));   // too few others: the current map makes the second choice
        Assert.Empty(RotationSupervisor.VoteChoices(new RotationSupervisor.RotationTurns(["mp_a"]), "mp_a", random));   // one map: no vote
        var args = RotationSupervisor.WithVoteMaps(["--map", "mp_a", "--vote-maps", "old_x,old_y"], ["mp_b", "mp_c"]);
        Assert.Equal(["--map", "mp_a", "--vote-maps", "mp_b,mp_c"], args);
        Assert.Equal(["--map", "mp_a"], RotationSupervisor.WithVoteMaps(["--map", "mp_a"], []));
    }

    [Fact]
    public void The_command_line_takes_the_vote_switch_and_the_supervisors_choices()
    {
        Assert.True(ServerCommandLine.TryParse([], out var none, out _));
        Assert.True(none.MapVote);
        Assert.Null(none.VoteMaps);
        Assert.True(ServerCommandLine.TryParse(["--map-vote", "off", "--vote-maps", "mp_a,mp_b,mp_c"], out var a, out string error), error);
        Assert.False(a.MapVote);
        Assert.Equal(["mp_a", "mp_b", "mp_c"], a.VoteMaps);
        Assert.False(ServerCommandLine.TryParse(["--map-vote", "maybe"], out _, out _));
        Assert.False(ServerCommandLine.TryParse(["--vote-maps", "mp_a"], out _, out _));                 // one map
        Assert.False(ServerCommandLine.TryParse(["--vote-maps", "mp_a,mp_b,mp_c,mp_d"], out _, out _));  // four
        Assert.False(ServerCommandLine.TryParse(["--vote-maps", "mp_a,MP_A"], out _, out _));            // the same twice
        Assert.False(ServerCommandLine.TryParse(["--vote-maps", "mp a,mp_b"], out _, out _));            // not a map name
    }
}
