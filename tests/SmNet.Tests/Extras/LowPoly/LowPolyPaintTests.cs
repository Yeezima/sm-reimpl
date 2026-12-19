using SmContent.Extras.LowPoly;

namespace SmNet.Tests.Extras.LowPoly;

/// <summary>
/// lowpoly-shapes-1218 T2: the low-poly look's colour rule for a painted character piece (owner card 2026-12-19, "Primary only, no trim"). Every texel
/// the paint mask paints (primary, secondary or tertiary zone) reads in the scheme's primary; unpainted texels (metal, gold, cloth, skin) read in the
/// mean of the unpainted texels only. Nothing washes into the texture's overall dark mean. Synthetic masks and colours only.
/// </summary>
public sealed class LowPolyPaintTests
{
    static readonly Rgb Red = new(0.8f, 0.05f, 0.05f);
    static readonly Rgb Gold = new(0.7f, 0.55f, 0.1f);
    static readonly Rgb Black = new(0.02f, 0.02f, 0.02f);

    [Theory]
    [InlineData(1f, 0f, 0f)]        // primary zone
    [InlineData(0f, 1f, 0f)]        // secondary trim: primary only (owner card)
    [InlineData(0f, 0f, 1f)]        // tertiary trim: primary only
    [InlineData(0.3f, 0.3f, 0f)]    // a blurred edge between two zones: still painted
    public void A_painted_texel_reads_in_the_primary(float r, float g, float b)
    {
        var c = LowPolyPaint.Resolve(new Rgb(r, g, b), Red, Gold);
        Assert.Equal(LowPolyPaint.PaintColour(Red), c);
        Assert.True(c.R > 0.5f && c.G < 0.2f && c.B < 0.2f, $"not the primary red: {c}");
    }

    [Theory]
    [InlineData(0f, 0f, 0f)]
    [InlineData(0.1f, 0.1f, 0.1f)]
    public void An_unpainted_texel_keeps_its_own_colour(float r, float g, float b) =>
        Assert.Equal(Gold, LowPolyPaint.Resolve(new Rgb(r, g, b), Red, Gold));

    [Fact]
    public void A_dark_primary_stays_dark() =>
        Assert.Equal(LowPolyPaint.PaintColour(Black), LowPolyPaint.Resolve(new Rgb(1, 0, 0), Black, Gold));

    [Fact]
    public void Paint_colour_is_the_primary_times_the_paint_gain_clamped()
    {
        Assert.Equal(new Rgb(0.8f * LowPolyRules.PaintGain, 0.05f * LowPolyRules.PaintGain, 0.05f * LowPolyRules.PaintGain), LowPolyPaint.PaintColour(Red));
        Assert.Equal(new Rgb(1f, 1f, 1f), LowPolyPaint.PaintColour(new Rgb(1f, 0.95f, 0.99f)));
    }

    /// <summary>
    /// A synthetic armour piece: a 4 x 4 diffuse whose painted plates are dark grey (the original's pre-paint shade) and whose unpainted rim is gold;
    /// the mask paints the body with R and a trim band with G. The unpainted colour is the gold, not the dark overall mean.
    /// </summary>
    [Fact]
    public void Unpainted_colour_is_the_mean_of_the_unpainted_texels_only()
    {
        const int n = 16;
        var albedo = new float[n * 4];
        var mask = new float[n * 4];
        for (int i = 0; i < n; i++)
        {
            bool rim = i % 4 == 0;          // one column unpainted
            bool trim = i / 4 == 3 && !rim; // the last row is secondary trim
            Set(albedo, i, rim ? Gold : new Rgb(0.1f, 0.1f, 0.1f));
            Set(mask, i, rim ? new Rgb(0, 0, 0) : trim ? new Rgb(0, 1, 0) : new Rgb(1, 0, 0));
        }
        var unpainted = LowPolyPaint.UnpaintedMean(albedo, mask);
        Assert.Equal(Gold.R, unpainted.R, 4);
        Assert.Equal(Gold.G, unpainted.G, 4);
        Assert.Equal(Gold.B, unpainted.B, 4);

        // every painted texel resolves to the primary, every rim texel to the gold: no texel reads the dark plate grey or the overall mean
        for (int i = 0; i < n; i++)
        {
            var c = LowPolyPaint.Resolve(new Rgb(mask[i * 4], mask[i * 4 + 1], mask[i * 4 + 2]), Red, unpainted);
            Assert.Equal(i % 4 == 0 ? unpainted : LowPolyPaint.PaintColour(Red), c);
        }
    }

    [Fact]
    public void A_fully_painted_piece_falls_back_to_the_overall_mean()
    {
        var albedo = new float[] { 0.2f, 0.2f, 0.2f, 1, 0.4f, 0.4f, 0.4f, 1 };
        var mask = new float[] { 1, 0, 0, 0, 0, 0, 1, 0 };
        var m = LowPolyPaint.UnpaintedMean(albedo, mask);
        Assert.Equal(0.3f, m.R, 4);
    }

    [Fact]
    public void Without_a_mask_the_unpainted_colour_is_the_overall_mean()
    {
        var albedo = new float[] { 0.2f, 0.4f, 0.6f, 1, 0.4f, 0.6f, 0.8f, 1 };
        var m = LowPolyPaint.UnpaintedMean(albedo, null);
        Assert.Equal(new Rgb(0.3f, 0.5f, 0.7f).R, m.R, 4);
        Assert.Equal(0.5f, m.G, 4);
        Assert.Equal(0.7f, m.B, 4);
    }

    [Fact]
    public void The_shader_lines_hold_the_same_threshold_and_read_only_the_primary()
    {
        string s = LowPolyPaint.VertexLines + LowPolyPaint.ShaderLines;
        Assert.Contains("0.5", s);
        Assert.Contains("primary", s);
        Assert.DoesNotContain("secondary", s);
        Assert.DoesNotContain("tertiary", s);
        Assert.Contains("step(0.5, vm.r + vm.g + vm.b)", LowPolyPaint.VertexLines);   // each vertex votes from its own UV: no stripes across UV islands
        Assert.Contains("varying float " + LowPolyPaint.Vote, LowPolyPaint.VertexLines);
        Assert.Contains(LowPolyPaint.Vote + " >= 0.5", LowPolyPaint.ShaderLines);
        Assert.Equal(0.5f, LowPolyPaint.PaintedThreshold);
        Assert.Equal(4f, LowPolyPaint.MaskMip);
    }

    static void Set(float[] a, int i, Rgb c) { a[i * 4] = c.R; a[i * 4 + 1] = c.G; a[i * 4 + 2] = c.B; a[i * 4 + 3] = 1f; }
}
