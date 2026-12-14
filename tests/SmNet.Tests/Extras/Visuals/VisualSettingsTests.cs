using SmClient.Extras.Visuals;

namespace SmNet.Tests.Extras.Visuals;

/// <summary>visuals-overhaul-1213 A1: visual-settings.json (DEFAULT and every part on but film grain and vignette until changed, owner card 2026-12-14; damaged or hostile files read as the default).</summary>
public sealed class VisualSettingsTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "sm-visual-settings-" + Guid.NewGuid().ToString("N"));
    string FilePath => Path.Combine(_dir, VisualSettings.FileName);

    public VisualSettingsTests()
    {
        Directory.CreateDirectory(_dir);
        VisualSettings.PathOverride = FilePath;
        VisualSettings.Reset();
    }

    public void Dispose()
    {
        VisualSettings.PathOverride = null;
        VisualSettings.Reset();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void No_file_reads_as_default_with_rim_on_and_grain_and_vignette_off_and_writes_nothing()
    {
        Assert.Equal(VisualStyleOption.Default, VisualSettings.Style);
        Assert.Equal(VisualToggles.Defaults, VisualSettings.Toggles);
        Assert.True(VisualSettings.Get(VisualPart.RimLight));
        Assert.False(VisualSettings.Get(VisualPart.FilmGrain));
        Assert.False(VisualSettings.Get(VisualPart.Vignette));
        foreach (var part in Enum.GetValues<VisualPart>()) if (part is not (VisualPart.FilmGrain or VisualPart.Vignette)) Assert.True(VisualSettings.Get(part), part.ToString());
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void A_change_is_saved_and_read_back()
    {
        VisualSettings.Style = VisualStyleOption.Classic;
        VisualSettings.Set(VisualPart.Vignette, false);
        VisualSettings.Reset();
        Assert.Equal(VisualStyleOption.Classic, VisualSettings.Style);
        Assert.False(VisualSettings.Get(VisualPart.Vignette));
        Assert.True(VisualSettings.Get(VisualPart.DistanceHaze));
        Assert.Contains("vignette", File.ReadAllText(FilePath));
    }

    [Fact]
    public void A_part_in_neither_list_keeps_its_default()
    {
        File.WriteAllText(FilePath, """{"Style":"enhanced","Off":["haze","a-part-of-a-newer-build"]}""");
        Assert.Equal(VisualStyleOption.Enhanced, VisualSettings.Style);
        Assert.False(VisualSettings.Get(VisualPart.DistanceHaze));
        Assert.True(VisualSettings.Get(VisualPart.RimLight));
        Assert.False(VisualSettings.Get(VisualPart.FilmGrain));
    }

    [Fact]
    public void A_default_off_part_turned_on_is_saved_and_read_back()
    {
        VisualSettings.Set(VisualPart.FilmGrain, true);
        VisualSettings.Reset();
        Assert.True(VisualSettings.Get(VisualPart.FilmGrain));
        Assert.False(VisualSettings.Get(VisualPart.Vignette));
    }

    [Fact]
    public void A_part_in_both_lists_stays_off()
    {
        File.WriteAllText(FilePath, """{"Style":"default","Off":["rim"],"On":["rim","grain"]}""");
        Assert.False(VisualSettings.Get(VisualPart.RimLight));
        Assert.True(VisualSettings.Get(VisualPart.FilmGrain));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"Style":"shiny","Off":null}""")]
    public void A_damaged_file_reads_as_the_default(string text)
    {
        File.WriteAllText(FilePath, text);
        Assert.Equal(VisualStyleOption.Default, VisualSettings.Style);
        Assert.Equal(VisualToggles.Defaults, VisualSettings.Toggles);
    }

    [Fact]
    public void A_huge_file_is_not_read()
    {
        File.WriteAllText(FilePath, """{"Style":"classic","Off":[""" + string.Join(",", Enumerable.Repeat("\"grain\"", 2000)) + "]}");
        Assert.Equal(VisualStyleOption.Default, VisualSettings.Style);
    }
}
