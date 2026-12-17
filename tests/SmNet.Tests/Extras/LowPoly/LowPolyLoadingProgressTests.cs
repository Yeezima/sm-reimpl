using SmClient.Extras.LowPoly;

namespace SmNet.Tests.Extras.LowPoly;

public sealed class LowPolyLoadingProgressTests
{
    [Fact]
    public void First_miss_on_the_completion_frame_requests_a_caption_without_holding_the_join()
    {
        var load = new LowPolyLoadingProgress();

        Assert.True(load.FinishFrame(builtUncached: true, mapDone: true));
        Assert.True(load.MapDone);
        Assert.False(load.ShowCaption);
        Assert.False(load.FinishFrame(builtUncached: true, mapDone: true));
    }

    [Fact]
    public void Cold_caption_remains_through_longer_conversion_and_clears_at_completion()
    {
        var load = new LowPolyLoadingProgress();

        Assert.False(load.FinishFrame(builtUncached: false, mapDone: false));
        Assert.False(load.ShowCaption);
        Assert.True(load.FinishFrame(builtUncached: true, mapDone: false));
        Assert.True(load.ShowCaption);
        Assert.False(load.FinishFrame(builtUncached: true, mapDone: false));
        Assert.True(load.ShowCaption);
        Assert.False(load.MapDone);

        Assert.False(load.FinishFrame(builtUncached: true, mapDone: true));
        Assert.False(load.ShowCaption);
        Assert.True(load.MapDone);
    }

    [Fact]
    public void Warm_map_stays_clear_even_if_later_character_meshes_miss_the_cache()
    {
        var load = new LowPolyLoadingProgress();

        Assert.False(load.FinishFrame(builtUncached: false, mapDone: false));
        Assert.False(load.ShowCaption);
        Assert.False(load.FinishFrame(builtUncached: false, mapDone: true));
        Assert.True(load.MapDone);
        Assert.False(load.ShowCaption);
        Assert.False(load.FinishFrame(builtUncached: true, mapDone: true));
        Assert.False(load.ShowCaption);
    }
}
