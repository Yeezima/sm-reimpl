using SmClient.Looks;
using Xunit;

namespace SmNet.Tests;

/// <summary>ui-polish-1212 (plan item 6): the drawn-text check's span arithmetic (client/Looks/TextFit.cs).</summary>
public class TextFitTests
{
    [Theory]
    [InlineData(100f, 200f, 80f, TextFit.Align.Start, 100f, 180f)]
    [InlineData(100f, 200f, 80f, TextFit.Align.Center, 160f, 240f)]
    [InlineData(100f, 200f, 80f, TextFit.Align.End, 220f, 300f)]
    [InlineData(100f, 200f, 260f, TextFit.Align.Center, 70f, 330f)]    // too long, centred: past both ends
    [InlineData(100f, 200f, 260f, TextFit.Align.Start, 100f, 360f)]    // too long, at the start: past the far end
    [InlineData(100f, 200f, 260f, TextFit.Align.End, 40f, 300f)]       // too long, at the end: past the near end
    [InlineData(100f, 200f, -5f, TextFit.Align.Center, 200f, 200f)]    // no text: an empty span at the box's centre
    public void InkSpanFollowsTheAlignment(float box, float size, float need, TextFit.Align align, float wantStart, float wantEnd)
    {
        var (start, end) = TextFit.InkSpan(box, size, need, align);
        Assert.Equal(wantStart, start, 3);
        Assert.Equal(wantEnd, end, 3);
    }

    [Theory]
    [InlineData(10f, 90f, 0f, 100f, true)]
    [InlineData(-0.5f, 100.5f, 0f, 100f, true)]   // within the 1 px tolerance
    [InlineData(-2f, 90f, 0f, 100f, false)]
    [InlineData(10f, 102f, 0f, 100f, false)]
    public void InsideAllowsOnePixel(float start, float end, float frameStart, float frameEnd, bool want) =>
        Assert.Equal(want, TextFit.Inside(start, end, frameStart, frameEnd));

    [Fact]
    public void ABoxInsideTheFrameCanStillOverflowWithItsText()
    {
        // The case a box check cannot see (a wrapping control with a word longer than its line): a 200 px box centred in a 240 px frame, its text 300 px long.
        var (start, end) = TextFit.InkSpan(20f, 200f, 300f, TextFit.Align.Center);
        Assert.False(TextFit.Inside(start, end, 0f, 240f));
        Assert.Equal(30f, TextFit.Overflow(start, end, 0f, 240f), 3);
        Assert.Equal(0f, TextFit.Overflow(30f, 200f, 0f, 240f), 3);
    }
}
