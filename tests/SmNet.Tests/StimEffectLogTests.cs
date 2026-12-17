using System.Numerics;
using SmContent;
using SmSim;

namespace SmNet.Tests;

/// <summary>release-aids-61 (E2 test aid): the stim effect's start and end lines carry the player, the start and end tick and the effect's length, which is the profile's lifetime (synthetic configs).</summary>
public class StimEffectLogTests
{
    static SimConfig Faithful => StimTests.Config;
    static SimConfig Extended => GameplayTuning.ForPerkText(StimTests.Config, ContentExtras.All) with { Extras = ContentExtras.All };

    static List<string> Run(SimConfig c, int ticks, int killAt = -1)
    {
        var w = new World(c, null, [new SpawnPoint(Vector3.Zero, 0f), new SpawnPoint(new Vector3(0f, 50f, 0f), 0f)]);
        w.Spawn(1, 0, equipmentChoice: 0);
        w.Spawn(2, 1, equipmentChoice: 0);
        var log = new StimEffectLog();
        var lines = new List<string>();
        for (int k = 0; k < ticks; k++)
        {
            int tick = k;
            uint view = w.Tick;
            w.Step(id => new PlayerInput(0, 0f, 0f, id == 2 ? MathF.PI : 0f, id == 1 && tick == 0 ? InputButtons.Grenade : InputButtons.None) with { ViewTick = view });
            var players = w.Players.Values.Where(p => killAt < 0 || tick < killAt || p.PlayerId != 1);
            lines.AddRange(log.Observe(c, w.Tick, players));
        }
        return lines;
    }

    [Theory]
    [InlineData(false, "5.00")]
    [InlineData(true, "10.00")]
    public void One_start_and_one_end_line_with_the_profiles_lifetime(bool extended, string seconds)
    {
        var c = extended ? Extended : Faithful;
        var lines = Run(c, (int)(12 * c.TickRate) + 30);
        Assert.Equal(2, lines.Count);
        Assert.Contains("stim effect of player 1 started", lines[0]);
        Assert.Contains("stim effect of player 1 ended (expired;", lines[1]);
        Assert.Contains($"lasted {seconds} s of {seconds} s lifetime", lines[1]);
        uint start = uint.Parse(lines[0].Split(':')[0]["tick ".Length..]);
        Assert.Contains($"started tick {start}, end tick {start + (uint)MathF.Round(float.Parse(seconds, System.Globalization.CultureInfo.InvariantCulture) * c.TickRate)}", lines[1]);
    }

    [Fact]
    public void A_player_who_is_gone_ends_the_effect_and_a_client_view_of_one_player_does_not()
    {
        var lines = Run(Faithful, 60, killAt: 30);
        Assert.Equal(2, lines.Count);
        Assert.Contains("ended (left;", lines[1]);
        var log = new StimEffectLog();
        var me = new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true) { Alive = true, StimLeft = 3f };
        Assert.Single(log.Observe(Faithful, 10, [me], complete: false));
        Assert.Empty(log.Observe(Faithful, 11, [], complete: false));
        Assert.Contains("ended (died;", Assert.Single(log.Observe(Faithful, 12, [me with { Alive = false, StimLeft = 0f }], complete: false)));
    }
}
