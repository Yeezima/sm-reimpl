using System.IO;
using SmClient.Customizer.Model;
using Xunit;

namespace SmFormats.Tests;

/// <summary>crosshair-1201: the shared colour picker's colour value (hex text, hue / saturation / value, the LAST 8 list) and its place in <c>frontend.json</c>. Engine-free.</summary>
public sealed class ColourValueTests
{
    [Theory]
    [InlineData("#78FF3CE6", 0x78FF3CE6u)]
    [InlineData("78ff3ce6", 0x78FF3CE6u)]
    [InlineData("  #00FF00  ", 0x00FF00FFu)]
    [InlineData("#0f0", 0x00FF00FFu)]
    [InlineData("ABC", 0xAABBCCFFu)]
    public void Hex_text_reads_as_rrggbbaa_rrggbb_or_rgb(string text, uint expected)
    {
        Assert.True(ColourValue.TryParseHex(text, out var c));
        Assert.Equal(expected, c);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("#")]
    [InlineData("#12345")]
    [InlineData("#1234567")]
    [InlineData("#GG0000FF")]
    [InlineData("#00FF00FF00")]
    [InlineData("red")]
    public void Text_that_is_not_a_hex_colour_is_refused(string? text) => Assert.False(ColourValue.TryParseHex(text, out _));

    [Fact]
    public void Hex_is_written_as_upper_case_rrggbbaa_and_reads_back()
    {
        Assert.Equal("#78FF3CE6", ColourValue.Hex(0x78FF3CE6));
        Assert.True(ColourValue.TryParseHex(ColourValue.Hex(0x0012ABCD), out var back));
        Assert.Equal(0x0012ABCDu, back);
    }

    [Theory]
    [InlineData(0xFF0000FFu)]
    [InlineData(0x00FF00FFu)]
    [InlineData(0x0000FFFFu)]
    [InlineData(0x78FF3CE6u)]
    [InlineData(0xFF8A00FFu)]
    [InlineData(0x808080FFu)]
    [InlineData(0x000000FFu)]
    [InlineData(0xFFFFFF40u)]
    public void Hsv_round_trips_within_one_step(uint colour)
    {
        var (h, s, v) = ColourValue.ToHsv(colour);
        uint back = ColourValue.FromHsv(h, s, v, ColourValue.A(colour) / 255f);
        Assert.InRange(ColourValue.R(back) - ColourValue.R(colour), -1, 1);
        Assert.InRange(ColourValue.G(back) - ColourValue.G(colour), -1, 1);
        Assert.InRange(ColourValue.B(back) - ColourValue.B(colour), -1, 1);
        Assert.Equal(ColourValue.A(colour), ColourValue.A(back));
    }

    [Fact]
    public void Recent_list_puts_the_newest_first_moves_a_repeat_and_keeps_eight()
    {
        System.Collections.Generic.IReadOnlyList<uint> list = [];
        for (uint i = 1; i <= 10; i++) list = ColourValue.PushRecent(list, i << 8 | 0xFF);
        Assert.Equal(8, list.Count);
        Assert.Equal(10u << 8 | 0xFF, list[0]);
        list = ColourValue.PushRecent(list, 5u << 8 | 0xFF);
        Assert.Equal(5u << 8 | 0xFF, list[0]);
        Assert.Equal(8, list.Count);
        Assert.Single(list, c => c == (5u << 8 | 0xFF));
        var text = ColourValue.WriteRecent(list);
        Assert.Equal(list, ColourValue.ReadRecent(text));
        Assert.Equal([0x112233FFu], ColourValue.ReadRecent("112233FF, nonsense,112233FF,#00FF00"));
    }

    [Fact]
    public void Recent_colours_are_saved_in_frontend_json_and_absent_when_empty()
    {
        string dir = Directory.CreateTempSubdirectory("sm-colours").FullName;
        try
        {
            var s = FrontEndSettings.Default;
            Assert.Null(s.Save(dir));
            Assert.DoesNotContain("recentColours", File.ReadAllText(Path.Combine(dir, FrontEndSettings.FileName)));
            s = s with { RecentColours = ColourValue.WriteRecent([0x78FF3CE6, 0x00E5FFFF]) };
            Assert.Null(s.Save(dir));
            var back = FrontEndSettings.Load(dir);
            Assert.Equal([0x78FF3CE6u, 0x00E5FFFFu], back.Recent);
        }
        finally { Directory.Delete(dir, true); }
    }
}
