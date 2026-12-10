using SmNet;
using static SmNet.InputScriptPlan;

namespace SmNet.Tests;

/// <summary>The QA input script's reader (<c>--input-script</c>, a classified test aid, off by default; owner 2026-12-08 item 8): engine-free, so the client only turns steps into input events.</summary>
public class InputScriptPlanTests
{
    [Fact]
    public void A_script_is_read_in_time_order_and_equal_times_keep_their_written_order()
    {
        var (steps, errors) = Parse("2:+W; 0.5:mark=start ;2:tapLMB;1.25:turn=-40;2:-W");
        Assert.Empty(errors);
        Assert.Equal([0.5, 1.25, 2, 2, 2], steps.Select(s => s.At));
        Assert.Equal(["mark=start", "turn=-40", "+W", "tapLMB", "-W"], steps.Select(s => s.Op));
    }

    [Theory]
    [InlineData("mark=hop", Kind.Mark)]
    [InlineData("QUIT", Kind.Quit)]
    [InlineData("turn=12.5", Kind.Turn)]
    [InlineData("pan=-90", Kind.Pan)]
    [InlineData("tapRMB", Kind.Tap)]
    [InlineData("+Shift", Kind.Press)]
    [InlineData("-space", Kind.Release)]
    [InlineData("+LMB", Kind.Press)]
    [InlineData("turn=abc", Kind.Unknown)]
    [InlineData("pan=NaN", Kind.Unknown)]
    [InlineData("tapMMB", Kind.Unknown)]
    [InlineData("+", Kind.Unknown)]
    [InlineData("+../x", Kind.Unknown)]
    [InlineData("+12", Kind.Unknown)]
    [InlineData("jump", Kind.Unknown)]
    public void Each_op_is_classified(string op, Kind kind) => Assert.Equal(kind, Classify(0, op).Kind);

    [Fact]
    public void Values_buttons_and_key_names_are_carried()
    {
        Assert.Equal(12.5f, Classify(0, "turn=12.5").Value);
        Assert.Equal(-90f, Classify(0, "pan=-90").Value);
        var tap = Classify(0, "tapLMB0");
        Assert.Equal((Mouse.Left, true), (tap.Button, tap.SameFrame));
        var slow = Classify(0, "TAPrmb");
        Assert.Equal((Mouse.Right, false), (slow.Button, slow.SameFrame));
        Assert.Equal(Mouse.Right, Classify(0, "-rmb").Button);
        var key = Classify(0, "+Shift");
        Assert.Equal((Mouse.None, "Shift"), (key.Button, key.KeyName));
        Assert.Equal("Key1", Classify(0, "+1").KeyName);   // a digit is Godot's Key1, never the enum's raw value 1
    }

    [Fact]
    public void Unreadable_parts_are_reported_and_left_out()
    {
        var (steps, errors) = Parse("x:+W;;1:+W;-1:-W;3;  ;2:-W");
        Assert.Equal(["+W", "-W"], steps.Select(s => s.Op));
        Assert.Equal(3, errors.Count);   // "x:+W", "-1:-W" (no negative times), "3" (no op)
        Assert.All(errors, e => Assert.StartsWith("cannot read step", e));
        Assert.Empty(Parse(null).Steps);
        Assert.Empty(Parse("").Errors);
    }

    [Fact]
    public void The_aid_is_off_without_its_switch()
    {
        // The client turns the aid on only for an exact --input-script argument; its option flags do not.
        string[] args = ["--connect", "127.0.0.1:27015", "--input-script-start", "2", "--input-script-fps"];
        Assert.DoesNotContain(Flag, args);
        Assert.Equal("--input-script", Flag);
        Assert.Equal(3.0, DefaultStartSeconds);
        Assert.Contains(Flag[2..], LeanBot.PresentationAids);   // a capture aid: a bot given it loads the presentation
        Assert.Contains("grab-frames", LeanBot.PresentationAids);
    }
}
