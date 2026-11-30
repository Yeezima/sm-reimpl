using SmServer;
using SmSim;
using Xunit.Abstractions;
using static SmNet.Tests.Extras.FirstShot.FirstShotKit;

namespace SmNet.Tests.Extras.FirstShot;

/// <summary>
/// First shot: the own client's prediction matches the server through the first-shot rules (swing cancels on the chain ticks, hops with taps, sprint pulls with the latch, Shift onto a held trigger,
/// taps then hops, plasma holds) under 150 ms round trip and 5 % loss. The InputBufferTests pattern.
/// </summary>
public class FirstShotPredictionTests(ITestOutputHelper output)
{
    public static TheoryData<int, string> Cases()
    {
        var d = new TheoryData<int, string>();
        foreach (int seed in new[] { 911, 912 }) foreach (var c in new[] { "flag", "faithful" }) d.Add(seed, c);
        d.Add(913, "extended");
        return d;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Prediction_matches_the_server_with_the_first_shot_rules_under_150ms_rtt_and_5pct_loss(int seed, string profile)
    {
        var baseConfig = (profile == "faithful" ? Faithful : Flag) with
        {
            Weapons = [.. Faithful.Weapons.Select(w => w with { Damage = 0f })],   // no damage: hits are not predicted
            InputBufferWindow = 0.3f,
        };
        if (profile == "extended") baseConfig = baseConfig with { Extras = ContentExtras.All };
        foreach (var classes in new[] { new[] { AssaultBolt, AssaultPlasma }, new[] { Tactical, TacticalBurst } })
            Run(baseConfig, seed, classes, profile);
    }

    void Run(SimConfig config, int seed, int[] classes, string profile)
    {
        var link = new LinkConditions(TimeSpan.FromMilliseconds(75), TimeSpan.FromMilliseconds(10), 0.05);
        var h = new Harness(link, seed, 0, config, new ServerOptions { PeerTimeout = TimeSpan.FromMinutes(5) });
        for (int i = 0; i < classes.Length; i++) h.AddClient(nonce: (uint)(900 + i), options: new ClientOptions { RequestedClass = (byte)classes[i], SmoothInputLead = false });
        var truth = new SortedDictionary<uint, Dictionary<int, PlayerState>>();
        var predicted = classes.Select(_ => new Dictionary<uint, PlayerState>()).ToArray();
        PlayerInput Input(int i, uint t)
        {
            uint cycle = (t + (uint)i * 13) / 90, phase = (t + (uint)i * 13) % 90;
            var b = InputButtons.None;
            float my = 0f;
            switch (cycle % 6)
            {
                case 0:   // a swing, then a tap at a varying tick (chain ticks included: a second melee press queues the next strike)
                    if (phase is 0 or 6) b |= InputButtons.Melee;
                    if (phase == 2 + cycle % 17) b |= InputButtons.Fire;
                    break;
                case 1:   // a hop, then a tap near its end
                    my = 1f;
                    if (phase == 0) b |= InputButtons.Jump;
                    if (phase == 20 + cycle % 12) b |= InputButtons.Fire;
                    break;
                case 2:   // a sprint with a tap, a hold and a release, then Shift onto a held trigger
                    my = 1f;
                    if (phase < 80) b |= InputButtons.Sprint;
                    if (phase == 20 || (phase >= 35 && phase < 50)) b |= InputButtons.Fire;
                    if (phase >= 58 && phase < 75) b |= InputButtons.Fire;
                    if (phase is >= 58 and < 62) b &= ~InputButtons.Sprint;
                    break;
                case 3:   // a tap, then a hop one to three ticks later
                    if (phase == 5) b |= InputButtons.Fire;
                    if (phase == 6 + cycle % 3) b |= InputButtons.Jump;
                    my = 0.6f;
                    break;
                case 4:   // a jump with a tap in flight
                    if (phase < 13) b |= InputButtons.Jump;
                    if (phase == 15 + cycle % 10) b |= InputButtons.Fire;
                    break;
                default:  // a plasma (or trigger) hold of 25 ticks, and a tap; then the held-trigger cut (Q1 ruling, R2): Fire held from 55 to 62 and a swing pressed at 58 while it is down
                    if (phase is >= 5 and < 30) b |= InputButtons.Fire;
                    if (phase == 50) b |= InputButtons.Fire;
                    if (phase is >= 55 and < 62) b |= InputButtons.Fire;
                    if (phase == 58) b |= InputButtons.Melee;
                    break;
            }
            if (phase is 70 or 76 or 82) b |= InputButtons.Fire;   // plain taps after each scenario, so the run cannot pass by firing little
            return new PlayerInput(t, 0f, my, 0.3f * i + 0.01f * cycle, b, -0.2f);
        }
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
                if (pred != real) mismatches.Add($"tick {tick}: predicted {pred}; server {real}");
            }
            var mine = truth.Values.Where(w => w.ContainsKey(id)).Select(w => w[id]).ToList();
            int spent = mine.Zip(mine.Skip(1)).Sum(p => p.First.Slot == p.Second.Slot ? Math.Max(0, p.First.Clip - p.Second.Clip) : 0);
            var predList = predicted[i].Where(p => p.Key >= from).OrderBy(p => p.Key).Select(p => p.Value).ToList();
            int predictedSpent = predList.Zip(predList.Skip(1)).Sum(p => p.First.Slot == p.Second.Slot ? Math.Max(0, p.First.Clip - p.Second.Clip) : 0);
            output.WriteLine($"{profile} class {classes[i]}: compared {compared}, {mismatches.Count} mismatches, rounds spent {spent} (server), {predictedSpent} (predicted from tick {from})");
            foreach (var m in mismatches.Take(3)) output.WriteLine("  " + m);
            Assert.True(compared > 300);
            Assert.Empty(mismatches);
            Assert.True(spent >= 20, $"{profile} class {classes[i]}: only {spent} rounds spent");
        }
    }
}
