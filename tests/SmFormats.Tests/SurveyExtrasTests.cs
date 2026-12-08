using SmContent;
using SmFormats.Audio;
using SmFormats.Baf;
using SmSim;

namespace SmFormats.Tests;

/// <summary>
/// survey-extras (2026-12-08): the loading tips (<see cref="LoadTips"/>, <see cref="LoadTipCycle"/>), the music cue names (<see cref="MusicCues"/>) and the capture stingers
/// (<see cref="PointCaptureStingers"/>), on synthetic data only (no original bytes or text).
/// </summary>
public class SurveyExtrasTests
{
    static (string, object)[] Tip(string type, int id, string unlock = "none", int chapter = 0, string? entity = null) =>
    [
        ("game_type", type), ("tip", id), ("campaign_unlock", unlock),
        ("entities", entity is null ? Array.Empty<(string, object)>() : new (string, object)[] { ("entity", entity) }),
        ("wargear", Array.Empty<(string, object)>()), ("chapter_number", chapter),
    ];

    static BafDocument Global(float? cycle, params (string, object)[][] tips)
    {
        var settings = new List<(string, object)> { ("load_tips", tips.Select((t, i) => ($"tip {i}", (object)t)).ToArray()) };
        if (cycle is { } c) settings.Add(("cycle_time", c));
        return BafDocument.Read(SyntheticBafWriter.Build(("extensions", new (string, object)[] { ("load_tip_settings", settings.ToArray()) })));
    }

    [Fact]
    public void Load_tips_are_read_with_their_filters_and_each_mode_shows_its_own_the_generic_and_the_global_ones()
    {
        var tips = LoadTips.Read(Global(6f,
            Tip("multiplayer_pvp", 10), Tip("multiplayer", 11), Tip("invalid", 12), Tip("coop", 13), Tip("campaign", 14),
            Tip("invalid", 15, unlock: "fury_melee"), Tip("invalid", 16, chapter: 7), Tip("multiplayer_pvp", 17, entity: "ebps\\x"), Tip("multiplayer_pvp", 0)));
        Assert.Equal(8, tips.Records.Count);   // the record without a text id is left out
        Assert.Equal(6f, tips.CycleSeconds);
        Assert.Equal(new[] { 10, 11, 12 }, tips.TextIds(LoadTipMode.Versus));
        Assert.Equal(new[] { 11, 12, 13 }, tips.TextIds(LoadTipMode.Coop));
        Assert.Equal(new[] { 11, 12 }, tips.TextIds(LoadTipMode.Other));
        Assert.False(tips.Records.Single(r => r.TextId == 17).Unconditional);   // an entity list makes it a campaign tip
    }

    [Fact]
    public void Load_tips_without_settings_or_cycle_fall_back_to_none_and_six_seconds()
    {
        Assert.Equal(LoadTips.DefaultCycleSeconds, LoadTips.Read(Global(null, Tip("invalid", 5))).CycleSeconds);
        var empty = LoadTips.Read(BafDocument.Read(SyntheticBafWriter.Build(("extensions", Array.Empty<(string, object)>()))));
        Assert.Empty(empty.Records);
        Assert.Equal(6f, empty.CycleSeconds);
        Assert.Equal(6f, new LoadTips([], -1f).CycleSeconds);
        Assert.Null(LoadTips.Load(Path.Combine(Path.GetTempPath(), "no-such-install-" + Guid.NewGuid().ToString("N"))));
    }

    [Theory]
    [InlineData("Sprint with %SPRINT%.", "Sprint with Shift.")]
    [InlineData("Hold %AIM_MODE% to aim.", "Hold Right mouse to aim.")]
    [InlineData("HEADER:\\nLine two.", "HEADER:\nLine two.")]
    [InlineData("Unknown %NOT_BOUND% stays.", "Unknown %NOT_BOUND% stays.")]
    [InlineData("100% sure, 50% less.", "100% sure, 50% less.")]
    [InlineData("A lone % at the end %", "A lone % at the end %")]
    public void A_tips_tokens_become_the_players_keys_and_its_line_breaks_breaks(string text, string expected)
    {
        string? Key(string token) => token switch { "SPRINT" => "Shift", "AIM_MODE" => "Right mouse", _ => null };
        Assert.Equal(expected, LoadTips.Expand(text, Key));
    }

    [Fact]
    public void The_tip_cycle_holds_a_tip_for_the_cycle_time_and_never_shows_one_twice_in_a_row()
    {
        var cycle = new LoadTipCycle(5, new Random(3));
        int first = cycle.At(0, 6);
        Assert.InRange(first, 0, 4);
        Assert.Equal(first, cycle.At(5.9, 6));
        int last = first;
        for (int i = 1; i < 60; i++)
        {
            int next = cycle.At(6.0 * i, 6);
            Assert.InRange(next, 0, 4);
            Assert.NotEqual(last, next);
            last = next;
        }
        Assert.Equal(-1, new LoadTipCycle(0, new Random(1)).At(0, 6));
        var one = new LoadTipCycle(1, new Random(1));
        Assert.Equal(0, one.At(0, 6));
        Assert.Equal(0, one.At(12, 6));
    }

    [Fact]
    public void The_music_cue_names_hash_to_the_event_ids_found_in_the_install()
    {
        // The IDs are the banks' (docs/discovery.md "Menu music and stingers"); a name is right when its FNV-1 hash is the ID.
        Assert.Equal(0x5959cb81u, Fnv.Hash32(MusicCues.MenuMusicStart));
        Assert.Equal(0x84ceee2bu, Fnv.Hash32(MusicCues.MenuMusicLoop));
        Assert.Equal(0x11f1c0efu, Fnv.Hash32(MusicCues.MenuMusicStop));
        Assert.Equal(0x3f7600efu, Fnv.Hash32(MusicCues.PointCapturedFriendly));
        Assert.Equal(0x2a746caau, Fnv.Hash32(MusicCues.PointCapturedEnemy));
        Assert.Equal(0xe2be972cu, Fnv.Hash32(MusicCues.LevelUp));
        Assert.Equal(0xffcef6feu, Fnv.Hash32(MusicCues.HudLevelUpName));
    }

    [Fact]
    public void A_point_changing_hands_plays_the_friendly_or_the_enemy_stinger_for_the_local_side()
    {
        var s = new PointCaptureStingers();
        Assert.Empty(s.Step([Team.None, Team.Chaos, Team.SpaceMarines], Team.SpaceMarines));   // the first step only notes the owners
        Assert.Equal(new[] { MusicCues.PointCapturedFriendly }, s.Step([Team.SpaceMarines, Team.Chaos, Team.SpaceMarines], Team.SpaceMarines));
        Assert.Empty(s.Step([Team.SpaceMarines, Team.Chaos, Team.SpaceMarines], Team.SpaceMarines));   // no change, no stinger
        Assert.Equal(new[] { MusicCues.PointCapturedEnemy }, s.Step([Team.SpaceMarines, Team.Chaos, Team.Chaos], Team.SpaceMarines));
        Assert.Empty(s.Step([Team.SpaceMarines, Team.None, Team.Chaos], Team.SpaceMarines));   // a point gone neutral has no stinger
        Assert.Equal(new[] { MusicCues.PointCapturedFriendly, MusicCues.PointCapturedEnemy }, s.Step([Team.Chaos, Team.SpaceMarines, Team.Chaos], Team.Chaos));
        Assert.Empty(s.Step([Team.Chaos, Team.Chaos], Team.Chaos));   // another point count only notes again
        s.Reset();
        Assert.Empty(s.Step([Team.SpaceMarines, Team.SpaceMarines], Team.Chaos));
        Assert.Null(MusicCues.PointCaptured(Team.None, Team.Chaos));   // a spectator hears none
    }
}
