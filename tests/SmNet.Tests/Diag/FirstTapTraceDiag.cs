using System.Numerics;
using System.Text;
using SmContent;
using SmSim;
using Xunit.Abstractions;

namespace SmNet.Tests.Diag;

/// <summary>
/// DIAGNOSIS ONLY (diag/first-tap-1129, never merged): per-tick sim traces of a single Fire tap on the install's own tuning (read at run time, nothing
/// stored) for the player-feel item 1. Runs only with SM_DIAG_FIRST_TAP=1; writes its tables under %LOCALAPPDATA%\sm-reimpl\tmp\first-tap\.
/// </summary>
public class FirstTapTraceDiag(ITestOutputHelper output)
{
    public sealed class DiagFactAttribute : FactAttribute
    {
        public DiagFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("SM_DIAG_FIRST_TAP") != "1") Skip = "diagnosis: set SM_DIAG_FIRST_TAP=1";
            else if (GameInstall.TryLocate() is null) Skip = "no install";
        }
    }

    static readonly string OutDir = Environment.GetEnvironmentVariable("SM_DIAG_FIRST_TAP_DIR") is { Length: > 0 } dir ? dir : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "sm-reimpl", "tmp", "first-tap");   // DIAG first-tap-1130: SM_DIAG_FIRST_TAP_DIR

    /// <summary>One tick of input: stick, yaw and buttons.</summary>
    public readonly record struct In(float MX, float MY, float Yaw, InputButtons B);

    public sealed record Scenario(string Name, Func<int, In> Pre, int PreTicks, Func<int, In>? After = null);

    static PlayerState Spawn(SimConfig c, int cls, int pistolChoice, bool raised, int primary = -1)
    {
        var s = Combat.Respawned(new PlayerState(1, Vector3.Zero, Vector3.Zero, 0f, true) { Class = cls }, c);
        s = Loadouts.Choose(c, s, primary, Math.Max(0, pistolChoice), -1);
        s = Combat.Respawned(s, c);
        var want = primary >= 0 ? WeaponSlot.Ranged : WeaponSlot.Pistol;
        if (s.Slot != want && Loadouts.Weapon(c, s, want) is not null) s = s with { Slot = want };
        // clip of the slot now in hand
        if (Loadouts.InHand(c, s) is { } w && s.Clip == 0) s = s with { Clip = w.ClipSize };
        if (raised) s = s with { ReadyTicks = c.ReadyHoldTicks };
        return s;
    }

    static string Row(int k, In i, PlayerState s, SelfEvents e) =>
        $"{k,3} {i.B,-28} mv=({i.MX,4:0.#},{i.MY,4:0.#}) yaw={i.Yaw,5:0.00} | ready={s.ReadyTicks,3} raise={s.RaiseTicks,2} chg={(s.Charging ? 1 : 0)} ct={s.ChargeTime:0.000} pend={s.PendingShot} | " +
        $"FIRED={(e.Fired ? "Y" : ".")} st={e.ShotStage} clip={s.Clip,3} heat={s.Heat,6:0.0} ovh={(s.Overheated ? 1 : 0)} cd={s.Cooldown:0.000} | melee={s.MeleeStep}{(s.MeleeHeavy ? "H" : "")} mt={s.MeleeTime:0.000} lock={s.MeleeLock:0.000} rush={s.Rush} jump={s.Jump} ev={s.EvadeTicks} gnd={(s.Grounded ? 1 : 0)} z={s.Position.Z:0.00} spd={new Vector2(s.Velocity.X, s.Velocity.Y).Length():0.0} sprStop={(s.SprintStop ? 1 : 0)} buf={s.Buffered}";

    /// <summary>Runs the scenario with a Fire tap of <paramref name="tapLen"/> ticks from tick <paramref name="tapAt"/> on top of its buttons.</summary>
    static (int ShotTick, int Shots, List<string> Rows) Run(SimConfig c, PlayerState s, Scenario sc, int tapAt, int tapLen = 1, int total = 100)
    {
        var rows = new List<string>();
        int shotTick = -1, shots = 0;
        for (int k = 0; k < total; k++)
        {
            var i = k < sc.PreTicks ? sc.Pre(k) : sc.After?.Invoke(k) ?? new In(0, 0, 0, InputButtons.None);
            if (tapAt >= 0 && k >= tapAt && k < tapAt + tapLen) i = i with { B = i.B | InputButtons.Fire };
            s = Combat.StepPlayer(s, new PlayerInput((uint)(k + 1), i.MX, i.MY, i.Yaw, i.B), c, out var e);
            if (e.Fired) { shots++; if (shotTick < 0) shotTick = k; }
            rows.Add(Row(k, i, s, e));
        }
        return (shotTick, shots, rows);
    }

    static In Idle(int k) => new(0, 0, 0, InputButtons.None);

    static IEnumerable<Scenario> Scenarios()
    {
        yield return new("idle", Idle, 0);
        yield return new("strafe-right", k => new(1, 0, 0, InputButtons.None), 200);
        yield return new("reverse L->R at 12", k => new(k < 12 ? -1 : 1, 0, 0, InputButtons.None), 200);
        yield return new("stop at 12 (strafe released)", k => new(1, 0, 0, InputButtons.None), 12);
        yield return new("run-forward then stop at 12", k => new(0, 1, 0, InputButtons.None), 12);
        yield return new("back-pedal", k => new(0, -1, 0, InputButtons.None), 200);
        yield return new("turn 4 rad/s while running", k => new(0, 1, k * 4f / 30f, InputButtons.None), 200);
        yield return new("sprint 0..19 then W only", k => new(0, 1, 0, k < 20 ? InputButtons.Sprint : InputButtons.None), 200);
        yield return new("sprint 0..19 then released all", k => new(0, 1, 0, InputButtons.Sprint), 20);
        yield return new("sprint held throughout", k => new(0, 1, 0, InputButtons.Sprint), 200);
        yield return new("sprint, W released at 20 (Shift kept)", k => new(0, k < 20 ? 1 : 0, 0, InputButtons.Sprint), 200);
        yield return new("sprint, strafe D+Shift from 20", k => k < 20 ? new(0, 1, 0, InputButtons.Sprint) : new(1, 0, 0, InputButtons.Sprint), 200);
        yield return new("sprint 0..19, W only 20..21, Shift from 22", k => new(0, 1, 0, k is >= 20 and < 22 ? InputButtons.None : InputButtons.Sprint), 200);
        yield return new("light melee at 0", k => new(0, 0, 0, k == 0 ? InputButtons.Melee : InputButtons.None), 1);
        yield return new("heavy melee at 0", k => new(0, 0, 0, k == 0 ? InputButtons.MeleeHeavy : InputButtons.None), 1);
        yield return new("light melee x2 (0,8)", k => new(0, 0, 0, k is 0 or 8 ? InputButtons.Melee : InputButtons.None), 9);
        yield return new("hop (Jump tap) at 0", k => new(0, 0, 0, k == 0 ? InputButtons.Jump : InputButtons.None), 1);
        yield return new("hop right (Jump tap + D held)", k => new(1, 0, 0, k == 0 ? InputButtons.Jump : InputButtons.None), 30);
        yield return new("jump-pack jump (Jump+W held 0..14)", k => new(0, 1, 0, k < 15 ? InputButtons.Jump : InputButtons.None), 15, k => new(0, 1, 0, InputButtons.None));
        yield return new("jump-pack jump (Jump held 0..14) still", k => new(0, 0, 0, k < 15 ? InputButtons.Jump : InputButtons.None), 15);
        yield return new("charge (Shift+W 0..9, heavy at 10)", k => new(0, 1, 0, InputButtons.Sprint | (k == 10 ? InputButtons.MeleeHeavy : InputButtons.None)), 11);
        yield return new("sprint-melee charge (Shift+W, light at 10)", k => new(0, 1, 0, InputButtons.Sprint | (k == 10 ? InputButtons.Melee : InputButtons.None)), 11);
        yield return new("grenade at 0", k => new(0, 0, 0, k == 0 ? InputButtons.Grenade : InputButtons.None), 1);
        for (int j = 1; j <= 6; j++)
        {
            int jj = j;
            yield return new($"tap at 0 then Jump tap at {jj}", k => new(0, 0, 0, k == jj ? InputButtons.Jump : InputButtons.None), jj + 1);
            yield return new($"tap at 0 then melee at {jj}", k => new(0, 0, 0, k == jj ? InputButtons.Melee : InputButtons.None), jj + 1);
            yield return new($"tap at 0 then Shift+W from {jj}", k => k >= jj ? new(0, 1, 0, InputButtons.Sprint) : new(0, 0, 0, InputButtons.None), 200);
            yield return new($"tap at 0 then grenade at {jj}", k => new(0, 0, 0, k == jj ? InputButtons.Grenade : InputButtons.None), jj + 1);
        }
        yield return new("tap at 0 while running W, then Shift at 3", k => new(0, 1, 0, k >= 3 ? InputButtons.Sprint : InputButtons.None), 200);
        yield return new("evade/roll (Jump tap + A) at 0", k => new(-1, 0, 0, k == 0 ? InputButtons.Jump : InputButtons.None), 1);
        yield return new("tap at 0 then Jump tap at 2 (old)", k => new(0, 0, 0, k == 2 ? InputButtons.Jump : InputButtons.None), 3);
    }

    static void Dump(SimConfig c, string profile, int cls, int pistolChoice, string label, StringBuilder summary, int primary = -1)
    {
        foreach (bool raised in new[] { false, true })
        {
            var s0 = Spawn(c, cls, pistolChoice, raised, primary);
            var w = Loadouts.InHand(c, s0);
            summary.AppendLine($"## {profile} {label} class={c.Classes[cls].Name} weapon={w?.Name} slot={s0.Slot} raiseDelay={w?.RaiseDelay:0.000} raiseTicks={(w is null ? 0 : Combat.RaiseTicksOf(w, c))} waits={w?.WaitsToRaise} start={(raised ? "RAISED" : "LOWERED")} clip={s0.Clip} cooldown={w?.ShotCooldown:0.000} trigger={w?.Trigger} charge={(w?.Charge is { } ch ? $"stages={ch.Stages.Count} press={ch.FiresOnPress} start={ch.AmmoToStart}" : "-")}");
            foreach (var sc in Scenarios())
            {
                bool tapFixed = sc.Name.StartsWith("tap at 0", StringComparison.Ordinal);
                var line = new StringBuilder($"  {sc.Name,-48} tap tick -> delay: ");
                var results = new List<string>();
                for (int tap = 0; tap <= (tapFixed ? 0 : 60); tap++)
                {
                    var (shot, shots, rows) = Run(c, s0, sc, tap, total: 130);
                    results.Add(shot < 0 ? "LOST" : $"{shot - tap}{(shots > 1 ? $"x{shots}" : "")}");
                    if (tapFixed || tap is 0 or 3 or 6 or 10 or 12 or 15 or 20 or 22 or 25 or 30)
                    {
                        string file = Path.Combine(OutDir, $"{profile}-{label}-{(raised ? "raised" : "lowered")}-{Safe(sc.Name)}-tap{tap}.txt");
                        File.WriteAllLines(file, rows);
                    }
                }
                for (int a = 0; a < results.Count;)
                {
                    int b = a;
                    while (b + 1 < results.Count && results[b + 1] == results[a]) b++;
                    line.Append(a == b ? $" [{a}]={results[a]}" : $" [{a}-{b}]={results[a]}");
                    a = b + 1;
                }
                summary.AppendLine(line.ToString());
            }
            // Plasma (or any) hold: Fire held n ticks from a lowered/raised idle start.
            var hold = new StringBuilder("  hold n ticks then release (idle): ");
            foreach (int n in new[] { 1, 2, 3, 4, 5, 6, 8, 10, 15, 19, 20, 21, 25, 30 })
            {
                var (shot, shots, rows) = Run(c, s0, new("idle", Idle, 0), 0, n);
                hold.Append(shot < 0 ? $" {n}:LOST" : $" {n}:shot@{shot}{(shots > 1 ? $"x{shots}" : "")}/stage{StageOf(rows)}");
                File.WriteAllLines(Path.Combine(OutDir, $"{profile}-{label}-{(raised ? "raised" : "lowered")}-hold{n}.txt"), rows);
            }
            summary.AppendLine(hold.ToString());
        }
    }

    static string StageOf(List<string> rows) => rows.FirstOrDefault(r => r.Contains("FIRED=Y")) is { } r ? r[(r.IndexOf(" st=", StringComparison.Ordinal) + 4)..].Split(' ')[0] : "-";

    static string Safe(string n) => new(n.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray());

    [DiagFact]
    public void Trace()
    {
        Directory.CreateDirectory(OutDir);
        string game = GameInstall.TryLocate()!.Dir;
        var summary = new StringBuilder();
        foreach (var (profile, extras) in new[] { ("extended", ContentExtras.All), ("faithful", ContentExtras.None), ("warfront", ContentProfiles.WarfrontProfile) })
        {
            var c = GameplayTuning.LoadForMatch(game, extras).Config;
            summary.AppendLine($"# {profile} tick={c.TickSeconds:0.0000} readyHold={c.ReadyHoldTicks} quickdraw={c.QuickdrawSwitch} buffer={c.InputBufferWindow} lockScale={c.ActionLockScale} hash={c.Hash():x16}");
            for (int i = 0; i < c.Classes.Count; i++)
            {
                var cl = c.Classes[i];
                summary.AppendLine($"class {i} {cl.Name} side={cl.Side} pistols=[{string.Join(",", cl.PistolChoices.Select(p => c.Weapons[p].Name))}] primaries=[{string.Join(",", cl.PrimaryChoices.Select(p => c.Weapons[p].Name))}] jumpPack={cl.JumpPack} evade={cl.Evade}");
            }
            for (int cls = 0; cls < c.Classes.Count; cls++)
            {
                var cl = c.Classes[cls];
                if (cl.Side != Team.SpaceMarines) continue;
                if (cl.Name.Contains("assault", StringComparison.OrdinalIgnoreCase))
                    for (int p = 0; p < 2; p++) Dump(c, profile, cls, p, Safe(c.Weapons[cl.PistolChoices[p]].Name), summary);
                else if (cl.Name.Contains("tactical", StringComparison.OrdinalIgnoreCase)) Dump(c, profile, cls, -1, "tactical_bolter", summary, primary: 0);
                else if (cl.Name.Contains("devastator", StringComparison.OrdinalIgnoreCase)) Dump(c, profile, cls, 0, "devastator_pistol", summary);
            }
        }
        File.WriteAllText(Path.Combine(OutDir, "summary.txt"), summary.ToString());
        output.WriteLine(summary.ToString());
    }
}
