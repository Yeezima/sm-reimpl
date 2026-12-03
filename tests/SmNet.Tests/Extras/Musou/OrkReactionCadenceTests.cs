using System.Numerics;
using SmSim;
using SmSim.Extras.Musou;
using Xunit.Abstractions;

namespace SmNet.Tests.Extras.Musou;

/// <summary>
/// Item 7 (lead 43, owner 2026-12-01; brought in from the diagnosis branch after review m4): the simulation side of an Ork's hit reaction. Hits taken during an Ork's attack must not change the tick
/// its attack lands on (the brief: "the attack lands on the same tick"; damage, hitstun, movement and attack cadence preserved). Each case runs the same scripted Ork twice on synthetic ground
/// (no install bytes): a control with no hits, and a run with hits on the chosen ticks (light shots as <see cref="MusouSim.Damage"/>, two attackers alternating, automatic fire, a heavy blow as
/// <see cref="MusouSim.StaggerMelee"/>, whose hitstun is the one case that may move the attack), and compares their attack, strike and telegraph ticks. The client's reaction never reaches the
/// simulation, so this guards that it stays so.
/// </summary>
public class OrkReactionCadenceTests(ITestOutputHelper output)
{
    sealed record Run(List<(uint Tick, MusouEnemyState State)> States, List<uint> Strikes, List<uint> Attacks, List<uint> Telegraphs);

    /// <summary>One Ork of <paramref name="type"/> <paramref name="distance"/> m from a still target; <paramref name="hit"/> acts on each tick from the first telegraph or attack (its offset in ticks).</summary>
    static Run Record(MusouEnemyType type, float distance, int ticks, Action<MusouSim, ushort, int>? hit)
    {
        var sim = new MusouSim(null);
        ushort id = sim.Spawn(type, new Vector3(0f, distance, 0f), MathF.PI, 1e6f);
        MusouTarget[] targets = [new(1, Vector3.Zero, true)];
        var attacks = new List<MusouAttack>();
        var run = new Run(new(), new(), new(), new());
        uint? first = null;
        for (uint tick = 1; tick <= ticks; tick++)
        {
            sim.BeginTick(tick);
            if (first is { } f && hit is not null) hit(sim, id, (int)(tick - f));
            int before = attacks.Count;
            sim.Step(targets, null, true, attacks);
            for (int k = before; k < attacks.Count; k++) { run.Attacks.Add(tick); first ??= tick; }
            foreach (var e in sim.Events)
            {
                if (e.Tick != tick || e.Enemy != id) continue;
                if (e.Kind == MusouEventKind.Telegraph) { run.Telegraphs.Add(tick); first ??= tick; }
                if (e.Kind == MusouEventKind.Strike) run.Strikes.Add(tick);
            }
            if (sim.TryGet(id, out var en)) run.States.Add((tick, en.State));
        }
        return run;
    }

    string Trace(Run r, uint from, uint to) =>
        string.Join(" ", r.States.Where(s => s.Tick >= from && s.Tick <= to).Select(s => $"{s.Tick}:{Short(s.State)}"));

    static string Short(MusouEnemyState s) => s switch
    {
        MusouEnemyState.Seek => "Sk", MusouEnemyState.WindUp => "WU", MusouEnemyState.Strike => "St", MusouEnemyState.Recover => "Rc", MusouEnemyState.Stagger => "SG", _ => s.ToString(),
    };

    void Compare(string name, MusouEnemyType type, float distance, int ticks, Action<MusouSim, ushort, int> hit, bool expectSame)
    {
        var control = Record(type, distance, ticks, null);
        var hitRun = Record(type, distance, ticks, hit);
        Assert.NotEmpty(control.Attacks);   // the control attacks at all: a run that never attacks would compare equal for nothing (review 2 nit)
        uint t0 = control.Telegraphs.Count > 0 ? control.Telegraphs[0] : 1;
        output.WriteLine($"ORKCADENCE {type} {name}");
        output.WriteLine($"  control telegraphs [{string.Join(",", control.Telegraphs)}] strikes [{string.Join(",", control.Strikes)}] attacks [{string.Join(",", control.Attacks)}]");
        output.WriteLine($"  hit     telegraphs [{string.Join(",", hitRun.Telegraphs)}] strikes [{string.Join(",", hitRun.Strikes)}] attacks [{string.Join(",", hitRun.Attacks)}]");
        output.WriteLine($"  control trace {Trace(control, t0, t0 + 40)}");
        output.WriteLine($"  hit     trace {Trace(hitRun, t0, t0 + 40)}");
        bool same = control.Attacks.SequenceEqual(hitRun.Attacks) && control.Strikes.SequenceEqual(hitRun.Strikes) && control.Telegraphs.SequenceEqual(hitRun.Telegraphs);
        output.WriteLine($"  same attack ticks: {same}");
        Assert.Equal(expectSame, same);
    }

    public static IEnumerable<object[]> Melee => [[MusouEnemyType.Boy], [MusouEnemyType.Nob]];

    [Theory, MemberData(nameof(Melee))]
    public void Light_hit_in_the_wind_up(MusouEnemyType type) =>
        Compare("light shot at wind-up tick 5", type, 1.3f, 150, (sim, id, dt) => { if (dt == 5) sim.Damage(id, 1, 10f, new Vector3(0f, 1f, 0f), out _); }, expectSame: true);

    [Theory, MemberData(nameof(Melee))]
    public void Automatic_fire_through_the_attack(MusouEnemyType type) =>
        Compare("a shot every 3 ticks (10 a second) from the telegraph for 3 s", type, 1.3f, 200, (sim, id, dt) => { if (dt >= 0 && dt < 90 && dt % 3 == 0) sim.Damage(id, 1, 5f, new Vector3(0f, 1f, 0f), out _); }, expectSame: true);

    [Theory, MemberData(nameof(Melee))]
    public void Two_attackers_during_the_wind_up(MusouEnemyType type) =>
        Compare("players 1 and 2 alternating every tick of the wind-up (a melee marker for 2)", type, 1.3f, 150, (sim, id, dt) =>
        {
            if (dt < 0 || dt >= 15) return;
            if (dt % 2 == 0) sim.Damage(id, 1, 5f, new Vector3(0f, 1f, 0f), out _);
            else sim.Damage(id, 2, 8f, new Vector3(1f, 0f, 0f), out _, marker: 3, cause: MusouDeathKind.Melee);
        }, expectSame: true);

    [Theory, MemberData(nameof(Melee))]
    public void Heavy_blow_in_the_wind_up_staggers(MusouEnemyType type) =>
        Compare("heavy melee (StaggerMelee) at wind-up tick 5: the sim's hitstun", type, 1.3f, 150, (sim, id, dt) =>
        {
            if (dt == 5) { sim.Damage(id, 1, 30f, new Vector3(0f, 1f, 0f), out _, marker: 3, cause: MusouDeathKind.Melee); sim.StaggerMelee(id, new Vector2(0f, 1f), 2f, 1); }
        }, expectSame: false);

    [Fact]
    public void Shoota_bursts_under_automatic_fire() =>
        Compare("a shot every 3 ticks from its first burst for 4 s", MusouEnemyType.ShootaBoy, 14f, 300, (sim, id, dt) => { if (dt >= 0 && dt < 120 && dt % 3 == 0) sim.Damage(id, 1, 5f, new Vector3(0f, 1f, 0f), out _); }, expectSame: true);
}
