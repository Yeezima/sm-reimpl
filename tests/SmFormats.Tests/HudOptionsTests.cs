using SmClient.Customizer.Model;

namespace SmFormats.Tests;

/// <summary>HUD options (owner 2026-12-01): scale and opacity, per-element scale, edit-mode anchoring, clamp and snapping, profiles, the share code, Show HUD's session state and the team colours' ΔE.</summary>
public class HudOptionsTests
{
    const float W169 = 1920f, H = 1080f;

    [Fact]
    public void The_defaults_are_todays_hud()
    {
        var d = HudSettings.Default;
        Assert.Equal(1f, d.Scale); Assert.Equal(1f, d.Opacity); Assert.Equal(1f, d.Vignette);
        Assert.Equal(3, d.FeedLines); Assert.Equal(4f, d.FeedSeconds);
        Assert.Equal(TeamColourSet.Original, d.Colours);
        Assert.All(Enum.GetValues<HudElement>(), e => Assert.True(d.IsShown(e)));
        Assert.All(Enum.GetValues<HudPart>(), p => Assert.Equal(HudPartLayout.Default, d.Part(p)));
        // At 100 % and unmoved every part draws exactly where it does today (identity transform).
        foreach (var p in Enum.GetValues<HudPart>())
        {
            var pl = HudLayout.Place(p, d.Part(p), d.PartScale(p), W169);
            Assert.Equal(1f, pl.Scale);
            Assert.Equal((0f, 0f), pl.Offset);
        }
    }

    [Theory]
    [InlineData(0.5f, 0.75f)] [InlineData(0.77f, 0.75f)] [InlineData(1.12f, 1.1f)] [InlineData(2f, 1.25f)] [InlineData(float.NaN, 1f)]
    public void Hud_scale_is_snapped_to_its_range(float asked, float expected) => Assert.Equal(expected, (HudSettings.Default with { Scale = asked }).Clamped().Scale, 3);

    [Theory]
    [InlineData(0.1f, 0.4f)] [InlineData(0.62f, 0.6f)] [InlineData(1.5f, 1f)]
    public void Opacity_is_snapped_to_40_to_100_percent(float asked, float expected) => Assert.Equal(expected, (HudSettings.Default with { Opacity = asked }).Clamped().Opacity, 3);

    [Fact]
    public void Feed_lines_and_time_and_vignette_stay_in_range()
    {
        var s = (HudSettings.Default with { FeedLines = 12, FeedSeconds = 1.2f, Vignette = -1f }).Clamped();
        Assert.Equal(8, s.FeedLines); Assert.Equal(3f, s.FeedSeconds); Assert.Equal(0f, s.Vignette);
    }

    [Fact]
    public void Per_element_scale_multiplies_the_global_scale()
    {
        var s = (HudSettings.Default with { Scale = 1.2f }).WithPartScale(HudPart.WeaponBox, 1.5f).WithPartScale(HudPart.NameTags, 0.5f);
        Assert.Equal(1.8f, s.PartScale(HudPart.WeaponBox), 3);
        Assert.Equal(0.6f, s.PartScale(HudPart.NameTags), 3);
        Assert.Equal(1.2f, s.PartScale(HudPart.KillFeed), 3);
        // The score box's own scale sizes the team score bars too (one element on the elements screen).
        var t = HudSettings.Default.WithElementScale(HudElement.ScoreBox, 0.8f);
        Assert.Equal(0.8f, t.PartScale(HudPart.MatchBar), 3);
        Assert.Equal(0.8f, t.PartScale(HudPart.ScoreBox), 3);
        Assert.Equal(1f, HudSettings.Default.WithPartScale(HudPart.ScoreBox, 0.8f).PartScale(HudPart.MatchBar), 3);   // edit mode sizes them apart
        // A part scale outside 50-150 % is clamped.
        Assert.Equal(1.5f, HudSettings.Default.WithPartScale(HudPart.Vitals, 3f).Part(HudPart.Vitals).Scale, 3);
    }

    [Fact]
    public void An_unmoved_part_scales_toward_its_screen_anchor()
    {
        var b0 = HudLayout.DefaultBox(HudPart.WeaponBox, W169);
        var pl = HudLayout.Place(HudPart.WeaponBox, HudPartLayout.Default, 1.25f, W169);
        Assert.Equal((W169 - b0.Right) * 1.25f, W169 - pl.Box.Right, 3);    // bottom-right anchored: the part and its margins scale toward the corner
        Assert.Equal((H - b0.Bottom) * 1.25f, H - pl.Box.Bottom, 3);
        // Neighbours keep their order: at 125 % the score box still stands right of the match bar's bars.
        var bar = HudLayout.Place(HudPart.MatchBar, HudPartLayout.Default, 1.25f, W169).Box;
        var score = HudLayout.Place(HudPart.ScoreBox, HudPartLayout.Default, 1.25f, W169).Box;
        Assert.Equal(HudLayout.DefaultBox(HudPart.ScoreBox, W169).X - HudLayout.DefaultBox(HudPart.MatchBar, W169).X, (score.X - bar.X) / 1.25f, 3);
        Assert.Equal(b0.W * 1.25f, pl.Box.W, 3);
        // A top-centre part stays centred on the screen.
        var v = HudLayout.Place(HudPart.Vitals, HudPartLayout.Default, 0.75f, W169);
        Assert.Equal(HudLayout.DefaultBox(HudPart.Vitals, W169).Y * 0.75f, v.Box.Y, 3);
        Assert.Equal(HudLayout.DefaultBox(HudPart.Vitals, W169).X + 322f * 0.25f, v.Box.X, 3);   // about the screen's centre line
    }

    [Fact]
    public void Hidden_elements_hide_their_parts()
    {
        var s = HudSettings.Default.WithShown(HudElement.ScoreBox, false);
        Assert.False(s.PartShown(HudPart.ScoreBox));
        Assert.False(s.PartShown(HudPart.MatchBar));
        Assert.True(s.PartShown(HudPart.Vitals));
        Assert.True(s.PartShown(HudPart.Prompts));
    }

    [Fact]
    public void A_moved_part_keeps_its_distance_to_the_nearest_edges_across_resolutions()
    {
        // Dropped in the top-left corner on a 1280 x 720 window (virtual 1920 x 1080).
        float vw720 = HudLayout.VirtualWidth(1280, 720);
        Assert.Equal(W169, vw720, 3);
        var box = new HudRect(40f, 50f, 500f, 214f);
        var layout = HudLayout.Anchor(box, vw720, H, 1f);
        Assert.Equal((0f, 0f), (layout.Ax, layout.Ay));
        var at720 = HudLayout.Place(HudPart.WeaponBox, layout, 1f, vw720).Box;
        Assert.Equal(box, at720);
        // 2560 x 1440: the same virtual place (and so the same place in screen pixels times 2).
        var at1440 = HudLayout.Place(HudPart.WeaponBox, layout, 1f, HudLayout.VirtualWidth(2560, 1440)).Box;
        Assert.Equal(at720, at1440);
        // A part dropped near the bottom-right keeps its margins on a 4:3 window (1440 virtual wide).
        var right = new HudRect(W169 - 520f, H - 230f, 500f, 214f);
        var rl = HudLayout.Anchor(right, W169, H, 1f);
        Assert.Equal((1f, 1f), (rl.Ax, rl.Ay));
        float vw43 = HudLayout.VirtualWidth(1024, 768);
        Assert.Equal(1440f, vw43, 3);
        var at43 = HudLayout.Place(HudPart.WeaponBox, rl, 1f, vw43).Box;
        Assert.Equal(20f, vw43 - at43.Right, 3);
        Assert.Equal(16f, H - at43.Bottom, 3);
        // A centred part stays centred.
        var mid = new HudRect(W169 / 2f - 300f, 400f, 600f, 76f);
        var ml = HudLayout.Anchor(mid, W169, H, 1f);
        Assert.Equal(0.5f, ml.Ax);
        Assert.Equal(vw43 / 2f, HudLayout.Place(HudPart.Vitals, ml, 1f, vw43).Box.CentreX, 3);
    }

    [Fact]
    public void Boxes_stay_inside_the_screen()
    {
        // A part stored far outside (a hand edit, or a wide window's place on a narrow one) is drawn inside.
        var off = new HudPartLayout(1f, true, 1f, 1f, 900f, 900f);
        var b = HudLayout.Place(HudPart.WeaponBox, off, 1f, 1440f).Box;
        Assert.True(b.X >= 0f && b.Right <= 1440f + 1e-3f && b.Y >= 0f && b.Bottom <= H + 1e-3f);
        var neg = HudLayout.Place(HudPart.KillFeed, new HudPartLayout(1f, true, 0f, 0f, -500f, -500f), 1.5f, W169).Box;
        Assert.Equal(0f, neg.X); Assert.Equal(0f, neg.Y);
        // Larger than the screen: pinned to the top-left.
        var huge = HudLayout.Clamp(new HudRect(300f, 300f, 3000f, 2000f), W169);
        Assert.Equal((0f, 0f), (huge.X, huge.Y));
        // At 150 % x 125 % on 4:3 an unmoved bottom-right part is still inside.
        var big = HudLayout.Place(HudPart.WeaponBox, HudPartLayout.Default, 1.875f, 1440f).Box;
        Assert.True(big.X >= 0f && big.Y >= 0f);
    }

    [Fact]
    public void Snapping_finds_the_grid_the_centre_line_and_other_edges()
    {
        // The grid: 7 units from x 120.
        var (x, _, g) = HudLayout.Snap(127f, 333f, 100f, 50f, [], W169);
        Assert.Equal(120f, x);
        Assert.Contains(g, s => s.Vertical && s.Reason == "GRID");
        // The centre line: the box's centre within 10 units of the screen's (it wins over a grid line nearer still).
        var (cx, _, cg) = HudLayout.Snap(W169 / 2f - 50f + 6f, 333f, 100f, 50f, [], W169);
        Assert.Equal(W169 / 2f - 50f, cx);
        Assert.Contains(cg, s => s.Vertical && s.Reason == "CENTRE LINE");
        // Bottom edges level with another part.
        var other = new HudRect(70f, 880f, 404f, 100f);
        var (_, y, yg) = HudLayout.Snap(1000f, 980f - 214f + 4f, 500f, 214f, [other], W169);
        Assert.Equal(980f - 214f, y);
        Assert.Contains(yg, s => !s.Vertical && s.Reason == "BOTTOM EDGES LEVEL" && s.At == 980f);
        // Nothing near: no snap and no guide.
        var (fx, fy, none) = HudLayout.Snap(1033f, 585f, 77f, 33f, [], W169);
        Assert.Equal((1033f, 585f), (fx, fy));
        Assert.Empty(none);
    }

    [Fact]
    public void A_corner_drag_sets_the_parts_own_scale()
    {
        float w0 = HudLayout.DefaultBox(HudPart.WeaponBox, W169).W;
        Assert.Equal(1.1f, HudLayout.ScaleFromWidth(HudPart.WeaponBox, w0 * 1.1f, 1f, W169), 3);
        Assert.Equal(1.5f, HudLayout.ScaleFromWidth(HudPart.WeaponBox, w0 * 9f, 1f, W169), 3);
        Assert.Equal(0.5f, HudLayout.ScaleFromWidth(HudPart.WeaponBox, 1f, 1f, W169), 3);
        Assert.Equal(1f, HudLayout.ScaleFromWidth(HudPart.WeaponBox, w0 * 1.2f, 1.2f, W169), 3);
    }

    static HudSettings Busy() => (HudSettings.Default with { Scale = 1.15f, Opacity = 0.65f, Vignette = 0.3f, FeedLines = 6, FeedSeconds = 9f, Colours = TeamColourSet.Custom, CustomAlly = 0x11AA33FF, CustomEnemy = 0xCC22EE80 })
        .WithShown(HudElement.NameTags, false).WithShown(HudElement.HitMarkers, false)
        .WithPartScale(HudPart.WeaponBox, 1.35f)
        .WithPart(HudPart.KillFeed, new HudPartLayout(0.85f, true, 0f, 1f, 22f, -40f))
        .WithPart(HudPart.Vitals, new HudPartLayout(1f, true, 0.5f, 0.5f, -12f, 300f));

    [Fact]
    public void Profiles_save_load_and_delete()
    {
        var store = HudStore.Default with { Current = Busy() };
        var saved = store.SaveProfile("  competitive  ")!;
        Assert.Equal("COMPETITIVE", saved.Selected);
        Assert.Single(saved.Profiles);
        var reset = saved with { Current = HudSettings.Default };
        var loaded = reset.LoadProfile("competitive")!;
        Assert.Equal(Busy(), loaded.Current);   // LOAD applies the profile
        Assert.Null(reset.LoadProfile("nope"));
        Assert.Null(store.SaveProfile("   "));
        var deleted = loaded.DeleteProfile("COMPETITIVE")!;
        Assert.Empty(deleted.Profiles);
        Assert.Equal("", deleted.Selected);
        Assert.Equal(Busy(), deleted.Current);   // DELETE keeps the settings in use
        // Saved twice under one name: replaced, not doubled.
        var twice = saved.SaveProfile("COMPETITIVE")!;
        Assert.Single(twice.Profiles);
    }

    [Fact]
    public void The_store_round_trips_through_its_file_and_a_default_store_writes_none()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sm-hud-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = (HudStore.Default with { Current = Busy() }).SaveProfile("Comp")!.SaveProfile("Two")!;
            Assert.Null(store.WriteFile(dir));
            var back = HudStore.ReadFile(dir);
            Assert.Equal(store.Current, back.Current);
            Assert.Equal(store.Profiles.Select(p => p.Name), back.Profiles.Select(p => p.Name));
            Assert.Equal(store.Profiles[0].Settings, back.Profiles[0].Settings);
            Assert.Equal("TWO", back.Selected);
            Assert.Null(HudStore.Default.WriteFile(dir));
            Assert.False(File.Exists(Path.Combine(dir, HudStore.FileName)));
            // A damaged file gives the defaults.
            File.WriteAllText(Path.Combine(dir, HudStore.FileName), "{ not json");
            Assert.True(HudStore.ReadFile(dir).IsDefault);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void Show_hud_is_not_persisted()
    {
        HudSession.ResetForTests();
        Assert.True(HudSession.Shown);
        HudSession.Toggle();
        Assert.False(HudSession.Shown);
        // Nothing of Show HUD is in the settings, the file or the share code.
        var json = (HudStore.Default with { Current = Busy() }).ToJson();
        Assert.DoesNotContain("show", json.Replace("\"shown\"", ""), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(typeof(HudSettings).GetProperties(), p => p.Name.Contains("ShowHud", StringComparison.OrdinalIgnoreCase) || p.Name == "Visible");
        HudSession.ResetForTests();
        Assert.True(HudSession.Shown);   // every launch starts shown
    }

    [Fact]
    public void The_share_code_round_trips_the_whole_profile()
    {
        foreach (var s in new[] { HudSettings.Default, Busy(), HudSettings.Default with { Colours = TeamColourSet.HighContrast } })
        {
            string code = HudShareCode.Encode(s);
            Assert.StartsWith("SMH1-", code);
            var back = HudShareCode.Decode(code, out var error);
            Assert.True(back is not null, error);
            Assert.Equal(s.Clamped(), back);
            // Case, spaces and missing dashes do not matter.
            Assert.Equal(back, HudShareCode.Decode(" " + code.ToLowerInvariant().Replace("-", " ") + " ", out _));
        }
    }

    /// <summary>
    /// B8-HUD3 (lead 51 review L2): the share code carries POINT ICONS and every capture point setting (version 2); a profile without point changes still writes version 1, the code older clients
    /// wrote and read, and a version 1 code reads with default point settings.
    /// </summary>
    [Fact]
    public void The_share_code_carries_the_point_settings_and_keeps_old_codes_readable()
    {
        var pts = PointHudSettings.Default with
        {
            StandardScale = 1.25f, LabelOffset = -30f, BeamHeight = 1.75f, BeamWidth = 0.5f, BeamIntensity = 0.35f, EdgeScale = 0.8f, EdgeInset = -40f, BarScale = 1.5f, BarOffset = 60f,
            RowX = -600f, RowY = 245f, RowScale = 0.65f, Wear = 0.4f, BlinkSpeed = 1.7f, RowVisible = false,
        };
        pts = pts.WithOverride(PointSlot.HeldOurs, 0x00FFFFFF).WithOverride(PointSlot.HeldEnemy, 0x2E7DFFFF).WithOverride(PointSlot.Flash, 0xFF00FFFF);
        foreach (var s in new[]
        {
            Busy() with { PointIcons = PointIconMode.Original, Points = pts },
            HudSettings.Default with { PointIcons = PointIconMode.New },
            HudSettings.Default with { Points = PointHudSettings.Default with { Wear = 0f } },
            HudSettings.Default with { Points = PointHudSettings.Default.WithOverride(PointSlot.CaptureEnemy, 0xFF8000FF) },
        })
        {
            string code = HudShareCode.Encode(s);
            var back = HudShareCode.Decode(code, out var error);
            Assert.True(back is not null, error);
            Assert.Equal(s.Clamped(), back);
            Assert.Equal(s.PointIcons, back!.PointIcons);
            Assert.Equal(s.Clamped().Points, back.Points);
        }
        // No point changes: version 1 (the first byte after the prefix decodes to 1), byte for byte the code of the version before batch 8.
        Assert.Equal(OldBusyCode, HudShareCode.Encode(Busy()));
        var old = HudShareCode.Decode(OldBusyCode, out var e);
        Assert.True(old is not null, e);
        Assert.Equal(PointIconMode.Auto, old!.PointIcons);
        Assert.Equal(PointHudSettings.Default, old.Points);
        Assert.Equal(Busy().Clamped(), old);
        // A version 2 code cut inside its point block, with its check rewritten to match (so only the point block's own reading can refuse it), is refused, not half-read (b8b, review L4).
        var full = CodeBytes(HudShareCode.Encode(Busy() with { Points = pts }));
        for (int cut = 1; cut <= 6; cut++)
        {
            var body = full[..^(1 + cut)];
            Assert.Null(HudShareCode.Decode(CodeOf(body), out var cutError));
            Assert.Equal("The code is damaged or incomplete.", cutError);
        }
    }

    /// <summary>
    /// b8b (review L6): a point mask with a bit this build does not know (a field added later) is refused as a newer version, not read as damaged or dropped; and every property of
    /// <see cref="PointHudSettings"/> is one the code carries (a new property fails here until the share code learns it).
    /// </summary>
    [Fact]
    public void A_point_field_from_a_later_version_is_refused_as_newer()
    {
        var bytes = CodeBytes(HudShareCode.Encode(HudSettings.Default with { PointIcons = PointIconMode.New }));   // ... icons, mask 0 0 0 0, crc
        Assert.Equal(2, bytes[0]);
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, bytes[^5..^1]);
        Assert.NotNull(HudShareCode.Decode(CodeOf(bytes[..^1]), out _));   // rewriting the check alone changes nothing
        foreach (int bit in new[] { 20, 21, 25, 31 })
        {
            var body = bytes[..^1];
            uint mask = 1u << bit;
            body[^4] = (byte)(mask >> 24); body[^3] = (byte)(mask >> 16); body[^2] = (byte)(mask >> 8); body[^1] = (byte)mask;
            Assert.Null(HudShareCode.Decode(CodeOf(body), out var error));
            Assert.Equal(HudShareCode.NewerVersion, error);
        }
        // b8b round 2 (review nit): a point icon mode this build does not know (a later mode) is refused the same way.
        var later = bytes[..^1];
        later[^5] = (byte)(Enum.GetValues<PointIconMode>().Max(m => (int)m) + 1);
        Assert.Null(HudShareCode.Decode(CodeOf(later), out var iconError));
        Assert.Equal(HudShareCode.NewerVersion, iconError);
        // 14 numeric fields, RowVisible and the five colour overrides: the fields the point block carries.
        var props = typeof(PointHudSettings).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance).Where(p => p.CanWrite).Select(p => p.Name).Order().ToArray();
        Assert.Equal(new[] { "BarOffset", "BarScale", "BeamHeight", "BeamIntensity", "BeamWidth", "BlinkSpeed", "CaptureEnemy", "CaptureOurs", "EdgeInset", "EdgeScale", "Flash", "HeldEnemy", "HeldOurs",
            "LabelOffset", "RowScale", "RowVisible", "RowX", "RowY", "StandardScale", "Wear" }, props);
    }

    /// <summary>
    /// Owner 2026-12-09, lead 52 item 32: the HUD editor offers no "Blink colour"; an old saved setting (<c>hud.json</c>, a profile) and an old share code with one still load, keep the value on
    /// save (stored slot order and share-code bits unchanged), and no point look uses it (the word never blinks since items 21-23).
    /// </summary>
    [Fact]
    public void The_blink_colour_is_gone_from_the_editor_but_old_settings_and_codes_still_load()
    {
        Assert.DoesNotContain(PointSlot.Flash, PointHudSettings.EditorColourSlots);
        Assert.Equal(PointHudSettings.ColourSlots.Where(s => s != PointSlot.Flash), PointHudSettings.EditorColourSlots);
        Assert.Equal(PointSlot.Flash, PointHudSettings.ColourSlots[^1]);   // share-code colour bit 19: unchanged

        // An old saved setting with a blink colour and speed.
        var node = System.Text.Json.Nodes.JsonNode.Parse("""{ "flash": "#FF00FF", "blinkSpeed": 1.5, "heldEnemy": "#4499FF" }""");
        var read = PointHudSettings.Read(node);
        Assert.Equal(0xFF00FFFFu, read.Override(PointSlot.Flash) | 0xFF);
        Assert.Equal(1.5f, read.BlinkSpeed);
        var written = read.Write();
        Assert.NotNull(written);
        Assert.Equal(read, PointHudSettings.Read(written));   // the ignored value is not lost on save

        // An old share code with a blink colour.
        var s = HudSettings.Default with { Points = PointHudSettings.Default.WithOverride(PointSlot.Flash, 0xFF00FFFF) };
        var back = HudShareCode.Decode(HudShareCode.Encode(s), out var error);
        Assert.True(back is not null, error);
        Assert.Equal(0xFF00FFFFu, back!.Points.Override(PointSlot.Flash) | 0xFF);

        // Ignored: no look in any state asks for the word blink, so the flash colour is never drawn.
        foreach (var owner in Enum.GetValues<PointRel>())
            foreach (var side in Enum.GetValues<PointRel>())
                foreach (bool contested in new[] { false, true })
                    foreach (bool working in new[] { false, true })
                    {
                        var look = PointHudRules.Look(owner, side, 0.5f, contested, working);
                        Assert.False(look.Blink);
                        Assert.NotEqual(PointSlot.Flash, look.WordColour);
                        Assert.NotEqual(PointSlot.Flash, look.Bar);
                    }
    }

    const string ShareAlphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>A share code's bytes (the check byte last), read as <see cref="HudShareCode"/> reads them.</summary>
    static byte[] CodeBytes(string code)
    {
        var bytes = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (char c in code[HudShareCode.Prefix.Length..].Replace("-", ""))
        {
            buffer = (buffer << 5) | ShareAlphabet.IndexOf(c); bits += 5;
            if (bits >= 8) { bytes.Add((byte)(buffer >> (bits - 8))); bits -= 8; buffer &= (1 << bits) - 1; }
        }
        return bytes.ToArray();
    }

    /// <summary>A code for <paramref name="body"/> with a matching check byte (CRC-8, polynomial 0x07), as a hand-made or later-version code would be.</summary>
    static string CodeOf(byte[] body)
    {
        byte crc = 0;
        foreach (byte d in body) { crc ^= d; for (int k = 0; k < 8; k++) crc = (byte)((crc & 0x80) != 0 ? (crc << 1) ^ 0x07 : crc << 1); }
        var data = body.Append(crc).ToArray();
        var sb = new System.Text.StringBuilder(HudShareCode.Prefix);
        int buffer = 0, bits = 0;
        foreach (byte d in data)
        {
            buffer = (buffer << 8) | d; bits += 8;
            while (bits >= 5) { sb.Append(ShareAlphabet[(buffer >> (bits - 5)) & 31]); bits -= 5; }
        }
        if (bits > 0) sb.Append(ShareAlphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    /// <summary><see cref="Busy"/>'s share code as written before batch 8 (version 1).</summary>
    const string OldBusyCode = "SMH1-05SM-27G6-1431-3AHK-ZZ62-5VM0-AW02-8011-GXAG-9ZZM-04P0-400P-ZZC2-T";

    [Fact]
    public void A_damaged_or_foreign_code_is_refused()
    {
        string code = HudShareCode.Encode(Busy());
        char last = code[^1];
        string damaged = code[..^1] + (last == '0' ? '1' : '0');
        Assert.Null(HudShareCode.Decode(damaged, out var e1)); Assert.NotEmpty(e1);
        Assert.Null(HudShareCode.Decode("SMX1-ABCD", out var e2)); Assert.NotEmpty(e2);
        Assert.Null(HudShareCode.Decode("SMH1-12", out _));
        Assert.Null(HudShareCode.Decode(null, out _));
    }

    [Fact]
    public void Team_colour_sets_clear_the_colour_blind_check()
    {
        foreach (var set in Enum.GetValues<TeamColourSet>().Where(s => s != TeamColourSet.Custom))
        {
            var pair = TeamColours.Of(set);
            Assert.True(TeamColours.DeltaE(pair.Ally, pair.Enemy) >= TeamColours.MinDeltaE, $"{set} normal vision");
            if (pair.Target is { } target) Assert.True(TeamColours.DeltaE(pair.Ally, pair.Enemy, target) >= TeamColours.MinDeltaE, $"{set} {target}");
        }
        // Original (nudged) clears deuteranopia, and every type.
        var o = TeamColours.Of(TeamColourSet.Original);
        Assert.InRange(TeamColours.DeltaE(o.Ally, o.Enemy, ColourVision.Deuteranopia), 40.0, 42.0);
        Assert.True(TeamColours.WorstDeltaE(o.Ally, o.Enemy) >= 40.0);
        // The un-nudged red did not (why it was nudged), and the nudge stays small (close to the original look).
        Assert.True(TeamColours.DeltaE(TeamColours.OriginalGold, TeamColours.OriginalRed, ColourVision.Deuteranopia) < 40.0);
        Assert.InRange(TeamColours.DeltaE(TeamColours.OriginalRed, o.Enemy), 1.0, 15.0);
        // High contrast and the colour-blind safe set clear all three types.
        foreach (var set in new[] { TeamColourSet.HighContrast, TeamColourSet.Deuteranopia })
        {
            var p = TeamColours.Of(set);
            foreach (var v in new[] { ColourVision.Deuteranopia, ColourVision.Protanopia, ColourVision.Tritanopia })
                Assert.True(TeamColours.DeltaE(p.Ally, p.Enemy, v) >= 40.0, $"{set} {v}");
        }
        Assert.Equal("COLOUR-BLIND SAFE", TeamColours.Label(TeamColourSet.Deuteranopia));
    }

    [Fact]
    public void The_simulation_matches_the_mockups_reference_numbers()
    {
        // The mockup r2 07 sheet's numbers (its own rounded colours): Blue / Red 126 normal, 120 deuteranopia; the old high-contrast cyan / magenta 43 deuteranopia.
        Assert.InRange(TeamColours.DeltaE(0x4499FFFF, 0xF0302AFF), 124.0, 128.0);
        Assert.InRange(TeamColours.DeltaE(0x4499FFFF, 0xF0302AFF, ColourVision.Deuteranopia), 116.0, 122.0);
        Assert.InRange(TeamColours.DeltaE(0x00FFFFFF, 0xFF00FFFF, ColourVision.Deuteranopia), 41.0, 45.0);
        Assert.Equal(0.0, TeamColours.DeltaE(0x123456FF, 0x123456FF), 6);
    }

    [Fact]
    public void Hex_colours_read_and_write()
    {
        Assert.True(TeamColours.TryParseHex("#E6122C", out var c)); Assert.Equal(0xE6122CFFu, c);
        Assert.True(TeamColours.TryParseHex("11aa3380", out var d)); Assert.Equal(0x11AA3380u, d);
        Assert.False(TeamColours.TryParseHex("#12345", out _));
        Assert.Equal("#E6122CFF", TeamColours.Hex(0xE6122CFF));
    }

    [Fact]
    public void Profile_names_are_cleaned()
    {
        Assert.Equal("COMP 2", HudStore.CleanName("  comp 2 "));
        Assert.Equal("", HudStore.CleanName("\t"));
        Assert.Equal(HudStore.MaxNameLength, HudStore.CleanName(new string('a', 60)).Length);
        Assert.Equal("AB", HudStore.CleanName("a<>b"));
    }
}
