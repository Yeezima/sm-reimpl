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

    // ---- review 1 R3: the unpainted colour's sample (lowpoly-shapes-1218 T2 repair) ----

    /// <summary>The mip the client reads for the unpainted colour: the smallest whose sides are both at least 16 (B1's sample took the 4 x 4 mip and blew it up).</summary>
    [Theory]
    [InlineData(512, 512, 9, 5)]     // 16 x 16
    [InlineData(256, 512, 9, 4)]     // 16 x 32: box-averaged to 16 x 16
    [InlineData(1024, 256, 10, 4)]   // 64 x 16
    [InlineData(512, 512, 3, 3)]     // a short chain: its smallest level (64 x 64)
    [InlineData(512, 512, 0, 0)]     // no mipmaps: the image itself
    [InlineData(8, 8, 3, 0)]         // smaller than the sample: the image itself
    public void The_sample_mip_is_the_smallest_with_both_sides_at_least_16(int w, int h, int mips, int level)
    {
        Assert.Equal(level, LowPolyPaint.SampleLevel(w, h, mips));
        if (level > 0) Assert.True(w >> level >= LowPolyPaint.SampleSide && h >> level >= LowPolyPaint.SampleSide);
    }

    [Fact]
    public void Downsample_box_averages_to_16_by_16()
    {
        // 16 x 32: each output texel is the mean of two rows
        var src = new float[16 * 32 * 4];
        for (int y = 0; y < 32; y++)
            for (int x = 0; x < 16; x++) Set(src, y * 16 + x, y % 2 == 0 ? new Rgb(0, 0, 0) : new Rgb(1, 0.5f, 0.2f));
        var d = LowPolyPaint.Downsample(src, 16, 32);
        Assert.Equal(16 * 16 * 4, d.Length);
        for (int i = 0; i < 256; i++) { Assert.Equal(0.5f, d[i * 4], 4); Assert.Equal(0.25f, d[i * 4 + 1], 4); Assert.Equal(0.1f, d[i * 4 + 2], 4); }

        // 4 x 4: each source texel covers a 4 x 4 block (nearest, no blur between zones)
        var small = new float[16 * 4];
        Set(small, 0, Gold);
        var up = LowPolyPaint.Downsample(small, 4, 4);
        Assert.Equal(Gold.R, up[0], 4);
        Assert.Equal(Gold.R, up[(3 * 16 + 3) * 4], 4);
        Assert.Equal(0f, up[4 * 4], 4);
    }

    /// <summary>The texels a mesh's UVs use: the left half of UV space covered by two triangles; a UV past 1 wraps (the textures repeat).</summary>
    [Fact]
    public void Coverage_marks_only_the_texels_the_uvs_use()
    {
        float[] uv = [0f, 0f, 0.5f, 0f, 0.5f, 1f, 0f, 1f];
        int[] tris = [0, 1, 2, 0, 2, 3];
        var c = LowPolyPaint.Coverage(uv, tris);
        Assert.Equal(256, c.Length);
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++) Assert.True(x < 8 ? c[y * 16 + x] > 0.99f : c[y * 16 + x] == 0f, $"cell {x},{y}: {c[y * 16 + x]}");

        float[] wrapped = [1f, 0f, 1.5f, 0f, 1.5f, 1f, 1f, 1f];
        Assert.Equal(c, LowPolyPaint.Coverage(wrapped, tris));

        // a sliver thinner than a cell still counts its cells
        float[] sliver = [0.70f, 0.1f, 0.71f, 0.1f, 0.705f, 0.9f];
        var s = LowPolyPaint.Coverage(sliver, [0, 1, 2]);
        Assert.True(s[8 * 16 + 11] > 0f, "the sliver's cell is used");
        Assert.Equal(0f, s[8 * 16 + 2]);
    }

    /// <summary>
    /// Review 1 R3: an atlas whose unused texels are black padding (mask 0) and whose used unpainted texels are gold. Without the coverage the padding counts
    /// as unpainted and the colour goes dark; with it the colour is the gold.
    /// </summary>
    [Fact]
    public void Atlas_padding_does_not_count_as_unpainted()
    {
        const int n = 256;
        var albedo = new float[n * 4];
        var mask = new float[n * 4];
        for (int i = 0; i < n; i++)
        {
            int x = i % 16;
            bool used = x < 8, painted = x < 4;
            Set(albedo, i, !used ? new Rgb(0f, 0f, 0f) : painted ? new Rgb(0.1f, 0.1f, 0.1f) : Gold);
            Set(mask, i, painted ? new Rgb(1, 0, 0) : new Rgb(0, 0, 0));
        }
        float[] uv = [0f, 0f, 0.5f, 0f, 0.5f, 1f, 0f, 1f];
        var coverage = LowPolyPaint.Coverage(uv, [0, 1, 2, 0, 2, 3]);

        var without = LowPolyPaint.UnpaintedMean(albedo, mask);
        Assert.True(without.R < 0.4f, $"padding counted: {without}");
        var with = LowPolyPaint.UnpaintedMean(albedo, mask, coverage);
        Assert.Equal(Gold.R, with.R, 3);
        Assert.Equal(Gold.G, with.G, 3);
        Assert.Equal(Gold.B, with.B, 3);
    }

    [Fact]
    public void With_no_used_unpainted_texel_the_used_texels_mean_is_taken()
    {
        var albedo = new float[] { 0.2f, 0.2f, 0.2f, 1, 0.4f, 0.4f, 0.4f, 1, 0f, 0f, 0f, 1 };
        var mask = new float[] { 1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0 };
        var m = LowPolyPaint.UnpaintedMean(albedo, mask, [1f, 1f, 0f]);
        Assert.Equal(0.3f, m.R, 4);   // the third texel (black padding) is not used
    }

    // ---- MCL QA g3 C1: the shoulder pad's main zone (lowpoly-shapes-1218 T2 pad repair) ----

    static readonly Rgb Green = new(0.164f, 0.419f, 0.211f);
    static readonly Rgb DarkTrim = new(0.141f, 0.141f, 0.141f);

    /// <summary>
    /// A synthetic shoulder pad as the game's pads are laid out (live data on e7dd39ab: mask mean R 0.18, G 0.30): the dome is the secondary (G) zone, a rim
    /// band the primary (R) zone, and the slot's primary is a dark trim colour while its secondary is the scheme's green. The pad reads in the green.
    /// </summary>
    [Fact]
    public void A_pad_whose_dome_is_the_secondary_zone_reads_in_the_secondary()
    {
        var mask = new float[256 * 4];
        for (int i = 0; i < 256; i++) Set(mask, i, i / 16 < 5 ? new Rgb(1, 0, 0) : i / 16 < 14 ? new Rgb(0, 1, 0) : new Rgb(0, 0, 0));
        var shares = LowPolyPaint.ZoneShares(mask);
        Assert.True(shares.G > shares.R, $"dome not the larger zone: {shares}");
        Assert.Equal(1, LowPolyPaint.MainZone(shares));
        Assert.Equal(Green, LowPolyPaint.PieceColour(mask, null, DarkTrim, Green, Black));
    }

    /// <summary>A plate painted mostly in the primary (a torso, an arm) keeps the primary, even with a secondary trim band.</summary>
    [Fact]
    public void A_plate_painted_mostly_in_the_primary_keeps_the_primary()
    {
        var mask = new float[256 * 4];
        for (int i = 0; i < 256; i++) Set(mask, i, i / 16 < 10 ? new Rgb(1, 0, 0) : i / 16 < 13 ? new Rgb(0, 1, 0) : new Rgb(0, 0, 1));
        Assert.Equal(0, LowPolyPaint.MainZone(LowPolyPaint.ZoneShares(mask)));
        Assert.Equal(Green, LowPolyPaint.PieceColour(mask, null, Green, DarkTrim, Gold));
    }

    [Fact]
    public void Zone_shares_follow_the_strongest_channel_and_ignore_unpainted_and_unused_texels()
    {
        // texel 0: primary; 1: tertiary; 2: secondary but not used; 3: unpainted
        var mask = new float[] { 0.9f, 0.1f, 0f, 0, 0.1f, 0.2f, 0.7f, 0, 0f, 1f, 0f, 0, 0.1f, 0.1f, 0.1f, 0 };
        var shares = LowPolyPaint.ZoneShares(mask, [1f, 1f, 0f, 1f]);
        Assert.Equal(0.5f, shares.R, 4);
        Assert.Equal(0f, shares.G, 4);
        Assert.Equal(0.5f, shares.B, 4);
        Assert.Equal(0, LowPolyPaint.MainZone(shares));   // a tie goes to the primary
        Assert.Equal(new Rgb(0, 0, 0), LowPolyPaint.ZoneShares(new float[] { 0.1f, 0.1f, 0.1f, 0 }));
        Assert.Equal(0, LowPolyPaint.MainZone(new Rgb(0, 0, 0)));
        Assert.Equal(2, LowPolyPaint.MainZone(new Rgb(0.2f, 0.3f, 0.5f)));
        // the live shares on e7dd39ab: pads move to the secondary, near-even torso and helmet surfaces keep the primary
        Assert.Equal(1, LowPolyPaint.MainZone(new Rgb(0.43f, 0.57f, 0f)));
        Assert.Equal(1, LowPolyPaint.MainZone(new Rgb(0.44f, 0.56f, 0f)));
        Assert.Equal(0, LowPolyPaint.MainZone(new Rgb(0.40f, 0.43f, 0.17f)));
        Assert.Equal(0, LowPolyPaint.MainZone(new Rgb(0.49f, 0.51f, 0f)));
        Assert.Equal(1.15f, LowPolyPaint.ZoneMargin);
        Assert.Equal(Gold, LowPolyPaint.ZoneColour(2, Red, Green, Gold));
    }

    static void Set(float[] a, int i, Rgb c) { a[i * 4] = c.R; a[i * 4 + 1] = c.G; a[i * 4 + 2] = c.B; a[i * 4 + 3] = 1f; }
}
