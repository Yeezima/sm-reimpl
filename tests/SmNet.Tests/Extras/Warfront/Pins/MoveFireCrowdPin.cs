using SmSim;
using SmSim.Extras.Musou;
using SmSim.Extras.Musou.Campaign;
using SmNet.Tests.Extras.Musou.Campaign;
using Xunit.Abstractions;

namespace SmNet.Tests.Extras.Warfront.Pins;

/// <summary>
/// Move fire (player feel item 1b, 2026-12-01): the crowd Orks of a scripted war play the same with move fire on and with <c>--old-move-fire</c> while the human walks, sprints, rolls and charges
/// without shooting: move fire changes no rule of the crowd. With the human firing standing and walking the runs are equal too (pinned): the scripts send no camera ray, so the pre-move origin
/// does not apply, and Warfront has no scatter. These pins live under Extras/Warfront and do not run in a -p:SmWarfront=false build, by design.
/// </summary>
public class MoveFireCrowdPin(ITestOutputHelper output)
{
    static PlayerInput Moving(int k) => new(0, (k / 90) % 2 == 0 ? 0.5f : -0.5f, k % 120 < 80 ? 1f : 0f, (k % 360) * 0.0174f,
        (k % 150 == 20 ? InputButtons.Jump : InputButtons.None) | (k % 200 is > 100 and < 140 ? InputButtons.Sprint : InputButtons.None) | (k % 200 == 140 ? InputButtons.MeleeHeavy | InputButtons.Sprint : InputButtons.None));
    static PlayerInput Standing(int k) => new(0, 0f, 0f, (k % 360) * 0.0174f, k % 30 < 12 ? InputButtons.Fire : InputButtons.None);
    static PlayerInput Walking(int k) => new(0, (k / 90) % 2 == 0 ? 0.5f : -0.5f, k % 120 < 80 ? 1f : 0f, (k % 360) * 0.0174f, k % 30 < 12 ? InputButtons.Fire : InputButtons.None);

    static (ulong War, ulong Enemies, int Kills) Run(SimConfig config, Func<int, PlayerInput> script)
    {
        var w = TfwRig.War(config: config);
        TfwRig.Command(w, TfwCommand.Deploy, TfwLane.B);
        TfwRig.Seconds(w, TfwBattleRules.TravelSeconds + 0.2f);
        for (int k = 0; k < 900; k++) w.Step(_ => script(k));
        var all = new MusouEnemy[MusouSim.Capacity];
        int n = w.Musou!.CopyTo(all);
        ulong h = 14695981039346656037UL;
        void Mix(ulong v) { h = (h ^ v) * 1099511628211UL; }
        foreach (var e in all.Take(n).Where(e => e.Alive).OrderBy(e => e.Id))
        {
            Mix((ulong)e.Type);
            Mix((ulong)(long)MathF.Round(e.Position.X * 100f)); Mix((ulong)(long)MathF.Round(e.Position.Y * 100f)); Mix((ulong)(long)MathF.Round(e.Position.Z * 100f));
            Mix((ulong)(long)MathF.Round(e.Health * 10f));
        }
        return (w.Tfw!.War.StateHash(), h, n);
    }

    [Fact]
    public void The_crowd_orks_play_the_same_with_move_fire_on_and_off()
    {
        var on = TfwRig.Config with { Extras = ContentExtras.Musou | ContentExtras.FirstShot };
        var off = on with { OldMoveFire = true };
        Assert.True(on.MoveFire);
        Assert.False(off.MoveFire);
        var a = Run(on, Moving);
        var b = Run(off, Moving);
        output.WriteLine($"moving, no fire: war 0x{a.War:X16} / 0x{b.War:X16}, crowd 0x{a.Enemies:X16} / 0x{b.Enemies:X16}, alive {a.Kills} / {b.Kills}");
        Assert.Equal(b, a);
        // Firing, standing and walking: equal too. The scripts send no camera ray (no origin offset: MoveFire.Converged), so the shot leaves from the eye after the move as before, and Warfront has
        // no scatter (Musou's NoBulletSpread), so the idle band changes nothing.
        var e = Run(on, Standing);
        var f = Run(off, Standing);
        output.WriteLine($"standing with fire: war 0x{e.War:X16} / 0x{f.War:X16}, crowd 0x{e.Enemies:X16} / 0x{f.Enemies:X16}, alive {e.Kills} / {f.Kills}");
        Assert.Equal(f, e);
        var c = Run(on, Walking);
        var d = Run(off, Walking);
        output.WriteLine($"walking with fire: war 0x{c.War:X16} / 0x{d.War:X16}, crowd 0x{c.Enemies:X16} / 0x{d.Enemies:X16}, alive {c.Kills} / {d.Kills}");
        Assert.Equal(d, c);
    }
}
