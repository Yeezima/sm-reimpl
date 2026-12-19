using SmClient.Extras.Visuals;

namespace SmNet.Tests.Extras.Visuals;

/// <summary>visuals-overhaul-1213 A1: visual-settings.json (DEFAULT and every part on but film grain and vignette until changed, owner card 2026-12-14; damaged or hostile files read as the default).</summary>
[Collection(VisualSettingsFile.Name)]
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
    public void No_file_reads_as_default_with_grain_and_vignette_off_and_writes_nothing()
    {
        Assert.Equal(VisualStyleOption.Default, VisualSettings.Style);
        Assert.Equal(VisualToggles.Defaults, VisualSettings.Toggles);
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
        Assert.True(VisualSettings.Get(VisualPart.SmogSky));
        Assert.False(VisualSettings.Get(VisualPart.FilmGrain));
    }

    [Theory]
    [InlineData("""{"Style":"enhanced","Off":["grain","vignette"],"On":["grade","atmosphere","contact-shadows","sharp-shadows","eye-adaptation","clarity","smog-sky","haze","rim"]}""")]
    [InlineData("""{"Style":"enhanced","Off":["rim","grain","vignette"],"On":["grade","atmosphere","contact-shadows","sharp-shadows","eye-adaptation","clarity","smog-sky","haze"]}""")]
    public void A_file_saved_with_the_retired_rim_word_still_reads(string text)
    {
        // fog-glow-1218 T2: files written before the rim light was removed list "rim" in On or Off; the word is ignored and the rest reads as saved.
        File.WriteAllText(FilePath, text);
        VisualSettings.Reset();
        Assert.Equal(VisualStyleOption.Enhanced, VisualSettings.Style);
        Assert.Equal(VisualToggles.Defaults, VisualSettings.Toggles);
        VisualSettings.Style = VisualStyleOption.Classic;   // the next save drops the retired word
        VisualSettings.Reset();
        Assert.DoesNotContain("rim", File.ReadAllText(FilePath));
        Assert.Equal(VisualStyleOption.Classic, VisualSettings.Style);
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
        File.WriteAllText(FilePath, """{"Style":"default","Off":[" haze "],"On":["HAZE","grain"]}""");
        Assert.False(VisualSettings.Get(VisualPart.DistanceHaze));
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

    // lowpoly-mode-1213 B1: the LOW POLY choice in the same file (off until changed; a file written before the key reads as off; the other values survive).
    [Fact]
    public void Low_poly_is_off_until_changed_and_a_file_without_the_key_reads_as_off()
    {
        Assert.False(VisualSettings.LowPoly);
        File.WriteAllText(FilePath, """{"Style":"classic","Off":["grain"]}""");
        VisualSettings.Reset();
        Assert.False(VisualSettings.LowPoly);
        Assert.Equal(VisualStyleOption.Classic, VisualSettings.Style);
    }

    [Fact]
    public void Low_poly_is_saved_and_read_back_beside_the_style_and_the_parts()
    {
        VisualSettings.Style = VisualStyleOption.Enhanced;
        VisualSettings.Set(VisualPart.DistanceHaze, false);
        VisualSettings.LowPoly = true;
        VisualSettings.Reset();
        Assert.True(VisualSettings.LowPoly);
        Assert.Equal(VisualStyleOption.Enhanced, VisualSettings.Style);
        Assert.False(VisualSettings.Get(VisualPart.DistanceHaze));
        Assert.Contains("\"LowPoly\":true", File.ReadAllText(FilePath));
        VisualSettings.Style = VisualStyleOption.Classic;   // another change keeps the choice
        VisualSettings.Reset();
        Assert.True(VisualSettings.LowPoly);
        VisualSettings.LowPoly = false;
        VisualSettings.Reset();
        Assert.False(VisualSettings.LowPoly);
    }

    [Fact]
    public void Restoring_a_snapshot_persists_style_parts_and_low_poly_together()
    {
        var opening = VisualSettings.Current;
        VisualSettings.Style = VisualStyleOption.Enhanced;
        VisualSettings.Set(VisualPart.FilmGrain, true);
        VisualSettings.SaveNow();
        var applied = VisualSettings.Current;
        VisualSettings.Style = VisualStyleOption.Classic;
        VisualSettings.Set(VisualPart.FilmGrain, false);
        VisualSettings.LowPoly = true;

        VisualSettings.Restore(applied);
        Assert.Null(VisualSettings.LastSaveError);
        VisualSettings.Reset();
        Assert.Equal(applied, VisualSettings.Current);

        VisualSettings.Restore(opening);
        Assert.Null(VisualSettings.LastSaveError);
        VisualSettings.Reset();
        Assert.Equal(opening, VisualSettings.Current);
    }

    [Fact]
    public void A_failed_restore_keeps_its_choices_pending_and_can_be_retried()
    {
        var opening = VisualSettings.Current;
        VisualSettings.Style = VisualStyleOption.Classic;
        VisualSettings.LowPoly = true;
        string blocked = FilePath + ".tmp";
        Directory.CreateDirectory(blocked);

        VisualSettings.Restore(opening);
        Assert.Equal(opening, VisualSettings.Current);
        var error = Assert.IsType<string>(VisualSettings.LastSaveError);
        Assert.DoesNotContain(_dir, error);
        Assert.Contains("\"LowPoly\":true", File.ReadAllText(FilePath));
        VisualSettings.SaveNow();
        Assert.Equal(error, VisualSettings.LastSaveError);

        Directory.Delete(blocked);
        VisualSettings.SaveNow();
        Assert.Null(VisualSettings.LastSaveError);
        VisualSettings.Reset();
        Assert.Equal(opening, VisualSettings.Current);
    }

    [Fact]
    public void A_hostile_low_poly_value_reads_as_the_default()
    {
        File.WriteAllText(FilePath, """{"Style":"classic","LowPoly":"yes please"}""");
        VisualSettings.Reset();
        Assert.False(VisualSettings.LowPoly);
    }
}

/// <summary>Tests that point <see cref="VisualSettings.PathOverride"/> at a file of their own run one at a time (the settings are static).</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class VisualSettingsFile { public const string Name = "visual settings file"; }
