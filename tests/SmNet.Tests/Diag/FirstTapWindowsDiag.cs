using System.Numerics;
using System.Text;
using SmContent;
using SmNet;
using SmServer;
using SmSim;
using Xunit.Abstractions;

namespace SmNet.Tests.Diag;

/// <summary>
/// DIAGNOSIS ONLY (diag/first-tap-1129, never merged): the install's commitment-window data for the Assault and the Devastator (melee steps, evades,
/// jump pack, charge), a landing sweep for the jump-pack jump, and a prediction-versus-server check of Fire taps at 150 ms RTT and 5 % loss on the
/// install's own Assault config. Runs only with SM_DIAG_FIRST_TAP=1; writes under %LOCALAPPDATA%\sm-reimpl\tmp\first-tap\.
/// </summary>
public class FirstTapWindowsDiag(ITestOutputHelper output)
{
    static readonly string OutDir = Environment.GetEnvironmentVariable("SM_DIAG_FIRST_TAP_DIR") is { Length: > 0 } dir ? dir : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "sm-reimpl", "tmp", "first-tap");   // DIAG first-tap-1130: SM_DIAG_FIRST_TAP_DIR
    static string T(float s) => float.IsFinite(s) ? $"{s:0.000}s/{s * 30f:0.0}t" : "inf";

    [FirstTapTraceDiag.DiagFact]
    public void Windows()
    {
        Directory.CreateDirectory(OutDir);
        string game = GameInstall.TryLocate()!.Dir;
        var c = GameplayTuning.LoadForMatch(game, ContentExtras.All).Config;
        var sb = new StringBuilder();
        sb.AppendLine($"extended lockScale={c.ActionLockScale} (LockTime scales MoveAt-type gates)");
        foreach (int cls in new[] { 0, 2 })
        {
            var cl = c.Classes[cls];
            var s = Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true) { Class = cls }, c);
            sb.AppendLine($"== class {cls} {cl.Name}");
            void Steps(string label, IReadOnlyList<MeleeStep> list)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    var m = list[i];
                    sb.AppendLine($"  {label}{i + 1}: dur={T(m.Duration)} hit={T(m.HitTime)} combo=[{T(m.ComboOpen)},{T(m.ComboClose)}] RangedAt={T(m.RangedAt)} MoveAt={T(m.MoveAt)} (scaled {T(c.LockTime(m.MoveAt))}) EvadeAt={T(m.EvadeAt)} inPlace={m.InPlace}");
                }
            }
            Steps("light", Loadouts.Melee(c, s));
            Steps("heavy", Loadouts.MeleeHeavy(c, s));
            if (Loadouts.Evade(c, s) is { } ev)
                foreach (var (n, mv) in new[] { ("F", ev.Forward), ("B", ev.Back), ("L", ev.Left), ("R", ev.Right) })
                    sb.AppendLine($"  evade {ev.Name} {n}: {mv.Animation} dur={T(mv.Duration)} MoveAt={T(mv.MoveAt)} RangedAt={T(mv.RangedAt)} SwitchAt={T(mv.SwitchAt)} MeleeAt={T(mv.MeleeAt)} NextAt={T(mv.NextAt)} dash={ev.Dash} toJumpAt={ev.ToJumpAt}");
            if (Loadouts.Rush(c, s) is { } r) sb.AppendLine($"  rush: {r}");
            if (Loadouts.JumpPack(c, s) is { } p) sb.AppendLine($"  jumppack: {p}");
        }
        // Landing sweep: the jump-pack jump (Jump + W held 15 ticks), Fire taps from tick 120 to 230.
        var a = Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true) { Class = 0 }, c);
        foreach (int pistol in new[] { 0, 1 })
        {
            var s0 = Combat.Respawned(Loadouts.Choose(c, a, -1, pistol, -1), c) with { Slot = WeaponSlot.Pistol };
            var line = new StringBuilder($"landing sweep {Loadouts.InHand(c, s0)!.Name}: ");
            int landed = -1;
            var results = new List<(int Tap, string R)>();
            for (int tap = 70; tap <= 140; tap++)
            {
                var s = s0; int shot = -1;
                for (int k = 0; k < 300; k++)
                {
                    var b = k < 15 ? InputButtons.Jump : InputButtons.None;
                    if (k == tap) b |= InputButtons.Fire;
                    bool wasAir = !s.Grounded;
                    s = Combat.StepPlayer(s, new PlayerInput((uint)(k + 1), 0f, k < 60 ? 1f : 0f, 0f, b), c, out var e);
                    if (landed < 0 && wasAir && s.Grounded && k > 5) landed = k;
                    if (e.Fired && shot < 0 && k >= tap) shot = k;
                }
                results.Add((tap, shot < 0 ? "LOST" : (shot - tap).ToString()));
            }
            line.Append($"landed at tick {landed}; ");
            for (int i = 0; i < results.Count;)
            {
                int j = i;
                while (j + 1 < results.Count && results[j + 1].R == results[i].R) j++;
                line.Append($" [{results[i].Tap}-{results[j].Tap}]={results[i].R}");
                i = j + 1;
            }
            sb.AppendLine(line.ToString());
            // the per-tick landing trace for one tap just after landing
            var tr = s0; var rows = new List<string>();
            for (int k = 0; k < 300; k++)
            {
                var b = k < 15 ? InputButtons.Jump : InputButtons.None;
                tr = Combat.StepPlayer(tr, new PlayerInput((uint)(k + 1), 0f, k < 60 ? 1f : 0f, 0f, b), c, out var e);
                rows.Add($"{k} jump={tr.Jump} gnd={(tr.Grounded ? 1 : 0)} z={tr.Position.Z:0.00} ev={tr.EvadeTicks} ready={tr.ReadyTicks} raise={tr.RaiseTicks} fired={(e.Fired ? 1 : 0)}");
            }
            File.WriteAllLines(Path.Combine(OutDir, $"landing-{pistol}.txt"), rows);
        }
        File.WriteAllText(Path.Combine(OutDir, "windows.txt"), sb.ToString());
        output.WriteLine(sb.ToString());
    }

    /// <summary>The latency probe's plasma schedule (a raise press, 12 fire holds of 2 ticks, 12 one-tick taps, 0.5 s apart): heat and overheat at each press.</summary>
    [FirstTapTraceDiag.DiagFact]
    public void Plasma_heat_over_the_probe_schedule()
    {
        string game = GameInstall.TryLocate()!.Dir;
        var c = GameplayTuning.LoadForMatch(game, ContentExtras.All).Config;
        var s = Combat.Respawned(Loadouts.Choose(c, Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true) { Class = 0 }, c), -1, 1, -1), c) with { Slot = WeaponSlot.Pistol };
        var sb = new StringBuilder(); sb.AppendLine($"heat spec {Loadouts.InHand(c, s)!.Heat}");
        int k = 0, shots = 0;
        for (int press = 0; press < 25; press++)
        {
            int hold = press <= 12 ? 2 : 1;
            int at = k; float heatBefore = s.Heat; bool ovBefore = s.Overheated; bool fired = false;
            for (int j = 0; j < 15; j++, k++)
            {
                s = Combat.StepPlayer(s, new PlayerInput((uint)(k + 1), 0f, 0f, 0f, j < hold ? InputButtons.Fire : InputButtons.None), c, out var e);
                fired |= e.Fired;
            }
            if (fired) shots++;
            sb.AppendLine($"press {press} (hold {hold}) at tick {at}: heat before {heatBefore:0.0} overheated {ovBefore} -> fired {fired}, heat after {s.Heat:0.0} overheated {s.Overheated}");
        }
        File.WriteAllText(Path.Combine(OutDir, "plasma-heat.txt"), sb.ToString());
        output.WriteLine(sb.ToString());
    }

    /// <summary>Fire taps through hops, swings, sprints and jumps on the install's Assault (both pistols): the prediction against the server's own ticks at 75 ms each way, 10 ms jitter, 5 % loss.</summary>
    [FirstTapTraceDiag.DiagFact]
    public void Prediction_matches_the_server_for_fire_taps_under_150ms_rtt_and_5pct_loss()
    {
        Directory.CreateDirectory(OutDir);
        string game = GameInstall.TryLocate()!.Dir;
        var report = new StringBuilder();
        foreach (var (profile, extras) in new[] { ("extended", ContentExtras.All), ("faithful", ContentExtras.None) })
        {
            var config = GameplayTuning.LoadForMatch(game, extras).Config;
            foreach (int seed in new[] { 911, 912 })
            {
                var link = new LinkConditions(TimeSpan.FromMilliseconds(75), TimeSpan.FromMilliseconds(10), 0.05);
                var h = new Harness(link, seed, 0, config, new ServerOptions { PeerTimeout = TimeSpan.FromMinutes(5) });
                h.AddClient(nonce: 900, options: new ClientOptions { RequestedClass = 0, RequestedPistol = 0, SmoothInputLead = false });
                h.AddClient(nonce: 901, options: new ClientOptions { RequestedClass = 0, RequestedPistol = 1, SmoothInputLead = false });
                var truth = new SortedDictionary<uint, Dictionary<int, PlayerState>>();
                var predicted = Enumerable.Range(0, 2).Select(_ => new Dictionary<uint, PlayerState>()).ToArray();
                var predictedFired = Enumerable.Range(0, 2).Select(_ => new HashSet<uint>()).ToArray();
                PlayerInput Input(int i, uint t)
                {
                    uint cycle = (t + (uint)i * 7) / 75, phase = (t + (uint)i * 7) % 75;
                    var b = InputButtons.None; float my = 0f, mx = 0f;
                    switch (cycle % 5)
                    {
                        case 0: if (phase == 0) b |= InputButtons.Melee; if (phase == 3 + cycle % 12) b |= InputButtons.Fire; break;                 // swing then a tap
                        case 1: if (phase == 0) b |= InputButtons.Jump; if (phase == 30 + cycle % 9) b |= InputButtons.Fire; break;                // hop then a tap near its end
                        case 2: my = 1f; if (phase < 30) b |= InputButtons.Sprint; if (phase == 28 + cycle % 5) b |= InputButtons.Fire; break;       // sprint, a tap at its end
                        case 3: mx = phase < 30 ? 1f : -1f; if (phase == 30) b |= InputButtons.Fire; if (phase == 32 + cycle % 4) b |= InputButtons.Jump; break;   // reverse, tap, hop in the raise
                        default: if (phase < 15) b |= InputButtons.Jump; my = 1f; if (phase == 20 + cycle % 20) b |= InputButtons.Fire; break;       // jump-pack jump, a tap in flight
                    }
                    return new PlayerInput(t, mx, my, 0.2f * i, b, -0.1f);
                }
                h.Run(TimeSpan.FromSeconds(40), Input, () =>
                {
                    truth[h.Server.World.Tick] = new Dictionary<int, PlayerState>(h.Server.World.Players);
                    for (int i = 0; i < 2; i++)
                        if (h.Clients[i].Status == ClientStatus.Connected) predicted[i][h.Clients[i].Tick] = h.Clients[i].Predicted;
                });
                for (int i = 0; i < 2; i++)
                {
                    int id = h.Clients[i].PlayerId, compared = 0, mismatches = 0, clipDropsServer = 0, clipDropsPredicted = 0, shown = 0;
                    var fields = new List<string>();
                    uint from = truth.Keys.First() + 90;
                    PlayerState? prevReal = null, prevPred = null;
                    foreach (var (tick, pred) in predicted[i].OrderBy(x => x.Key))
                    {
                        if (tick < from || !truth.TryGetValue(tick, out var world) || !world.TryGetValue(id, out var real)) { prevReal = prevPred = null; continue; }
                        compared++;
                        if (pred != real)
                        {
                            mismatches++;
                            var diff = typeof(PlayerState).GetProperties().Where(pi => !Equals(pi.GetValue(pred), pi.GetValue(real))).Select(pi => $"{pi.Name}: {pi.GetValue(pred)} vs {pi.GetValue(real)}");
                            string d = string.Join("; ", diff);
                            fields.Add(string.Join(",", typeof(PlayerState).GetProperties().Where(pi => !Equals(pi.GetValue(pred), pi.GetValue(real))).Select(pi => pi.Name)));
                            if (shown++ < 6) report.AppendLine($"  tick {tick} (server fired {(prevReal is { } q && real.Clip < q.Clip ? 1 : 0)}): {d}");
                        }
                        if (prevReal is { } pr && real.Clip < pr.Clip) clipDropsServer++;
                        if (prevPred is { } pp && pred.Clip < pp.Clip) clipDropsPredicted++;
                        prevReal = real; prevPred = pred;
                    }
                    report.AppendLine($"{profile} seed {seed} client {i} (pistol {i}): compared {compared} ticks, {mismatches} mismatches, rounds spent server {clipDropsServer} / predicted {clipDropsPredicted}");
                    foreach (var g in fields.GroupBy(x => x).OrderByDescending(g => g.Count()).Take(6)) report.AppendLine($"  differing [{g.Key}] x{g.Count()}");
                }
            }
        }
        File.WriteAllText(Path.Combine(OutDir, "prediction.txt"), report.ToString());
        output.WriteLine(report.ToString());
    }
}
