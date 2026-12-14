using SmServer;
using SmSim;
using Xunit.Abstractions;
using static SmNet.Tests.Extras.FirstShot.FirstShotKit;

namespace SmNet.Tests;

/// <summary>
/// sprint-ramp-1213 (protocol 100): the own client's prediction matches the server through the sprint ramp (long sprints with gentle turns and strafing that climb to the top, sudden flicks,
/// releases, a throw, a swing and a roll that reset it, re-ramps) under 150 ms round trip and 5 % loss, with the counter carried in the own record. The FirstShotPredictionTests pattern.
/// </summary>
public class SprintRampPredictionTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(1001, "faithful")]
    [InlineData(1002, "faithful")]
    [InlineData(1003, "extended")]
    public void Prediction_matches_the_server_through_the_sprint_ramp_under_150ms_rtt_and_5pct_loss(int seed, string profile)
    {
        var config = Faithful with
        {
            Weapons = [.. Faithful.Weapons.Select(w => w with { Damage = 0f })],   // no damage: hits are not predicted
            InputBufferWindow = 0.3f,
            SprintRamp = SprintRampSpec.Owner,
            Extras = profile switch { "extended" => ContentExtras.All, _ => ContentExtras.None },
        };
        Assert.True(SprintRamp.Active(config));
        Run(config, seed, [Tactical, AssaultBolt], profile);
    }

    static PlayerInput Input(int i, uint t)
    {
        uint cycle = (t + (uint)i * 23) / 150, phase = (t + (uint)i * 23) % 150;
        var b = InputButtons.None;
        float mx = 0f, my = 0f, yaw = MathF.PI * i + 0.004f * t;   // the two players run apart, turning gently all the time
        if (phase < 120) { b |= InputButtons.Sprint; my = 1f; }   // 4 s sprints: the top after about 2.2 s
        switch (cycle % 5)
        {
            case 0:   // a 120 degree flick at 3 s, then a re-ramp
                if (phase >= 90) yaw += 2.1f;
                break;
            case 1:   // strafing A and D through the sprint, then a slow 90 degree curve
                if (phase is >= 70 and < 85) mx = 1f;
                if (phase is >= 85 and < 100) mx = -1f;
                if (phase >= 100) yaw += (phase - 100) * 0.08f;
                break;
            case 2:   // a diagonal sprint from rest (W + D: review S2), a grenade at full speed, a swing on the re-ramp
                if (phase < 70) mx = 1f;
                if (phase == 80) b |= InputButtons.Grenade;
                if (phase == 110) b |= InputButtons.Melee;
                break;
            case 3:   // a trigger press (blocked in the faithful sprint, the sprint pull in extended), then a roll
                if (phase is 75 or 76) b |= InputButtons.Fire;
                if (phase == 105) b |= InputButtons.Jump;
                break;
            default:  // Sprint let go briefly at full speed, then a U-turn over 6 ticks
                if (phase is >= 80 and < 84) b &= ~InputButtons.Sprint;
                if (phase >= 100) yaw += Math.Min(phase - 100, 6) * MathF.PI / 6f;
                break;
        }
        return new PlayerInput(t, mx, my, yaw, b, -0.1f);
    }

    void Run(SimConfig config, int seed, int[] classes, string profile)
    {
        var link = new LinkConditions(TimeSpan.FromMilliseconds(75), TimeSpan.FromMilliseconds(10), 0.05);
        var h = new Harness(link, seed, 0, config, new ServerOptions { PeerTimeout = TimeSpan.FromMinutes(5) });
        for (int i = 0; i < classes.Length; i++) h.AddClient(nonce: (uint)(1000 + i), options: new ClientOptions { RequestedClass = (byte)classes[i], SmoothInputLead = false });
        var truth = new SortedDictionary<uint, Dictionary<int, PlayerState>>();
        var predicted = classes.Select(_ => new Dictionary<uint, PlayerState>()).ToArray();
        h.Run(TimeSpan.FromSeconds(40), Input, () =>
        {
            truth[h.Server.World.Tick] = new Dictionary<int, PlayerState>(h.Server.World.Players);
            for (int i = 0; i < classes.Length; i++)
                if (h.Clients[i].Status == ClientStatus.Connected) predicted[i][h.Clients[i].Tick] = h.Clients[i].Predicted;
        });
        for (int i = 0; i < classes.Length; i++)
        {
            int id = h.Clients[i].PlayerId, compared = 0;
            var mismatches = new List<string>();
            uint from = truth.Keys.First() + 90;
            foreach (var (tick, pred) in predicted[i])
            {
                if (tick < from || !truth.TryGetValue(tick, out var world) || !world.TryGetValue(id, out var real)) continue;
                compared++;
                if (pred != real) mismatches.Add($"tick {tick}: predicted ramp {pred.SprintRampTicks} {pred}; server ramp {real.SprintRampTicks} {real}");
            }
            var mine = truth.Values.Where(w => w.ContainsKey(id)).Select(w => w[id]).ToList();
            int tops = mine.Count(p => p.SprintRampTicks == SprintRamp.MaxTicks(config));
            int resets = mine.Zip(mine.Skip(1)).Count(p => p.First.SprintRampTicks > 10 && p.Second.SprintRampTicks == 0);
            float fastest = mine.Max(p => new System.Numerics.Vector2(p.Velocity.X, p.Velocity.Y).Length());
            output.WriteLine($"{profile} class {classes[i]}: compared {compared}, {mismatches.Count} mismatches, {tops} ticks at the top, {resets} resets from above 10, fastest {fastest:F2} m/s");
            foreach (var m in mismatches.Take(3)) output.WriteLine("  " + m);
            Assert.True(compared > 300);
            Assert.Empty(mismatches);
            Assert.True(tops > 100, $"only {tops} ticks at the top");
            Assert.True(resets >= 5, $"only {resets} resets");
            Assert.True(fastest > SprintSpeed * 1.45f, $"fastest {fastest}");
        }
    }
}
