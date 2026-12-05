using System.Numerics;
using SmBots;
using SmBots.Extras.Warfront;
using SmSim;
using Iso = SmNet.Tests.BotFireteamIsolationTests;

namespace SmNet.Tests.Extras.Warfront.Retainers;

/// <summary>
/// Bot tactics M1 isolation (test aid, ours): the Warfront retainers never reach the Classic fireteam layer; a retainer brain gives the same inputs with and without
/// <c>--bot-no-fireteams</c> on the scene where a Classic bot's layer runs (<see cref="BotFireteamIsolationTests"/>).
/// </summary>
public class RetainerFireteamIsolationTests
{
    [Fact]
    public void A_warfront_retainer_brain_is_the_same_with_and_without_the_switch()
    {
        var work = new BotWork();
        var a = new Iso.YardWorld(work); var b = new Iso.YardWorld(work);
        var sa = new WarfrontRetainerStrategy(); var sb = new WarfrontRetainerStrategy();
        sa.Situation.Owner = sb.Situation.Owner = new Vector3(18, 58, 0);
        var with = Iso.Brain(a, ["--bot-no-fireteams"], sa);
        var without = Iso.Brain(b, [], sb);
        PlayerInput? last = null;
        for (uint tick = 1; tick <= 600; tick++)
        {
            Iso.Scene(a, tick, last); Iso.Scene(b, tick, last);
            b.Me = a.Me;
            b.Yaw = a.Yaw; b.Pitch = a.Pitch;
            work.Poll();
            var ia = with.Hold(with.Step(tick));
            var ib = without.Hold(without.Step(tick));
            Assert.Equal(ia, ib);
            Assert.DoesNotContain("fireteam", without.Note);
            last = ia;
        }
    }
}
