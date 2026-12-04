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

    /// <summary>
    /// Move fire (item 1b, 2026-12-01): pistols firing through rolls, hops and dashes, every weapon through the charge and the aerial tackle, Aim ending a charge, Aim's instant cuts of the roll,
    /// the hops and the dash landing (and aim mode in the dash's flight), the roll's shortening (its mark in ReadyTicks across the reconcile), under 150 ms round trip and 5 % loss: 0 mismatches.
    /// </summary>
    [Theory]
    [InlineData(921, "move fire")]
    [InlineData(922, "move fire")]
    [InlineData(921, "old move fire")]
    public void Prediction_matches_the_server_with_move_fire_under_150ms_rtt_and_5pct_loss(int seed, string profile)
    {
        var baseConfig = (profile == "move fire" ? MoveFireKit.On : MoveFireKit.Item1) with
        {
            Weapons = [.. MoveFireKit.On.Weapons.Select(w => w with { Damage = 0f })],
            InputBufferWindow = 0.3f,
        };
        PlayerInput MoveInput(int i, uint t)
        {
            uint cycle = (t + (uint)i * 17) / 75, phase = (t + (uint)i * 17) % 75;
            var b = InputButtons.None;
            float mx = 0f, my = 0f;
            if (phase == 1 && cycle % 2 == 0) b |= InputButtons.SlotPistol;   // pistols in hand every other cycle, the primary in the others
            if (phase == 1 && cycle % 2 == 1) b |= InputButtons.SlotPrimary;
            switch (cycle % 6)
            {
                case 5:   // Aim's instant cuts (lead ruling 2026-12-01): a roll or hop ended by Aim mid-move; the dash aimed in its flight (no cut) and its landing ended by Aim; taps with Aim
                    if (phase == 20) { b |= InputButtons.Jump; my = 1f; }
                    if (phase is >= 26 and < 32 || phase is >= 44 and < 52) b |= InputButtons.Aim;
                    if (phase is 27 or 45 or 50) b |= InputButtons.Fire;
                    break;
                case 0:   // a roll or hop (Space with the stick), fire mashed through it
                    if (phase == 20) { b |= InputButtons.Jump; my = 1f; }
                    if (phase is > 20 and < 55 && phase % 3 == 0) b |= InputButtons.Fire;
                    break;
                case 1:   // a charge from a sprint, fire mashed and held through it
                    if (phase is >= 5 and < 40) { b |= InputButtons.Sprint; my = 1f; }
                    if (phase == 40) { b |= InputButtons.Sprint | InputButtons.MeleeHeavy; my = 1f; }
                    if ((phase is > 41 and < 50 && phase % 2 == 0) || phase is >= 55 and < 62) b |= InputButtons.Fire;
                    break;
                case 2:   // a charge ended by Aim, with a shot
                    if (phase is >= 5 and < 40) { b |= InputButtons.Sprint; my = 1f; }
                    if (phase == 40) { b |= InputButtons.Sprint | InputButtons.MeleeHeavy; my = 1f; }
                    if (phase is >= 48 and < 60) b |= InputButtons.Aim;
                    if (phase == 50) b |= InputButtons.Fire;
                    break;
                case 3:   // the Assault's dash and its tackle (a melee press in its window), fire through both
                    if (phase == 20) { b |= InputButtons.Jump; my = 1f; }
                    if (phase == 32) b |= InputButtons.Melee;
                    if (phase is > 20 and < 60 && phase % 4 == 1) b |= InputButtons.Fire;
                    break;
                default:  // a plasma hold carried into a roll or dash and released in it
                    if (phase is >= 15 and < 40) b |= InputButtons.Fire;
                    if (phase == 20) { b |= InputButtons.Jump; mx = 1f; }
                    break;
            }
            return new PlayerInput(t, mx, my, MathF.PI * i + 0.02f * phase, b, -0.1f);   // the two players run apart (the server keeps bodies apart; the prediction does not model the other body)
        }
        foreach (var classes in new[] { new[] { MoveFireKit.Tactical, MoveFireKit.AssaultBolt }, new[] { MoveFireKit.TacticalPlasma, MoveFireKit.AssaultPlasma }, new[] { MoveFireKit.Devastator, MoveFireKit.Ork } })
            Run(baseConfig, seed, classes, profile, MoveInput, profile == "move fire" ? 20 : 8);   // item 1 fires nothing in the rolls, dashes and charges of this script
    }

    void Run(SimConfig config, int seed, int[] classes, string profile, Func<int, uint, PlayerInput>? custom = null, int minSpent = 20)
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
        h.Run(TimeSpan.FromSeconds(40), custom ?? Input, () =>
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
            Assert.True(spent >= minSpent, $"{profile} class {classes[i]}: only {spent} rounds spent");
        }
    }
}
