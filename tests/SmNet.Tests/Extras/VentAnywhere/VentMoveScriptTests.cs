using SmClient.Extras.VentAnywhere;
using SmSim;

namespace SmNet.Tests.Extras.VentAnywhere;

/// <summary>plasma-vent-1206 pass 3: the vent-move capture aid's engine-free parser (<see cref="VentMoveScript"/>; the <c>mv*</c> words of <c>--dev-script</c>).</summary>
public class VentMoveScriptTests
{
    [Fact]
    public void The_words_are_known_and_others_are_not()
    {
        foreach (var w in new[] { "mv", "mvvent", "mvheat", "mvjump", "mvroll", "mvcharge", "mvledge", "mvface", "mvstop" }) Assert.True(VentMoveScript.IsWord(w), w);
        foreach (var w in new[] { "jump", "wxmove", "inv", "mvx", "" }) Assert.False(VentMoveScript.IsWord(w), w);
    }

    [Fact]
    public void Vent_taps_rapid_presses_with_gap_and_delay()
    {
        Assert.True(VentMoveScript.TryTrack("mvvent", "", out var one, out _));
        Assert.Equal([new MoveStep(InputButtons.Reload, 0f, 0f, VentMoveScript.Tap), new MoveStep(InputButtons.None, 0f, 0f, 0.2f - VentMoveScript.Tap)], one);
        Assert.True(VentMoveScript.TryTrack("mvvent", "12:0.1:0.5", out var rapid, out _));
        Assert.Equal(1 + 24, rapid.Count);
        Assert.Equal(new MoveStep(InputButtons.None, 0f, 0f, 0.5f), rapid[0]);
        Assert.Equal(12, rapid.Count(s => s.Buttons == InputButtons.Reload));
        Assert.Equal(0.5f + 12 * 0.1f, rapid.Sum(s => s.Seconds), 4);
        Assert.False(VentMoveScript.TryTrack("mvvent", "3:0.05", out _, out string tooFast));   // a gap shorter than a tap and a release
        Assert.Contains("gap", tooFast);
        Assert.False(VentMoveScript.TryTrack("mvvent", "0", out _, out _));
        Assert.False(VentMoveScript.TryTrack("mvvent", "x", out _, out _));
        Assert.True(VentMoveScript.TryTrack("mvheat", "", out var heat, out _));
        Assert.Equal(6, heat.Count(s => s.Buttons == InputButtons.Fire));
    }

    [Fact]
    public void Moves_jump_roll_and_charge()
    {
        Assert.True(VentMoveScript.TryTrack("mvjump", "0.8", out var takeOff, out _));
        Assert.Equal([new MoveStep(InputButtons.Jump, 0f, 0f, 0.8f)], takeOff);
        Assert.True(VentMoveScript.TryTrack("mvjump", ":fwd", out var hop, out _));
        Assert.Equal(new MoveStep(InputButtons.Jump, 0f, 1f, VentMoveScript.Tap), hop[0]);
        Assert.False(VentMoveScript.TryTrack("mvjump", "0.5:up", out _, out _));
        Assert.True(VentMoveScript.TryTrack("mvroll", "left", out var roll, out _));
        Assert.Equal(InputButtons.Jump, roll[0].Buttons);
        Assert.All(roll, s => Assert.Equal((-1f, 0f), (s.MoveX, s.MoveY)));
        Assert.Equal(0.6f, roll.Sum(s => s.Seconds), 4);
        Assert.True(VentMoveScript.TryTrack("mvcharge", "", out var charge, out _));
        Assert.Equal(InputButtons.Sprint | InputButtons.MeleeHeavy, charge[1].Buttons);
    }

    [Fact]
    public void Timeline_keys_repeats_and_errors()
    {
        Assert.True(VentMoveScript.TryTrack("mv", "sprint+fwd@0.5/heavy+fwd@0.07/vent@0.07*3", out var t, out _));
        Assert.Equal(5, t.Count);
        Assert.Equal(new MoveStep(InputButtons.Sprint, 0f, 1f, 0.5f), t[0]);
        Assert.Equal(InputButtons.MeleeHeavy, t[1].Buttons);
        Assert.All(t.Skip(2), s => Assert.Equal(InputButtons.Reload, s.Buttons));
        Assert.True(VentMoveScript.TryKeys("fwd+right+jump", out var b, out float x, out float y, out _));
        Assert.Equal((InputButtons.Jump, 1f, 1f), (b, x, y));
        Assert.False(VentMoveScript.TryTrack("mv", "", out _, out _));
        Assert.False(VentMoveScript.TryTrack("mv", "jump", out _, out string noAt));
        Assert.Contains("keys@seconds", noAt);
        Assert.False(VentMoveScript.TryTrack("mv", "kick@0.1", out _, out string bad));
        Assert.Contains("kick", bad);
        Assert.False(VentMoveScript.TryTrack("mv", "jump@0", out _, out _));
        Assert.False(VentMoveScript.TryTrack("mv", "jump@0.1*0", out _, out _));
        Assert.False(VentMoveScript.TryTrack("mvface", "90", out _, out _));   // the view's words are not tracks
    }

    [Fact]
    public void Tracks_overlap_buttons_or_and_sticks_add()
    {
        VentMoveScript.TryTrack("mvjump", "0.8", out var jump, out _);
        VentMoveScript.TryTrack("mvvent", "3:0.2:0.1", out var vent, out _);
        VentMoveScript.TryTrack("mv", "right@1", out var right, out _);
        var tracks = new List<(List<MoveStep>, double)> { (jump, 10.0), (vent, 10.0), (right, 10.5) };
        Assert.Equal((InputButtons.Jump, 0f, 0f), VentMoveScript.At(tracks, 10.05));
        Assert.Equal((InputButtons.Jump | InputButtons.Reload, 0f, 0f), VentMoveScript.At(tracks, 10.12));
        Assert.Equal((InputButtons.Jump | InputButtons.Reload, 1f, 0f), VentMoveScript.At(tracks, 10.52));
        var done = new List<int>();
        VentMoveScript.At(tracks, 10.9, done);
        Assert.Equal([0, 1], done);   // the jump (0.8 s) and the three taps (0.7 s) are over; the stick runs on
        Assert.Equal(MathF.PI / 2f, VentMoveScript.Face("90")!.Value, 5);
        Assert.Null(VentMoveScript.Face("north"));
    }

    [Fact]
    public void Ledge_tracks_press_the_charge_before_the_edge_and_tap_reload_from_the_press()
    {
        var (run, vent) = VentMoveScript.LedgeTracks(2f, vent: true);
        Assert.Equal((InputButtons.Sprint, 0f, 1f), (run[0].Buttons, run[0].MoveX, run[0].MoveY));
        Assert.Equal(0.8f, run[0].Seconds, 4);   // 0.65 x 2 s - 0.5 s
        Assert.Equal(InputButtons.Sprint | InputButtons.MeleeHeavy, run[1].Buttons);
        Assert.NotNull(vent);
        Assert.Equal(0.8f + VentMoveScript.Tap, vent![0].Seconds, 4);
        Assert.Equal(15, vent.Count(s => s.Buttons == InputButtons.Reload));
        var (shortRun, none) = VentMoveScript.LedgeTracks(0.4f, vent: false);
        Assert.Equal(0.5f, shortRun[0].Seconds);   // never sooner than 0.5 s
        Assert.Null(none);
    }
}
